namespace Loupedeck.MagnetPlugin.Models
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json.Serialization;

    internal enum MagnetAxis
    {
        Horizontal,
        Vertical,
    }

    internal enum MagnetParseStatus
    {
        Success,
        MissingCommandKeys,
        InvalidFormat,
    }

    /// <summary>
    /// One rectangular segment of a Magnet target area in Magnet's grid coordinates
    /// (24x12 for horizontal displays, 12x24 for vertical displays).
    /// </summary>
    internal sealed record MagnetRect(Double X, Double Y, Double Width, Double Height);

    internal sealed record MagnetShortcut(
        Int32 CarbonKeyCode,
        Int32 CarbonModifiers,
        VirtualKeyCode VirtualKeyCode,
        ModifierKey ModifierKey,
        String DisplayShortcut);

    internal sealed record MagnetCommand(
        String Id,
        String DisplayName,
        String? GroupName,
        MagnetAxis Axis,
        String? SpecialType,
        MagnetShortcut Shortcut,
        IReadOnlyList<MagnetRect> TargetRects,
        Double GridWidth,
        Double GridHeight)
    {
        public String PickerGroupName => MagnetConstants.FormatPickerGroupName(this.Axis, this.GroupName);
    }

    internal sealed record MagnetGroup(
        String Id,
        MagnetAxis Axis,
        String Name,
        IReadOnlyList<MagnetCommand> Commands);

    internal sealed record MagnetRawGroup(
        MagnetAxis Axis,
        String SeedName,
        IReadOnlyList<MagnetCommand> Commands);

    internal sealed class MagnetRawCatalog
    {
        public static MagnetRawCatalog Empty { get; } = new(
            [],
            [],
            sourceDescription: MagnetConstants.EmptySourceDescription,
            skippedWithoutShortcutCount: 0,
            skippedInvalidCount: 0);

        public MagnetRawCatalog(
            IReadOnlyList<MagnetCommand> commands,
            IReadOnlyList<MagnetRawGroup> seedGroups,
            String sourceDescription,
            Int32 skippedWithoutShortcutCount,
            Int32 skippedInvalidCount)
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(seedGroups);

            this.Commands = commands;
            this.SeedGroups = seedGroups;
            this.SourceDescription = sourceDescription ?? String.Empty;
            this.SkippedWithoutShortcutCount = skippedWithoutShortcutCount;
            this.SkippedInvalidCount = skippedInvalidCount;
            this.ById = MagnetCatalog.BuildCommandIndex(commands);
        }

        public IReadOnlyList<MagnetCommand> Commands { get; }

        public IReadOnlyList<MagnetRawGroup> SeedGroups { get; }

        public IReadOnlyDictionary<String, MagnetCommand> ById { get; }

        public String SourceDescription { get; }

        public Int32 SkippedWithoutShortcutCount { get; }

        public Int32 SkippedInvalidCount { get; }
    }

    internal sealed class MagnetCatalog
    {
        public static MagnetCatalog Empty { get; } = new(
            [],
            [],
            [],
            sourceDescription: MagnetConstants.EmptySourceDescription,
            skippedWithoutShortcutCount: 0,
            skippedInvalidCount: 0);

        public MagnetCatalog(
            IReadOnlyList<MagnetCommand> commands,
            IReadOnlyList<MagnetGroup> groups,
            String sourceDescription,
            Int32 skippedWithoutShortcutCount,
            Int32 skippedInvalidCount)
            : this(commands, groups, [], sourceDescription, skippedWithoutShortcutCount, skippedInvalidCount)
        {
        }

        public MagnetCatalog(
            IReadOnlyList<MagnetCommand> commands,
            IReadOnlyList<MagnetGroup> groups,
            IReadOnlyList<MagnetCommand> ungroupedCommands,
            String sourceDescription,
            Int32 skippedWithoutShortcutCount,
            Int32 skippedInvalidCount)
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(groups);
            ArgumentNullException.ThrowIfNull(ungroupedCommands);

            this.Commands = commands;
            this.SourceDescription = sourceDescription ?? String.Empty;
            this.SkippedWithoutShortcutCount = skippedWithoutShortcutCount;
            this.SkippedInvalidCount = skippedInvalidCount;
            this.ById = BuildCommandIndex(commands);

            var resolvedGroups = new List<MagnetGroup>(groups.Count);
            var groupsByAxis = new Dictionary<MagnetAxis, List<MagnetGroup>>(2);
            var byAxisAndGroup = new Dictionary<(MagnetAxis Axis, String Name), MagnetGroup>(groups.Count);
            var byGroupId = new Dictionary<String, MagnetGroup>(groups.Count, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                if (group.Commands.Count == 0)
                {
                    continue;
                }

                resolvedGroups.Add(group);

                if (!groupsByAxis.TryGetValue(group.Axis, out var axisList))
                {
                    axisList = [];
                    groupsByAxis[group.Axis] = axisList;
                }

                axisList.Add(group);
                byAxisAndGroup[(group.Axis, group.Name)] = group;
                byGroupId[group.Id] = group;
            }

            var ungroupedByAxis = new Dictionary<MagnetAxis, List<MagnetCommand>>(2);
            foreach (var command in ungroupedCommands)
            {
                if (!ungroupedByAxis.TryGetValue(command.Axis, out var axisUngrouped))
                {
                    axisUngrouped = [];
                    ungroupedByAxis[command.Axis] = axisUngrouped;
                }

                axisUngrouped.Add(command);
            }

            var activeAxes = new List<MagnetAxis>(MagnetConstants.AllAxes.Count);
            foreach (var axis in MagnetConstants.AllAxes)
            {
                var hasGroups = groupsByAxis.TryGetValue(axis, out var axisGroups) && axisGroups.Count > 0;
                var hasUngrouped = ungroupedByAxis.TryGetValue(axis, out var axisUngrouped) && axisUngrouped.Count > 0;
                if (hasGroups || hasUngrouped)
                {
                    activeAxes.Add(axis);
                }
            }

            this.Groups = resolvedGroups;
            this.ActiveAxes = activeAxes;
            this.GroupsByAxis = groupsByAxis.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<MagnetGroup>)kv.Value);
            this.UngroupedByAxis = ungroupedByAxis.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<MagnetCommand>)kv.Value);
            this.ByAxisAndGroup = byAxisAndGroup;
            this.ByGroupId = byGroupId;
        }

        public IReadOnlyList<MagnetCommand> Commands { get; }

        public IReadOnlyList<MagnetGroup> Groups { get; }

        public IReadOnlyList<MagnetAxis> ActiveAxes { get; }

        public IReadOnlyDictionary<MagnetAxis, IReadOnlyList<MagnetGroup>> GroupsByAxis { get; }

        public IReadOnlyDictionary<MagnetAxis, IReadOnlyList<MagnetCommand>> UngroupedByAxis { get; }

        public IReadOnlyDictionary<(MagnetAxis Axis, String Name), MagnetGroup> ByAxisAndGroup { get; }

        public IReadOnlyDictionary<String, MagnetGroup> ByGroupId { get; }

        public IReadOnlyDictionary<String, MagnetCommand> ById { get; }

        public String SourceDescription { get; }

        public Int32 SkippedWithoutShortcutCount { get; }

        public Int32 SkippedInvalidCount { get; }

        internal static IReadOnlyDictionary<String, MagnetCommand> BuildCommandIndex(IReadOnlyList<MagnetCommand> commands)
        {
            var byId = new Dictionary<String, MagnetCommand>(commands.Count, StringComparer.Ordinal);
            foreach (var command in commands)
            {
                byId[command.Id] = command;
            }

            return byId;
        }
    }

    internal sealed record MagnetLoadResult(
        Boolean Success,
        MagnetRawCatalog? RawCatalog,
        String SourceDescription,
        String? ErrorMessage)
    {
        public static MagnetLoadResult Ok(MagnetRawCatalog rawCatalog, String sourceDescription)
        {
            ArgumentNullException.ThrowIfNull(rawCatalog);
            return new MagnetLoadResult(true, rawCatalog, sourceDescription, null);
        }

        public static MagnetLoadResult Fail(String sourceDescription, String errorMessage) =>
            new(false, null, sourceDescription, errorMessage);
    }

    internal sealed record MagnetGroupDefinition(
        [property: JsonPropertyName("id")] String Id,
        [property: JsonPropertyName("name")] String Name,
        [property: JsonPropertyName("commandIds")] IReadOnlyList<String> CommandIds);

    internal sealed record MagnetAxisLayout(
        [property: JsonPropertyName("groups")] IReadOnlyList<MagnetGroupDefinition> Groups,
        [property: JsonPropertyName("ungroupedOrder")] IReadOnlyList<String> UngroupedOrder,
        [property: JsonPropertyName("hidden")] IReadOnlyList<String> Hidden)
    {
        public static MagnetAxisLayout Empty { get; } = new([], [], []);
    }

    internal sealed record MagnetLayout(
        [property: JsonPropertyName("version")] Int32 Version,
        [property: JsonPropertyName("horizontal")] MagnetAxisLayout Horizontal,
        [property: JsonPropertyName("vertical")] MagnetAxisLayout Vertical)
    {
        public static MagnetLayout Empty { get; } = new(
            MagnetConstants.LayoutSchemaVersion,
            MagnetAxisLayout.Empty,
            MagnetAxisLayout.Empty);

        public MagnetAxisLayout GetAxis(MagnetAxis axis) =>
            axis == MagnetAxis.Vertical ? this.Vertical : this.Horizontal;
    }

    internal sealed record MagnetApplyLayoutResult(
        Boolean Success,
        MagnetCatalog? Catalog,
        String? ErrorMessage)
    {
        public static MagnetApplyLayoutResult Ok(MagnetCatalog catalog) => new(true, catalog, null);

        public static MagnetApplyLayoutResult Fail(String errorMessage) => new(false, null, errorMessage);
    }
}
