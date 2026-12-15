namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    internal interface IMagnetSettingsLoader
    {
        String PreferencesDirectory { get; }

        String PreferencesFileName { get; }

        MagnetLoadResult Load();
    }

    /// <summary>
    /// Reads Magnet 3.x settings from <c>~/Library/Preferences/com.crowdcafe.windowmagnet.plist</c>
    /// via <c>/usr/bin/plutil -convert xml1 -o -</c>, falling back to Magnet.app's bundled
    /// default JSON files if the user plist does not exist yet.
    /// </summary>
    internal sealed class MagnetSettingsLoader : IMagnetSettingsLoader
    {
        private const String PlutilPath = "/usr/bin/plutil";
        private const Int32 PlutilTimeoutMs = 5000;
        private const String DefaultPlistFileName = "com.crowdcafe.windowmagnet.plist";
        private const String DefaultAppResourcesDir = "/Applications/Magnet.app/Contents/Resources";

        private readonly String _plistPath;
        private readonly String _appResourcesDir;

        public MagnetSettingsLoader(String? plistPath = null, String? appResourcesDir = null)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            this._plistPath = plistPath ?? Path.Combine(home, "Library", "Preferences", DefaultPlistFileName);
            this._appResourcesDir = appResourcesDir ?? DefaultAppResourcesDir;
        }

        public String PreferencesDirectory => Path.GetDirectoryName(this._plistPath) ?? String.Empty;

        public String PreferencesFileName => Path.GetFileName(this._plistPath);

        public MagnetLoadResult Load()
        {
            if (File.Exists(this._plistPath))
            {
                var plistResult = this.LoadFromUserPlist();
                if (plistResult.Success)
                {
                    return plistResult;
                }

                // If the user plist exists but lacks command keys (fresh Magnet install before first edit),
                // fall back to app bundle defaults; if the plist is corrupted or plutil failed, surface the error.
                if (plistResult.ErrorMessage != null
                    && plistResult.ErrorMessage.Contains("does not contain horizontalCommands", StringComparison.Ordinal))
                {
                    PluginLog.Info($"Magnet user plist has no saved commands yet; falling back to app bundle defaults.");
                }
                else
                {
                    return plistResult;
                }
            }

            return this.LoadFromAppDefaults();
        }

        private MagnetLoadResult LoadFromUserPlist()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return new MagnetLoadResult(
                    Success: false,
                    Catalog: null,
                    SourceDescription: this._plistPath,
                    ErrorMessage: "Magnet is a macOS-only application; plist conversion requires macOS.");
            }

            if (!File.Exists(PlutilPath))
            {
                return new MagnetLoadResult(
                    Success: false,
                    Catalog: null,
                    SourceDescription: this._plistPath,
                    ErrorMessage: $"System tool '{PlutilPath}' was not found.");
            }

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = PlutilPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                startInfo.ArgumentList.Add("-convert");
                startInfo.ArgumentList.Add("xml1");
                startInfo.ArgumentList.Add("-o");
                startInfo.ArgumentList.Add("-");
                startInfo.ArgumentList.Add(this._plistPath);

                using var process = Process.Start(startInfo);
                if (process == null)
                {
                    return new MagnetLoadResult(
                        Success: false,
                        Catalog: null,
                        SourceDescription: this._plistPath,
                        ErrorMessage: "Failed to start /usr/bin/plutil.");
                }

                var xmlTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(PlutilTimeoutMs))
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (Exception killEx)
                    {
                        PluginLog.Warning(killEx, "Failed to kill timed-out plutil process.");
                    }

                    return new MagnetLoadResult(
                        Success: false,
                        Catalog: null,
                        SourceDescription: this._plistPath,
                        ErrorMessage: $"Timed out after {PlutilTimeoutMs} ms reading Magnet preferences.");
                }

                var xml = xmlTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();

                if (process.ExitCode != 0)
                {
                    return new MagnetLoadResult(
                        Success: false,
                        Catalog: null,
                        SourceDescription: this._plistPath,
                        ErrorMessage: $"plutil exited with code {process.ExitCode}: {stderr.Trim()}");
                }

                if (!MagnetSettingsParser.TryParseXmlPlist(xml, this._plistPath, out var catalog, out var parseError))
                {
                    return new MagnetLoadResult(
                        Success: false,
                        Catalog: null,
                        SourceDescription: this._plistPath,
                        ErrorMessage: parseError);
                }

                return new MagnetLoadResult(
                    Success: true,
                    Catalog: catalog,
                    SourceDescription: this._plistPath,
                    ErrorMessage: null);
            }
            catch (Exception ex)
            {
                return new MagnetLoadResult(
                    Success: false,
                    Catalog: null,
                    SourceDescription: this._plistPath,
                    ErrorMessage: $"Error reading Magnet plist '{this._plistPath}': {ex.Message}");
            }
        }

        private MagnetLoadResult LoadFromAppDefaults()
        {
            var horizontalPath = Path.Combine(this._appResourcesDir, "HorizontalCommands.json");
            var verticalPath = Path.Combine(this._appResourcesDir, "VerticalCommands.json");

            if (!File.Exists(horizontalPath) && !File.Exists(verticalPath))
            {
                return new MagnetLoadResult(
                    Success: false,
                    Catalog: null,
                    SourceDescription: this._appResourcesDir,
                    ErrorMessage: $"Magnet preferences were not found at '{this._plistPath}' and default commands were not found in '{this._appResourcesDir}'. Verify Magnet is installed.");
            }

            try
            {
                var horizontalJson = File.Exists(horizontalPath) ? File.ReadAllText(horizontalPath) : null;
                var verticalJson = File.Exists(verticalPath) ? File.ReadAllText(verticalPath) : null;

                if (!MagnetSettingsParser.TryParseCommandJson(
                    horizontalJson,
                    verticalJson,
                    this._appResourcesDir,
                    out var catalog,
                    out var parseError))
                {
                    return new MagnetLoadResult(
                        Success: false,
                        Catalog: null,
                        SourceDescription: this._appResourcesDir,
                        ErrorMessage: parseError);
                }

                return new MagnetLoadResult(
                    Success: true,
                    Catalog: catalog,
                    SourceDescription: this._appResourcesDir,
                    ErrorMessage: null);
            }
            catch (Exception ex)
            {
                return new MagnetLoadResult(
                    Success: false,
                    Catalog: null,
                    SourceDescription: this._appResourcesDir,
                    ErrorMessage: $"Error reading Magnet default command files: {ex.Message}");
            }
        }
    }
}
