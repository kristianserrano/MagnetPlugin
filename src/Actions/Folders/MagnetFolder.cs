namespace Loupedeck.MagnetPlugin.Actions.Folders
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Dynamic folder exposing Magnet's categories on the root page (Halves, Quarters, Thirds,
    /// Two Thirds, Displays, Window, Custom, Vertical) and opening each category's commands as a
    /// subpage with Back/Up navigation and procedural layout icons.
    /// </summary>
    public class MagnetFolder : PluginDynamicFolder
    {
        private const Int32 ActivateRefreshDelayMs = 250;

        private readonly Object _syncRoot = new();
        private readonly MagnetFolderNavigator _navigator = new();
        private IMagnetService? _magnetService;
        private Boolean _isActive;

        public MagnetFolder()
        {
            this.DisplayName = "Magnet";
            this.GroupName = "Magnet";
        }

        public override Boolean Load()
        {
            this._magnetService = ServiceLocator.TryGetMagnetService();
            if (this._magnetService != null)
            {
                this._magnetService.CatalogChanged += this.OnCatalogChanged;
            }

            return base.Load();
        }

        public override Boolean Unload()
        {
            if (this._magnetService != null)
            {
                this._magnetService.CatalogChanged -= this.OnCatalogChanged;
                this._magnetService = null;
            }

            return base.Unload();
        }

        public override Boolean Activate()
        {
            lock (this._syncRoot)
            {
                this._isActive = true;
                this._navigator.ResetToRoot();
            }

            var result = base.Activate();

            // Re-emit page action names right after Activate (and once more after a short delay)
            // so the host never displays a stale subpage from a previous open.
            this.ButtonActionNamesChanged();
            _ = Task.Delay(ActivateRefreshDelayMs).ContinueWith(_ =>
            {
                Boolean shouldRefresh;
                lock (this._syncRoot)
                {
                    shouldRefresh = this._isActive && this._navigator.IsAtRoot;
                }

                if (shouldRefresh)
                {
                    this.ButtonActionNamesChanged();
                }
            });

            return result;
        }

        public override Boolean Deactivate()
        {
            lock (this._syncRoot)
            {
                this._isActive = false;
                this._navigator.ResetToRoot();
            }

            this.ButtonActionNamesChanged();
            return base.Deactivate();
        }

        public override String GetButtonDisplayName(PluginImageSize imageSize) => String.Empty;

        public override BitmapImage GetButtonImage(PluginImageSize imageSize) =>
            MagnetIconRenderer.RenderFolderButtonIcon(imageSize);

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType)
        {
            var catalog = this.GetCurrentCatalog();
            IReadOnlyList<String> parameters;
            lock (this._syncRoot)
            {
                parameters = this._navigator.GetActionParameters(catalog);
            }

            return parameters.Select(this.CreateCommandName).ToList();
        }

        public override void RunCommand(String actionParameter)
        {
            var service = this._magnetService ?? ServiceLocator.TryGetMagnetService();
            if (service == null)
            {
                PluginLog.Warning($"MagnetFolder.RunCommand('{actionParameter}'): MagnetService unavailable.");
                return;
            }

            Boolean layoutChanged;
            lock (this._syncRoot)
            {
                layoutChanged = this._navigator.HandleCommand(
                    actionParameter,
                    service.CurrentCatalog,
                    service.TryExecuteCommand,
                    service.Reload);
            }

            if (layoutChanged)
            {
                this.ButtonActionNamesChanged();
            }
        }

        public override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            if (String.Equals(actionParameter, MagnetFolderNavigator.ActionUp, StringComparison.Ordinal))
            {
                return MagnetIconRenderer.RenderUpIcon(imageSize);
            }

            if (String.Equals(actionParameter, MagnetFolderNavigator.ActionRefresh, StringComparison.Ordinal))
            {
                return MagnetIconRenderer.RenderRefreshIcon(imageSize);
            }

            if (MagnetFolderNavigator.TryParseTitleParameter(actionParameter, out var title))
            {
                return MagnetIconRenderer.RenderHeaderIcon(title, imageSize);
            }

            if (MagnetFolderNavigator.TryParseGroupParameter(actionParameter, out var groupName))
            {
                return MagnetIconRenderer.RenderCategoryIcon(groupName, imageSize);
            }

            if (MagnetFolderNavigator.TryParseCommandParameter(actionParameter, out var commandId)
                && this.GetCurrentCatalog().ById.TryGetValue(commandId, out var command))
            {
                return MagnetIconRenderer.RenderCommandIcon(command, imageSize);
            }

            return MagnetIconRenderer.RenderMissingIcon(imageSize);
        }

        private MagnetCatalog GetCurrentCatalog()
        {
            var service = this._magnetService ?? ServiceLocator.TryGetMagnetService();
            return service?.CurrentCatalog ?? MagnetCatalog.Empty;
        }

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog)
        {
            this.ButtonActionNamesChanged();
        }
    }
}
