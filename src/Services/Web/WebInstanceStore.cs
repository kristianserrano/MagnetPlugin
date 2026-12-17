namespace Loupedeck.MagnetPlugin.Services
{
    using System;

    /// <summary>
    /// Small key/value store for the web server's port preference and active-instance metadata.
    /// Backed by the plugin's local-only settings in production and by memory in tests.
    /// </summary>
    internal interface IWebInstanceStore
    {
        String? Get(String name);

        void Set(String name, String? value);
    }

    internal sealed class InMemoryWebInstanceStore : IWebInstanceStore
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, String> _values = new(StringComparer.Ordinal);

        public String? Get(String name) => this._values.TryGetValue(name, out var value) ? value : null;

        public void Set(String name, String? value)
        {
            if (value is null)
            {
                this._values.TryRemove(name, out _);
            }
            else
            {
                this._values[name] = value;
            }
        }
    }

    /// <summary>Stores web instance metadata in plugin settings, never backed up online.</summary>
    internal sealed class PluginWebInstanceStore : IWebInstanceStore
    {
        private readonly Plugin _plugin;

        public PluginWebInstanceStore(Plugin plugin)
        {
            ArgumentNullException.ThrowIfNull(plugin);
            this._plugin = plugin;
        }

        public String? Get(String name) =>
            this._plugin.TryGetPluginSetting(name, out var value) && !String.IsNullOrEmpty(value) ? value : null;

        public void Set(String name, String? value) =>
            this._plugin.SetPluginSetting(name, value ?? String.Empty, backupOnline: false);
    }
}
