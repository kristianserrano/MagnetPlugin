namespace Loupedeck.MagnetPlugin
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    /// <summary>
    /// Entry point for the Magnet Logi Options+ plugin.
    /// Creates and registers lightweight in-memory services in the constructor (so dynamic actions
    /// and folders whose Load/OnLoad runs before <see cref="Load"/> can subscribe immediately),
    /// while deferring plist I/O, watcher setup, and localhost web server startup to background tasks in <see cref="Load"/>.
    /// </summary>
    public class MagnetPlugin : Plugin
    {
        private readonly Lock _lifecycleLock = new();
        private readonly Lock _statusLock = new();
        private readonly PluginPreferenceAccount _groupManagerPreference;

        private CancellationTokenSource? _loadCts;
        private MagnetService? _magnetService;
        private GroupManagerWebServer? _webServer;
        private volatile Boolean _isUnloading;

        private Loupedeck.PluginStatus _lastStatus = Loupedeck.PluginStatus.Normal;
        private String _lastStatusMessage = String.Empty;
        private String _lastStatusUrl = String.Empty;
        private String _lastStatusUrlTitle = String.Empty;

        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        internal GroupManagerWebServer? WebServer => this._webServer;

        public MagnetPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);

            this._groupManagerPreference = new PluginPreferenceAccount("magnet-group-manager")
            {
                DisplayName = MagnetConstants.OpenGroupManagerDisplayName,
                Description = MagnetConstants.ManageGroupsDescription,
                LoginUrlTitle = MagnetConstants.OpenGroupManagerDisplayName,
                LogoutUrlTitle = MagnetConstants.OpenGroupManagerDisplayName,
                HasLogout = true,
                IsRequired = false,
            };
            this.PluginPreferences.Add(this._groupManagerPreference);

            var loader = new MagnetSettingsLoader();
            var dispatcher = new PluginShortcutDispatcher(this);
            var layoutStore = new MagnetLayoutStore();
            var service = new MagnetService(loader, dispatcher, watchSettings: true, layoutStore: layoutStore);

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
                this._isUnloading = false;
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

            this._groupManagerPreference.LoginRequested += this.OnGroupManagerPreferenceRequested;
            this._groupManagerPreference.LogoutRequested += this.OnGroupManagerPreferenceRequested;
            this.ReportGroupManagerPreferenceReady();

            service.CatalogChanged += this.OnCatalogChanged;

            _ = Task.Run(() => this.StartServicesInBackground(service, token), CancellationToken.None);
        }

        public override void Unload()
        {
            PluginLog.Info("Unloading MagnetPlugin...");

            this._groupManagerPreference.LoginRequested -= this.OnGroupManagerPreferenceRequested;
            this._groupManagerPreference.LogoutRequested -= this.OnGroupManagerPreferenceRequested;

            MagnetService? serviceToDispose;
            GroupManagerWebServer? serverToDispose;

            lock (this._lifecycleLock)
            {
                this._isUnloading = true;
                this.CancelAndDisposeLoadCtsLocked();
                serviceToDispose = this._magnetService;
                this._magnetService = null;
                serverToDispose = this._webServer;
                this._webServer = null;
            }

            if (serverToDispose is not null)
            {
                serverToDispose.StatusLinkUsed -= this.OnStatusLinkUsed;
                serverToDispose.Dispose();
            }

            if (serviceToDispose is not null)
            {
                serviceToDispose.CatalogChanged -= this.OnCatalogChanged;
                ServiceLocator.UnregisterMagnetService(serviceToDispose);
                serviceToDispose.Dispose();
            }

            MagnetIconRenderer.ClearGlyphCache();
        }

        private void StartServicesInBackground(MagnetService service, CancellationToken token)
        {
            if (token.IsCancellationRequested || this._isUnloading)
            {
                return;
            }

            try
            {
                service.Reload(token);
                if (!token.IsCancellationRequested && !this._isUnloading)
                {
                    service.StartWatching();
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Unexpected error loading Magnet shortcuts during startup.");
            }

            if (token.IsCancellationRequested || this._isUnloading)
            {
                return;
            }

            GroupManagerWebServer? startedServer = null;
            try
            {
                startedServer = new GroupManagerWebServer(service, new PluginWebInstanceStore(this));
                if (!startedServer.Start())
                {
                    startedServer.Dispose();
                    this.UpdatePluginStatus();
                    return;
                }

                var keepServer = false;
                lock (this._lifecycleLock)
                {
                    if (!this._isUnloading && !token.IsCancellationRequested)
                    {
                        this._webServer = startedServer;
                        startedServer.StatusLinkUsed += this.OnStatusLinkUsed;
                        keepServer = true;
                    }
                }

                if (!keepServer)
                {
                    startedServer.Dispose();
                    return;
                }

                this.UpdatePluginStatus();
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Failed to start Group Manager web server.");
                startedServer?.Dispose();
            }
        }

        private void OnGroupManagerPreferenceRequested(Object? sender, EventArgs e)
        {
            GroupManagerLauncher.Open(this);
            this.ReportGroupManagerPreferenceReady();
        }

        private void ReportGroupManagerPreferenceReady() =>
            this._groupManagerPreference.ReportLogin(MagnetConstants.PluginDisplayName, "local-settings", null);

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog) => this.UpdatePluginStatus();

        private void OnStatusLinkUsed(Object? sender, EventArgs e) => Task.Run(() =>
        {
            if (!this._isUnloading)
            {
                this.UpdatePluginStatus();
            }
        });

        private void UpdatePluginStatus()
        {
            if (this._isUnloading)
            {
                return;
            }

            try
            {
                GroupManagerWebServer? server;
                MagnetService? service;
                lock (this._lifecycleLock)
                {
                    server = this._webServer;
                    service = this._magnetService;
                }

                var statusUrl = server is not null && server.ActivePort > 0 ? server.StatusLinkUrl : String.Empty;
                var rawCount = service?.CurrentRawCatalog.Commands.Count ?? 0;
                var visibleCount = service?.CurrentCatalog.Commands.Count ?? 0;

                if (rawCount > 0 && visibleCount == 0 && !String.IsNullOrEmpty(statusUrl))
                {
                    this.ReportPluginStatusIfChanged(
                        Loupedeck.PluginStatus.Warning,
                        "All Magnet shortcuts are currently hidden.",
                        statusUrl,
                        MagnetConstants.OpenGroupManagerDisplayName);
                    return;
                }

                if (!String.IsNullOrEmpty(statusUrl))
                {
                    this.ReportPluginStatusIfChanged(
                        Loupedeck.PluginStatus.Normal,
                        MagnetConstants.ManageGroupsDescription,
                        statusUrl,
                        MagnetConstants.OpenGroupManagerDisplayName);
                    return;
                }

                this.ReportPluginStatusIfChanged(Loupedeck.PluginStatus.Normal, String.Empty, String.Empty, String.Empty);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Error updating Magnet plugin status.");
            }
        }

        private void ReportPluginStatusIfChanged(
            Loupedeck.PluginStatus status,
            String message,
            String supportUrl,
            String supportUrlTitle)
        {
            lock (this._statusLock)
            {
                if (this._lastStatus == status
                    && String.Equals(this._lastStatusMessage, message, StringComparison.Ordinal)
                    && String.Equals(this._lastStatusUrl, supportUrl, StringComparison.Ordinal)
                    && String.Equals(this._lastStatusUrlTitle, supportUrlTitle, StringComparison.Ordinal))
                {
                    return;
                }

                this._lastStatus = status;
                this._lastStatusMessage = message;
                this._lastStatusUrl = supportUrl;
                this._lastStatusUrlTitle = supportUrlTitle;
            }

            if (String.IsNullOrEmpty(supportUrl))
            {
                this.OnPluginStatusChanged(status, message);
            }
            else
            {
                this.OnPluginStatusChanged(status, message, supportUrl, supportUrlTitle);
            }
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
