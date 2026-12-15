namespace MagnetPlugin.Tests.Services
{
    using System;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

    public class CarbonKeyMapTests
    {
        [Theory]
        [InlineData(123, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option, "⌃⌥←")]
        [InlineData(124, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.ArrowRight, ModifierKey.Control | ModifierKey.Option, "⌃⌥→")]
        [InlineData(126, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.ArrowUp, ModifierKey.Control | ModifierKey.Option, "⌃⌥↑")]
        [InlineData(125, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.ArrowDown, ModifierKey.Control | ModifierKey.Option, "⌃⌥↓")]
        [InlineData(124, MagnetTestFactory.CtrlOptCmdModifiers, VirtualKeyCode.ArrowRight, ModifierKey.Control | ModifierKey.Option | ModifierKey.Command, "⌃⌥⌘→")]
        [InlineData(32, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.KeyU, ModifierKey.Control | ModifierKey.Option, "⌃⌥U")]
        [InlineData(36, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.Return, ModifierKey.Control | ModifierKey.Option, "⌃⌥↩")]
        [InlineData(51, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.Back, ModifierKey.Control | ModifierKey.Option, "⌃⌥⌫")]
        [InlineData(122, MagnetTestFactory.ShiftCmdModifiers, VirtualKeyCode.F1, ModifierKey.Shift | ModifierKey.Command, "⇧⌘F1")]
        [InlineData(0, CarbonKeyMap.CarbonAlphaLock, VirtualKeyCode.KeyA, ModifierKey.CapsLock, "⇪A")]
        [InlineData(87, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.NumPad5, ModifierKey.Control | ModifierKey.Option, "⌃⌥Num5")]
        [InlineData(76, MagnetTestFactory.CtrlOptModifiers, VirtualKeyCode.Return, ModifierKey.Control | ModifierKey.Option, "⌃⌥⌤")]
        public void TryMap_KnownCarbonShortcut_ReturnsExpectedSdkValues(
            Int32 carbonKeyCode,
            Int32 carbonModifiers,
            VirtualKeyCode expectedKey,
            ModifierKey expectedModifiers,
            String expectedDisplay)
        {
            var ok = CarbonKeyMap.TryMap(
                carbonKeyCode,
                carbonModifiers,
                out var keyCode,
                out var modifierKey,
                out var display);

            Assert.True(ok);
            Assert.Equal(expectedKey, keyCode);
            Assert.Equal(expectedModifiers, modifierKey);
            Assert.Equal(expectedDisplay, display);
        }

        [Theory]
        [InlineData(-1, MagnetTestFactory.CtrlOptModifiers)]
        [InlineData(999, MagnetTestFactory.CtrlOptModifiers)]
        [InlineData(123, -1)]
        public void TryMap_UnsupportedOrNegativeInput_ReturnsFalse(Int32 carbonKeyCode, Int32 carbonModifiers)
        {
            var ok = CarbonKeyMap.TryMap(
                carbonKeyCode,
                carbonModifiers,
                out var keyCode,
                out var modifierKey,
                out var display);

            Assert.False(ok);
            Assert.Equal(VirtualKeyCode.None, keyCode);
            Assert.Equal(ModifierKey.None, modifierKey);
            Assert.Equal(String.Empty, display);
        }
    }
}
