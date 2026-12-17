namespace MagnetPlugin.Tests.TestSupport
{
    using System;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    internal static class MagnetTestFactory
    {
        public const Int32 CtrlOptModifiers = CarbonKeyMap.CarbonControlKey | CarbonKeyMap.CarbonOptionKey;
        public const Int32 CtrlOptCmdModifiers = CtrlOptModifiers | CarbonKeyMap.CarbonCmdKey;
        public const Int32 ShiftCmdModifiers = CarbonKeyMap.CarbonShiftKey | CarbonKeyMap.CarbonCmdKey;
        public const Int32 CarbonArrowLeft = 123;

        public static MagnetCommand CreateCommand(
            String id,
            String name,
            String? groupName = "Group 1",
            MagnetAxis axis = MagnetAxis.Horizontal,
            String? specialType = null,
            MagnetRect[]? targetRects = null,
            Double? gridWidth = null,
            Double? gridHeight = null,
            VirtualKeyCode virtualKeyCode = VirtualKeyCode.ArrowLeft,
            ModifierKey modifierKey = ModifierKey.Control | ModifierKey.Option)
        {
            var defaultGridW = axis == MagnetAxis.Vertical
                ? MagnetConstants.VerticalGridWidth
                : MagnetConstants.HorizontalGridWidth;
            var defaultGridH = axis == MagnetAxis.Vertical
                ? MagnetConstants.VerticalGridHeight
                : MagnetConstants.HorizontalGridHeight;

            return new MagnetCommand(
                Id: id,
                DisplayName: name,
                GroupName: groupName,
                Axis: axis,
                SpecialType: specialType,
                Shortcut: new MagnetShortcut(CarbonArrowLeft, CtrlOptModifiers, virtualKeyCode, modifierKey, "⌃⌥←"),
                TargetRects: targetRects ?? [new MagnetRect(0, 0, 12, 12)],
                GridWidth: gridWidth ?? defaultGridW,
                GridHeight: gridHeight ?? defaultGridH);
        }

        public static MagnetCatalog CreateSingleCommandCatalog(
            String id,
            String name,
            VirtualKeyCode keyCode,
            ModifierKey modifiers)
        {
            var cmd = CreateCommand(id, name, groupName: "Group 1", axis: MagnetAxis.Horizontal, virtualKeyCode: keyCode, modifierKey: modifiers);
            var group = new MagnetGroup("g_h_1", MagnetAxis.Horizontal, "Group 1", [cmd]);
            return new MagnetCatalog([cmd], [group], "test", 0, 0);
        }

        public static MagnetRawCatalog CreateSingleCommandRawCatalog(
            String id,
            String name,
            VirtualKeyCode keyCode,
            ModifierKey modifiers)
        {
            var cmd = CreateCommand(id, name, groupName: null, axis: MagnetAxis.Horizontal, virtualKeyCode: keyCode, modifierKey: modifiers);
            var group = new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [cmd]);
            return new MagnetRawCatalog([cmd], [group], "test", 0, 0);
        }

        public static MagnetCatalog CreateDualAxisCatalog()
        {
            var hLeft = CreateCommand("h-left", "Left", "Group 1", MagnetAxis.Horizontal, targetRects: []);
            var hRight = CreateCommand("h-right", "Right", "Group 1", MagnetAxis.Horizontal, targetRects: []);
            var hTopLeft = CreateCommand("h-top-left", "Top Left", "Group 2", MagnetAxis.Horizontal, targetRects: []);
            var vTopThird = CreateCommand("v-top-third", "Top Third", "Group 1", MagnetAxis.Vertical, targetRects: []);

            MagnetGroup[] groups =
            [
                new MagnetGroup("g_h_1", MagnetAxis.Horizontal, "Group 1", [hLeft, hRight]),
                new MagnetGroup("g_h_2", MagnetAxis.Horizontal, "Group 2", [hTopLeft]),
                new MagnetGroup("g_v_1", MagnetAxis.Vertical, "Group 1", [vTopThird]),
            ];

            return new MagnetCatalog([hLeft, hRight, hTopLeft, vTopThird], groups, "test", 0, 0);
        }

        public static MagnetRawCatalog CreateDualAxisRawCatalog()
        {
            var hLeft = CreateCommand("h-left", "Left", null, MagnetAxis.Horizontal, targetRects: []);
            var hRight = CreateCommand("h-right", "Right", null, MagnetAxis.Horizontal, targetRects: []);
            var hTopLeft = CreateCommand("h-top-left", "Top Left", null, MagnetAxis.Horizontal, targetRects: []);
            var vTopThird = CreateCommand("v-top-third", "Top Third", null, MagnetAxis.Vertical, targetRects: []);

            MagnetRawGroup[] seedGroups =
            [
                new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [hLeft, hRight]),
                new MagnetRawGroup(MagnetAxis.Horizontal, "Group 2", [hTopLeft]),
                new MagnetRawGroup(MagnetAxis.Vertical, "Group 1", [vTopThird]),
            ];

            return new MagnetRawCatalog([hLeft, hRight, hTopLeft, vTopThird], seedGroups, "test", 0, 0);
        }
    }

    internal sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset initialUtc)
        {
            this._utcNow = initialUtc;
        }

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow = this._utcNow.Add(delta);
    }

    internal sealed class StubMagnetSettingsLoader : IMagnetSettingsLoader
    {
        private readonly Func<System.Threading.CancellationToken, MagnetLoadResult> _load;

        public StubMagnetSettingsLoader(Func<System.Threading.CancellationToken, MagnetLoadResult> load) =>
            this._load = load;

        public StubMagnetSettingsLoader(MagnetRawCatalog rawCatalog, String source = "test")
            : this(_ => MagnetLoadResult.Ok(rawCatalog, source))
        {
        }

        public String PreferencesDirectory { get; init; } = String.Empty;

        public String PreferencesFileName { get; init; } = String.Empty;

        public MagnetLoadResult Load(System.Threading.CancellationToken cancellationToken = default) =>
            this._load(cancellationToken);
    }

    internal sealed class RecordingShortcutDispatcher : IShortcutDispatcher
    {
        public System.Collections.Generic.List<(VirtualKeyCode KeyCode, ModifierKey ModifierKey)> Sent { get; } = [];

        public void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey) =>
            this.Sent.Add((keyCode, modifierKey));
    }
}
