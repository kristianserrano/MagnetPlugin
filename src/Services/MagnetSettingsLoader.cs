namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    internal interface IMagnetSettingsLoader
    {
        String PreferencesDirectory { get; }

        String PreferencesFileName { get; }

        MagnetLoadResult Load(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Reads Magnet 3.x settings from <c>~/Library/Preferences/com.crowdcafe.windowmagnet.plist</c>
    /// via <c>/usr/bin/plutil -convert xml1 -o -</c>, falling back to Magnet.app's bundled
    /// default JSON files if the user plist does not exist yet or lacks saved command keys.
    /// </summary>
    internal sealed class MagnetSettingsLoader : IMagnetSettingsLoader
    {
        private const String PlutilPath = "/usr/bin/plutil";
        private const Int32 PlutilTimeoutMs = 5000;
        private const Int32 PlutilKillWaitMs = 500;

        private readonly String _plistPath;
        private readonly String _appResourcesDir;

        public MagnetSettingsLoader(String? plistPath = null, String? appResourcesDir = null)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            this._plistPath = plistPath ?? Path.Combine(home, "Library", "Preferences", MagnetConstants.DefaultPlistFileName);
            this._appResourcesDir = appResourcesDir ?? Path.Combine(MagnetConstants.MagnetAppPath, MagnetConstants.AppResourcesRelativePath);
        }

        public String PreferencesDirectory => Path.GetDirectoryName(this._plistPath) ?? String.Empty;

        public String PreferencesFileName => Path.GetFileName(this._plistPath);

        public MagnetLoadResult Load(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return MagnetLoadResult.Fail(this._plistPath, "Loading Magnet preferences was cancelled.");
            }

            if (File.Exists(this._plistPath))
            {
                var (plistResult, parseStatus) = this.LoadFromUserPlist(cancellationToken);
                if (plistResult.Success)
                {
                    return plistResult;
                }

                // If the user plist exists but lacks command keys (fresh Magnet install before first edit),
                // fall back to app bundle defaults; if the plist is corrupted or plutil failed, surface the error.
                if (parseStatus == MagnetParseStatus.MissingCommandKeys)
                {
                    PluginLog.Info("Magnet user plist has no saved commands yet; falling back to app bundle defaults.");
                }
                else
                {
                    return plistResult;
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return MagnetLoadResult.Fail(this._appResourcesDir, "Loading Magnet preferences was cancelled.");
            }

            return this.LoadFromAppDefaults();
        }

        private (MagnetLoadResult Result, MagnetParseStatus Status) LoadFromUserPlist(CancellationToken cancellationToken)
        {
            if (!OperatingSystem.IsMacOS())
            {
                return (
                    MagnetLoadResult.Fail(this._plistPath, "Magnet is a macOS-only application; plist conversion requires macOS."),
                    MagnetParseStatus.InvalidFormat);
            }

            if (!File.Exists(PlutilPath))
            {
                return (
                    MagnetLoadResult.Fail(this._plistPath, $"System tool '{PlutilPath}' was not found."),
                    MagnetParseStatus.InvalidFormat);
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
                if (process is null)
                {
                    return (
                        MagnetLoadResult.Fail(this._plistPath, $"Failed to start {PlutilPath}."),
                        MagnetParseStatus.InvalidFormat);
                }

                var xmlTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
                var errTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                linkedCts.CancelAfter(PlutilTimeoutMs);

                try
                {
                    process.WaitForExitAsync(linkedCts.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    TerminateProcessQuietly(process);
                    ObserveTaskQuietly(xmlTask);
                    ObserveTaskQuietly(errTask);

                    var reason = cancellationToken.IsCancellationRequested
                        ? "Cancelled while reading Magnet preferences."
                        : $"Timed out after {PlutilTimeoutMs} ms reading Magnet preferences.";

                    return (MagnetLoadResult.Fail(this._plistPath, reason), MagnetParseStatus.InvalidFormat);
                }

                var xml = xmlTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();

                if (process.ExitCode != 0)
                {
                    return (
                        MagnetLoadResult.Fail(this._plistPath, $"plutil exited with code {process.ExitCode}: {stderr.Trim()}"),
                        MagnetParseStatus.InvalidFormat);
                }

                var parseStatus = MagnetSettingsParser.ParseXmlPlist(xml, this._plistPath, out var catalog, out var parseError);
                if (parseStatus != MagnetParseStatus.Success || catalog is null)
                {
                    return (
                        MagnetLoadResult.Fail(this._plistPath, parseError ?? "Unknown plist parsing error."),
                        parseStatus);
                }

                return (MagnetLoadResult.Ok(catalog, this._plistPath), MagnetParseStatus.Success);
            }
            catch (Exception ex)
            {
                return (
                    MagnetLoadResult.Fail(this._plistPath, $"Error reading Magnet plist '{this._plistPath}': {ex.Message}"),
                    MagnetParseStatus.InvalidFormat);
            }
        }

        private MagnetLoadResult LoadFromAppDefaults()
        {
            var horizontalPath = Path.Combine(this._appResourcesDir, MagnetConstants.HorizontalCommandsFileName);
            var verticalPath = Path.Combine(this._appResourcesDir, MagnetConstants.VerticalCommandsFileName);

            if (!File.Exists(horizontalPath) && !File.Exists(verticalPath))
            {
                return MagnetLoadResult.Fail(
                    this._appResourcesDir,
                    $"Magnet preferences were not found at '{this._plistPath}' and default commands were not found in '{this._appResourcesDir}'. Verify Magnet is installed.");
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
                    out var parseError) || catalog is null)
                {
                    return MagnetLoadResult.Fail(this._appResourcesDir, parseError ?? "Unknown JSON parsing error.");
                }

                return MagnetLoadResult.Ok(catalog, this._appResourcesDir);
            }
            catch (Exception ex)
            {
                return MagnetLoadResult.Fail(this._appResourcesDir, $"Error reading Magnet default command files: {ex.Message}");
            }
        }

        private static void TerminateProcessQuietly(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(PlutilKillWaitMs);
            }
            catch (Exception killEx)
            {
                PluginLog.Warning(killEx, "Failed to kill timed-out or cancelled plutil process.");
            }
        }

        private static void ObserveTaskQuietly(Task task)
        {
            _ = task.ContinueWith(
                t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
