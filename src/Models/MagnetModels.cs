namespace Loupedeck.MagnetPlugin.Models
{
    using System;
    using System.Collections.Generic;

    internal enum MagnetAxis
    {
        Horizontal,
        Vertical,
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
        String RawName,
        String DisplayName,
        String GroupName,
        MagnetAxis Axis,
        String Category,
        String? SpecialType,
        MagnetShortcut Shortcut,
        IReadOnlyList<MagnetRect> TargetRects,
        Double GridWidth,
        Double GridHeight,
        Int32 GroupOrder,
        Int32 OrderInGroup);

    internal sealed record MagnetGroup(
        String Name,
        Int32 Order,
        IReadOnlyList<MagnetCommand> Commands);

    internal sealed class MagnetCatalog
    {
        public static MagnetCatalog Empty { get; } = new(
            Array.Empty<MagnetCommand>(),
            Array.Empty<MagnetGroup>(),
            sourceDescription: "none",
            skippedWithoutShortcutCount: 0,
            skippedInvalidCount: 0);

        public MagnetCatalog(
            IReadOnlyList<MagnetCommand> commands,
            IReadOnlyList<MagnetGroup> groups,
            String sourceDescription,
            Int32 skippedWithoutShortcutCount,
            Int32 skippedInvalidCount)
        {
            this.Commands = commands ?? throw new ArgumentNullException(nameof(commands));
            this.Groups = groups ?? throw new ArgumentNullException(nameof(groups));
            this.SourceDescription = sourceDescription ?? String.Empty;
            this.SkippedWithoutShortcutCount = skippedWithoutShortcutCount;
            this.SkippedInvalidCount = skippedInvalidCount;

            var byId = new Dictionary<String, MagnetCommand>(commands.Count, StringComparer.Ordinal);
            foreach (var command in commands)
            {
                byId[command.Id] = command;
            }

            this.ById = byId;

            var byGroup = new Dictionary<String, MagnetGroup>(groups.Count, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                byGroup[group.Name] = group;
            }

            this.ByGroupName = byGroup;
        }

        public IReadOnlyList<MagnetCommand> Commands { get; }

        public IReadOnlyList<MagnetGroup> Groups { get; }

        public IReadOnlyDictionary<String, MagnetCommand> ById { get; }

        public IReadOnlyDictionary<String, MagnetGroup> ByGroupName { get; }

        public String SourceDescription { get; }

        public Int32 SkippedWithoutShortcutCount { get; }

        public Int32 SkippedInvalidCount { get; }
    }

    internal sealed record MagnetLoadResult(
        Boolean Success,
        MagnetCatalog? Catalog,
        String SourceDescription,
        String? ErrorMessage);
}
