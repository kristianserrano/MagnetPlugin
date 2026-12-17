namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net.Http.Headers;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>
    /// Request checks, shared loopback/MIME constants, and asset allowlist for <see cref="GroupManagerWebServer"/>.
    /// Any web page the user has open can send requests to a localhost port, so being local is not proof of being
    /// the Group Manager page: every /api call must also present the session token.
    /// </summary>
    internal static class GroupManagerWebSecurity
    {
        internal const String TokenHeader = "X-Magnet-Token";
        internal const String LocalhostHost = "localhost";
        internal const String LoopbackIpHost = "127.0.0.1";
        internal const String LaunchFragmentPrefix = "#launch=";

        internal const String JsonMediaType = "application/json";
        internal const String JsonContentTypeUtf8 = "application/json; charset=utf-8";

        internal const Int32 MaxBodyBytes = 256 * 1024;

        internal const String PageAsset = "group-manager.html";

        // Every file the page uses. A new file in the page must be added here.
        private static readonly HashSet<String> Assets = new(StringComparer.Ordinal)
        {
            PageAsset, "group-manager.css", "group-manager.js", "magnet-app-icon.png",
        };

        // Scripts and styles come only from this server, nothing inline, and the page can't be framed.
        internal const String ContentSecurityPolicy =
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; "
            + "base-uri 'none'; form-action 'none'; frame-ancestors 'none'; "
            + "require-trusted-types-for 'script'; trusted-types 'none'";

        internal static String CreateToken() =>
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        internal static Boolean TokensMatch(String? presented, String expected) =>
            !String.IsNullOrEmpty(presented)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(expected));

        internal static Boolean IsAllowedLocalHost(String? host) =>
            String.Equals(host, LocalhostHost, StringComparison.OrdinalIgnoreCase)
            || String.Equals(host, LoopbackIpHost, StringComparison.Ordinal);

        internal static String BuildLocalhostUrl(Int32 port, String relativePath = "/") =>
            $"http://{LocalhostHost}:{port}{relativePath}";

        internal static String BuildLoopbackPrefix(String host, Int32 port) =>
            $"http://{host}:{port}/";

        /// <summary>Browsers omit Origin on same-origin GETs; when it is present it must be this server's own.</summary>
        internal static Boolean IsAllowedOrigin(String? origin, Int32 port) =>
            origin is null
            || String.Equals(origin, $"http://{LocalhostHost}:{port}", StringComparison.OrdinalIgnoreCase)
            || String.Equals(origin, $"http://{LoopbackIpHost}:{port}", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Lets other sites open the page itself (a link, say) but not load its files. Browsers that don't send
        /// Sec-Fetch headers are let through; the files are not secret.
        /// </summary>
        internal static Boolean IsAllowedAssetRequest(String path, String? fetchSite, String? fetchMode) =>
            fetchSite is null or "same-origin" or "none" || (path == "/" && fetchMode == "navigate");

        internal static Boolean TryGetAsset(String path, out String assetName, out String contentType)
        {
            assetName = path == "/" ? PageAsset : path.TrimStart('/');
            contentType = Path.GetExtension(assetName) switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" => "application/javascript; charset=utf-8",
                ".png" => "image/png",
                _ => "application/octet-stream",
            };

            return Assets.Contains(assetName);
        }

        /// <summary>
        /// Reads a request body, giving up once it passes <see cref="MaxBodyBytes"/>. A chunked body has no declared
        /// length (-1), so the bytes are counted too.
        /// </summary>
        internal static Boolean TryReadBody(Stream stream, Int64 declaredLength, out String body)
        {
            body = String.Empty;
            if (declaredLength > MaxBodyBytes)
            {
                return false;
            }

            using var buffer = new MemoryStream();
            var chunk = new Byte[8192];
            Int32 read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > MaxBodyBytes)
                {
                    return false;
                }

                buffer.Write(chunk, 0, read);
            }

            body = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (Int32)buffer.Length);
            return true;
        }

        internal static Boolean IsJsonContentType(String? contentType) =>
            MediaTypeHeaderValue.TryParse(contentType, out var parsed)
            && String.Equals(parsed.MediaType, JsonMediaType, StringComparison.OrdinalIgnoreCase);
    }
}
