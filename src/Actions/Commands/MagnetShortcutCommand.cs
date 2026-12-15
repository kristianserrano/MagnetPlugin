namespace Loupedeck.MagnetPlugin.Actions.Commands
{
    using System;
    using System.Collections.Generic;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Dynamically registers one individual command action parameter per enabled Magnet shortcut,
    /// grouped in Options+ by Magnet's inferred command category (Halves, Quarters, Thirds, etc.).
    /// </summary>
    public class MagnetShortcutCommand : PluginDynamicCommand
    {
        private readonly Object _syncRoot = new();
        private readonly Dictionary<String, (String DisplayName, String GroupName)> _registeredParameters = new(StringComparer.Ordinal);
        private IMagnetService? _magnetService;

        public MagnetShortcutCommand()
            : base()
        {
            this.DisplayName = "Magnet Shortcut";
            this.Description = "Triggers a configured Magnet window tiling keyboard shortcut.";
            this.GroupName = "Magnet";
        }

        protected override Boolean OnLoad()
        {
            this._magnetService = ServiceLocator.TryGetMagnetService();
            if (this._magnetService == null)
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
            if (this._magnetService != null)
            {
                this._magnetService.CatalogChanged -= this.OnCatalogChanged;
                this._magnetService = null;
            }

            return true;
        }

        protected override void RunCommand(String actionParameter)
        {
            var service = this._magnetService ?? ServiceLocator.TryGetMagnetService();
            if (service == null)
            {
                PluginLog.Warning($"Cannot run Magnet shortcut '{actionParameter}': MagnetService unavailable.");
                return;
            }

            service.TryExecuteCommand(actionParameter);
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var service = this._magnetService ?? ServiceLocator.TryGetMagnetService();
            if (service != null && service.TryGetCommand(actionParameter, out var command) && command != null)
            {
                return MagnetIconRenderer.RenderCommandIcon(command, imageSize);
            }

            return MagnetIconRenderer.RenderMissingIcon(imageSize);
        }

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog)
        {
            this.SyncParameters(catalog);
        }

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
                        || !String.Equals(current.GroupName, kv.Value.GroupName, StringComparison.Ordinal))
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

                // Register commands in Magnet's group and command order.
                foreach (var command in catalog.Commands)
                {
                    if (this._registeredParameters.ContainsKey(command.Id))
                    {
                        continue;
                    }

                    this.AddParameter(command.Id, command.DisplayName, command.GroupName);
                    this._registeredParameters[command.Id] = (command.DisplayName, command.GroupName);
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
