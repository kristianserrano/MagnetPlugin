namespace Loupedeck.MagnetPlugin.Actions.Folders
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Dynamic folder exposing Magnet's active axes (Horizontal / Vertical) and Group Manager launcher
    /// on the root page, user-managed custom groups plus ungrouped sibling shortcuts inside each axis,
    /// and each group's ordered commands with procedural layout icons.
    /// </summary>
    public class MagnetFolder : PluginDynamicFolder
    {
        private const Int32 ActivateRefreshDelayMs = 250;

        private readonly Lock _syncRoot = new();
        private readonly MagnetFolderNavigator _navigator = new();
        private IMagnetService? _magnetService;
        private Int64 _activateGeneration;
        private Boolean _isActive;

        public MagnetFolder()
        {
            this.DisplayName = MagnetConstants.PluginDisplayName;
            this.GroupName = MagnetConstants.PluginGroupName;
        }

        public override Boolean Load()
        {
            this._magnetService = ServiceLocator.TryGetMagnetService();
            if (this._magnetService is not null)
            {
                this._magnetService.CatalogChanged += this.OnCatalogChanged;
            }
            else
            {
                PluginLog.Warning("MagnetFolder.Load: IMagnetService is not registered yet.");
            }

            return base.Load();
        }

        public override Boolean Unload()
        {
            lock (this._syncRoot)
            {
                this._isActive = false;
                this._activateGeneration++;
            }

            if (this._magnetService is not null)
            {
                this._magnetService.CatalogChanged -= this.OnCatalogChanged;
                this._magnetService = null;
            }

            return base.Unload();
        }

        public override Boolean Activate()
        {
            Int64 generation;
            lock (this._syncRoot)
            {
                this._isActive = true;
                this._navigator.ResetToRoot();
                generation = ++this._activateGeneration;
            }

            var result = base.Activate();

            // Re-emit page action names right after Activate (and once more after a short delay)
            // so the host never displays a stale subpage from a previous open.
            this.ButtonActionNamesChanged();
            this.SchedulePostActivateRefresh(generation);

            return result;
        }

        public override Boolean Deactivate()
        {
            lock (this._syncRoot)
            {
                this._isActive = false;
                this._activateGeneration++;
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
            var service = this.GetService();
            if (service is null)
            {
                PluginLog.Warning($"MagnetFolder.RunCommand('{actionParameter}'): MagnetService unavailable.");
                return;
            }

            FolderCommandEffect effect;
            lock (this._syncRoot)
            {
                effect = this._navigator.HandleCommand(actionParameter, service.CurrentCatalog);
            }

            // Execute side effects outside the navigation lock so host callbacks and reloads cannot block or deadlock.
            if (effect.ShouldOpenManager)
            {
                GroupManagerLauncher.Open(this.Plugin);
            }

            if (effect.ShouldReload)
            {
                service.ReloadAsync();
            }

            if (effect.CommandIdToExecute is not null)
            {
                service.TryExecuteCommand(effect.CommandIdToExecute);
            }

            if (effect.LayoutChanged)
            {
                this.ButtonActionNamesChanged();
            }
        }

        public override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            if (String.Equals(actionParameter, MagnetFolderNavigator.ActionUp, StringComparison.Ordinal))
            {
                return MagnetIconRenderer.RenderUpIcon(imageSize, MagnetIconSurface.FolderBlue);
            }

            if (String.Equals(actionParameter, MagnetFolderNavigator.ActionManage, StringComparison.Ordinal))
            {
                return MagnetIconRenderer.RenderManageGroupsIcon(imageSize, MagnetIconSurface.FolderBlue);
            }

            if (String.Equals(actionParameter, MagnetFolderNavigator.ActionRefresh, StringComparison.Ordinal))
            {
                return MagnetIconRenderer.RenderRefreshIcon(imageSize, MagnetIconSurface.FolderBlue);
            }

            if (MagnetFolderNavigator.TryParseTitleParameter(actionParameter, out var title))
            {
                return MagnetIconRenderer.RenderTextIcon(title, imageSize, MagnetIconSurface.FolderBlue);
            }

            if (MagnetFolderNavigator.TryParseAxisParameter(actionParameter, out var axis))
            {
                return MagnetIconRenderer.RenderTextIcon(MagnetConstants.GetAxisName(axis), imageSize, MagnetIconSurface.FolderBlue);
            }

            if (MagnetFolderNavigator.TryParseGroupParameter(actionParameter, out var groupId))
            {
                return this.GetCurrentCatalog().ByGroupId.TryGetValue(groupId, out var group)
                    ? MagnetIconRenderer.RenderTextIcon(group.Name, imageSize, MagnetIconSurface.FolderBlue)
                    : MagnetIconRenderer.RenderMissingIcon(imageSize, MagnetIconSurface.FolderBlue);
            }

            if (MagnetFolderNavigator.TryParseCommandParameter(actionParameter, out var commandId)
                && this.GetCurrentCatalog().ById.TryGetValue(commandId, out var command))
            {
                return MagnetIconRenderer.RenderCommandIcon(command, imageSize, MagnetIconSurface.FolderBlue);
            }

            return MagnetIconRenderer.RenderMissingIcon(imageSize, MagnetIconSurface.FolderBlue);
        }

        private IMagnetService? GetService() => this._magnetService ?? ServiceLocator.TryGetMagnetService();

        private MagnetCatalog GetCurrentCatalog() => this.GetService()?.CurrentCatalog ?? MagnetCatalog.Empty;

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog) => this.ButtonActionNamesChanged();

        private void SchedulePostActivateRefresh(Int64 expectedGeneration)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(ActivateRefreshDelayMs).ConfigureAwait(false);

                Boolean shouldRefresh;
                lock (this._syncRoot)
                {
                    shouldRefresh = this._isActive
                        && this._activateGeneration == expectedGeneration
                        && this._navigator.IsAtRoot;
                }

                if (shouldRefresh)
                {
                    try
                    {
                        this.ButtonActionNamesChanged();
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Warning(ex, "MagnetFolder post-activate refresh failed.");
                    }
                }
            });
        }
    }
}
