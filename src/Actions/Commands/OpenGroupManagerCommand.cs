namespace Loupedeck.MagnetPlugin.Actions.Commands
{
    using System;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Opens the localhost Magnet Group Manager web interface in the user's default browser.
    /// </summary>
    public class OpenGroupManagerCommand : PluginDynamicCommand
    {
        public OpenGroupManagerCommand()
            : base(
                displayName: MagnetConstants.OpenGroupManagerDisplayName,
                description: MagnetConstants.ManageGroupsDescription,
                groupName: MagnetConstants.PluginGroupName)
        {
        }

        protected override void RunCommand(String actionParameter) =>
            GroupManagerLauncher.Open(this.Plugin);

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize) =>
            MagnetIconRenderer.RenderManageGroupsIcon(imageSize);
    }
}
