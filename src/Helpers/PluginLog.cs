namespace Loupedeck.MagnetPlugin.Helpers
{
    using System;
    using System.Diagnostics;
    using System.IO;

    /// <summary>
    /// Static facade over the SDK plugin log plus opt-in rotating file debug logging
    /// (<c>MAGNET_DEBUG=1</c> or <c>magnet_debug_enable.flag</c> in <see cref="Path.GetTempPath"/>).
    /// </summary>
    internal static class PluginLog
    {
        private const String DebugEnvVar = "MAGNET_DEBUG";
        private const String DebugFlagFileName = "magnet_debug_enable.flag";
        private const String DebugLogFileName = "magnet_debug.log";
        private const Int64 MaxDebugLogBytes = 5 * 1024 * 1024;
        private const Int32 MaxRotatedFiles = 3;

        private static readonly Object DebugLock = new();
        private static volatile PluginLogFile? _pluginLogFile;

        public static void Init(PluginLogFile pluginLogFile)
        {
            pluginLogFile.CheckNullArgument(nameof(pluginLogFile));
            PluginLog._pluginLogFile = pluginLogFile;
        }

        [Conditional("DEBUG")]
        public static void Verbose(String text) => PluginLog._pluginLogFile?.Verbose(text);

        [Conditional("DEBUG")]
        public static void Verbose(Exception ex, String text) => PluginLog._pluginLogFile?.Verbose(ex, text);

        public static void Info(String text) => PluginLog._pluginLogFile?.Info(text);

        public static void Info(Exception ex, String text) => PluginLog._pluginLogFile?.Info(ex, text);

        public static void Warning(String text) => PluginLog._pluginLogFile?.Warning(text);

        public static void Warning(Exception ex, String text) => PluginLog._pluginLogFile?.Warning(ex, text);

        public static void Error(String text) => PluginLog._pluginLogFile?.Error(text);

        public static void Error(Exception ex, String text) => PluginLog._pluginLogFile?.Error(ex, text);

        public static void Debug(String text)
        {
            if (!IsDebugEnabled())
            {
                return;
            }

            WriteDebugLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {text}");
        }

        public static void Debug(Exception ex, String text)
        {
            if (!IsDebugEnabled())
            {
                return;
            }

            WriteDebugLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {text} | {ex}");
        }

        private static Boolean IsDebugEnabled()
        {
            try
            {
                if (String.Equals(Environment.GetEnvironmentVariable(DebugEnvVar), "1", StringComparison.Ordinal))
                {
                    return true;
                }

                var flagPath = Path.Combine(Path.GetTempPath(), DebugFlagFileName);
                return File.Exists(flagPath);
            }
            catch
            {
                return false;
            }
        }

        private static void WriteDebugLine(String line)
        {
            lock (DebugLock)
            {
                try
                {
                    var logPath = Path.Combine(Path.GetTempPath(), DebugLogFileName);
                    RotateIfNeeded(logPath);
                    File.AppendAllText(logPath, line + Environment.NewLine);
                }
                catch
                {
                    // Debug file logging is strictly opt-in and non-fatal.
                }
            }
        }

        private static void RotateIfNeeded(String logPath)
        {
            var info = new FileInfo(logPath);
            if (!info.Exists || info.Length < MaxDebugLogBytes)
            {
                return;
            }

            for (var i = MaxRotatedFiles; i >= 1; i--)
            {
                var source = i == 1 ? logPath : $"{logPath}.{i - 1}";
                var target = $"{logPath}.{i}";
                if (File.Exists(source))
                {
                    File.Move(source, target, overwrite: true);
                }
            }
        }
    }
}
