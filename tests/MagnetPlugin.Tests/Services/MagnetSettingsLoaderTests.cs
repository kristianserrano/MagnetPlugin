namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.IO;
    using Loupedeck.MagnetPlugin.Services;

    public class MagnetSettingsLoaderTests : IDisposable
    {
        private readonly String _tempDir;

        public MagnetSettingsLoaderTests()
        {
            this._tempDir = Path.Combine(Path.GetTempPath(), "MagnetPluginTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(this._tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }

        [Fact]
        public void Load_MissingPlistAndMissingAppDefaults_ReturnsFailureWithActionableMessage()
        {
            var missingPlist = Path.Combine(this._tempDir, "missing.plist");
            var missingResources = Path.Combine(this._tempDir, "missing-resources");
            var loader = new MagnetSettingsLoader(missingPlist, missingResources);

            var result = loader.Load();

            Assert.False(result.Success);
            Assert.Null(result.Catalog);
            Assert.Contains("Verify Magnet is installed", result.ErrorMessage);
        }

        [Fact]
        public void Load_MissingPlistWithValidAppDefaults_LoadsFromFallbackJson()
        {
            var missingPlist = Path.Combine(this._tempDir, "missing.plist");
            var resourcesDir = Path.Combine(this._tempDir, "Resources");
            Directory.CreateDirectory(resourcesDir);

            File.WriteAllText(
                Path.Combine(resourcesDir, "HorizontalCommands.json"),
                """
                [
                  {
                    "id": "cmd-left",
                    "name": "command:default.name.left",
                    "category": "custom",
                    "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 123, "carbonModifiers": 6144 } }
                  }
                ]
                """);

            var loader = new MagnetSettingsLoader(missingPlist, resourcesDir);

            var result = loader.Load();

            Assert.True(result.Success, result.ErrorMessage);
            Assert.NotNull(result.Catalog);
            Assert.Single(result.Catalog!.Commands);
            Assert.Equal("Left", result.Catalog.Commands[0].DisplayName);
        }

        [Fact]
        public void Load_CorruptFallbackJson_ReturnsFailureWithoutThrowing()
        {
            var missingPlist = Path.Combine(this._tempDir, "missing.plist");
            var resourcesDir = Path.Combine(this._tempDir, "Resources");
            Directory.CreateDirectory(resourcesDir);
            File.WriteAllText(Path.Combine(resourcesDir, "HorizontalCommands.json"), "{ invalid json");

            var loader = new MagnetSettingsLoader(missingPlist, resourcesDir);

            var result = loader.Load();

            Assert.False(result.Success);
            Assert.Null(result.Catalog);
            Assert.False(String.IsNullOrWhiteSpace(result.ErrorMessage));
        }
    }
}
