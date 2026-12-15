namespace Loupedeck.MagnetPlugin
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Entry point for the Magnet Logi Options+ plugin.
    /// Creates and registers lightweight in-memory services in the constructor (so dynamic actions
    /// and folders whose Load/OnLoad runs before <see cref="Load"/> can subscribe immediately),
    /// while deferring all plist I/O and watcher setup to a background task in <see cref="Load"/>.
    /// </summary>
    public class MagnetPlugin : Plugin
    {
        private CancellationTokenSource? _loadCts;
        private MagnetService? _magnetService;

        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        public MagnetPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);

            var eventService = new PluginEventServiceAdapter(this);
            ServiceLocator.RegisterPluginEventService(eventService);

            var loader = new MagnetSettingsLoader();
            var dispatcher = new PluginShortcutDispatcher(this);
            var service = new MagnetService(loader, dispatcher, watchSettings: true);

            this._magnetService = service;
            ServiceLocator.RegisterMagnetService(service);
        }

        public override void Load()
        {
            PluginLog.Info("Loading MagnetPlugin...");

            var service = this._magnetService;
            if (service == null)
            {
                PluginLog.Error("MagnetPlugin.Load called with no MagnetService instance.");
                return;
            }

            this._loadCts = new CancellationTokenSource();
            var token = this._loadCts.Token;

            _ = Task.Run(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    service.Reload();
                    if (!token.IsCancellationRequested)
                    {
                        service.StartWatching();
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Unexpected error during MagnetPlugin background startup.");
                }
            }, token);
        }

        public override void Unload()
        {
            PluginLog.Info("Unloading MagnetPlugin...");

            try
            {
                this._loadCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed during prior teardown.
            }

            this._loadCts?.Dispose();
            this._loadCts = null;

            this._magnetService?.Dispose();
            this._magnetService = null;

            ServiceLocator.Reset();
        }
    }
}
