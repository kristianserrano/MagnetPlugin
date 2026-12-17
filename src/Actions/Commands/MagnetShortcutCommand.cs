namespace Loupedeck.MagnetPlugin.Actions.Commands
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Dynamically registers one individual command action parameter per visible Magnet shortcut,
    /// grouped in Options+ by axis and user-managed group (<c>Horizontal###Halves</c>, …) or bare
    /// axis (<c>Horizontal</c> / <c>Vertical</c>) for ungrouped shortcuts.
    /// </summary>
    public class MagnetShortcutCommand : PluginDynamicCommand
    {
        private readonly Lock _syncRoot = new();
        private readonly Dictionary<String, (String DisplayName, String GroupName)> _registeredParameters = new(StringComparer.Ordinal);
        private IMagnetService? _magnetService;

        public MagnetShortcutCommand()
            : base()
        {
            this.DisplayName = "Magnet Shortcut";
            this.Description = "Triggers a configured Magnet window tiling keyboard shortcut.";
            this.GroupName = MagnetConstants.PluginGroupName;
        }

        protected override Boolean OnLoad()
        {
            this._magnetService = ServiceLocator.TryGetMagnetService();
            if (this._magnetService is null)
            {
                PluginLog.Warning("MagnetShortcutCommand.OnLoad: IMagnetService is not registered yet.");
                return true;
            }

            this._magnetService.CatalogChanged += this.OnCatalogChanged;
            this.SyncParameters(this._magnetService.CurrentCatalog);
            return true;
        }

        protected override Boolean OnUnload()
        {
            if (this._magnetService is not null)
            {
                this._magnetService.CatalogChanged -= this.OnCatalogChanged;
                this._magnetService = null;
            }

            return true;
        }

        protected override void RunCommand(String actionParameter)
        {
            var service = this.GetService();
            if (service is null)
            {
                PluginLog.Warning($"Cannot run Magnet shortcut '{actionParameter}': MagnetService unavailable.");
                return;
            }

            service.TryExecuteCommand(actionParameter);
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var service = this.GetService();
            if (service is not null && service.TryGetCommand(actionParameter, out var command) && command is not null)
            {
                return MagnetIconRenderer.RenderCommandIcon(command, imageSize);
            }

            return MagnetIconRenderer.RenderMissingIcon(imageSize);
        }

        private IMagnetService? GetService() => this._magnetService ?? ServiceLocator.TryGetMagnetService();

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog) => this.SyncParameters(catalog);

        private void SyncParameters(MagnetCatalog catalog)
        {
            lock (this._syncRoot)
            {
                var changed = false;

                // Remove parameters that no longer exist or whose display name/group changed.
                var toRemove = new List<String>();
                foreach (var kv in this._registeredParameters)
                {
                    if (!catalog.ById.TryGetValue(kv.Key, out var current)
                        || !String.Equals(current.DisplayName, kv.Value.DisplayName, StringComparison.Ordinal)
                        || !String.Equals(current.PickerGroupName, kv.Value.GroupName, StringComparison.Ordinal))
                    {
                        toRemove.Add(kv.Key);
                    }
                }

                foreach (var id in toRemove)
                {
                    this.RemoveParameter(id);
                    this._registeredParameters.Remove(id);
                    changed = true;
                }

                // Register commands in Magnet's axis, group, and command order.
                foreach (var command in catalog.Commands)
                {
                    if (this._registeredParameters.ContainsKey(command.Id))
                    {
                        continue;
                    }

                    this.AddParameter(command.Id, command.DisplayName, command.PickerGroupName);
                    this._registeredParameters[command.Id] = (command.DisplayName, command.PickerGroupName);
                    changed = true;
                }

                if (changed)
                {
                    this.ParametersChanged();
                    PluginLog.Info($"MagnetShortcutCommand synced {this._registeredParameters.Count} action parameter(s) across {catalog.Groups.Count} group(s).");
                }

                // Always redraw images in case a command's targetArea geometry changed without changing its name/group.
                this.ActionImageChanged();
            }
        }
    }
}
