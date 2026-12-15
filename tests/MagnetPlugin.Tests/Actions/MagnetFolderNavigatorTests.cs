namespace MagnetPlugin.Tests.Actions
{
    using System;
    using Loupedeck.MagnetPlugin.Actions.Folders;
    using Loupedeck.MagnetPlugin.Models;
    using MagnetPlugin.Tests.TestSupport;

    public class MagnetFolderNavigatorTests
    {
        [Fact]
        public void GetActionParameters_AtRootWithBothAxes_ListsHorizontalVerticalThenRefresh()
        {
            var catalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator();

            var actions = nav.GetActionParameters(catalog);

            Assert.Equal(
                [
                    MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisHorizontal,
                    MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisVertical,
                    MagnetFolderNavigator.ActionRefresh,
                ],
                actions);
        }

        [Fact]
        public void GetActionParameters_AtRootWithOnlyHorizontal_OmitsEmptyVerticalAxis()
        {
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog(
                "h-left",
                "Left",
                Loupedeck.VirtualKeyCode.ArrowLeft,
                Loupedeck.ModifierKey.Control);
            var nav = new MagnetFolderNavigator();

            var actions = nav.GetActionParameters(catalog);

            Assert.Equal(
                [
                    MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisHorizontal,
                    MagnetFolderNavigator.ActionRefresh,
                ],
                actions);
        }

        [Fact]
        public void GetActionParameters_EmptyCatalog_ShowsNoShortcutsHeaderAndRefresh()
        {
            var nav = new MagnetFolderNavigator();

            var actions = nav.GetActionParameters(MagnetCatalog.Empty);

            Assert.Equal(
                [
                    MagnetFolderNavigator.ActionTitlePrefix + MagnetConstants.LabelNoShortcuts,
                    MagnetFolderNavigator.ActionRefresh,
                ],
                actions);
        }

        [Fact]
        public void HandleCommand_NavigateAxisGroupCommandAndBackUp_TransitionsCleanly()
        {
            var catalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator();

            // Level 1 -> Level 2 (Horizontal axis)
            var axisEffect = nav.HandleCommand(
                MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisHorizontal,
                catalog);

            Assert.True(axisEffect.LayoutChanged);
            Assert.Equal(MagnetAxis.Horizontal, nav.CurrentAxis);
            Assert.Null(nav.CurrentGroupName);
            Assert.Equal(
                [
                    MagnetFolderNavigator.ActionUp,
                    MagnetFolderNavigator.ActionTitlePrefix + MagnetConstants.AxisHorizontal,
                    MagnetFolderNavigator.ActionGroupPrefix + "Group 1",
                    MagnetFolderNavigator.ActionGroupPrefix + "Group 2",
                ],
                nav.GetActionParameters(catalog));

            // Level 2 -> Level 3 (Group 1)
            var groupEffect = nav.HandleCommand(
                MagnetFolderNavigator.ActionGroupPrefix + "Group 1",
                catalog);

            Assert.True(groupEffect.LayoutChanged);
            Assert.Equal(MagnetAxis.Horizontal, nav.CurrentAxis);
            Assert.Equal("Group 1", nav.CurrentGroupName);
            Assert.Equal(
                [
                    MagnetFolderNavigator.ActionUp,
                    MagnetFolderNavigator.ActionTitlePrefix + "Group 1",
                    MagnetFolderNavigator.ActionCommandPrefix + "h-left",
                    MagnetFolderNavigator.ActionCommandPrefix + "h-right",
                ],
                nav.GetActionParameters(catalog));

            // Execute command on group page (stays on group page)
            var cmdEffect = nav.HandleCommand(MagnetFolderNavigator.ActionCommandPrefix + "h-left", catalog);
            Assert.False(cmdEffect.LayoutChanged);
            Assert.Equal("h-left", cmdEffect.CommandIdToExecute);
            Assert.Equal("Group 1", nav.CurrentGroupName);

            // Tap display-only title header (no-op)
            Assert.Equal(
                FolderCommandEffect.None,
                nav.HandleCommand(MagnetFolderNavigator.ActionTitlePrefix + "Group 1", catalog));

            // Level 3 -> Level 2 (Back to Horizontal axis)
            var backToAxis = nav.HandleCommand(MagnetFolderNavigator.ActionUp, catalog);
            Assert.True(backToAxis.LayoutChanged);
            Assert.Equal(MagnetAxis.Horizontal, nav.CurrentAxis);
            Assert.Null(nav.CurrentGroupName);

            // Level 2 -> Level 1 (Back to Root)
            var backToRoot = nav.HandleCommand(MagnetFolderNavigator.ActionUp, catalog);
            Assert.True(backToRoot.LayoutChanged);
            Assert.True(nav.IsAtRoot);
        }

        [Fact]
        public void HandleCommand_Refresh_RequestsAsyncReloadWithoutImmediateLayoutChange()
        {
            var catalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator();

            var effect = nav.HandleCommand(MagnetFolderNavigator.ActionRefresh, catalog);

            Assert.False(effect.LayoutChanged);
            Assert.True(effect.ShouldReload);
            Assert.Null(effect.CommandIdToExecute);
        }

        [Fact]
        public void GetActionParameters_WhenOpenGroupRemovedOnReload_FallsBackToAxisThenRoot()
        {
            var dualCatalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator();

            nav.HandleCommand(MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisHorizontal, dualCatalog);
            nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "Group 2", dualCatalog);

            // Reload keeps Horizontal Group 1 but removes Group 2 -> falls back to Horizontal axis page.
            var singleGroupCatalog = MagnetTestFactory.CreateSingleCommandCatalog(
                "h-left",
                "Left",
                Loupedeck.VirtualKeyCode.ArrowLeft,
                Loupedeck.ModifierKey.Control);

            var axisActions = nav.GetActionParameters(singleGroupCatalog);
            Assert.Equal(MagnetAxis.Horizontal, nav.CurrentAxis);
            Assert.Null(nav.CurrentGroupName);
            Assert.Equal(MagnetFolderNavigator.ActionTitlePrefix + MagnetConstants.AxisHorizontal, axisActions[1]);

            // Reload removes Horizontal entirely -> falls back to root.
            var rootActions = nav.GetActionParameters(MagnetCatalog.Empty);
            Assert.True(nav.IsAtRoot);
            Assert.Equal(MagnetFolderNavigator.ActionTitlePrefix + MagnetConstants.LabelNoShortcuts, rootActions[0]);
        }

        [Fact]
        public void GetActionParameters_AfterIdleTimeout_ResetsFromGroupToRoot()
        {
            var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
            var catalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator(clock, TimeSpan.FromSeconds(30));

            nav.HandleCommand(MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisVertical, catalog);
            nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "Group 1", catalog);
            Assert.False(nav.IsAtRoot);

            clock.Advance(TimeSpan.FromSeconds(31));
            var actions = nav.GetActionParameters(catalog);

            Assert.True(nav.IsAtRoot);
            Assert.Equal(MagnetFolderNavigator.ActionAxisPrefix + MagnetConstants.AxisHorizontal, actions[0]);
        }

        [Fact]
        public void HandleCommand_UnknownEmptyOrOutOfContextParameter_ReturnsNoneSafely()
        {
            var catalog = MagnetTestFactory.CreateDualAxisCatalog();
            var nav = new MagnetFolderNavigator();

            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(String.Empty, catalog));
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand("unknown_action", catalog));
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(MagnetFolderNavigator.ActionAxisPrefix, catalog));
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(MagnetFolderNavigator.ActionAxisPrefix + "Diagonal", catalog));
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "Group 1", catalog)); // No axis selected yet.
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(MagnetFolderNavigator.ActionCommandPrefix, catalog));
            Assert.Equal(FolderCommandEffect.None, nav.HandleCommand(MagnetFolderNavigator.ActionUp, catalog));
        }

        [Fact]
        public void TryParseHelpers_ValidAndInvalidInputs_MatchStrictly()
        {
            Assert.True(MagnetFolderNavigator.TryParseAxisParameter("nav_axis_Horizontal", out var hAxis));
            Assert.Equal(MagnetAxis.Horizontal, hAxis);
            Assert.True(MagnetFolderNavigator.TryParseAxisParameter("nav_axis_Vertical", out var vAxis));
            Assert.Equal(MagnetAxis.Vertical, vAxis);
            Assert.False(MagnetFolderNavigator.TryParseAxisParameter("nav_axis_", out _));
            Assert.False(MagnetFolderNavigator.TryParseAxisParameter("nav_axis_Unknown", out _));

            Assert.True(MagnetFolderNavigator.TryParseGroupParameter("nav_group_Group 1", out var group));
            Assert.Equal("Group 1", group);
            Assert.False(MagnetFolderNavigator.TryParseGroupParameter("nav_group_", out _));

            Assert.True(MagnetFolderNavigator.TryParseTitleParameter("nav_title_Horizontal", out var title));
            Assert.Equal("Horizontal", title);
            Assert.False(MagnetFolderNavigator.TryParseTitleParameter("nav_title_", out _));

            Assert.True(MagnetFolderNavigator.TryParseCommandParameter("cmd_left", out var cmd));
            Assert.Equal("left", cmd);
            Assert.False(MagnetFolderNavigator.TryParseCommandParameter("cmd_", out _));
        }
    }
}
