namespace Loupedeck.MagnetPlugin.Actions.Commands
{
    using System;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Manually reloads shortcuts from Magnet's preferences on demand without blocking the SDK callback thread.
    /// </summary>
    public class RefreshMagnetShortcutsCommand : PluginDynamicCommand
    {
        public RefreshMagnetShortcutsCommand()
            : base(
                displayName: "Refresh Magnet Shortcuts",
                description: "Reloads keyboard shortcuts and categories from Magnet settings.",
                groupName: MagnetConstants.PluginGroupName)
        {
        }

        protected override void RunCommand(String actionParameter)
        {
            var service = ServiceLocator.TryGetMagnetService();
            if (service is null)
            {
                PluginLog.Warning("Cannot refresh Magnet shortcuts: MagnetService is not registered.");
                return;
            }

            service.ReloadAsync();
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            MagnetIconRenderer.RenderRefreshIcon(imageSize);
    }
}
