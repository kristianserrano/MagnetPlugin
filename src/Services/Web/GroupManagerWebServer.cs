namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Embedded localhost HTTP server for the Group Manager page. Every /api call must carry the session token
    /// (see <see cref="GroupManagerWebSecurity"/>); the page itself is served from embedded resources.
    /// </summary>
    internal sealed class GroupManagerWebServer : IDisposable
    {
        private const String WebServerPortSettingName = "ui.web.port";
        private const String ActiveWebInstanceSettingName = "ui.web.active-instance";

        private const String ApiPrefix = "/api/";
        private const String SessionPath = "/api/session";
        private const String LayoutPath = "/api/layout";
        private const String InstanceInfoPath = "/api/instance-info";
        private const String SelfRetirePath = "/api/self-retire";

        private const Int32 MinPort = 8790;
        private const Int32 MaxPort = 8809;
        private const Int32 MaxRetries = 10;
        private const Int32 PreferredPortRetryAttempts = 5;
        private const Int32 PreferredPortRetryDelayMs = 150;
        private const Int32 RetireTimeoutMs = 500;
        private const Int32 RetireFlushDelayMs = 75;
        private const Int32 ShutdownDrainTimeoutMs = 1000;
        internal const Int32 DefaultLongPollMaxWaitMs = 25_000;

        // OS-specific HttpListenerException error codes when a TCP port is already bound.
        private const Int32 Win32ErrorSharingViolation = 32;
        private const Int32 PosixErrorAddressInUse = 48;
        private const Int32 Win32ErrorAlreadyExists = 183;

        private static readonly HttpClient RetireClient = new() { Timeout = TimeSpan.FromMilliseconds(RetireTimeoutMs) };
        private static readonly JsonSerializerOptions ResponseJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        private readonly IMagnetService _service;
        private readonly IWebInstanceStore _store;
        private readonly Int32 _longPollMaxWaitMs;
        private readonly Lock _lifecycleLock = new();
        private readonly Object _changeLock = new();
        private readonly ManualResetEventSlim _requestHandlersDrained = new(true);
        private readonly String _instanceId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        private readonly String _sessionToken = GroupManagerWebSecurity.CreateToken();
        private readonly GroupManagerLaunchCodes _launchCodes = new();
        private readonly String _startedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

        private HttpListener? _listener;
        private Thread? _listenerThread;
        private volatile Boolean _isRunning;
        private Boolean _isDisposed;
        private Int32 _inFlightRequestHandlers;
        private Int32 _activePort;
        private Int64 _version;

        public GroupManagerWebServer(
            IMagnetService service,
            IWebInstanceStore store,
            Int32 longPollMaxWaitMs = DefaultLongPollMaxWaitMs)
        {
            ArgumentNullException.ThrowIfNull(service);
            ArgumentNullException.ThrowIfNull(store);
            ArgumentOutOfRangeException.ThrowIfLessThan(longPollMaxWaitMs, 10);

            this._service = service;
            this._store = store;
            this._longPollMaxWaitMs = longPollMaxWaitMs;
        }

        /// <summary>Raised when the <see cref="StatusLinkUrl"/> code has been used, so the Options+ link needs replacing.</summary>
        public event EventHandler? StatusLinkUsed;

        internal Int32 ActivePort => this._activePort;

        internal String SessionToken => this._sessionToken;

        /// <summary>A URL that opens the page now. Its code works once and expires after a minute; don't store it.</summary>
        public String CreateLaunchUrl() => this.LaunchUrl(this._launchCodes.CreateCode());

        /// <summary>A URL for the Options+ status link, which may be clicked much later. Stable until used.</summary>
        public String StatusLinkUrl => this.LaunchUrl(this._launchCodes.GetLinkCode());

        // The code is in the fragment, which browsers don't send, so it stays out of requests, redirects and Referer headers.
        private String LaunchUrl(String code) =>
            GroupManagerWebSecurity.BuildLocalhostUrl(this._activePort, $"/{GroupManagerWebSecurity.LaunchFragmentPrefix}{code}");

        public Boolean Start()
        {
            lock (this._lifecycleLock)
            {
                if (this._isDisposed || this._isRunning)
                {
                    return this._isRunning;
                }
            }

            this._service.CatalogChanged += this.OnCatalogChanged;
            this.TryRetireKnownActiveInstance();

            var attempted = new HashSet<Int32>();
            Exception? lastFailure = null;

            if (Int32.TryParse(this._store.Get(WebServerPortSettingName), NumberStyles.None, CultureInfo.InvariantCulture, out var preferred)
                && preferred >= MinPort && preferred <= MaxPort)
            {
                attempted.Add(preferred);
                for (var retry = 0; retry < PreferredPortRetryAttempts; retry++)
                {
                    if (this.TryStartOnPort(preferred, out lastFailure))
                    {
                        return true;
                    }

                    if (retry < PreferredPortRetryAttempts - 1)
                    {
                        Thread.Sleep(PreferredPortRetryDelayMs);
                    }
                }

                PluginLog.Info($"Preferred Group Manager port {preferred} unavailable; trying other ports.");
            }

            for (var port = MinPort; port <= MaxPort && attempted.Count <= MaxRetries + 1; port++)
            {
                if (attempted.Add(port) && this.TryStartOnPort(port, out lastFailure))
                {
                    return true;
                }
            }

            PluginLog.Error($"Group Manager web server could not start on any port in {MinPort}-{MaxPort}. Last error: {lastFailure?.Message}");
            this._service.CatalogChanged -= this.OnCatalogChanged;
            return false;
        }

        public void Stop()
        {
            HttpListener? listenerToStop;
            Thread? threadToJoin;

            lock (this._lifecycleLock)
            {
                if (!this._isRunning && this._listener is null && this._listenerThread is null)
                {
                    return;
                }

                this._isRunning = false;
                listenerToStop = this._listener;
                threadToJoin = this._listenerThread;
                this._listener = null;
                this._listenerThread = null;
            }

            this._service.CatalogChanged -= this.OnCatalogChanged;
            this.WakeLongPollers();

            try
            {
                listenerToStop?.Stop();
                listenerToStop?.Close();

                if (threadToJoin is not null && !threadToJoin.Join(ShutdownDrainTimeoutMs))
                {
                    PluginLog.Warning("Group Manager listener thread did not exit within timeout.");
                }

                if (!this._requestHandlersDrained.Wait(ShutdownDrainTimeoutMs))
                {
                    PluginLog.Warning("Group Manager request handlers did not drain within timeout.");
                }

                this.ClearActiveWebInstance();
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Error stopping Group Manager web server.");
            }
        }

        public void Dispose()
        {
            lock (this._lifecycleLock)
            {
                if (this._isDisposed)
                {
                    return;
                }

                this._isDisposed = true;
            }

            this.Stop();
            this._requestHandlersDrained.Dispose();
        }

        private void OnCatalogChanged(Object? sender, MagnetCatalog catalog)
        {
            lock (this._changeLock)
            {
                this._version++;
                Monitor.PulseAll(this._changeLock);
            }
        }

        private void WakeLongPollers()
        {
            lock (this._changeLock)
            {
                Monitor.PulseAll(this._changeLock);
            }
        }

        private void Listen()
        {
            while (this._isRunning)
            {
                try
                {
                    var listener = this._listener;
                    if (listener is null)
                    {
                        break;
                    }

                    this.QueueRequestHandler(listener.GetContext());
                }
                catch (HttpListenerException)
                {
                    // Expected when stopping.
                    if (this._isRunning)
                    {
                        PluginLog.Warning("HttpListener exception in Group Manager listen loop.");
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Error in Group Manager listen loop.");
                }
            }
        }

        private void QueueRequestHandler(HttpListenerContext context)
        {
            if (!this._isRunning)
            {
                TryCloseWithStatus(context.Response, (Int32)HttpStatusCode.ServiceUnavailable);
                return;
            }

            Interlocked.Increment(ref this._inFlightRequestHandlers);
            this._requestHandlersDrained.Reset();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    this.HandleRequest(context);
                }
                finally
                {
                    if (Interlocked.Decrement(ref this._inFlightRequestHandlers) == 0)
                    {
                        this._requestHandlersDrained.Set();
                    }
                }
            });
        }

        private void HandleRequest(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;

            try
            {
                AddSecurityHeaders(response);

                if (!IsLocalRequest(request)
                    || !GroupManagerWebSecurity.IsAllowedOrigin(request.Headers["Origin"], this._activePort))
                {
                    SendError(response, (Int32)HttpStatusCode.Forbidden, "Forbidden");
                    return;
                }

                var path = request.Url?.AbsolutePath ?? "/";

                if (!path.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    this.HandlePageRequest(request, response, path);
                    return;
                }

                // /api/session is how the page gets the token, using a launch code instead.
                if (path != SessionPath
                    && !GroupManagerWebSecurity.TokensMatch(request.Headers[GroupManagerWebSecurity.TokenHeader], this._sessionToken))
                {
                    SendError(response, (Int32)HttpStatusCode.Unauthorized, "Missing or expired session token. Reopen the Group Manager from Options+.");
                    return;
                }

                var method = request.HttpMethod;
                if (method is not ("GET" or "POST" or "PUT"))
                {
                    SendError(response, (Int32)HttpStatusCode.MethodNotAllowed, "Method not allowed");
                    return;
                }

                var body = String.Empty;
                if (method != "GET")
                {
                    if (!GroupManagerWebSecurity.IsJsonContentType(request.ContentType))
                    {
                        SendError(response, (Int32)HttpStatusCode.UnsupportedMediaType, $"Content-Type must be {GroupManagerWebSecurity.JsonMediaType}");
                        return;
                    }

                    if (!GroupManagerWebSecurity.TryReadBody(request.InputStream, request.ContentLength64, out body))
                    {
                        SendError(response, (Int32)HttpStatusCode.RequestEntityTooLarge, "Request body is too large");
                        return;
                    }
                }

                this.RouteApi(request, response, path, method, body);
            }
            catch (Exception ex)
            {
                if (!IsResponseClosedException(ex))
                {
                    PluginLog.Error(ex, "Error handling Group Manager request.");
                }

                try
                {
                    SendError(response, (Int32)HttpStatusCode.InternalServerError, "Internal server error");
                }
                catch (Exception sendEx)
                {
                    PluginLog.Debug($"Could not send Group Manager error response: {sendEx.Message}");
                }
            }
        }

        private void HandlePageRequest(HttpListenerRequest request, HttpListenerResponse response, String path)
        {
            if (request.HttpMethod != "GET")
            {
                SendError(response, (Int32)HttpStatusCode.MethodNotAllowed, "Method not allowed");
                return;
            }

            // Any site can request these (an img tag sends no Origin), so unknown names must cost nothing:
            // no lookup, no log entry, no echo.
            if (!GroupManagerWebSecurity.IsAllowedAssetRequest(path, request.Headers["Sec-Fetch-Site"], request.Headers["Sec-Fetch-Mode"]))
            {
                SendError(response, (Int32)HttpStatusCode.Forbidden, "Forbidden");
                return;
            }

            if (!GroupManagerWebSecurity.TryGetAsset(path, out var assetName, out var contentType))
            {
                SendError(response, (Int32)HttpStatusCode.NotFound, "Not found");
                return;
            }

            if (this.TryForwardToActiveInstance(request, response))
            {
                return;
            }

            try
            {
                SendBinary(response, PluginResources.ReadBinaryFile(assetName), contentType);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Error serving Group Manager file '{assetName}'.");
                SendError(response, (Int32)HttpStatusCode.InternalServerError, "Failed to load file");
            }
        }

        private void RouteApi(HttpListenerRequest request, HttpListenerResponse response, String path, String method, String body)
        {
            switch (path)
            {
                case SessionPath when method == "POST":
                    this.StartSession(body, response);
                    break;

                case LayoutPath when method == "GET":
                    this.GetLayout(request, response);
                    break;

                case LayoutPath when method is "PUT" or "POST":
                    this.SaveLayout(body, response);
                    break;

                case InstanceInfoPath when method == "GET":
                    this.GetInstanceInfo(response);
                    break;

                case SelfRetirePath when method == "POST":
                    this.SelfRetire(response);
                    break;

                case SessionPath or LayoutPath or InstanceInfoPath or SelfRetirePath:
                    SendError(response, (Int32)HttpStatusCode.MethodNotAllowed, "Method not allowed");
                    break;

                default:
                    SendError(response, (Int32)HttpStatusCode.NotFound, "Not found");
                    break;
            }
        }

        private void StartSession(String json, HttpListenerResponse response)
        {
            String? code = null;
            try
            {
                code = JsonSerializer.Deserialize<Dictionary<String, String>>(json)?.GetValueOrDefault("code");
            }
            catch (JsonException)
            {
                // Treated as a missing code below.
            }

            if (!this._launchCodes.TryRedeem(code, out var wasLinkCode))
            {
                SendError(response, (Int32)HttpStatusCode.Unauthorized, "This Group Manager link has already been used or has expired. Open it again from Options+.");
                return;
            }

            // Before the response, so whoever opened the page can rely on the link having been replaced.
            if (wasLinkCode)
            {
                try
                {
                    this.StatusLinkUsed?.Invoke(this, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Replacing the Group Manager status link failed.");
                }
            }

            SendJson(response, new { token = this._sessionToken });
        }

        /// <summary>
        /// GET /api/layout[?since=N]: returns the layout plus the live shortcut list. With <c>since</c> equal to the
        /// current version it waits for a change and returns <c>204 No Content</c> if nothing changed before timeout.
        /// </summary>
        private void GetLayout(HttpListenerRequest request, HttpListenerResponse response)
        {
            var hasSince = Int64.TryParse(
                request.QueryString["since"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var since);

            Int64 version;
            lock (this._changeLock)
            {
                if (hasSince && this._version == since && this._isRunning)
                {
                    Monitor.Wait(this._changeLock, this._longPollMaxWaitMs);
                }

                version = this._version;
            }

            if (hasSince && version == since)
            {
                response.ContentLength64 = 0;
                TryCloseWithStatus(response, (Int32)HttpStatusCode.NoContent);
                return;
            }

            var raw = this._service.CurrentRawCatalog;
            var commands = raw.Commands.Select(c => new
            {
                id = c.Id,
                name = c.DisplayName,
                axis = MagnetConstants.GetAxisName(c.Axis),
                shortcut = c.Shortcut.DisplayShortcut,
                specialType = c.SpecialType,
                gridWidth = c.GridWidth,
                gridHeight = c.GridHeight,
                rects = c.TargetRects.Select(r => new[] { r.X, r.Y, r.Width, r.Height }),
            });

            SendJson(response, new
            {
                version,
                layout = this._service.CurrentLayout,
                seedLayout = MagnetLayoutResolver.CreateSeedLayout(raw),
                commands,
                reservedNames = new[] { MagnetConstants.ReservedGroupNameHidden, MagnetConstants.ReservedGroupNameUngrouped },
                maxGroupNameLength = MagnetConstants.MaxGroupNameLength,
            });
        }

        private void SaveLayout(String json, HttpListenerResponse response)
        {
            MagnetLayout? layout;
            try
            {
                layout = JsonSerializer.Deserialize<MagnetLayout>(json);
            }
            catch (JsonException)
            {
                SendError(response, (Int32)HttpStatusCode.BadRequest, "Invalid request body");
                return;
            }

            if (layout is null)
            {
                SendError(response, (Int32)HttpStatusCode.BadRequest, "Invalid request body");
                return;
            }

            var result = this._service.ApplyLayout(layout);
            if (!result.Success)
            {
                // Validation messages are written by this plugin; save failures were already logged in full.
                SendError(response, (Int32)HttpStatusCode.BadRequest, result.ErrorMessage ?? "The layout could not be saved.");
                return;
            }

            Int64 version;
            lock (this._changeLock)
            {
                version = this._version;
            }

            SendJson(response, new { success = true, version });
        }

        private void GetInstanceInfo(HttpListenerResponse response)
        {
            var active = this.GetActiveWebInstance();
            SendJson(response, new
            {
                self = new { instanceId = this._instanceId, port = this._activePort, startedUtc = this._startedUtc },
                active = active is null ? null : new { instanceId = active.InstanceId, port = active.Port, startedUtc = active.StartedUtc },
            });
        }

        private void SelfRetire(HttpListenerResponse response)
        {
            SendJson(response, new { status = "retiring" });

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Thread.Sleep(RetireFlushDelayMs);
                    this.Dispose();
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Failed to retire Group Manager web service.");
                }
            });
        }

        private Boolean TryStartOnPort(Int32 port, out Exception? failure)
        {
            failure = null;
            HttpListener? candidate = null;

            try
            {
                candidate = new HttpListener();
                candidate.Prefixes.Add(GroupManagerWebSecurity.BuildLoopbackPrefix(GroupManagerWebSecurity.LoopbackIpHost, port));
                candidate.Prefixes.Add(GroupManagerWebSecurity.BuildLoopbackPrefix(GroupManagerWebSecurity.LocalhostHost, port));
                candidate.Start();

                lock (this._lifecycleLock)
                {
                    this._listener = candidate;
                    this._activePort = port;
                    this._isRunning = true;
                    this._listenerThread = new Thread(this.Listen)
                    {
                        IsBackground = true,
                        Name = "MagnetGroupManagerWebServer",
                    };
                    this._listenerThread.Start();
                }

                this._store.Set(WebServerPortSettingName, port.ToString(CultureInfo.InvariantCulture));
                this.SetActiveWebInstance(port);

                PluginLog.Info($"Group Manager web server started on port {port}.");
                return true;
            }
            catch (HttpListenerException ex) when (ex.ErrorCode is Win32ErrorSharingViolation or PosixErrorAddressInUse or Win32ErrorAlreadyExists)
            {
                // Port in use; the caller tries another.
                failure = ex;
            }
            catch (Exception ex)
            {
                failure = ex;
                PluginLog.Error(ex, $"Error trying to start the Group Manager web server on port {port}.");
            }
            finally
            {
                if (!this._isRunning)
                {
                    try
                    {
                        candidate?.Close();
                    }
                    catch (Exception closeEx)
                    {
                        PluginLog.Debug($"Closing unused Group Manager listener failed: {closeEx.Message}");
                    }
                }
            }

            return false;
        }

        private void TryRetireKnownActiveInstance()
        {
            var active = this.GetActiveWebInstance();
            if (active is null
                || String.IsNullOrWhiteSpace(active.InstanceId)
                || active.Port <= 0
                || String.IsNullOrEmpty(active.Token)
                || String.Equals(active.InstanceId, this._instanceId, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                var infoUrl = GroupManagerWebSecurity.BuildLocalhostUrl(active.Port, InstanceInfoPath);
                var infoJson = RetireRequest(HttpMethod.Get, infoUrl, active.Token, null);
                if (infoJson is null)
                {
                    return;
                }

                using var doc = JsonDocument.Parse(infoJson);
                if (!doc.RootElement.TryGetProperty("self", out var self)
                    || !self.TryGetProperty("instanceId", out var idNode)
                    || !String.Equals(idNode.GetString(), active.InstanceId, StringComparison.Ordinal))
                {
                    return;
                }

                var retireUrl = GroupManagerWebSecurity.BuildLocalhostUrl(active.Port, SelfRetirePath);
                if (RetireRequest(HttpMethod.Post, retireUrl, active.Token, "{}") is not null)
                {
                    PluginLog.Info($"Requested retirement of prior Group Manager instance {active.InstanceId} on port {active.Port}.");
                }
            }
            catch (Exception ex)
            {
                // Startup continues regardless; a stale instance stops when its own plugin load unloads.
                PluginLog.Warning(ex, $"Could not retire the prior Group Manager instance on port {active.Port}.");
            }
        }

        private static String? RetireRequest(HttpMethod method, String url, String token, String? jsonBody)
        {
            try
            {
                using var message = new HttpRequestMessage(method, url);
                message.Headers.Add(GroupManagerWebSecurity.TokenHeader, token);
                if (jsonBody is not null)
                {
                    message.Content = new StringContent(jsonBody, Encoding.UTF8, GroupManagerWebSecurity.JsonMediaType);
                }

                using var reply = RetireClient.Send(message);
                if (!reply.IsSuccessStatusCode)
                {
                    return null;
                }

                using var reader = new StreamReader(reply.Content.ReadAsStream());
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                // Nothing is listening there any more, which is the common case after a clean unload.
                PluginLog.Debug($"No prior Group Manager instance answered: {ex.Message}");
                return null;
            }
        }

        private Boolean TryForwardToActiveInstance(HttpListenerRequest request, HttpListenerResponse response)
        {
            // Only pages and assets get here: the page at another port is another origin with another token.
            var path = request.Url?.AbsolutePath;
            var active = this.GetActiveWebInstance();
            if (String.IsNullOrWhiteSpace(path)
                || active is null
                || String.IsNullOrWhiteSpace(active.InstanceId)
                || active.Port <= 0
                || String.Equals(active.InstanceId, this._instanceId, StringComparison.Ordinal)
                || active.Port == this._activePort)
            {
                return false;
            }

            response.StatusCode = (Int32)HttpStatusCode.TemporaryRedirect;
            response.RedirectLocation = GroupManagerWebSecurity.BuildLocalhostUrl(active.Port, $"{path}{request.Url?.Query}");
            response.Close();
            return true;
        }

        private ActiveWebInstance? GetActiveWebInstance()
        {
            var raw = this._store.Get(ActiveWebInstanceSettingName);
            if (String.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<ActiveWebInstance>(raw);
            }
            catch (JsonException ex)
            {
                PluginLog.Warning(ex, "Stored Group Manager instance metadata was unreadable; ignoring it.");
                return null;
            }
        }

        private void SetActiveWebInstance(Int32 port) =>
            this._store.Set(
                ActiveWebInstanceSettingName,
                JsonSerializer.Serialize(new ActiveWebInstance
                {
                    InstanceId = this._instanceId,
                    Port = port,
                    StartedUtc = this._startedUtc,
                    Token = this._sessionToken,
                }));

        private void ClearActiveWebInstance()
        {
            // Only clear metadata this instance wrote, so a newer instance's entry survives.
            var active = this.GetActiveWebInstance();
            if (active is not null && String.Equals(active.InstanceId, this._instanceId, StringComparison.Ordinal))
            {
                this._store.Set(ActiveWebInstanceSettingName, null);
            }
        }

        private static Boolean IsLocalRequest(HttpListenerRequest request) =>
            request.IsLocal && GroupManagerWebSecurity.IsAllowedLocalHost(request.Url?.Host);

        private static void AddSecurityHeaders(HttpListenerResponse response)
        {
            response.AddHeader("Content-Security-Policy", GroupManagerWebSecurity.ContentSecurityPolicy);
            response.AddHeader("X-Content-Type-Options", "nosniff");
            response.AddHeader("X-Frame-Options", "DENY");
            response.AddHeader("Referrer-Policy", "same-origin");
            response.AddHeader("Cross-Origin-Resource-Policy", "same-origin");
            response.AddHeader("Cross-Origin-Opener-Policy", "same-origin");
            response.AddHeader("Cache-Control", "no-store");
        }

        private static void SendError(HttpListenerResponse response, Int32 statusCode, String message) =>
            SendJson(response, new { error = message }, statusCode);

        private static void SendJson(HttpListenerResponse response, Object data, Int32 statusCode = (Int32)HttpStatusCode.OK)
        {
            var buffer = JsonSerializer.SerializeToUtf8Bytes(data, ResponseJson);
            SendBytes(response, buffer, GroupManagerWebSecurity.JsonContentTypeUtf8, statusCode);
        }

        private static void SendBinary(HttpListenerResponse response, Byte[] data, String contentType) =>
            SendBytes(response, data, contentType, (Int32)HttpStatusCode.OK);

        private static void SendBytes(HttpListenerResponse response, Byte[] data, String contentType, Int32 statusCode)
        {
            try
            {
                response.ContentType = contentType;
                response.ContentLength64 = data.Length;
                response.StatusCode = statusCode;
                response.OutputStream.Write(data, 0, data.Length);
            }
            catch (Exception ex) when (IsResponseClosedException(ex))
            {
                // The browser went away mid-response.
                PluginLog.Debug($"Group Manager response closed early: {ex.Message}");
            }
            finally
            {
                TryCloseWithStatus(response, null);
            }
        }

        private static void TryCloseWithStatus(HttpListenerResponse response, Int32? statusCode)
        {
            try
            {
                if (statusCode.HasValue)
                {
                    response.StatusCode = statusCode.Value;
                }

                response.Close();
            }
            catch (Exception ex)
            {
                PluginLog.Debug($"Closing Group Manager response failed: {ex.Message}");
            }
        }

        private static Boolean IsResponseClosedException(Exception ex) =>
            ex is ObjectDisposedException or HttpListenerException or IOException;

        private sealed class ActiveWebInstance
        {
            public String InstanceId { get; set; } = String.Empty;

            public Int32 Port { get; set; }

            public String StartedUtc { get; set; } = String.Empty;

            // Lets the next instance ask this one to retire.
            public String Token { get; set; } = String.Empty;
        }
    }
}
