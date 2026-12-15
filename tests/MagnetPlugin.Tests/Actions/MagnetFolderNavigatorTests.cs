namespace MagnetPlugin.Tests.Actions
{
    using System;
    using System.Collections.Generic;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Actions.Folders;
    using Loupedeck.MagnetPlugin.Models;

    public class MagnetFolderNavigatorTests
    {
        [Fact]
        public void GetActionParameters_AtRoot_ListsCategorySubpagesThenRefresh()
        {
            var catalog = CreateTwoGroupCatalog();
            var nav = new MagnetFolderNavigator();

            var actions = nav.GetActionParameters(catalog);

            Assert.Equal(
                new[]
                {
                    MagnetFolderNavigator.ActionGroupPrefix + "Halves",
                    MagnetFolderNavigator.ActionGroupPrefix + "Quarters",
                    MagnetFolderNavigator.ActionRefresh,
                },
                actions);
        }

        [Fact]
        public void GetActionParameters_EmptyCatalog_ShowsNoShortcutsHeaderAndRefresh()
        {
            var nav = new MagnetFolderNavigator();

            var actions = nav.GetActionParameters(MagnetCatalog.Empty);

            Assert.Equal(
                new[]
                {
                    MagnetFolderNavigator.ActionTitlePrefix + "No Shortcuts",
                    MagnetFolderNavigator.ActionRefresh,
                },
                actions);
        }

        [Fact]
        public void HandleCommand_OpenCategoryExecuteCommandAndNavigateUp_TransitionsCleanly()
        {
            var catalog = CreateTwoGroupCatalog();
            var nav = new MagnetFolderNavigator();
            var executed = new List<String>();

            // Open Halves subpage
            var opened = nav.HandleCommand(
                MagnetFolderNavigator.ActionGroupPrefix + "Halves",
                catalog,
                id => { executed.Add(id); return true; },
                () => true);

            Assert.True(opened);
            Assert.Equal("Halves", nav.CurrentGroupName);
            Assert.Equal(
                new[]
                {
                    MagnetFolderNavigator.ActionUp,
                    MagnetFolderNavigator.ActionTitlePrefix + "Halves",
                    MagnetFolderNavigator.ActionCommandPrefix + "left",
                    MagnetFolderNavigator.ActionCommandPrefix + "right",
                },
                nav.GetActionParameters(catalog));

            // Execute Left command on subpage (stays on subpage)
            var ranCommand = nav.HandleCommand(
                MagnetFolderNavigator.ActionCommandPrefix + "left",
                catalog,
                id => { executed.Add(id); return true; },
                () => true);

            Assert.False(ranCommand);
            Assert.Equal(new[] { "left" }, executed);
            Assert.Equal("Halves", nav.CurrentGroupName);

            // Tap display-only title header (no-op)
            Assert.False(nav.HandleCommand(
                MagnetFolderNavigator.ActionTitlePrefix + "Halves",
                catalog,
                _ => true,
                () => true));

            // Navigate up back to root
            var wentUp = nav.HandleCommand(
                MagnetFolderNavigator.ActionUp,
                catalog,
                _ => true,
                () => true);

            Assert.True(wentUp);
            Assert.True(nav.IsAtRoot);
        }

        [Fact]
        public void GetActionParameters_WhenOpenCategoryRemovedOnReload_FallsBackToRoot()
        {
            var catalog = CreateTwoGroupCatalog();
            var nav = new MagnetFolderNavigator();
            nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "Quarters", catalog, _ => true, () => true);

            // Reload removes Quarters
            var actions = nav.GetActionParameters(MagnetCatalog.Empty);

            Assert.True(nav.IsAtRoot);
            Assert.Equal(MagnetFolderNavigator.ActionTitlePrefix + "No Shortcuts", actions[0]);
        }

        [Fact]
        public void GetActionParameters_AfterIdleTimeout_ResetsToRoot()
        {
            var now = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
            var catalog = CreateTwoGroupCatalog();
            var nav = new MagnetFolderNavigator(() => now, TimeSpan.FromSeconds(30));

            nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "Halves", catalog, _ => true, () => true);
            Assert.False(nav.IsAtRoot);

            now = now.AddSeconds(31);
            var actions = nav.GetActionParameters(catalog);

            Assert.True(nav.IsAtRoot);
            Assert.Equal(MagnetFolderNavigator.ActionGroupPrefix + "Halves", actions[0]);
        }

        [Fact]
        public void HandleCommand_UnknownOrEmptyParameter_ReturnsFalseSafely()
        {
            var catalog = CreateTwoGroupCatalog();
            var nav = new MagnetFolderNavigator();

            Assert.False(nav.HandleCommand(String.Empty, catalog, _ => true, () => true));
            Assert.False(nav.HandleCommand("unknown_action", catalog, _ => true, () => true));
            Assert.False(nav.HandleCommand(MagnetFolderNavigator.ActionGroupPrefix + "NonExistent", catalog, _ => true, () => true));
            Assert.False(nav.HandleCommand(MagnetFolderNavigator.ActionUp, catalog, _ => true, () => true));
        }

        private static MagnetCatalog CreateTwoGroupCatalog()
        {
            MagnetCommand Make(String id, String name, String group, Int32 groupOrder, Int32 order) =>
                new(
                    id,
                    name,
                    name,
                    group,
                    MagnetAxis.Horizontal,
                    "custom",
                    null,
                    new MagnetShortcut(123, 6144, VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option, "⌃⌥←"),
                    Array.Empty<MagnetRect>(),
                    24,
                    12,
                    groupOrder,
                    order);

            var left = Make("left", "Left", "Halves", 0, 0);
            var right = Make("right", "Right", "Halves", 0, 1);
            var topLeft = Make("top-left", "Top Left", "Quarters", 1, 0);

            var groups = new[]
            {
                new MagnetGroup("Halves", 0, new[] { left, right }),
                new MagnetGroup("Quarters", 1, new[] { topLeft }),
            };

            return new MagnetCatalog(new[] { left, right, topLeft }, groups, "test", 0, 0);
        }
    }
}
