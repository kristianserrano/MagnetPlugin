namespace Loupedeck.MagnetPlugin.Actions.Folders
{
    using System;
    using System.Collections.Generic;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Describes the side effects that <see cref="MagnetFolder"/> should perform outside its lock
    /// after <see cref="MagnetFolderNavigator.HandleCommand"/> finishes a pure state transition.
    /// </summary>
    internal readonly record struct FolderCommandEffect(
        Boolean LayoutChanged,
        String? CommandIdToExecute = null,
        Boolean ShouldReload = false,
        Boolean ShouldOpenManager = false)
    {
        public static FolderCommandEffect None => default;
    }

    /// <summary>
    /// Pure 3-level navigation state machine for <see cref="MagnetFolder"/>:
    /// Root (non-empty axes: Horizontal / Vertical + Manage + Refresh)
    /// -> Axis (groups by stable ID, followed by ungrouped commands as siblings)
    /// -> Group Commands.
    /// </summary>
    internal sealed class MagnetFolderNavigator
    {
        public const String ActionUp = "nav_up";
        public const String ActionManage = "nav_manage";
        public const String ActionRefresh = "nav_refresh";
        public const String ActionTitlePrefix = "nav_title_";
        public const String ActionAxisPrefix = "nav_axis_";
        public const String ActionGroupPrefix = "nav_group_";
        public const String ActionCommandPrefix = "cmd_";

        public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(30);

        private readonly TimeProvider _timeProvider;
        private readonly TimeSpan _idleTimeout;
        private DateTimeOffset _lastNavigationUtc = DateTimeOffset.MinValue;

        public MagnetFolderNavigator(TimeProvider? timeProvider = null, TimeSpan? idleTimeout = null)
        {
            this._timeProvider = timeProvider ?? TimeProvider.System;
            this._idleTimeout = idleTimeout ?? DefaultIdleTimeout;
        }

        public MagnetAxis? CurrentAxis { get; private set; }

        public String? CurrentGroupId { get; private set; }

        public Boolean IsAtRoot => this.CurrentAxis is null && this.CurrentGroupId is null;

        public void ResetToRoot()
        {
            this.CurrentAxis = null;
            this.CurrentGroupId = null;
            this._lastNavigationUtc = this._timeProvider.GetUtcNow();
        }

        public Boolean ResetIfIdle()
        {
            if (this.IsAtRoot)
            {
                return false;
            }

            if (this._lastNavigationUtc != DateTimeOffset.MinValue
                && (this._timeProvider.GetUtcNow() - this._lastNavigationUtc) > this._idleTimeout)
            {
                this.CurrentAxis = null;
                this.CurrentGroupId = null;
                return true;
            }

            return false;
        }

        public IReadOnlyList<String> GetActionParameters(MagnetCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);

            this.ResetIfIdle();

            // Level 3: Commands inside an axis group, tracked by stable group ID so renames keep the page open.
            if (this.CurrentAxis is { } axis && this.CurrentGroupId is not null)
            {
                if (catalog.ByGroupId.TryGetValue(this.CurrentGroupId, out var group)
                    && group.Axis == axis
                    && group.Commands.Count > 0)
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

                // Group was deleted or emptied after a layout/settings reload; fall back to the axis page.
                this.CurrentGroupId = null;
            }

            // Level 2: Non-empty groups followed by ungrouped commands as siblings.
            if (this.CurrentAxis is { } selectedAxis)
            {
                catalog.GroupsByAxis.TryGetValue(selectedAxis, out var axisGroups);
                catalog.UngroupedByAxis.TryGetValue(selectedAxis, out var ungrouped);

                var groupCount = axisGroups?.Count ?? 0;
                var ungroupedCount = ungrouped?.Count ?? 0;

                if (groupCount > 0 || ungroupedCount > 0)
                {
                    var axisPage = new List<String>(groupCount + ungroupedCount + 2)
                    {
                        ActionUp,
                        ActionTitlePrefix + MagnetConstants.GetAxisName(selectedAxis),
                    };

                    if (axisGroups is not null)
                    {
                        foreach (var group in axisGroups)
                        {
                            axisPage.Add(ActionGroupPrefix + group.Id);
                        }
                    }

                    if (ungrouped is not null)
                    {
                        foreach (var command in ungrouped)
                        {
                            axisPage.Add(ActionCommandPrefix + command.Id);
                        }
                    }

                    return axisPage;
                }

                // Axis has no visible commands after reload; fall back to root.
                this.CurrentAxis = null;
            }

            // Level 1: Root page showing active axes, Group Manager launcher, and Refresh.
            if (catalog.ActiveAxes.Count == 0)
            {
                return
                [
                    ActionTitlePrefix + MagnetConstants.LabelNoShortcuts,
                    ActionManage,
                    ActionRefresh,
                ];
            }

            var root = new List<String>(catalog.ActiveAxes.Count + 2);
            foreach (var activeAxis in catalog.ActiveAxes)
            {
                root.Add(ActionAxisPrefix + MagnetConstants.GetAxisName(activeAxis));
            }

            root.Add(ActionManage);
            root.Add(ActionRefresh);
            return root;
        }

        /// <summary>
        /// Processes a folder action press as a pure state transition and returns the side effects
        /// (layout refresh, shortcut execution, manager launch, or async reload) for the caller to run outside locks.
        /// </summary>
        public FolderCommandEffect HandleCommand(String actionParameter, MagnetCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);

            if (String.IsNullOrEmpty(actionParameter))
            {
                return FolderCommandEffect.None;
            }

            if (String.Equals(actionParameter, ActionUp, StringComparison.Ordinal))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                if (this.CurrentGroupId is not null)
                {
                    this.CurrentGroupId = null;
                    return new FolderCommandEffect(LayoutChanged: true);
                }

                if (this.CurrentAxis is not null)
                {
                    this.CurrentAxis = null;
                    return new FolderCommandEffect(LayoutChanged: true);
                }

                return FolderCommandEffect.None;
            }

            if (TryParseTitleParameter(actionParameter, out _))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                return FolderCommandEffect.None; // Display-only page header.
            }

            if (String.Equals(actionParameter, ActionManage, StringComparison.Ordinal))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                return new FolderCommandEffect(LayoutChanged: false, ShouldOpenManager: true);
            }

            if (String.Equals(actionParameter, ActionRefresh, StringComparison.Ordinal))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                return new FolderCommandEffect(LayoutChanged: false, ShouldReload: true);
            }

            if (TryParseAxisParameter(actionParameter, out var targetAxis))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                if (HasVisibleCommandsOnAxis(catalog, targetAxis))
                {
                    this.CurrentAxis = targetAxis;
                    this.CurrentGroupId = null;
                    return new FolderCommandEffect(LayoutChanged: true);
                }

                return FolderCommandEffect.None;
            }

            if (TryParseGroupParameter(actionParameter, out var groupId))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                if (this.CurrentAxis is { } axis
                    && catalog.ByGroupId.TryGetValue(groupId, out var group)
                    && group.Axis == axis
                    && group.Commands.Count > 0)
                {
                    this.CurrentGroupId = groupId;
                    return new FolderCommandEffect(LayoutChanged: true);
                }

                return FolderCommandEffect.None;
            }

            if (TryParseCommandParameter(actionParameter, out var commandId))
            {
                this._lastNavigationUtc = this._timeProvider.GetUtcNow();
                return new FolderCommandEffect(LayoutChanged: false, CommandIdToExecute: commandId);
            }

            return FolderCommandEffect.None;
        }

        public static Boolean TryParseAxisParameter(String actionParameter, out MagnetAxis axis)
        {
            if (TryStripPrefix(actionParameter, ActionAxisPrefix, out var axisName)
                && MagnetConstants.TryParseAxisName(axisName, out axis))
            {
                return true;
            }

            axis = MagnetAxis.Horizontal;
            return false;
        }

        public static Boolean TryParseGroupParameter(String actionParameter, out String groupId) =>
            TryStripPrefix(actionParameter, ActionGroupPrefix, out groupId);

        public static Boolean TryParseTitleParameter(String actionParameter, out String title) =>
            TryStripPrefix(actionParameter, ActionTitlePrefix, out title);

        public static Boolean TryParseCommandParameter(String actionParameter, out String commandId) =>
            TryStripPrefix(actionParameter, ActionCommandPrefix, out commandId);

        private static Boolean HasVisibleCommandsOnAxis(MagnetCatalog catalog, MagnetAxis axis)
        {
            var hasGroups = catalog.GroupsByAxis.TryGetValue(axis, out var groups) && groups.Count > 0;
            var hasUngrouped = catalog.UngroupedByAxis.TryGetValue(axis, out var ungrouped) && ungrouped.Count > 0;
            return hasGroups || hasUngrouped;
        }

        private static Boolean TryStripPrefix(String? actionParameter, String prefix, out String value)
        {
            if (actionParameter is not null
                && actionParameter.StartsWith(prefix, StringComparison.Ordinal)
                && actionParameter.Length > prefix.Length)
            {
                value = actionParameter[prefix.Length..];
                return true;
            }

            value = String.Empty;
            return false;
        }
    }
}
