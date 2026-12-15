namespace MagnetPlugin.Tests.Services
{
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Services;

    public class CarbonKeyMapTests
    {
        [Theory]
        [InlineData(123, 6144, VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option, "⌃⌥←")]
        [InlineData(124, 6144, VirtualKeyCode.ArrowRight, ModifierKey.Control | ModifierKey.Option, "⌃⌥→")]
        [InlineData(126, 6144, VirtualKeyCode.ArrowUp, ModifierKey.Control | ModifierKey.Option, "⌃⌥↑")]
        [InlineData(125, 6144, VirtualKeyCode.ArrowDown, ModifierKey.Control | ModifierKey.Option, "⌃⌥↓")]
        [InlineData(124, 6400, VirtualKeyCode.ArrowRight, ModifierKey.Control | ModifierKey.Option | ModifierKey.Command, "⌃⌥⌘→")]
        [InlineData(32, 6144, VirtualKeyCode.KeyU, ModifierKey.Control | ModifierKey.Option, "⌃⌥U")]
        [InlineData(36, 6144, VirtualKeyCode.Return, ModifierKey.Control | ModifierKey.Option, "⌃⌥↩")]
        [InlineData(51, 6144, VirtualKeyCode.Back, ModifierKey.Control | ModifierKey.Option, "⌃⌥⌫")]
        [InlineData(122, 768, VirtualKeyCode.F1, ModifierKey.Shift | ModifierKey.Command, "⇧⌘F1")]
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
        [InlineData(-1, 6144)]
        [InlineData(999, 6144)]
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
