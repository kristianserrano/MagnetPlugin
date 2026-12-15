namespace Loupedeck.MagnetPlugin.Actions.Folders
{
    using System;
    using System.Collections.Generic;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Pure navigation state machine for <see cref="MagnetFolder"/>: manages the root category list,
    /// per-category subpages, idle reset, and action-parameter routing.
    /// </summary>
    internal sealed class MagnetFolderNavigator
    {
        public const String ActionUp = "nav_up";
        public const String ActionRefresh = "nav_refresh";
        public const String ActionTitlePrefix = "nav_title_";
        public const String ActionGroupPrefix = "nav_group_";
        public const String ActionCommandPrefix = "cmd_";

        public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(30);

        private readonly Func<DateTime> _utcNow;
        private readonly TimeSpan _idleTimeout;

        public MagnetFolderNavigator(Func<DateTime>? utcNow = null, TimeSpan? idleTimeout = null)
        {
            this._utcNow = utcNow ?? (() => DateTime.UtcNow);
            this._idleTimeout = idleTimeout ?? DefaultIdleTimeout;
        }

        public String? CurrentGroupName { get; private set; }

        public Boolean IsAtRoot => this.CurrentGroupName == null;

        public DateTime LastNavigationUtc { get; private set; } = DateTime.MinValue;

        public void ResetToRoot()
        {
            this.CurrentGroupName = null;
            this.LastNavigationUtc = this._utcNow();
        }

        public Boolean ResetIfIdle()
        {
            if (this.CurrentGroupName == null)
            {
                return false;
            }

            if (this.LastNavigationUtc != DateTime.MinValue && (this._utcNow() - this.LastNavigationUtc) > this._idleTimeout)
            {
                this.CurrentGroupName = null;
                return true;
            }

            return false;
        }

        public IReadOnlyList<String> GetActionParameters(MagnetCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);

            this.ResetIfIdle();

            if (this.CurrentGroupName != null)
            {
                if (catalog.ByGroupName.TryGetValue(this.CurrentGroupName, out var group) && group.Commands.Count > 0)
                {
                    var subpage = new List<String>(group.Commands.Count + 2)
                    {
                        ActionUp,
                        ActionTitlePrefix + group.Name,
                    };

                    foreach (var command in group.Commands)
                    {
                        subpage.Add(ActionCommandPrefix + command.Id);
                    }

                    return subpage;
                }

                // Category vanished after a settings reload; fall back cleanly to the root list.
                this.CurrentGroupName = null;
            }

            if (catalog.Groups.Count == 0)
            {
                return new[]
                {
                    ActionTitlePrefix + "No Shortcuts",
                    ActionRefresh,
                };
            }

            var root = new List<String>(catalog.Groups.Count + 1);
            foreach (var group in catalog.Groups)
            {
                root.Add(ActionGroupPrefix + group.Name);
            }

            root.Add(ActionRefresh);
            return root;
        }

        /// <summary>
        /// Processes a folder action press. Returns <see langword="true"/> when the folder's
        /// visible action list changed and the host must refresh the page.
        /// </summary>
        public Boolean HandleCommand(
            String actionParameter,
            MagnetCatalog catalog,
            Func<String, Boolean> executeCommand,
            Func<Boolean> reload)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            ArgumentNullException.ThrowIfNull(executeCommand);
            ArgumentNullException.ThrowIfNull(reload);

            if (String.IsNullOrEmpty(actionParameter))
            {
                return false;
            }

            this.LastNavigationUtc = this._utcNow();

            if (String.Equals(actionParameter, ActionUp, StringComparison.Ordinal))
            {
                if (this.CurrentGroupName != null)
                {
                    this.CurrentGroupName = null;
                    return true;
                }

                return false;
            }

            if (actionParameter.StartsWith(ActionTitlePrefix, StringComparison.Ordinal))
            {
                return false; // Display-only page header.
            }

            if (String.Equals(actionParameter, ActionRefresh, StringComparison.Ordinal))
            {
                reload();
                return true;
            }

            if (actionParameter.StartsWith(ActionGroupPrefix, StringComparison.Ordinal))
            {
                var groupName = actionParameter.Substring(ActionGroupPrefix.Length);
                if (catalog.ByGroupName.ContainsKey(groupName))
                {
                    this.CurrentGroupName = groupName;
                    return true;
                }

                return false;
            }

            if (actionParameter.StartsWith(ActionCommandPrefix, StringComparison.Ordinal))
            {
                var commandId = actionParameter.Substring(ActionCommandPrefix.Length);
                executeCommand(commandId);
                return false;
            }

            return false;
        }

        public static Boolean TryParseGroupParameter(String actionParameter, out String groupName) =>
            TryStripPrefix(actionParameter, ActionGroupPrefix, out groupName);

        public static Boolean TryParseTitleParameter(String actionParameter, out String title) =>
            TryStripPrefix(actionParameter, ActionTitlePrefix, out title);

        public static Boolean TryParseCommandParameter(String actionParameter, out String commandId) =>
            TryStripPrefix(actionParameter, ActionCommandPrefix, out commandId);

        private static Boolean TryStripPrefix(String actionParameter, String prefix, out String value)
        {
            if (actionParameter.StartsWith(prefix, StringComparison.Ordinal) && actionParameter.Length > prefix.Length)
            {
                value = actionParameter.Substring(prefix.Length);
                return true;
            }

            value = String.Empty;
            return false;
        }
    }
}
