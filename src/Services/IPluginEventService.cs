namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using Loupedeck.MagnetPlugin.Helpers;

    /// <summary>
    /// Abstraction over SDK plugin event registration and dispatch (cross-plugin architecture standard).
    /// </summary>
    internal interface IPluginEventService
    {
        void AddEvent(String name, String displayName, String description);

        void RaiseEvent(String name);
    }

    internal sealed class PluginEventServiceAdapter : IPluginEventService
    {
        private readonly Plugin _plugin;

        public PluginEventServiceAdapter(Plugin plugin)
        {
            this._plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        }

        public void AddEvent(String name, String displayName, String description)
        {
            try
            {
                this._plugin.PluginEvents.AddEvent(name, displayName, description);
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, $"Failed to register plugin event '{name}'.");
            }
        }

        public void RaiseEvent(String name)
        {
            try
            {
                this._plugin.PluginEvents.RaiseEvent(name);
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, $"Failed to raise plugin event '{name}'.");
            }
        }
    }
}
