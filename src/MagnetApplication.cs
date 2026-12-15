namespace Loupedeck.MagnetPlugin
{
    using System;
    using System.IO;

    /// <summary>
    /// Universal plugin client application bridge for Magnet on macOS.
    /// Keeps <see cref="GetBundleName"/> empty so the plugin stays active across all foreground apps
    /// while reporting Magnet's installation status accurately.
    /// </summary>
    public class MagnetApplication : ClientApplication
    {
        internal const String MagnetAppPath = "/Applications/Magnet.app";

        public MagnetApplication()
        {
        }

        protected override String GetProcessName() => String.Empty;

        protected override String GetBundleName() => String.Empty;

        public override ClientApplicationStatus GetApplicationStatus()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return ClientApplicationStatus.NotInstalled;
            }

            return Directory.Exists(MagnetAppPath)
                ? ClientApplicationStatus.Installed
                : ClientApplicationStatus.NotInstalled;
        }
    }
}
