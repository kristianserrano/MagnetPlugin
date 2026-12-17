namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.Linq;
    using System.Text;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    public class MagnetSettingsParserTests
    {
        private const String SampleHorizontalJson = """
        [
          {
            "id": "custom-mini",
            "name": "Mini",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 46, "carbonModifiers": 6144 }
            },
            "targetArea": {
              "available": true,
              "area": { "segments": [ { "frame": [ [9, 9], [5, 3] ] } ] }
            }
          },
          { "id": "div-0", "category": "divider", "axis": "horizontal" },
          {
            "id": "cmd-left",
            "name": "command:default.name.left",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 123, "carbonModifiers": 6144 }
            },
            "targetArea": {
              "available": true,
              "area": { "segments": [ { "frame": [ [0, 0], [12, 12] ] } ] }
            }
          },
          { "id": "div-1", "category": "divider", "axis": "horizontal" },
          {
            "id": "cmd-left-third-disabled",
            "name": "command:default.name.leftThird",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": { "available": true, "enabled": false }
          },
          { "id": "div-2", "category": "divider", "axis": "horizontal" },
          {
            "id": "cmd-next-display",
            "name": "command:default.name.nextDisplay",
            "category": "special",
            "specialType": "nextDisplay",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 124, "carbonModifiers": 6400 }
            }
          }
        ]
        """;

        private const String SampleVerticalJson = """
        [
          {
            "id": "v-left",
            "name": "command:default.name.left",
            "category": "custom",
            "axis": "vertical",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 123, "carbonModifiers": 6144 }
            }
          },
          { "id": "v-div-0", "category": "divider", "axis": "vertical" },
          {
            "id": "v-top-left-drifted",
            "name": "command:default.name.topLeft",
            "category": "custom",
            "axis": "vertical",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6400 }
            }
          }
        ]
        """;

        [Fact]
        public void TryParseXmlPlist_ValidBase64Data_CreatesSymmetricNumberedGroupsAndPreservesVerticalEdits()
        {
            var hBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SampleHorizontalJson));
            var vBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SampleVerticalJson));
            var xml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>horizontalCommands</key>
                    <data>{hBase64}</data>
                    <key>verticalCommands</key>
                    <data>{vBase64}</data>
                </dict>
                </plist>
                """;

            var ok = MagnetSettingsParser.TryParseXmlPlist(xml, "test.plist", out var rawCatalog, out var error);

            Assert.True(ok, error);
            Assert.NotNull(rawCatalog);
            Assert.Null(error);
            Assert.Equal(1, rawCatalog!.SkippedWithoutShortcutCount);
            Assert.Equal(0, rawCatalog.SkippedInvalidCount);

            var catalog = MagnetLayoutResolver.Resolve(rawCatalog, MagnetLayoutResolver.CreateSeedLayout(rawCatalog));
            Assert.Equal([MagnetAxis.Horizontal, MagnetAxis.Vertical], catalog.ActiveAxes);

            // Empty disabled section between div-1 and div-2 is omitted, so horizontal groups number 1..3 contiguously.
            Assert.Equal(
                ["Group 1", "Group 2", "Group 3"],
                catalog.GroupsByAxis[MagnetAxis.Horizontal].Select(g => g.Name).ToArray());

            Assert.Equal(
                ["Group 1", "Group 2"],
                catalog.GroupsByAxis[MagnetAxis.Vertical].Select(g => g.Name).ToArray());

            Assert.True(catalog.ById.TryGetValue("custom-mini", out var mini));
            Assert.Equal("Mini", mini!.DisplayName);
            Assert.Equal("Group 1", mini.GroupName);
            Assert.Equal("Horizontal###Group 1", mini.PickerGroupName);
            Assert.Equal(new MagnetRect(9, 9, 5, 3), Assert.Single(mini.TargetRects));

            Assert.True(catalog.ById.TryGetValue("cmd-next-display", out var nextDisplay));
            Assert.Equal("Group 3", nextDisplay!.GroupName);
            Assert.Equal("Horizontal###Group 3", nextDisplay.PickerGroupName);

            // Both identical-shortcut and drifted-shortcut Vertical commands are preserved under Vertical.
            Assert.True(catalog.ById.TryGetValue("v-left", out var vLeft));
            Assert.Equal(MagnetAxis.Vertical, vLeft!.Axis);
            Assert.Equal("Vertical###Group 1", vLeft.PickerGroupName);

            Assert.True(catalog.ById.TryGetValue("v-top-left-drifted", out var vTopLeft));
            Assert.Equal(MagnetAxis.Vertical, vTopLeft!.Axis);
            Assert.Equal("Vertical###Group 2", vTopLeft.PickerGroupName);
            Assert.Equal(VirtualKeyCode.KeyA, vTopLeft.Shortcut.VirtualKeyCode);
            Assert.Equal(ModifierKey.Control | ModifierKey.Option | ModifierKey.Command, vTopLeft.Shortcut.ModifierKey);
        }

        [Fact]
        public void TryParseCommandJson_AllVerticalCommandsDisabled_OmitsVerticalAxisCompletely()
        {
            const String verticalDisabledJson = """
            [
              {
                "id": "v-disabled",
                "name": "command:default.name.left",
                "axis": "vertical",
                "keyboardShortcut": { "enabled": false }
              }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(
                SampleHorizontalJson,
                verticalDisabledJson,
                "test",
                out var rawCatalog,
                out var error);

            Assert.True(ok, error);
            var catalog = MagnetLayoutResolver.Resolve(rawCatalog!, MagnetLayoutResolver.CreateSeedLayout(rawCatalog!));
            Assert.Equal([MagnetAxis.Horizontal], catalog.ActiveAxes);
            Assert.False(catalog.GroupsByAxis.ContainsKey(MagnetAxis.Vertical));
        }

        [Fact]
        public void TryParseCommandJson_AllHorizontalCommandsDisabled_OmitsHorizontalAxisCompletely()
        {
            const String horizontalDisabledJson = """
            [
              {
                "id": "h-disabled",
                "name": "command:default.name.left",
                "axis": "horizontal",
                "keyboardShortcut": { "enabled": false }
              }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(
                horizontalDisabledJson,
                SampleVerticalJson,
                "test",
                out var rawCatalog,
                out var error);

            Assert.True(ok, error);
            var catalog = MagnetLayoutResolver.Resolve(rawCatalog!, MagnetLayoutResolver.CreateSeedLayout(rawCatalog!));
            Assert.Equal([MagnetAxis.Vertical], catalog.ActiveAxes);
            Assert.False(catalog.GroupsByAxis.ContainsKey(MagnetAxis.Horizontal));
        }

        [Fact]
        public void ParseXmlPlist_MissingCommandKeys_ReturnsMissingCommandKeysStatus()
        {
            const String xml = """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0">
                <dict>
                    <key>launchOnLogin</key>
                    <true/>
                </dict>
                </plist>
                """;

            var status = MagnetSettingsParser.ParseXmlPlist(xml, "fresh.plist", out var catalog, out var error);

            Assert.Equal(MagnetParseStatus.MissingCommandKeys, status);
            Assert.Null(catalog);
            Assert.False(String.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void TryParseXmlPlist_StringValueInsteadOfData_ParsesSuccessfully()
        {
            const String xml = """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0">
                <dict>
                    <key>horizontalCommands</key>
                    <string>[{"id":"s1","name":"Left","keyboardShortcut":{"enabled":true,"shortcut":{"carbonKeyCode":123,"carbonModifiers":6144}}}]</string>
                </dict>
                </plist>
                """;

            var ok = MagnetSettingsParser.TryParseXmlPlist(xml, "string.plist", out var catalog, out var error);

            Assert.True(ok, error);
            Assert.Single(catalog!.Commands);
            Assert.Equal("Left", catalog.Commands[0].DisplayName);
        }

        [Fact]
        public void TryParseCommandJson_ConsecutiveDividersAndDisabledSections_NeverCreatesEmptyGroups()
        {
            const String json = """
            [
              { "id": "d0", "category": "divider" },
              {
                "id": "disabled-1",
                "name": "Disabled",
                "keyboardShortcut": { "enabled": false }
              },
              { "id": "d1", "category": "divider" },
              { "id": "d2", "category": "divider" },
              {
                "id": "enabled-1",
                "name": "First Active",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6144 } }
              },
              { "id": "d3", "category": "divider" },
              {
                "id": "enabled-2",
                "name": "Second Active",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 11, "carbonModifiers": 6144 } }
              },
              { "id": "d4", "category": "divider" }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(json, null, "test", out var rawCatalog, out var error);

            Assert.True(ok, error);
            Assert.Equal(["Group 1", "Group 2"], rawCatalog!.SeedGroups.Select(g => g.SeedName).ToArray());
            Assert.All(rawCatalog.SeedGroups, g => Assert.NotEmpty(g.Commands));
        }

        [Fact]
        public void TryParseCommandJson_ExplicitVerticalGridAndMixedSegments_PreservesGridAndValidRects()
        {
            const String json = """
            [
              {
                "id": "v-in-h",
                "name": "Tall Tile",
                "axis": "vertical",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6144 } },
                "targetArea": {
                  "area": {
                    "segments": [
                      { "frame": [ [0, 0], [0, 12] ] },
                      { "frame": [ [0, 0], [12, -4] ] },
                      { "frame": [ [0, 0], [12, 8] ] }
                    ]
                  }
                }
              }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(json, null, "test", out var catalog, out var error);

            Assert.True(ok, error);
            var cmd = Assert.Single(catalog!.Commands);
            Assert.Equal(MagnetConstants.VerticalGridWidth, cmd.GridWidth);
            Assert.Equal(MagnetConstants.VerticalGridHeight, cmd.GridHeight);
            Assert.Equal(new MagnetRect(0, 0, 12, 8), Assert.Single(cmd.TargetRects));
        }

        [Theory]
        [InlineData(null, MagnetConstants.LabelUnnamed)]
        [InlineData("   ", MagnetConstants.LabelUnnamed)]
        [InlineData("command:default.name.left", "Left")]
        [InlineData("command:default.name.futureCustomSplit", "Future Custom Split")]
        [InlineData("command:default.name.", MagnetConstants.LabelCommand)]
        [InlineData("  My Layout  ", "My Layout")]
        public void ResolveDisplayName_VariousInputs_ReturnsExpectedName(String? rawName, String expected)
        {
            Assert.Equal(expected, MagnetSettingsParser.ResolveDisplayName(rawName));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not xml at all")]
        [InlineData("<plist><array/></plist>")]
        [InlineData("<plist><dict><key>other</key><string>x</string></dict></plist>")]
        [InlineData("<plist><dict><key>horizontalCommands</key><data>!!!not-base64!!!</data></dict></plist>")]
        [InlineData("<plist><dict><key>horizontalCommands</key><integer>42</integer></dict></plist>")]
        public void TryParseXmlPlist_MalformedInput_ReturnsFalseWithError(String xml)
        {
            var ok = MagnetSettingsParser.TryParseXmlPlist(xml, "bad.plist", out var catalog, out var error);

            Assert.False(ok);
            Assert.Null(catalog);
            Assert.False(String.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void TryParseCommandJson_MalformedJson_ReturnsFalseWithError()
        {
            var ok = MagnetSettingsParser.TryParseCommandJson("{not an array}", null, "bad.json", out var catalog, out var error);

            Assert.False(ok);
            Assert.Null(catalog);
            Assert.False(String.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void TryParseCommandJson_InvalidEntries_SkipsSafelyAndCountsSkipped()
        {
            const String json = """
            [
              {
                "id": "",
                "name": "Missing Id",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6144 } }
              },
              {
                "id": "bad-key",
                "name": "Bad Key",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 999, "carbonModifiers": 6144 } }
              },
              {
                "id": "dup-id",
                "name": "First",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6144 } }
              },
              {
                "id": "dup-id",
                "name": "Second",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 1, "carbonModifiers": 6144 } }
              }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(json, null, "mixed.json", out var catalog, out var error);

            Assert.True(ok, error);
            Assert.Single(catalog!.Commands);
            Assert.Equal("First", catalog.Commands[0].DisplayName);
            Assert.Equal(3, catalog.SkippedInvalidCount);
        }
    }
}
