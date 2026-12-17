namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Diagnostics;
    using Loupedeck.MagnetPlugin.Helpers;

    /// <summary>
    /// Shared entry point for opening the Magnet Group Manager web UI in the user's default browser.
    /// Used by <c>OpenGroupManagerCommand</c>, the dynamic folder's <c>Manage Groups</c> button,
    /// and the Logi Options+ plugin settings button.
    /// </summary>
    internal static class GroupManagerLauncher
    {
        public static Boolean Open(Plugin? plugin) =>
            Open((plugin as MagnetPlugin)?.WebServer, LaunchInDefaultBrowser);

        internal static Boolean Open(GroupManagerWebServer? server, Action<String> openUrl)
        {
            ArgumentNullException.ThrowIfNull(openUrl);

            if (server is null || server.ActivePort <= 0)
            {
                PluginLog.Error("Cannot open Magnet Group Manager: web server is not running.");
                return false;
            }

            try
            {
                var url = server.CreateLaunchUrl();
                openUrl(url);
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Failed to open Magnet Group Manager in the default browser.");
                return false;
            }
        }

        private static void LaunchInDefaultBrowser(String url)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
    }
}
