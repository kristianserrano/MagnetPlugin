namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.IO;
    using System.Text;
    using System.Text.Json;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    internal enum MagnetLayoutLoadStatus
    {
        Missing,
        Loaded,
        CorruptBackedUp,
        Unreadable,
    }

    internal sealed record MagnetLayoutLoadResult(
        MagnetLayoutLoadStatus Status,
        MagnetLayout? Layout,
        String? ErrorMessage);

    internal interface IMagnetLayoutStore
    {
        MagnetLayoutLoadResult Load();

        Boolean Save(MagnetLayout layout, out String? errorMessage);
    }

    /// <summary>
    /// Reads and atomically writes the plugin's custom group layout JSON file.
    /// Corrupt files are logged and moved aside to <c>.bak</c> instead of being silently overwritten.
    /// </summary>
    internal sealed class MagnetLayoutStore : IMagnetLayoutStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
        };

        private readonly String _filePath;

        public MagnetLayoutStore(String? filePath = null)
        {
            this._filePath = filePath ?? GetDefaultLayoutFilePath();
        }

        public String FilePath => this._filePath;

        public static String GetDefaultLayoutFilePath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            MagnetConstants.AppDataVendorFolderName,
            MagnetConstants.PluginDataFolderName,
            MagnetConstants.LayoutFileName);

        public MagnetLayoutLoadResult Load()
        {
            if (!File.Exists(this._filePath))
            {
                return new MagnetLayoutLoadResult(MagnetLayoutLoadStatus.Missing, null, null);
            }

            String json;
            try
            {
                json = File.ReadAllText(this._filePath, Utf8NoBom);
            }
            catch (Exception ex)
            {
                var readError = $"Failed to read layout file '{this._filePath}': {ex.Message}";
                PluginLog.Error(ex, readError);
                return new MagnetLayoutLoadResult(MagnetLayoutLoadStatus.Unreadable, null, readError);
            }

            MagnetLayout? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<MagnetLayout>(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                var parseError = $"Layout file '{this._filePath}' contains invalid JSON: {ex.Message}";
                PluginLog.Error(ex, parseError);
                var status = this.TryBackupCorruptFile()
                    ? MagnetLayoutLoadStatus.CorruptBackedUp
                    : MagnetLayoutLoadStatus.Unreadable;
                return new MagnetLayoutLoadResult(status, null, parseError);
            }

            if (!MagnetLayoutResolver.TryValidateStructure(parsed, out var normalized, out var validationError))
            {
                var error = $"Layout file '{this._filePath}' failed validation: {validationError}";
                PluginLog.Error(error);
                var status = this.TryBackupCorruptFile()
                    ? MagnetLayoutLoadStatus.CorruptBackedUp
                    : MagnetLayoutLoadStatus.Unreadable;
                return new MagnetLayoutLoadResult(status, null, error);
            }

            return new MagnetLayoutLoadResult(MagnetLayoutLoadStatus.Loaded, normalized, null);
        }

        public Boolean Save(MagnetLayout layout, out String? errorMessage)
        {
            if (!MagnetLayoutResolver.TryValidateStructure(layout, out var normalized, out errorMessage) || normalized is null)
            {
                return false;
            }

            var directory = Path.GetDirectoryName(this._filePath);
            if (!String.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = $"{this._filePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(normalized, JsonOptions);
                File.WriteAllText(tempPath, json, Utf8NoBom);
                File.Move(tempPath, this._filePath, overwrite: true);
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                TryDeleteQuietly(tempPath);
                errorMessage = $"Failed to save layout file '{this._filePath}': {ex.Message}";
                PluginLog.Error(ex, errorMessage);
                return false;
            }
        }

        private Boolean TryBackupCorruptFile()
        {
            var backupPath = this._filePath + ".bak";
            try
            {
                File.Move(this._filePath, backupPath, overwrite: true);
                PluginLog.Warning($"Moved unreadable layout file to '{backupPath}'.");
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Failed to back up corrupt layout file '{this._filePath}' to '{backupPath}'.");
                return false;
            }
        }

        private static void TryDeleteQuietly(String path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Debug($"Could not delete temporary layout file '{path}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Non-persisting layout store used by unit tests that construct <see cref="MagnetService"/>
    /// without specifying a disk path.
    /// </summary>
    internal sealed class InMemoryMagnetLayoutStore : IMagnetLayoutStore
    {
        private MagnetLayout? _layout;

        public MagnetLayoutLoadResult Load() =>
            this._layout is null
                ? new MagnetLayoutLoadResult(MagnetLayoutLoadStatus.Missing, null, null)
                : new MagnetLayoutLoadResult(MagnetLayoutLoadStatus.Loaded, this._layout, null);

        public Boolean Save(MagnetLayout layout, out String? errorMessage)
        {
            if (!MagnetLayoutResolver.TryValidateStructure(layout, out var normalized, out errorMessage) || normalized is null)
            {
                return false;
            }

            this._layout = normalized;
            return true;
        }
    }
}
