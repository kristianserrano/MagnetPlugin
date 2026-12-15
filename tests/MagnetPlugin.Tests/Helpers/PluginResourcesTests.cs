namespace MagnetPlugin.Tests.Helpers
{
    using System;
    using System.IO;
    using Loupedeck.MagnetPlugin.Helpers;

    public class PluginResourcesTests
    {
        [Fact]
        public void FindFileInNames_ExactBoundaryMatch_DoesNotShadowWithHyphenatedPrefix()
        {
            String[] names =
            [
                "Loupedeck.MagnetPlugin.Resources.cancel-refresh.png",
                "Loupedeck.MagnetPlugin.Resources.refresh.png",
            ];

            var match = PluginResources.FindFileInNames(names, "refresh.png");

            Assert.Equal("Loupedeck.MagnetPlugin.Resources.refresh.png", match);
        }

        [Fact]
        public void FindFileInNames_CaseInsensitiveMatch_FindsResource()
        {
            String[] names = ["Loupedeck.MagnetPlugin.Resources.Magnet-App-Icon.PNG"];

            var match = PluginResources.FindFileInNames(names, "magnet-app-icon.png");

            Assert.Equal("Loupedeck.MagnetPlugin.Resources.Magnet-App-Icon.PNG", match);
        }

        [Fact]
        public void FindFileInNames_MissingResource_ThrowsFileNotFoundException()
        {
            String[] names = ["Loupedeck.MagnetPlugin.Resources.cancel-refresh.png"];

            Assert.Throws<FileNotFoundException>(() => PluginResources.FindFileInNames(names, "refresh.png"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void FindFileInNames_EmptyOrWhitespaceFileName_ThrowsArgumentException(String fileName)
        {
            Assert.Throws<ArgumentException>(() => PluginResources.FindFileInNames([], fileName));
        }
    }
}
