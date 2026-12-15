namespace Loupedeck.MagnetPlugin.Services
{
    using System;

    /// <summary>
    /// Dispatches a keyboard shortcut through the host SDK's <see cref="ClientApplication"/>.
    /// Extracted as an interface so command execution can be unit-tested without a live host.
    /// </summary>
    internal interface IShortcutDispatcher
    {
        void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey);
    }

    internal sealed class PluginShortcutDispatcher : IShortcutDispatcher
    {
        private readonly Plugin _plugin;

        public PluginShortcutDispatcher(Plugin plugin)
        {
            ArgumentNullException.ThrowIfNull(plugin);
            this._plugin = plugin;
        }

        public void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey)
        {
            if (this._plugin.ClientApplication is null)
            {
                throw new InvalidOperationException("Plugin ClientApplication is not initialized; cannot send keyboard shortcut.");
            }

            this._plugin.ClientApplication.SendKeyboardShortcut(keyCode, modifierKey);
        }
    }
}
