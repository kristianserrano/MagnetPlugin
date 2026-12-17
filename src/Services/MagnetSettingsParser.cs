namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Frozen;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.Json;
    using System.Xml;
    using System.Xml.Linq;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Parses Magnet 3.x preferences (XML plist containing base64 UTF-8 JSON under
    /// <c>horizontalCommands</c>/<c>verticalCommands</c>, or raw JSON command arrays)
    /// into a <see cref="MagnetRawCatalog"/> with divider-separated seed sections
    /// (<c>Group 1</c>, <c>Group 2</c>, …) for <see cref="MagnetLayoutResolver"/>.
    /// </summary>
    internal static class MagnetSettingsParser
    {
        private const String DefaultNamePrefix = "command:default.name.";
        private const String DefaultNameRoot = "command:default.name";
        private const String DividerCategory = "divider";

        // Display-name fallback for Magnet's internal localization keys (e.g., "command:default.name.left").
        // Grouping never inspects names or translations; only command labels use this lookup.
        private static readonly FrozenDictionary<String, String> DefaultLocalizedNames =
            new Dictionary<String, String>(StringComparer.Ordinal)
            {
                [DefaultNameRoot] = MagnetConstants.LabelCommand,
                [DefaultNamePrefix + "left"] = "Left",
                [DefaultNamePrefix + "right"] = "Right",
                [DefaultNamePrefix + "up"] = "Top",
                [DefaultNamePrefix + "down"] = "Bottom",
                [DefaultNamePrefix + "topLeft"] = "Top Left",
                [DefaultNamePrefix + "topRight"] = "Top Right",
                [DefaultNamePrefix + "bottomLeft"] = "Bottom Left",
                [DefaultNamePrefix + "bottomRight"] = "Bottom Right",
                [DefaultNamePrefix + "leftThird"] = "Left Third",
                [DefaultNamePrefix + "centerThird"] = "Center Third",
                [DefaultNamePrefix + "rightThird"] = "Right Third",
                [DefaultNamePrefix + "topThird"] = "Top Third",
                [DefaultNamePrefix + "bottomThird"] = "Bottom Third",
                [DefaultNamePrefix + "leftTwoThirds"] = "Left Two Thirds",
                [DefaultNamePrefix + "centerTwoThirds"] = "Center Two Thirds",
                [DefaultNamePrefix + "rightTwoThirds"] = "Right Two Thirds",
                [DefaultNamePrefix + "topTwoThirds"] = "Top Two Thirds",
                [DefaultNamePrefix + "bottomTwoThirds"] = "Bottom Two Thirds",
                [DefaultNamePrefix + "nextDisplay"] = "Next Display",
                [DefaultNamePrefix + "previousDisplay"] = "Previous Display",
                [DefaultNamePrefix + "maximize"] = "Maximize",
                [DefaultNamePrefix + "center"] = "Center",
                [DefaultNamePrefix + "restore"] = "Restore",
                [DefaultNamePrefix + "stayOnTop"] = "Stay On Top",
                [DefaultNamePrefix + "settings"] = "Settings",
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly XmlReaderSettings SafeXmlSettings = new()
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
        };

        /// <summary>
        /// Parses an XML plist exported by <c>plutil -convert xml1</c>, returning a typed
        /// <see cref="MagnetParseStatus"/> so callers can distinguish missing command keys
        /// (fresh install) from genuinely malformed data without matching error text.
        /// </summary>
        public static MagnetParseStatus ParseXmlPlist(
            String xmlContent,
            String sourceDescription,
            out MagnetRawCatalog? rawCatalog,
            out String? errorMessage)
        {
            rawCatalog = null;
            errorMessage = null;

            if (String.IsNullOrWhiteSpace(xmlContent))
            {
                errorMessage = "Magnet preferences XML was empty.";
                return MagnetParseStatus.InvalidFormat;
            }

            XDocument doc;
            try
            {
                using var stringReader = new StringReader(xmlContent);
                using var xmlReader = XmlReader.Create(stringReader, SafeXmlSettings);
                doc = XDocument.Load(xmlReader, LoadOptions.None);
            }
            catch (Exception ex)
            {
                errorMessage = $"Failed to parse Magnet XML plist: {ex.Message}";
                return MagnetParseStatus.InvalidFormat;
            }

            var rootDict = doc.Root?.Element("dict");
            if (rootDict is null)
            {
                errorMessage = "Magnet XML plist does not contain a root <dict> element.";
                return MagnetParseStatus.InvalidFormat;
            }

            if (!TryExtractCommandJson(rootDict, MagnetConstants.HorizontalCommandsKey, out var horizontalJson, out var horizontalError))
            {
                errorMessage = horizontalError;
                return MagnetParseStatus.InvalidFormat;
            }

            if (!TryExtractCommandJson(rootDict, MagnetConstants.VerticalCommandsKey, out var verticalJson, out var verticalError))
            {
                errorMessage = verticalError;
                return MagnetParseStatus.InvalidFormat;
            }

            if (horizontalJson is null && verticalJson is null)
            {
                errorMessage = $"Magnet plist does not contain {MagnetConstants.HorizontalCommandsKey} or {MagnetConstants.VerticalCommandsKey}.";
                return MagnetParseStatus.MissingCommandKeys;
            }

            return TryParseCommandJson(horizontalJson, verticalJson, sourceDescription, out rawCatalog, out errorMessage)
                ? MagnetParseStatus.Success
                : MagnetParseStatus.InvalidFormat;
        }

        /// <summary>
        /// Convenience boolean wrapper over <see cref="ParseXmlPlist"/>.
        /// </summary>
        public static Boolean TryParseXmlPlist(
            String xmlContent,
            String sourceDescription,
            out MagnetRawCatalog? rawCatalog,
            out String? errorMessage) =>
            ParseXmlPlist(xmlContent, sourceDescription, out rawCatalog, out errorMessage) == MagnetParseStatus.Success;

        /// <summary>
        /// Parses raw Magnet command JSON arrays symmetrically for Horizontal and Vertical axes,
        /// preserving divider-separated <c>Group 1</c>, <c>Group 2</c>, … seed sections.
        /// </summary>
        public static Boolean TryParseCommandJson(
            String? horizontalJson,
            String? verticalJson,
            String sourceDescription,
            out MagnetRawCatalog? rawCatalog,
            out String? errorMessage)
        {
            rawCatalog = null;
            errorMessage = null;

            var skippedWithoutShortcut = 0;
            var skippedInvalid = 0;

            if (!TryDeserializeOptionalRawArray(horizontalJson, MagnetAxis.Horizontal, out var horizontalRaw, out errorMessage)
                || !TryDeserializeOptionalRawArray(verticalJson, MagnetAxis.Vertical, out var verticalRaw, out errorMessage))
            {
                return false;
            }

            var allCommands = new List<MagnetCommand>();
            var seedGroups = new List<MagnetRawGroup>();
            var seenIds = new HashSet<String>(StringComparer.Ordinal);

            BuildAxisGroups(
                horizontalRaw,
                MagnetAxis.Horizontal,
                seenIds,
                allCommands,
                seedGroups,
                ref skippedWithoutShortcut,
                ref skippedInvalid);

            BuildAxisGroups(
                verticalRaw,
                MagnetAxis.Vertical,
                seenIds,
                allCommands,
                seedGroups,
                ref skippedWithoutShortcut,
                ref skippedInvalid);

            rawCatalog = new MagnetRawCatalog(
                allCommands,
                seedGroups,
                sourceDescription,
                skippedWithoutShortcut,
                skippedInvalid);

            return true;
        }

        internal static String ResolveDisplayName(String? rawName)
        {
            if (String.IsNullOrWhiteSpace(rawName))
            {
                return MagnetConstants.LabelUnnamed;
            }

            if (DefaultLocalizedNames.TryGetValue(rawName, out var localized))
            {
                return localized;
            }

            if (rawName.StartsWith(DefaultNamePrefix, StringComparison.Ordinal))
            {
                var suffix = rawName[DefaultNamePrefix.Length..];
                return HumanizeCamelCase(suffix);
            }

            return rawName.Trim();
        }

        private static void BuildAxisGroups(
            List<RawMagnetCommand> rawItems,
            MagnetAxis axis,
            HashSet<String> seenIds,
            List<MagnetCommand> allCommands,
            List<MagnetRawGroup> seedGroups,
            ref Int32 skippedWithoutShortcut,
            ref Int32 skippedInvalid)
        {
            var sections = SplitByDividers(rawItems);
            var groupNumber = 0;

            foreach (var section in sections)
            {
                var nextGroupName = MagnetConstants.FormatGroupName(groupNumber + 1);
                var sectionCommands = BuildSectionCommands(
                    section,
                    axis,
                    seenIds,
                    ref skippedWithoutShortcut,
                    ref skippedInvalid);

                // Omit divider sections with no enabled commands so empty groups are never produced.
                if (sectionCommands.Count == 0)
                {
                    continue;
                }

                groupNumber++;
                seedGroups.Add(new MagnetRawGroup(axis, nextGroupName, sectionCommands));
                allCommands.AddRange(sectionCommands);
            }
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
                if (keyEl.Name != "key")
                {
                    continue;
                }

                var valueEl = children[i + 1];
                i++; // Consume the paired value element in <key>/<value> plist dictionaries.

                if (!String.Equals(keyEl.Value, targetKey, StringComparison.Ordinal))
                {
                    continue;
                }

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

        private static Boolean TryDeserializeOptionalRawArray(
            String? json,
            MagnetAxis defaultAxis,
            out List<RawMagnetCommand> items,
            out String? errorMessage)
        {
            if (String.IsNullOrWhiteSpace(json))
            {
                items = [];
                errorMessage = null;
                return true;
            }

            return TryDeserializeRawArray(json, defaultAxis, out items, out errorMessage);
        }

        private static Boolean TryDeserializeRawArray(
            String json,
            MagnetAxis defaultAxis,
            out List<RawMagnetCommand> items,
            out String? errorMessage)
        {
            items = [];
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
                if (String.Equals(item.Category, DividerCategory, StringComparison.OrdinalIgnoreCase))
                {
                    if (current.Count > 0)
                    {
                        sections.Add(current);
                        current = [];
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

        private static List<MagnetCommand> BuildSectionCommands(
            List<RawMagnetCommand> rawCommands,
            MagnetAxis sectionAxis,
            HashSet<String> seenIds,
            ref Int32 skippedWithoutShortcut,
            ref Int32 skippedInvalid)
        {
            var results = new List<MagnetCommand>();

            foreach (var raw in rawCommands)
            {
                if (!raw.ShortcutEnabled || raw.CarbonKeyCode is null || raw.CarbonModifiers is null)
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

                var commandAxis = raw.Axis;
                var gridWidth = commandAxis == MagnetAxis.Vertical
                    ? MagnetConstants.VerticalGridWidth
                    : MagnetConstants.HorizontalGridWidth;
                var gridHeight = commandAxis == MagnetAxis.Vertical
                    ? MagnetConstants.VerticalGridHeight
                    : MagnetConstants.HorizontalGridHeight;

                var shortcut = new MagnetShortcut(
                    raw.CarbonKeyCode.Value,
                    raw.CarbonModifiers.Value,
                    vk,
                    mods,
                    formatted);

                results.Add(new MagnetCommand(
                    Id: raw.Id,
                    DisplayName: ResolveDisplayName(raw.RawName),
                    GroupName: null,
                    Axis: sectionAxis,
                    SpecialType: raw.SpecialType,
                    Shortcut: shortcut,
                    TargetRects: raw.TargetRects,
                    GridWidth: gridWidth,
                    GridHeight: gridHeight));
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
                return MagnetConstants.LabelCommand;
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
            String? SpecialType,
            MagnetAxis Axis,
            Boolean ShortcutEnabled,
            Int32? CarbonKeyCode,
            Int32? CarbonModifiers,
            IReadOnlyList<MagnetRect> TargetRects);
    }
}
