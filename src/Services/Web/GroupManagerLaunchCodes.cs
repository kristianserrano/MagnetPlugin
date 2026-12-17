namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;

    /// <summary>
    /// Single-use codes that open the Group Manager page. The page swaps one for the session token
    /// (POST /api/session), so the token never appears in a URL. Opening a URL puts it on a command line, where
    /// other accounts on the computer can read it from the process list; a code read that way has already been
    /// used up by the page.
    /// </summary>
    internal sealed class GroupManagerLaunchCodes
    {
        /// <summary>How long a code from <see cref="CreateCode"/> stays valid: long enough for a slow browser start.</summary>
        internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

        private readonly Lock _lock = new();
        private readonly Dictionary<String, DateTime> _expiryByCode = new(StringComparer.Ordinal);
        private readonly Func<DateTime> _utcNow;
        private String? _linkCode;

        internal GroupManagerLaunchCodes(Func<DateTime>? utcNow = null) => this._utcNow = utcNow ?? (() => DateTime.UtcNow);

        /// <summary>A code for opening the page right now. It works once and expires after <see cref="Lifetime"/>.</summary>
        internal String CreateCode()
        {
            lock (this._lock)
            {
                var now = this._utcNow();
                foreach (var expired in this._expiryByCode.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToList())
                {
                    this._expiryByCode.Remove(expired);
                }

                var code = GroupManagerWebSecurity.CreateToken();
                this._expiryByCode[code] = now + Lifetime;
                return code;
            }
        }

        /// <summary>
        /// The code for the Options+ status link, which may be clicked long after it was made. It doesn't expire
        /// and stays the same until it is used, then a new one replaces it.
        /// </summary>
        internal String GetLinkCode()
        {
            lock (this._lock)
            {
                if (this._linkCode is null)
                {
                    this._linkCode = GroupManagerWebSecurity.CreateToken();
                    this._expiryByCode[this._linkCode] = DateTime.MaxValue;
                }

                return this._linkCode;
            }
        }

        /// <summary>
        /// Uses up a code. Returns whether it was valid; <paramref name="wasLinkCode"/> says whether it was the
        /// link code, whose link now needs replacing.
        /// </summary>
        internal Boolean TryRedeem(String? code, out Boolean wasLinkCode)
        {
            wasLinkCode = false;
            if (String.IsNullOrEmpty(code))
            {
                return false;
            }

            lock (this._lock)
            {
                if (!this._expiryByCode.Remove(code, out var expiry))
                {
                    return false;
                }

                if (String.Equals(code, this._linkCode, StringComparison.Ordinal))
                {
                    this._linkCode = null;
                    wasLinkCode = true;
                }

                return this._utcNow() < expiry;
            }
        }
    }
}
