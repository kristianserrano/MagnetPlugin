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
        private readonly Lock _lifecycleLock = new();
        private CancellationTokenSource? _loadCts;
        private MagnetService? _magnetService;

        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        public MagnetPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);

            var loader = new MagnetSettingsLoader();
            var dispatcher = new PluginShortcutDispatcher(this);
            var service = new MagnetService(loader, dispatcher, watchSettings: true);

            this._magnetService = service;

            // Dev reload (loupedeck:plugin/Magnet/reload) does not always call Unload() on the prior instance.
            // Dispose any replaced service so its FileSystemWatcher and debounce timer do not leak.
            var previousService = ServiceLocator.RegisterMagnetService(service);
            if (previousService is not null && !Object.ReferenceEquals(previousService, service))
            {
                previousService.Dispose();
            }
        }

        public override void Load()
        {
            PluginLog.Info("Loading MagnetPlugin...");

            MagnetService? service;
            CancellationToken token;

            lock (this._lifecycleLock)
            {
                service = this._magnetService;
                if (service is null)
                {
                    PluginLog.Error("MagnetPlugin.Load called with no MagnetService instance.");
                    return;
                }

                this.CancelAndDisposeLoadCtsLocked();
                this._loadCts = new CancellationTokenSource();
                token = this._loadCts.Token;
            }

            _ = Task.Run(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    service.Reload(token);
                    if (!token.IsCancellationRequested)
                    {
                        service.StartWatching();
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Unexpected error during MagnetPlugin background startup.");
                }
            }, CancellationToken.None);
        }

        public override void Unload()
        {
            PluginLog.Info("Unloading MagnetPlugin...");

            MagnetService? serviceToDispose;
            lock (this._lifecycleLock)
            {
                this.CancelAndDisposeLoadCtsLocked();
                serviceToDispose = this._magnetService;
                this._magnetService = null;
            }

            if (serviceToDispose is not null)
            {
                ServiceLocator.UnregisterMagnetService(serviceToDispose);
                serviceToDispose.Dispose();
            }

            MagnetIconRenderer.ClearGlyphCache();
        }

        private void CancelAndDisposeLoadCtsLocked()
        {
            if (this._loadCts is null)
            {
                return;
            }

            try
            {
                this._loadCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed during prior teardown.
            }

            this._loadCts.Dispose();
            this._loadCts = null;
        }
    }
}
