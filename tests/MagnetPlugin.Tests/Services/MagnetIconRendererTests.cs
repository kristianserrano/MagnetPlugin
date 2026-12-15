namespace MagnetPlugin.Tests.Services
{
    using System;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    public class MagnetIconRendererTests
    {
        [Theory]
        [InlineData("Group 1", "Group\n1")]
        [InlineData("Group 2", "Group\n2")]
        [InlineData("Group 12", "Group\n12")]
        public void FormatTextAndSize_GroupLabels_StackUniformlyAtConsistentLargeSize(String input, String expectedText)
        {
            var (text, fontSize) = MagnetIconRenderer.FormatTextAndSize(input, usableWidth: 70, canvasHeight: 80);

            Assert.Equal(expectedText, text);
            Assert.Equal(20, fontSize);
        }

        [Fact]
        public void FormatTextAndSize_HorizontalAndVertical_UseIdenticalFontSize()
        {
            var (hText, hSize) = MagnetIconRenderer.FormatTextAndSize(MagnetConstants.AxisHorizontal, usableWidth: 70, canvasHeight: 80);
            var (vText, vSize) = MagnetIconRenderer.FormatTextAndSize(MagnetConstants.AxisVertical, usableWidth: 70, canvasHeight: 80);

            Assert.Equal(MagnetConstants.AxisHorizontal, hText);
            Assert.Equal(MagnetConstants.AxisVertical, vText);
            Assert.Equal(hSize, vSize);
            Assert.Equal(16, hSize);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void FormatTextAndSize_EmptyOrWhitespaceText_ReturnsSafeClampedSize(String? text)
        {
            var (_, fontSize) = MagnetIconRenderer.FormatTextAndSize(text, usableWidth: 70, canvasHeight: 80);

            Assert.Equal(18, fontSize);
        }

        [Fact]
        public void ComputeFittedFontSize_Width116Canvas_DoesNotThrottleBackOrGroupLabels()
        {
            var (_, groupSize) = MagnetIconRenderer.FormatTextAndSize("Group 1", usableWidth: 106, canvasHeight: 116);
            var (_, axisSize) = MagnetIconRenderer.FormatTextAndSize(MagnetConstants.AxisHorizontal, usableWidth: 106, canvasHeight: 116);
            var backSize = MagnetIconRenderer.ComputeFittedFontSize(
                MagnetConstants.LabelBack,
                usableWidth: 106,
                preferredSize: (Int32)Math.Round(116 * 0.215),
                minSize: 9,
                maxSize: 26);

            Assert.Equal(29, groupSize);
            Assert.Equal(23, axisSize);
            Assert.Equal(25, backSize);
        }

        [Fact]
        public void ComputeFittedFontSize_SmallKeyCanvas_NeverDropsBelowMinimumFontSize()
        {
            var fontSize = MagnetIconRenderer.ComputeFittedFontSize("VeryLongWord", usableWidth: 40, preferredSize: 14, minSize: 10, maxSize: 28);

            Assert.Equal(10, fontSize);
        }
    }
}
