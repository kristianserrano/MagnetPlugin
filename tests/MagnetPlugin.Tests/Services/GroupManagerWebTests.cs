namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

    public sealed class GroupManagerWebTests : IDisposable
    {
        private readonly MagnetService _service;
        private readonly GroupManagerWebServer _server;
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

        public GroupManagerWebTests()
        {
            Loupedeck.MagnetPlugin.Helpers.PluginResources.Init(typeof(GroupManagerWebServer).Assembly);
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            this._service = new MagnetService(new StubMagnetSettingsLoader(raw), new RecordingShortcutDispatcher(), watchSettings: false);
            this._service.Reload();
            this._server = new GroupManagerWebServer(this._service, new InMemoryWebInstanceStore());
            Assert.True(this._server.Start(), "Web server failed to start on any port in range.");
        }

        public void Dispose()
        {
            this._http.Dispose();
            this._server.Dispose();
            this._service.Dispose();
        }

        [Fact]
        public void SecurityHelpers_AssetAllowlistOriginTokenAndContentType_BehaveStrictly()
        {
            Assert.True(GroupManagerWebSecurity.TryGetAsset("/", out var page, out var type));
            Assert.Equal("group-manager.html", page);
            Assert.StartsWith("text/html", type);
            Assert.False(GroupManagerWebSecurity.TryGetAsset("/secrets.txt", out _, out _));
            Assert.False(GroupManagerWebSecurity.TryGetAsset("/../etc/passwd", out _, out _));

            Assert.True(GroupManagerWebSecurity.IsAllowedOrigin(null, 8790));
            Assert.True(GroupManagerWebSecurity.IsAllowedOrigin("http://localhost:8790", 8790));
            Assert.False(GroupManagerWebSecurity.IsAllowedOrigin("http://localhost:9999", 8790));
            Assert.False(GroupManagerWebSecurity.IsAllowedOrigin("https://evil.example", 8790));

            Assert.False(GroupManagerWebSecurity.TokensMatch(null, "abc"));
            Assert.False(GroupManagerWebSecurity.TokensMatch(String.Empty, "abc"));
            Assert.False(GroupManagerWebSecurity.TokensMatch("abd", "abc"));
            Assert.True(GroupManagerWebSecurity.TokensMatch("abc", "abc"));

            Assert.True(GroupManagerWebSecurity.IsJsonContentType("application/json; charset=utf-8"));
            Assert.False(GroupManagerWebSecurity.IsJsonContentType("text/plain"));
            Assert.False(GroupManagerWebSecurity.IsJsonContentType(null));

            Assert.False(GroupManagerWebSecurity.IsAllowedAssetRequest("/group-manager.js", "cross-site", "no-cors"));
            Assert.True(GroupManagerWebSecurity.IsAllowedAssetRequest("/", "cross-site", "navigate"));
        }

        [Fact]
        public void LaunchCodes_UsedTwiceOrExpired_AreRejected()
        {
            var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
            var codes = new GroupManagerLaunchCodes(() => now);

            var code = codes.CreateCode();
            Assert.True(codes.TryRedeem(code, out var wasLink));
            Assert.False(wasLink);
            Assert.False(codes.TryRedeem(code, out _));

            var late = codes.CreateCode();
            now = now.Add(GroupManagerLaunchCodes.Lifetime).AddSeconds(1);
            Assert.False(codes.TryRedeem(late, out _));

            var link = codes.GetLinkCode();
            Assert.Equal(link, codes.GetLinkCode());
            Assert.True(codes.TryRedeem(link, out var wasLinkCode));
            Assert.True(wasLinkCode);
            Assert.NotEqual(link, codes.GetLinkCode());
            Assert.False(codes.TryRedeem(null, out _));
            Assert.False(codes.TryRedeem("nonsense", out _));
        }

        [Fact]
        public async Task Api_WithoutOrWithWrongToken_Returns401()
        {
            var none = await this._http.GetAsync(this.Url("/api/layout"));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);

            using var wrong = this.Request(HttpMethod.Get, "/api/layout", token: "not-the-token");
            Assert.Equal(HttpStatusCode.Unauthorized, (await this._http.SendAsync(wrong)).StatusCode);
        }

        [Fact]
        public async Task Session_LaunchCodeWorksOnce_ThenIsRefused()
        {
            var code = CodeFromUrl(this._server.CreateLaunchUrl());

            var first = await this.PostSession(code);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

            var second = await this.PostSession(code);
            Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);

            var bogus = await this.PostSession("nope");
            Assert.Equal(HttpStatusCode.Unauthorized, bogus.StatusCode);
        }

        [Fact]
        public async Task Api_ForeignOrigin_Returns403EvenWithValidToken()
        {
            using var request = this.Request(HttpMethod.Get, "/api/layout", token: this._server.SessionToken);
            request.Headers.Add("Origin", "https://evil.example");

            var response = await this._http.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task SaveLayout_NonJsonContentTypeOrOversizedBody_IsRefused()
        {
            using var plain = this.Request(HttpMethod.Put, "/api/layout", token: this._server.SessionToken);
            plain.Content = new StringContent("{}", Encoding.UTF8, "text/plain");
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await this._http.SendAsync(plain)).StatusCode);

            using var huge = this.Request(HttpMethod.Put, "/api/layout", token: this._server.SessionToken);
            huge.Content = new StringContent(new String('x', GroupManagerWebSecurity.MaxBodyBytes + 10), Encoding.UTF8, "application/json");
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await this._http.SendAsync(huge)).StatusCode);
        }

        [Fact]
        public async Task SaveLayout_InvalidBodyOrBadNames_Returns400AndLeavesLayoutUnchanged()
        {
            var before = this._service.CurrentLayout;

            Assert.Equal(HttpStatusCode.BadRequest, (await this.PutLayout("not json")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await this.PutLayout("null")).StatusCode);

            var markupName = LayoutJson("<script>alert(1)</script>", ["h-left"]);
            Assert.Equal(HttpStatusCode.BadRequest, (await this.PutLayout(markupName)).StatusCode);

            var reserved = LayoutJson("Hidden", ["h-left"]);
            Assert.Equal(HttpStatusCode.BadRequest, (await this.PutLayout(reserved)).StatusCode);

            var unknownCommand = LayoutJson("Halves", ["no-such-command"]);
            Assert.Equal(HttpStatusCode.BadRequest, (await this.PutLayout(unknownCommand)).StatusCode);

            Assert.Same(before, this._service.CurrentLayout);
        }

        [Fact]
        public async Task SaveLayout_ValidLayout_AppliesToServiceAndAdvancesVersion()
        {
            var versionBefore = await this.GetVersion();

            var response = await this.PutLayout(LayoutJson("Halves", ["h-left", "h-right"]));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(this._service.CurrentCatalog.Groups, g => g.Name == "Halves");
            Assert.True(await this.GetVersion() > versionBefore);
        }

        [Fact]
        public async Task GetLayout_WithCurrentVersion_WaitsAndWakesWhenLayoutChanges()
        {
            var version = await this.GetVersion();
            using var poll = this.Request(HttpMethod.Get, $"/api/layout?since={version}", token: this._server.SessionToken);
            var pending = this._http.SendAsync(poll);

            await Task.Delay(300);
            Assert.False(pending.IsCompleted);

            await this.PutLayout(LayoutJson("Halves", ["h-left"]));

            var finished = await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(pending, finished);
            Assert.Equal(HttpStatusCode.OK, (await pending).StatusCode);
        }

        [Fact]
        public async Task GetLayout_WhenLongPollExpiresWithoutChanges_Returns204NoContent()
        {
            using var shortPollServer = new GroupManagerWebServer(
                this._service,
                new InMemoryWebInstanceStore(),
                longPollMaxWaitMs: 60);
            Assert.True(shortPollServer.Start());

            using var initReq = new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{shortPollServer.ActivePort}/api/layout");
            initReq.Headers.Add(GroupManagerWebSecurity.TokenHeader, shortPollServer.SessionToken);
            using var initRes = await this._http.SendAsync(initReq);
            using var doc = JsonDocument.Parse(await initRes.Content.ReadAsStringAsync());
            var version = doc.RootElement.GetProperty("version").GetInt64();

            using var pollReq = new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{shortPollServer.ActivePort}/api/layout?since={version}");
            pollReq.Headers.Add(GroupManagerWebSecurity.TokenHeader, shortPollServer.SessionToken);
            using var pollRes = await this._http.SendAsync(pollReq);

            Assert.Equal(HttpStatusCode.NoContent, pollRes.StatusCode);
        }

        [Fact]
        public async Task UnknownPathAndMethod_AreRejected()
        {
            using var missing = this.Request(HttpMethod.Get, "/api/nothing", token: this._server.SessionToken);
            Assert.Equal(HttpStatusCode.NotFound, (await this._http.SendAsync(missing)).StatusCode);

            using var delete = this.Request(HttpMethod.Delete, "/api/layout", token: this._server.SessionToken);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await this._http.SendAsync(delete)).StatusCode);

            var asset = await this._http.GetAsync(this.Url("/not-allowed.txt"));
            Assert.Equal(HttpStatusCode.NotFound, asset.StatusCode);
        }

        [Fact]
        public async Task EmbeddedAssetsAndLauncher_ServeAllowlistedFilesWithCspAndOpenValidUrl()
        {
            foreach (var path in new[] { "/", "/group-manager.css", "/group-manager.js", "/magnet-app-icon.png" })
            {
                var res = await this._http.GetAsync(this.Url(path));
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                Assert.True(res.Headers.Contains("Content-Security-Policy"));
            }

            String? launchedUrl = null;
            Assert.True(GroupManagerLauncher.Open(this._server, url => launchedUrl = url));
            Assert.NotNull(launchedUrl);
            Assert.Contains("#launch=", launchedUrl);

            Assert.False(GroupManagerLauncher.Open(server: null, _ => { }));
            Assert.False(GroupManagerLauncher.Open(this._server, _ => throw new InvalidOperationException("Browser missing")));

            var statusLinkUsed = false;
            this._server.StatusLinkUsed += (_, _) => statusLinkUsed = true;
            var statusCode = CodeFromUrl(this._server.StatusLinkUrl);
            Assert.Equal(HttpStatusCode.OK, (await this.PostSession(statusCode)).StatusCode);
            Assert.True(statusLinkUsed);
        }

        private static String LayoutJson(String groupName, String[] commandIds) =>
            JsonSerializer.Serialize(new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_test", groupName, commandIds)], [], []),
                MagnetAxisLayout.Empty));

        private static String CodeFromUrl(String url) => url[(url.IndexOf("#launch=", StringComparison.Ordinal) + "#launch=".Length)..];

        private String Url(String path) => $"http://localhost:{this._server.ActivePort}{path}";

        private HttpRequestMessage Request(HttpMethod method, String path, String? token)
        {
            var message = new HttpRequestMessage(method, this.Url(path));
            if (token is not null)
            {
                message.Headers.Add(GroupManagerWebSecurity.TokenHeader, token);
            }

            return message;
        }

        private async Task<HttpResponseMessage> PostSession(String code)
        {
            using var message = this.Request(HttpMethod.Post, "/api/session", token: null);
            message.Content = new StringContent(JsonSerializer.Serialize(new { code }), Encoding.UTF8, "application/json");
            return await this._http.SendAsync(message);
        }

        private async Task<HttpResponseMessage> PutLayout(String json)
        {
            using var message = this.Request(HttpMethod.Put, "/api/layout", token: this._server.SessionToken);
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
            return await this._http.SendAsync(message);
        }

        private async Task<Int64> GetVersion()
        {
            using var message = this.Request(HttpMethod.Get, "/api/layout", token: this._server.SessionToken);
            var response = await this._http.SendAsync(message);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("version").GetInt64();
        }
    }
}
