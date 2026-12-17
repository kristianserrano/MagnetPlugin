namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.IO;
    using System.Linq;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

    public sealed class MagnetLayoutTests : IDisposable
    {
        private readonly String _tempDir;

        public MagnetLayoutTests()
        {
            this._tempDir = Path.Combine(Path.GetTempPath(), "MagnetLayoutTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(this._tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }

        [Fact]
        public void Resolve_SeedLayout_PreservesDividerGroupsAndPickerNames()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var seed = MagnetLayoutResolver.CreateSeedLayout(raw);

            var catalog = MagnetLayoutResolver.Resolve(raw, seed);

            Assert.Equal(2, catalog.GroupsByAxis[MagnetAxis.Horizontal].Count);
            Assert.Single(catalog.GroupsByAxis[MagnetAxis.Vertical]);
            Assert.Empty(catalog.UngroupedByAxis);
            Assert.Equal("Horizontal###Group 1", catalog.ById["h-left"].PickerGroupName);
            Assert.Equal("Vertical###Group 1", catalog.ById["v-top-third"].PickerGroupName);
        }

        [Fact]
        public void Resolve_NewCommandNotInLayout_SurfacesAsUngroupedSibling()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var partialLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["h-left", "h-right"])], [], []),
                new MagnetAxisLayout([new MagnetGroupDefinition("g_2", "V", ["v-top-third"])], [], []));

            var catalog = MagnetLayoutResolver.Resolve(raw, partialLayout);

            var ungrouped = Assert.Single(catalog.UngroupedByAxis[MagnetAxis.Horizontal]);
            Assert.Equal("h-top-left", ungrouped.Id);
            Assert.Null(ungrouped.GroupName);
            Assert.Equal("Horizontal", ungrouped.PickerGroupName);
            Assert.True(catalog.ById.ContainsKey("h-top-left"));
        }

        [Fact]
        public void Resolve_HiddenCommands_ExcludedFromCatalogAndEmptyAxisOmitted()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["h-left"])], ["h-right"], ["h-top-left"]),
                new MagnetAxisLayout([], [], ["v-top-third"]));

            var catalog = MagnetLayoutResolver.Resolve(raw, layout);

            Assert.False(catalog.ById.ContainsKey("h-top-left"));
            Assert.False(catalog.ById.ContainsKey("v-top-third"));
            Assert.Equal([MagnetAxis.Horizontal], catalog.ActiveAxes);
            Assert.Equal(["h-left", "h-right"], catalog.Commands.Select(c => c.Id).ToArray());
        }

        [Fact]
        public void Resolve_StaleIdsInLayout_IgnoredWithoutThrowingAndRestoredWhenCommandReturns()
        {
            var hLeft = MagnetTestFactory.CreateCommand("h-left", "Left", null, MagnetAxis.Horizontal);
            var hRight = MagnetTestFactory.CreateCommand("h-right", "Right", null, MagnetAxis.Horizontal);
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["h-left", "h-right"])], [], []),
                MagnetAxisLayout.Empty);

            var withoutRight = new MagnetRawCatalog([hLeft], [new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [hLeft])], "test", 0, 0);
            var firstResolved = MagnetLayoutResolver.Resolve(withoutRight, layout);
            Assert.Single(firstResolved.Commands);
            Assert.Equal("Halves", firstResolved.ById["h-left"].GroupName);

            // When the command is re-enabled later in Magnet, the same layout restores it into Halves.
            var withRight = new MagnetRawCatalog([hLeft, hRight], [new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [hLeft, hRight])], "test", 0, 0);
            var secondResolved = MagnetLayoutResolver.Resolve(withRight, layout);
            Assert.Equal(2, secondResolved.GroupsByAxis[MagnetAxis.Horizontal][0].Commands.Count);
            Assert.Equal("Halves", secondResolved.ById["h-right"].GroupName);
        }

        [Fact]
        public void Resolve_CommandChangedAxisInMagnet_FollowsNewAxisAsUngrouped()
        {
            // Layout still references "cmd-1" under Horizontal, but Magnet now reports it under Vertical.
            var movedCmd = MagnetTestFactory.CreateCommand("cmd-1", "Moved", null, MagnetAxis.Vertical);
            var raw = new MagnetRawCatalog([movedCmd], [new MagnetRawGroup(MagnetAxis.Vertical, "Group 1", [movedCmd])], "test", 0, 0);
            var staleAxisLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Old H Group", ["cmd-1"])], [], []),
                MagnetAxisLayout.Empty);

            var catalog = MagnetLayoutResolver.Resolve(raw, staleAxisLayout);

            Assert.Empty(catalog.Groups);
            Assert.Equal([MagnetAxis.Vertical], catalog.ActiveAxes);
            var ungrouped = Assert.Single(catalog.UngroupedByAxis[MagnetAxis.Vertical]);
            Assert.Equal("cmd-1", ungrouped.Id);
            Assert.Equal("Vertical", ungrouped.PickerGroupName);
        }

        [Fact]
        public void Resolve_EmptyGroupAndDuplicateIdInLayout_OmitsEmptyGroupAndClaimsFirstOccurrenceOnly()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout(
                    [
                        new MagnetGroupDefinition("g_empty", "Empty", []),
                        new MagnetGroupDefinition("g_1", "First", ["h-left"]),
                        new MagnetGroupDefinition("g_2", "Second", ["h-left", "h-right"]),
                    ],
                    [],
                    []),
                MagnetAxisLayout.Empty);

            var catalog = MagnetLayoutResolver.Resolve(raw, layout);

            Assert.Equal(["First", "Second"], catalog.GroupsByAxis[MagnetAxis.Horizontal].Select(g => g.Name).ToArray());
            Assert.Equal(["h-left"], catalog.GroupsByAxis[MagnetAxis.Horizontal][0].Commands.Select(c => c.Id).ToArray());
            Assert.Equal(["h-right"], catalog.GroupsByAxis[MagnetAxis.Horizontal][1].Commands.Select(c => c.Id).ToArray());
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Hidden")]
        [InlineData("hidden")]
        [InlineData("Ungrouped")]
        [InlineData("UNGROUPED")]
        [InlineData("<script>")]
        [InlineData("Bad\nName")]
        public void TryValidateStructure_EmptyReservedOrForbiddenGroupName_Fails(String badName)
        {
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", badName, [])], [], []),
                MagnetAxisLayout.Empty);

            var valid = MagnetLayoutResolver.TryValidateStructure(layout, out var normalized, out var error);

            Assert.False(valid);
            Assert.Null(normalized);
            Assert.False(String.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void TryValidateStructure_OverlongOrDuplicateCaseInsensitiveNames_Fails()
        {
            var overlong = new String('A', MagnetConstants.MaxGroupNameLength + 1);
            var overlongLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", overlong, [])], [], []),
                MagnetAxisLayout.Empty);

            Assert.False(MagnetLayoutResolver.TryValidateStructure(overlongLayout, out _, out _));

            var dupNamesLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout(
                    [
                        new MagnetGroupDefinition("g_1", "Halves", []),
                        new MagnetGroupDefinition("g_2", "halves", []),
                    ],
                    [],
                    []),
                MagnetAxisLayout.Empty);

            Assert.False(MagnetLayoutResolver.TryValidateStructure(dupNamesLayout, out _, out _));
        }

        [Fact]
        public void TryValidateStructure_SameGroupNameInBothAxes_Succeeds()
        {
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_h", "  Halves ", [])], [], []),
                new MagnetAxisLayout([new MagnetGroupDefinition("g_v", "Halves", [])], [], []));

            Assert.True(MagnetLayoutResolver.TryValidateStructure(layout, out var normalized, out var error), error);
            Assert.Equal("Halves", normalized!.Horizontal.Groups[0].Name);

            var badCmdIdLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_h", "Halves", ["bad<id>"])], [], []),
                MagnetAxisLayout.Empty);
            Assert.False(MagnetLayoutResolver.TryValidateStructure(badCmdIdLayout, out _, out _));
        }

        [Fact]
        public void TryValidateForCatalog_UnknownOrDuplicateOrCrossAxisCommandId_Fails()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();

            var unknownCmdLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["does-not-exist"])], [], []),
                MagnetAxisLayout.Empty);
            Assert.False(MagnetLayoutResolver.TryValidateForCatalog(unknownCmdLayout, raw, out _, out _));

            var twoGroupsLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout(
                    [
                        new MagnetGroupDefinition("g_1", "Halves", ["h-left"]),
                        new MagnetGroupDefinition("g_2", "Others", ["h-left"]),
                    ],
                    [],
                    []),
                MagnetAxisLayout.Empty);
            Assert.False(MagnetLayoutResolver.TryValidateForCatalog(twoGroupsLayout, raw, out _, out _));

            var wrongAxisLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["v-top-third"])], [], []),
                MagnetAxisLayout.Empty);
            Assert.False(MagnetLayoutResolver.TryValidateForCatalog(wrongAxisLayout, raw, out _, out _));
        }

        [Fact]
        public void Store_SaveAndLoad_RoundTripsAtomically()
        {
            var path = Path.Combine(this._tempDir, MagnetConstants.LayoutFileName);
            var store = new MagnetLayoutStore(path);
            var layout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["h-left", "h-right"])], ["h-top-left"], []),
                new MagnetAxisLayout([], [], ["v-top-third"]));

            Assert.True(store.Save(layout, out var saveError), saveError);
            var loaded = store.Load();

            Assert.Equal(MagnetLayoutLoadStatus.Loaded, loaded.Status);
            Assert.NotNull(loaded.Layout);
            Assert.Equal("Halves", loaded.Layout!.Horizontal.Groups[0].Name);
            Assert.Equal(["h-left", "h-right"], loaded.Layout.Horizontal.Groups[0].CommandIds);
            Assert.Equal(["v-top-third"], loaded.Layout.Vertical.Hidden);
        }

        [Fact]
        public void Store_CorruptJsonOrUnknownVersion_BacksUpToBakAndDoesNotOverwrite()
        {
            var path = Path.Combine(this._tempDir, MagnetConstants.LayoutFileName);
            const String corruptContent = "{ not valid json";
            File.WriteAllText(path, corruptContent);
            var store = new MagnetLayoutStore(path);

            var corruptResult = store.Load();
            Assert.Equal(MagnetLayoutLoadStatus.CorruptBackedUp, corruptResult.Status);
            Assert.False(File.Exists(path));
            Assert.Equal(corruptContent, File.ReadAllText(path + ".bak"));

            const String unknownVersionContent = """{"version": 99, "horizontal": {"groups": [], "ungroupedOrder": [], "hidden": []}, "vertical": {"groups": [], "ungroupedOrder": [], "hidden": []}}""";
            File.WriteAllText(path, unknownVersionContent);

            var versionResult = store.Load();
            Assert.Equal(MagnetLayoutLoadStatus.CorruptBackedUp, versionResult.Status);
            Assert.False(File.Exists(path));
            Assert.Equal(unknownVersionContent, File.ReadAllText(path + ".bak"));
        }

        [Fact]
        public void Store_InvalidLayoutSave_LeavesExistingFileIntact()
        {
            var path = Path.Combine(this._tempDir, MagnetConstants.LayoutFileName);
            var store = new MagnetLayoutStore(path);
            var original = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_1", "Halves", ["h-left"])], [], []),
                MagnetAxisLayout.Empty);

            Assert.True(store.Save(original, out _));
            var originalBytes = File.ReadAllText(path);

            var invalid = new MagnetLayout(99, MagnetAxisLayout.Empty, MagnetAxisLayout.Empty);
            Assert.False(store.Save(invalid, out _));
            Assert.Equal(originalBytes, File.ReadAllText(path));
        }
    }
}
