namespace MagnetPlugin.Tests.Services
{
    using System;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    public class MagnetPillRendererTests
    {
        private static readonly Byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        [Theory]
        [InlineData("Left", 0, 0, 12, 12, false, 24, 12, null)]
        [InlineData("Mini", 9, 9, 5, 3, false, 24, 12, null)]
        [InlineData("Maximize", 0, 0, 24, 12, false, 24, 12, null)]
        [InlineData("Top Third", 0, 0, 12, 8, true, 12, 24, null)]
        public void RenderCommandGlyphPng_GeometricCommand_ProducesValidPng(
            String name,
            Double x,
            Double y,
            Double w,
            Double h,
            Boolean isVertical,
            Double gridW,
            Double gridH,
            String? specialType)
        {
            var axis = isVertical ? MagnetAxis.Vertical : MagnetAxis.Horizontal;
            var cmd = MakeCommand(name, axis, specialType, new[] { new MagnetRect(x, y, w, h) }, gridW, gridH);

            var bytes = MagnetPillRenderer.RenderCommandGlyphPng(cmd, 58, 36);

            Assert.True(bytes.Length > 64);
            Assert.Equal(PngSignature, bytes[..8]);
        }

        [Theory]
        [InlineData("nextDisplay")]
        [InlineData("previousDisplay")]
        [InlineData("center")]
        [InlineData("restore")]
        [InlineData("stayOnTop")]
        [InlineData(null)]
        public void RenderCommandGlyphPng_SpecialCommand_ProducesValidPng(String? specialType)
        {
            var cmd = MakeCommand(specialType ?? "Unknown", MagnetAxis.Horizontal, specialType, Array.Empty<MagnetRect>(), 24, 12);

            var bytes = MagnetPillRenderer.RenderCommandGlyphPng(cmd, 58, 36);

            Assert.True(bytes.Length > 64);
            Assert.Equal(PngSignature, bytes[..8]);
        }

        [Theory]
        [InlineData("Halves")]
        [InlineData("Quarters")]
        [InlineData("Thirds")]
        [InlineData("Two Thirds")]
        [InlineData("Displays")]
        [InlineData("Window")]
        [InlineData("Vertical")]
        [InlineData("Custom")]
        public void RenderCategoryGlyphPng_AllGroups_ProducesValidPng(String groupName)
        {
            var bytes = MagnetPillRenderer.RenderCategoryGlyphPng(groupName, 58, 36);

            Assert.True(bytes.Length > 64);
            Assert.Equal(PngSignature, bytes[..8]);
        }

        [Theory]
        [InlineData(0, 36)]
        [InlineData(58, 0)]
        [InlineData(4, 36)]
        [InlineData(600, 36)]
        public void RenderCategoryGlyphPng_InvalidDimensions_ThrowsArgumentOutOfRange(Int32 width, Int32 height)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                MagnetPillRenderer.RenderCategoryGlyphPng("Halves", width, height));
        }

        private static MagnetCommand MakeCommand(
            String name,
            MagnetAxis axis,
            String? specialType,
            MagnetRect[] rects,
            Double gridW,
            Double gridH) =>
            new(
                Id: Guid.NewGuid().ToString(),
                RawName: name,
                DisplayName: name,
                GroupName: "Halves",
                Axis: axis,
                Category: specialType == null ? "custom" : "special",
                SpecialType: specialType,
                Shortcut: new MagnetShortcut(123, 6144, VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option, "⌃⌥←"),
                TargetRects: rects,
                GridWidth: gridW,
                GridHeight: gridH,
                GroupOrder: 0,
                OrderInGroup: 0);
    }
}
