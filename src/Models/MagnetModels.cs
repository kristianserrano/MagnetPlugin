namespace Loupedeck.MagnetPlugin.Models
{
    using System;
    using System.Collections.Generic;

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
        String GroupName,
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
        MagnetAxis Axis,
        String Name,
        IReadOnlyList<MagnetCommand> Commands);

    internal sealed class MagnetCatalog
    {
        public static MagnetCatalog Empty { get; } = new(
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
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(groups);

            this.Commands = commands;
            this.Groups = groups;
            this.SourceDescription = sourceDescription ?? String.Empty;
            this.SkippedWithoutShortcutCount = skippedWithoutShortcutCount;
            this.SkippedInvalidCount = skippedInvalidCount;

            var byId = new Dictionary<String, MagnetCommand>(commands.Count, StringComparer.Ordinal);
            foreach (var command in commands)
            {
                byId[command.Id] = command;
            }

            this.ById = byId;

            var activeAxes = new List<MagnetAxis>(2);
            var groupsByAxis = new Dictionary<MagnetAxis, List<MagnetGroup>>(2);
            var byAxisAndGroup = new Dictionary<(MagnetAxis Axis, String Name), MagnetGroup>(groups.Count);

            foreach (var group in groups)
            {
                if (group.Commands.Count == 0)
                {
                    continue;
                }

                if (!groupsByAxis.TryGetValue(group.Axis, out var axisList))
                {
                    axisList = [];
                    groupsByAxis[group.Axis] = axisList;
                    activeAxes.Add(group.Axis);
                }

                axisList.Add(group);
                byAxisAndGroup[(group.Axis, group.Name)] = group;
            }

            this.ActiveAxes = activeAxes;
            this.GroupsByAxis = groupsByAxis.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<MagnetGroup>)kv.Value);
            this.ByAxisAndGroup = byAxisAndGroup;
        }

        public IReadOnlyList<MagnetCommand> Commands { get; }

        public IReadOnlyList<MagnetGroup> Groups { get; }

        public IReadOnlyList<MagnetAxis> ActiveAxes { get; }

        public IReadOnlyDictionary<MagnetAxis, IReadOnlyList<MagnetGroup>> GroupsByAxis { get; }

        public IReadOnlyDictionary<(MagnetAxis Axis, String Name), MagnetGroup> ByAxisAndGroup { get; }

        public IReadOnlyDictionary<String, MagnetCommand> ById { get; }

        public String SourceDescription { get; }

        public Int32 SkippedWithoutShortcutCount { get; }

        public Int32 SkippedInvalidCount { get; }
    }

    internal sealed record MagnetLoadResult(
        Boolean Success,
        MagnetCatalog? Catalog,
        String SourceDescription,
        String? ErrorMessage)
    {
        public static MagnetLoadResult Ok(MagnetCatalog catalog, String sourceDescription)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            return new MagnetLoadResult(true, catalog, sourceDescription, null);
        }

        public static MagnetLoadResult Fail(String sourceDescription, String errorMessage) =>
            new(false, null, sourceDescription, errorMessage);
    }
}
