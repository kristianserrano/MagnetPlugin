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
            "legacyKey": "expandWindowWestComboKey",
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
            "id": "cmd-top-left",
            "name": "command:default.name.topLeft",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 32, "carbonModifiers": 6144 }
            }
          },
          { "id": "div-2", "category": "divider", "axis": "horizontal" },
          {
            "id": "cmd-left-third-disabled",
            "name": "command:default.name.leftThird",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": { "available": true, "enabled": false }
          },
          {
            "id": "cmd-center-third-renamed",
            "name": "Center Third",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 3, "carbonModifiers": 6144 }
            }
          },
          { "id": "div-3", "category": "divider", "axis": "horizontal" },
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
          },
          { "id": "div-4", "category": "divider", "axis": "horizontal" },
          {
            "id": "cmd-maximize",
            "name": "command:default.name.maximize",
            "category": "custom",
            "axis": "horizontal",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 36, "carbonModifiers": 6144 }
            }
          }
        ]
        """;

        private const String SampleVerticalJson = """
        [
          {
            "id": "v-left-dup",
            "name": "command:default.name.left",
            "category": "custom",
            "axis": "vertical",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 123, "carbonModifiers": 6144 }
            }
          },
          {
            "id": "v-top-third-unique",
            "name": "command:default.name.topThird",
            "category": "custom",
            "axis": "vertical",
            "keyboardShortcut": {
              "available": true,
              "enabled": true,
              "shortcut": { "carbonKeyCode": 2, "carbonModifiers": 6144 }
            }
          }
        ]
        """;

        [Fact]
        public void TryParseXmlPlist_ValidBase64Data_GroupsByDividerAndDeduplicatesVertical()
        {
            var hBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SampleHorizontalJson));
            var vBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SampleVerticalJson));
            var xml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0">
                <dict>
                    <key>horizontalCommands</key>
                    <data>{hBase64}</data>
                    <key>verticalCommands</key>
                    <data>{vBase64}</data>
                </dict>
                </plist>
                """;

            var ok = MagnetSettingsParser.TryParseXmlPlist(xml, "test.plist", out var catalog, out var error);

            Assert.True(ok, error);
            Assert.NotNull(catalog);
            Assert.Null(error);
            Assert.Equal(1, catalog!.SkippedWithoutShortcutCount);
            Assert.Equal(0, catalog.SkippedInvalidCount);

            var groupNames = catalog.Groups.Select(g => g.Name).ToArray();
            Assert.Equal(
                new[] { "Custom", "Halves", "Quarters", "Thirds", "Displays", "Window", "Vertical" },
                groupNames);

            Assert.True(catalog.ById.TryGetValue("custom-mini", out var mini));
            Assert.Equal("Mini", mini!.DisplayName);
            Assert.Equal("Custom", mini.GroupName);
            Assert.Single(mini.TargetRects);
            Assert.Equal(new MagnetRect(9, 9, 5, 3), mini.TargetRects[0]);

            Assert.True(catalog.ById.TryGetValue("cmd-left", out var left));
            Assert.Equal("Left", left!.DisplayName);
            Assert.Equal(VirtualKeyCode.ArrowLeft, left.Shortcut.VirtualKeyCode);
            Assert.Equal(ModifierKey.Control | ModifierKey.Option, left.Shortcut.ModifierKey);

            // Duplicate vertical shortcut (123/6144) is omitted; unique vertical shortcut (2/6144) is included.
            Assert.False(catalog.ById.ContainsKey("v-left-dup"));
            Assert.True(catalog.ById.TryGetValue("v-top-third-unique", out var vTopThird));
            Assert.Equal("Top Third", vTopThird!.DisplayName);
            Assert.Equal("Vertical", vTopThird.GroupName);
            Assert.Equal(MagnetAxis.Vertical, vTopThird.Axis);
        }

        [Fact]
        public void TryParseCommandJson_MultipleCustomSections_NumbersSubsequentCustomGroups()
        {
            const String json = """
            [
              {
                "id": "c1",
                "name": "Alpha",
                "category": "custom",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 0, "carbonModifiers": 6144 } }
              },
              { "id": "d1", "category": "divider" },
              {
                "id": "c2",
                "name": "Beta",
                "category": "custom",
                "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 11, "carbonModifiers": 6144 } }
              }
            ]
            """;

            var ok = MagnetSettingsParser.TryParseCommandJson(json, null, "test", out var catalog, out var error);

            Assert.True(ok, error);
            Assert.Equal(new[] { "Custom", "Custom 2" }, catalog!.Groups.Select(g => g.Name).ToArray());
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
