namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Xml.Linq;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Parses Magnet 3.x preferences (XML plist containing base64 UTF-8 JSON under
    /// <c>horizontalCommands</c>/<c>verticalCommands</c>, or raw JSON command arrays)
    /// into a categorized <see cref="MagnetCatalog"/>.
    /// </summary>
    internal static class MagnetSettingsParser
    {
        public const String HorizontalCommandsKey = "horizontalCommands";
        public const String VerticalCommandsKey = "verticalCommands";

        public const String GroupHalves = "Halves";
        public const String GroupQuarters = "Quarters";
        public const String GroupThirds = "Thirds";
        public const String GroupTwoThirds = "Two Thirds";
        public const String GroupDisplays = "Displays";
        public const String GroupWindow = "Window";
        public const String GroupCustom = "Custom";
        public const String GroupVertical = "Vertical";

        private const Double HorizontalGridWidth = 24.0;
        private const Double HorizontalGridHeight = 12.0;
        private const Double VerticalGridWidth = 12.0;
        private const Double VerticalGridHeight = 24.0;

        private static readonly IReadOnlyDictionary<String, String> DefaultLocalizedNames =
            new Dictionary<String, String>(StringComparer.Ordinal)
            {
                ["command:default.name"] = "Command",
                ["command:default.name.left"] = "Left",
                ["command:default.name.right"] = "Right",
                ["command:default.name.up"] = "Top",
                ["command:default.name.down"] = "Bottom",
                ["command:default.name.topLeft"] = "Top Left",
                ["command:default.name.topRight"] = "Top Right",
                ["command:default.name.bottomLeft"] = "Bottom Left",
                ["command:default.name.bottomRight"] = "Bottom Right",
                ["command:default.name.leftThird"] = "Left Third",
                ["command:default.name.centerThird"] = "Center Third",
                ["command:default.name.rightThird"] = "Right Third",
                ["command:default.name.topThird"] = "Top Third",
                ["command:default.name.bottomThird"] = "Bottom Third",
                ["command:default.name.leftTwoThirds"] = "Left Two Thirds",
                ["command:default.name.centerTwoThirds"] = "Center Two Thirds",
                ["command:default.name.rightTwoThirds"] = "Right Two Thirds",
                ["command:default.name.topTwoThirds"] = "Top Two Thirds",
                ["command:default.name.bottomTwoThirds"] = "Bottom Two Thirds",
                ["command:default.name.nextDisplay"] = "Next Display",
                ["command:default.name.previousDisplay"] = "Previous Display",
                ["command:default.name.maximize"] = "Maximize",
                ["command:default.name.center"] = "Center",
                ["command:default.name.restore"] = "Restore",
                ["command:default.name.stayOnTop"] = "Stay On Top",
                ["command:default.name.settings"] = "Settings",
            };

        private static readonly HashSet<String> HalvesKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.left", "command:default.name.right",
            "command:default.name.up", "command:default.name.down",
            "expandWindowWestComboKey", "expandWindowEastComboKey",
            "expandWindowNorthComboKey", "expandWindowSouthComboKey",
            "Left", "Right", "Top", "Bottom",
        };

        private static readonly HashSet<String> QuartersKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.topLeft", "command:default.name.topRight",
            "command:default.name.bottomLeft", "command:default.name.bottomRight",
            "expandWindowNorthWestComboKey", "expandWindowNorthEastComboKey",
            "expandWindowSouthWestComboKey", "expandWindowSouthEastComboKey",
            "Top Left", "Top Right", "Bottom Left", "Bottom Right",
        };

        private static readonly HashSet<String> ThirdsKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.leftThird", "command:default.name.centerThird",
            "command:default.name.rightThird", "command:default.name.topThird",
            "command:default.name.bottomThird",
            "expandWindowLeftThirdComboKey", "expandWindowCenterThirdComboKey",
            "expandWindowRightThirdComboKey",
            "Left Third", "Center Third", "Right Third", "Top Third", "Bottom Third",
        };

        private static readonly HashSet<String> TwoThirdsKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.leftTwoThirds", "command:default.name.centerTwoThirds",
            "command:default.name.rightTwoThirds", "command:default.name.topTwoThirds",
            "command:default.name.bottomTwoThirds",
            "expandWindowLeftTwoThirdsComboKey", "expandWindowRightTwoThirdsComboKey",
            "Left Two Thirds", "Center Two Thirds", "Right Two Thirds", "Top Two Thirds", "Bottom Two Thirds",
        };

        private static readonly HashSet<String> DisplaysKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.nextDisplay", "command:default.name.previousDisplay",
            "moveWindowToNextDisplay", "moveWindowToPreviousDisplay",
            "nextDisplay", "previousDisplay",
            "Next Display", "Previous Display",
        };

        private static readonly HashSet<String> WindowKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "command:default.name.maximize", "command:default.name.center",
            "command:default.name.restore", "command:default.name.stayOnTop",
            "maximizeWindowComboKey", "centerWindowComboKey", "restoreWindowComboKey",
            "center", "restore", "stayOnTop",
            "Maximize", "Center", "Restore", "Stay On Top",
        };

        /// <summary>
        /// Parses an XML plist exported by <c>plutil -convert xml1</c>.
        /// Returns <see langword="false"/> if the XML or embedded JSON is malformed.
        /// </summary>
        public static Boolean TryParseXmlPlist(
            String xmlContent,
            String sourceDescription,
            out MagnetCatalog? catalog,
            out String? errorMessage)
        {
            catalog = null;
            errorMessage = null;

            if (String.IsNullOrWhiteSpace(xmlContent))
            {
                errorMessage = "Magnet preferences XML was empty.";
                return false;
            }

            XDocument doc;
            try
            {
                doc = XDocument.Parse(xmlContent, LoadOptions.None);
            }
            catch (Exception ex)
            {
                errorMessage = $"Failed to parse Magnet XML plist: {ex.Message}";
                return false;
            }

            var rootDict = doc.Root?.Element("dict");
            if (rootDict == null)
            {
                errorMessage = "Magnet XML plist does not contain a root <dict> element.";
                return false;
            }

            if (!TryExtractCommandJson(rootDict, HorizontalCommandsKey, out var horizontalJson, out var horizontalError))
            {
                errorMessage = horizontalError;
                return false;
            }

            if (!TryExtractCommandJson(rootDict, VerticalCommandsKey, out var verticalJson, out var verticalError))
            {
                errorMessage = verticalError;
                return false;
            }

            if (horizontalJson == null && verticalJson == null)
            {
                errorMessage = "Magnet plist does not contain horizontalCommands or verticalCommands.";
                return false;
            }

            return TryParseCommandJson(horizontalJson, verticalJson, sourceDescription, out catalog, out errorMessage);
        }

        /// <summary>
        /// Parses raw Magnet command JSON arrays (horizontal primary, plus any unique vertical-only shortcuts).
        /// </summary>
        public static Boolean TryParseCommandJson(
            String? horizontalJson,
            String? verticalJson,
            String sourceDescription,
            out MagnetCatalog? catalog,
            out String? errorMessage)
        {
            catalog = null;
            errorMessage = null;

            var skippedWithoutShortcut = 0;
            var skippedInvalid = 0;

            List<RawMagnetCommand> horizontalRaw;
            if (!String.IsNullOrWhiteSpace(horizontalJson))
            {
                if (!TryDeserializeRawArray(horizontalJson, MagnetAxis.Horizontal, out horizontalRaw, out errorMessage))
                {
                    return false;
                }
            }
            else
            {
                horizontalRaw = new List<RawMagnetCommand>();
            }

            List<RawMagnetCommand> verticalRaw;
            if (!String.IsNullOrWhiteSpace(verticalJson))
            {
                if (!TryDeserializeRawArray(verticalJson, MagnetAxis.Vertical, out verticalRaw, out errorMessage))
                {
                    return false;
                }
            }
            else
            {
                verticalRaw = new List<RawMagnetCommand>();
            }

            var allCommands = new List<MagnetCommand>();
            var groups = new List<MagnetGroup>();
            var usedShortcuts = new HashSet<(Int32 KeyCode, Int32 Modifiers)>();
            var seenIds = new HashSet<String>(StringComparer.Ordinal);
            var usedGroupNames = new Dictionary<String, Int32>(StringComparer.OrdinalIgnoreCase);

            var horizontalSections = SplitByDividers(horizontalRaw);
            var groupOrder = 0;

            foreach (var section in horizontalSections)
            {
                var inferredBaseName = InferSectionName(section);
                var groupName = DeduplicateGroupName(inferredBaseName, usedGroupNames);
                var sectionCommands = BuildSectionCommands(
                    section,
                    groupName,
                    groupOrder,
                    MagnetAxis.Horizontal,
                    seenIds,
                    usedShortcuts,
                    requireUniqueShortcut: false,
                    ref skippedWithoutShortcut,
                    ref skippedInvalid);

                if (sectionCommands.Count > 0)
                {
                    groups.Add(new MagnetGroup(groupName, groupOrder, sectionCommands));
                    allCommands.AddRange(sectionCommands);
                    groupOrder++;
                }
            }

            // Include any enabled Vertical-axis shortcuts whose (keyCode, modifiers) is not already
            // represented in Horizontal (e.g., if the user disabled a shortcut on Horizontal or added a vertical-only one).
            var verticalCommandsFlat = verticalRaw
                .Where(c => !String.Equals(c.Category, "divider", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var verticalOnlyCommands = BuildSectionCommands(
                verticalCommandsFlat,
                GroupVertical,
                groupOrder,
                MagnetAxis.Vertical,
                seenIds,
                usedShortcuts,
                requireUniqueShortcut: true,
                ref skippedWithoutShortcut,
                ref skippedInvalid);

            if (verticalOnlyCommands.Count > 0)
            {
                groups.Add(new MagnetGroup(GroupVertical, groupOrder, verticalOnlyCommands));
                allCommands.AddRange(verticalOnlyCommands);
            }

            catalog = new MagnetCatalog(
                allCommands,
                groups,
                sourceDescription,
                skippedWithoutShortcut,
                skippedInvalid);

            return true;
        }

        internal static String ResolveDisplayName(String? rawName)
        {
            if (String.IsNullOrWhiteSpace(rawName))
            {
                return "Unnamed";
            }

            if (DefaultLocalizedNames.TryGetValue(rawName, out var localized))
            {
                return localized;
            }

            const String DefaultPrefix = "command:default.name.";
            if (rawName.StartsWith(DefaultPrefix, StringComparison.Ordinal))
            {
                var suffix = rawName.Substring(DefaultPrefix.Length);
                return HumanizeCamelCase(suffix);
            }

            return rawName.Trim();
        }

        private static Boolean TryExtractCommandJson(
            XElement dict,
            String targetKey,
            out String? json,
            out String? errorMessage)
        {
            json = null;
            errorMessage = null;

            var children = dict.Elements().ToList();
            for (var i = 0; i < children.Count - 1; i++)
            {
                var keyEl = children[i];
                if (keyEl.Name != "key" || !String.Equals(keyEl.Value, targetKey, StringComparison.Ordinal))
                {
                    continue;
                }

                var valueEl = children[i + 1];
                if (valueEl.Name == "data")
                {
                    try
                    {
                        var bytes = Convert.FromBase64String(valueEl.Value.Trim());
                        json = Encoding.UTF8.GetString(bytes);
                        return true;
                    }
                    catch (FormatException ex)
                    {
                        errorMessage = $"Magnet plist key '{targetKey}' contains invalid base64 data: {ex.Message}";
                        return false;
                    }
                }

                if (valueEl.Name == "string")
                {
                    json = valueEl.Value;
                    return true;
                }

                errorMessage = $"Magnet plist key '{targetKey}' has unexpected element type <{valueEl.Name.LocalName}>.";
                return false;
            }

            return true;
        }

        private static Boolean TryDeserializeRawArray(
            String json,
            MagnetAxis defaultAxis,
            out List<RawMagnetCommand> items,
            out String? errorMessage)
        {
            items = new List<RawMagnetCommand>();
            errorMessage = null;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    errorMessage = $"Expected JSON array for {defaultAxis} commands, got {doc.RootElement.ValueKind}.";
                    return false;
                }

                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    items.Add(ParseRawElement(element, defaultAxis));
                }

                return true;
            }
            catch (JsonException ex)
            {
                errorMessage = $"Failed to parse Magnet {defaultAxis} commands JSON: {ex.Message}";
                return false;
            }
        }

        private static RawMagnetCommand ParseRawElement(JsonElement el, MagnetAxis defaultAxis)
        {
            var id = GetStringProperty(el, "id") ?? String.Empty;
            var name = GetStringProperty(el, "name");
            var category = GetStringProperty(el, "category") ?? "custom";
            var legacyKey = GetStringProperty(el, "legacyKey");
            var specialType = GetStringProperty(el, "specialType");
            var axisStr = GetStringProperty(el, "axis");
            var axis = String.Equals(axisStr, "vertical", StringComparison.OrdinalIgnoreCase)
                ? MagnetAxis.Vertical
                : defaultAxis;

            var shortcutEnabled = false;
            Int32? carbonKeyCode = null;
            Int32? carbonModifiers = null;

            if (el.TryGetProperty("keyboardShortcut", out var ksEl) && ksEl.ValueKind == JsonValueKind.Object)
            {
                shortcutEnabled = GetBoolProperty(ksEl, "enabled");
                if (ksEl.TryGetProperty("shortcut", out var scEl) && scEl.ValueKind == JsonValueKind.Object)
                {
                    carbonKeyCode = GetIntProperty(scEl, "carbonKeyCode");
                    carbonModifiers = GetIntProperty(scEl, "carbonModifiers");
                }
            }

            var rects = new List<MagnetRect>();
            if (el.TryGetProperty("targetArea", out var taEl)
                && taEl.ValueKind == JsonValueKind.Object
                && taEl.TryGetProperty("area", out var areaEl)
                && areaEl.ValueKind == JsonValueKind.Object
                && areaEl.TryGetProperty("segments", out var segsEl)
                && segsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var seg in segsEl.EnumerateArray())
                {
                    if (TryParseSegmentFrame(seg, out var rect))
                    {
                        rects.Add(rect);
                    }
                }
            }

            return new RawMagnetCommand(
                id,
                name,
                category,
                legacyKey,
                specialType,
                axis,
                shortcutEnabled,
                carbonKeyCode,
                carbonModifiers,
                rects);
        }

        private static Boolean TryParseSegmentFrame(JsonElement segment, out MagnetRect rect)
        {
            rect = new MagnetRect(0, 0, 0, 0);
            if (!segment.TryGetProperty("frame", out var frameEl)
                || frameEl.ValueKind != JsonValueKind.Array
                || frameEl.GetArrayLength() != 2)
            {
                return false;
            }

            var origin = frameEl[0];
            var size = frameEl[1];
            if (origin.ValueKind != JsonValueKind.Array || origin.GetArrayLength() != 2
                || size.ValueKind != JsonValueKind.Array || size.GetArrayLength() != 2)
            {
                return false;
            }

            if (!origin[0].TryGetDouble(out var x)
                || !origin[1].TryGetDouble(out var y)
                || !size[0].TryGetDouble(out var w)
                || !size[1].TryGetDouble(out var h))
            {
                return false;
            }

            if (w <= 0 || h <= 0)
            {
                return false;
            }

            rect = new MagnetRect(x, y, w, h);
            return true;
        }

        private static List<List<RawMagnetCommand>> SplitByDividers(List<RawMagnetCommand> items)
        {
            var sections = new List<List<RawMagnetCommand>>();
            var current = new List<RawMagnetCommand>();

            foreach (var item in items)
            {
                if (String.Equals(item.Category, "divider", StringComparison.OrdinalIgnoreCase))
                {
                    if (current.Count > 0)
                    {
                        sections.Add(current);
                        current = new List<RawMagnetCommand>();
                    }

                    continue;
                }

                current.Add(item);
            }

            if (current.Count > 0)
            {
                sections.Add(current);
            }

            return sections;
        }

        private static String InferSectionName(List<RawMagnetCommand> section)
        {
            var scores = new Dictionary<String, Int32>(StringComparer.Ordinal)
            {
                [GroupHalves] = 0,
                [GroupQuarters] = 0,
                [GroupThirds] = 0,
                [GroupTwoThirds] = 0,
                [GroupDisplays] = 0,
                [GroupWindow] = 0,
            };

            foreach (var item in section)
            {
                var bucket = ClassifyCommand(item);
                if (bucket != null && scores.ContainsKey(bucket))
                {
                    scores[bucket]++;
                }
            }

            var best = scores
                .Where(kv => kv.Value > 0)
                .OrderByDescending(kv => kv.Value)
                .FirstOrDefault();

            return String.IsNullOrEmpty(best.Key) ? GroupCustom : best.Key;
        }

        private static String? ClassifyCommand(RawMagnetCommand item)
        {
            var displayName = ResolveDisplayName(item.RawName);

            if (MatchesAny(item, displayName, DisplaysKeys))
            {
                return GroupDisplays;
            }

            if (MatchesAny(item, displayName, WindowKeys))
            {
                return GroupWindow;
            }

            if (MatchesAny(item, displayName, TwoThirdsKeys))
            {
                return GroupTwoThirds;
            }

            if (MatchesAny(item, displayName, ThirdsKeys))
            {
                return GroupThirds;
            }

            if (MatchesAny(item, displayName, QuartersKeys))
            {
                return GroupQuarters;
            }

            if (MatchesAny(item, displayName, HalvesKeys))
            {
                return GroupHalves;
            }

            return null;
        }

        private static Boolean MatchesAny(RawMagnetCommand item, String displayName, HashSet<String> keys)
        {
            return (!String.IsNullOrEmpty(item.RawName) && keys.Contains(item.RawName))
                || (!String.IsNullOrEmpty(item.LegacyKey) && keys.Contains(item.LegacyKey))
                || (!String.IsNullOrEmpty(item.SpecialType) && keys.Contains(item.SpecialType))
                || keys.Contains(displayName);
        }

        private static String DeduplicateGroupName(String baseName, Dictionary<String, Int32> usedCounts)
        {
            if (!usedCounts.TryGetValue(baseName, out var count))
            {
                usedCounts[baseName] = 1;
                return baseName;
            }

            count++;
            usedCounts[baseName] = count;
            return $"{baseName} {count}";
        }

        private static List<MagnetCommand> BuildSectionCommands(
            List<RawMagnetCommand> rawCommands,
            String groupName,
            Int32 groupOrder,
            MagnetAxis axis,
            HashSet<String> seenIds,
            HashSet<(Int32 KeyCode, Int32 Modifiers)> usedShortcuts,
            Boolean requireUniqueShortcut,
            ref Int32 skippedWithoutShortcut,
            ref Int32 skippedInvalid)
        {
            var results = new List<MagnetCommand>();
            var gridWidth = axis == MagnetAxis.Vertical ? VerticalGridWidth : HorizontalGridWidth;
            var gridHeight = axis == MagnetAxis.Vertical ? VerticalGridHeight : HorizontalGridHeight;
            var orderInGroup = 0;

            foreach (var raw in rawCommands)
            {
                if (!raw.ShortcutEnabled || raw.CarbonKeyCode == null || raw.CarbonModifiers == null)
                {
                    skippedWithoutShortcut++;
                    continue;
                }

                if (String.IsNullOrWhiteSpace(raw.Id))
                {
                    PluginLog.Warning($"Skipping Magnet command '{raw.RawName ?? "<unnamed>"}' because it has no ID.");
                    skippedInvalid++;
                    continue;
                }

                var shortcutPair = (raw.CarbonKeyCode.Value, raw.CarbonModifiers.Value);
                if (requireUniqueShortcut && usedShortcuts.Contains(shortcutPair))
                {
                    continue;
                }

                if (!CarbonKeyMap.TryMap(
                    raw.CarbonKeyCode.Value,
                    raw.CarbonModifiers.Value,
                    out var vk,
                    out var mods,
                    out var formatted))
                {
                    PluginLog.Warning(
                        $"Skipping Magnet command '{ResolveDisplayName(raw.RawName)}' ({raw.Id}): " +
                        $"unsupported Carbon keyCode={raw.CarbonKeyCode.Value}, modifiers={raw.CarbonModifiers.Value}.");
                    skippedInvalid++;
                    continue;
                }

                if (!seenIds.Add(raw.Id))
                {
                    PluginLog.Warning($"Skipping duplicate Magnet command ID '{raw.Id}'.");
                    skippedInvalid++;
                    continue;
                }

                usedShortcuts.Add(shortcutPair);

                var shortcut = new MagnetShortcut(
                    raw.CarbonKeyCode.Value,
                    raw.CarbonModifiers.Value,
                    vk,
                    mods,
                    formatted);

                results.Add(new MagnetCommand(
                    Id: raw.Id,
                    RawName: raw.RawName ?? String.Empty,
                    DisplayName: ResolveDisplayName(raw.RawName),
                    GroupName: groupName,
                    Axis: axis,
                    Category: raw.Category,
                    SpecialType: raw.SpecialType,
                    Shortcut: shortcut,
                    TargetRects: raw.TargetRects,
                    GridWidth: gridWidth,
                    GridHeight: gridHeight,
                    GroupOrder: groupOrder,
                    OrderInGroup: orderInGroup++));
            }

            return results;
        }

        private static String? GetStringProperty(JsonElement el, String propertyName)
        {
            return el.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
        }

        private static Boolean GetBoolProperty(JsonElement el, String propertyName)
        {
            return el.TryGetProperty(propertyName, out var prop)
                && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
                && prop.GetBoolean();
        }

        private static Int32? GetIntProperty(JsonElement el, String propertyName)
        {
            return el.TryGetProperty(propertyName, out var prop)
                && prop.ValueKind == JsonValueKind.Number
                && prop.TryGetInt32(out var value)
                ? value
                : null;
        }

        private static String HumanizeCamelCase(String text)
        {
            if (String.IsNullOrWhiteSpace(text))
            {
                return "Command";
            }

            var sb = new StringBuilder(text.Length + 4);
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (i == 0)
                {
                    sb.Append(Char.ToUpperInvariant(ch));
                }
                else if (Char.IsUpper(ch) && !Char.IsUpper(text[i - 1]))
                {
                    sb.Append(' ');
                    sb.Append(ch);
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private sealed record RawMagnetCommand(
            String Id,
            String? RawName,
            String Category,
            String? LegacyKey,
            String? SpecialType,
            MagnetAxis Axis,
            Boolean ShortcutEnabled,
            Int32? CarbonKeyCode,
            Int32? CarbonModifiers,
            IReadOnlyList<MagnetRect> TargetRects);
    }
}
