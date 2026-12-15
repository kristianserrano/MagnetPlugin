namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.Buffers.Binary;
    using System.Text;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

    public class MagnetPillRendererTests
    {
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
            var cmd = MagnetTestFactory.CreateCommand(
                Guid.NewGuid().ToString(),
                name,
                axis: axis,
                specialType: specialType,
                targetRects: [new MagnetRect(x, y, w, h)],
                gridWidth: gridW,
                gridHeight: gridH);

            var bytes = MagnetPillRenderer.RenderCommandGlyphPng(cmd, 58, 36);

            AssertValidRgbaPng(bytes, expectedWidth: 58, expectedHeight: 36);
        }

        [Theory]
        [InlineData(MagnetConstants.SpecialNextDisplay)]
        [InlineData(MagnetConstants.SpecialPreviousDisplay)]
        [InlineData(MagnetConstants.SpecialCenter)]
        [InlineData(MagnetConstants.SpecialRestore)]
        [InlineData(MagnetConstants.SpecialStayOnTop)]
        [InlineData(null)]
        public void RenderCommandGlyphPng_SpecialCommand_ProducesValidPng(String? specialType)
        {
            var cmd = MagnetTestFactory.CreateCommand(
                Guid.NewGuid().ToString(),
                specialType ?? "Unknown",
                specialType: specialType,
                targetRects: []);

            var bytes = MagnetPillRenderer.RenderCommandGlyphPng(cmd, 58, 36);

            AssertValidRgbaPng(bytes, expectedWidth: 58, expectedHeight: 36);
        }

        [Fact]
        public void RenderCommandGlyphPng_DistinctLayouts_ProduceDistinctPngBytes()
        {
            var left = MagnetTestFactory.CreateCommand("left", "Left", targetRects: [new MagnetRect(0, 0, 12, 12)]);
            var right = MagnetTestFactory.CreateCommand("right", "Right", targetRects: [new MagnetRect(12, 0, 12, 12)]);
            var nextDisplay = MagnetTestFactory.CreateCommand("next", "Next Display", specialType: MagnetConstants.SpecialNextDisplay, targetRects: []);

            var leftPng = MagnetPillRenderer.RenderCommandGlyphPng(left, 58, 36);
            var rightPng = MagnetPillRenderer.RenderCommandGlyphPng(right, 58, 36);
            var nextPng = MagnetPillRenderer.RenderCommandGlyphPng(nextDisplay, 58, 36);

            Assert.NotEqual(leftPng, rightPng);
            Assert.NotEqual(leftPng, nextPng);
            Assert.NotEqual(rightPng, nextPng);
        }

        [Fact]
        public void RenderCommandGlyphPng_OnBluePalette_ProducesValidAndDistinctPngFromDefault()
        {
            var left = MagnetTestFactory.CreateCommand("left", "Left", targetRects: [new MagnetRect(0, 0, 12, 12)]);

            var defaultPng = MagnetPillRenderer.RenderCommandGlyphPng(left, 58, 36, MagnetPillPalette.Default);
            var onBluePng = MagnetPillRenderer.RenderCommandGlyphPng(left, 58, 36, MagnetPillPalette.OnBlue);

            AssertValidRgbaPng(onBluePng, expectedWidth: 58, expectedHeight: 36);
            Assert.NotEqual(defaultPng, onBluePng);
        }

        [Theory]
        [InlineData(0, 36)]
        [InlineData(58, 0)]
        [InlineData(4, 36)]
        [InlineData(600, 36)]
        public void RenderCommandGlyphPng_InvalidDimensions_ThrowsArgumentOutOfRange(Int32 width, Int32 height)
        {
            var cmd = MagnetTestFactory.CreateCommand("left", "Left");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                MagnetPillRenderer.RenderCommandGlyphPng(cmd, width, height));
        }

        private static void AssertValidRgbaPng(Byte[] bytes, Int32 expectedWidth, Int32 expectedHeight)
        {
            Assert.True(bytes.Length > 64);
            Assert.True(bytes.AsSpan(0, 8).SequenceEqual(MagnetPillRenderer.PngHeaderSignature));

            var offset = 8;
            var sawIhdr = false;
            var sawIdat = false;
            var sawIend = false;

            while (offset < bytes.Length)
            {
                Assert.True(offset + 12 <= bytes.Length, "Truncated PNG chunk header.");
                var length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4));
                Assert.True(length >= 0 && offset + 12 + length <= bytes.Length, "Invalid PNG chunk length.");

                var typeSpan = bytes.AsSpan(offset + 4, 4);
                var dataSpan = bytes.AsSpan(offset + 8, length);
                var storedCrc = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset + 8 + length, 4));
                var computedCrc = MagnetPillRenderer.ComputeCrc(typeSpan, dataSpan);
                Assert.Equal(computedCrc, storedCrc);

                var chunkType = Encoding.ASCII.GetString(typeSpan);
                if (chunkType == "IHDR")
                {
                    Assert.Equal(13, length);
                    Assert.Equal(expectedWidth, BinaryPrimitives.ReadInt32BigEndian(dataSpan[..4]));
                    Assert.Equal(expectedHeight, BinaryPrimitives.ReadInt32BigEndian(dataSpan.Slice(4, 4)));
                    Assert.Equal(8, dataSpan[8]); // 8-bit depth
                    Assert.Equal(6, dataSpan[9]); // RGBA color type
                    sawIhdr = true;
                }
                else if (chunkType == "IDAT")
                {
                    Assert.True(length > 0);
                    sawIdat = true;
                }
                else if (chunkType == "IEND")
                {
                    Assert.Equal(0, length);
                    sawIend = true;
                }

                offset += 12 + length;
            }

            Assert.Equal(bytes.Length, offset);
            Assert.True(sawIhdr, "Missing IHDR chunk.");
            Assert.True(sawIdat, "Missing IDAT chunk.");
            Assert.True(sawIend, "Missing IEND chunk.");
        }
    }
}
