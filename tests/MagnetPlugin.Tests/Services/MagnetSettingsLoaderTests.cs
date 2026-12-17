namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    public sealed class MagnetSettingsLoaderTests : IDisposable
    {
        private const String SampleCommandJson = """
        [
          {
            "id": "cmd-left",
            "name": "command:default.name.left",
            "category": "custom",
            "keyboardShortcut": { "enabled": true, "shortcut": { "carbonKeyCode": 123, "carbonModifiers": 6144 } }
          }
        ]
        """;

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
            Assert.Null(result.RawCatalog);
            Assert.Contains("Verify Magnet is installed", result.ErrorMessage);
        }

        [Fact]
        public void Load_MissingPlistWithValidAppDefaults_LoadsFromFallbackJson()
        {
            var missingPlist = Path.Combine(this._tempDir, "missing.plist");
            var resourcesDir = this.WriteFallbackJson(SampleCommandJson);
            var loader = new MagnetSettingsLoader(missingPlist, resourcesDir);

            var result = loader.Load();

            Assert.True(result.Success, result.ErrorMessage);
            Assert.NotNull(result.RawCatalog);
            Assert.Single(result.RawCatalog!.Commands);
            Assert.Equal("Left", result.RawCatalog.Commands[0].DisplayName);
        }

        [Fact]
        public void Load_CorruptFallbackJson_ReturnsFailureWithoutThrowing()
        {
            var missingPlist = Path.Combine(this._tempDir, "missing.plist");
            var resourcesDir = this.WriteFallbackJson("{ invalid json");
            var loader = new MagnetSettingsLoader(missingPlist, resourcesDir);

            var result = loader.Load();

            Assert.False(result.Success);
            Assert.Null(result.RawCatalog);
            Assert.False(String.IsNullOrWhiteSpace(result.ErrorMessage));
        }

        [Fact]
        public void Load_PreCancelledToken_ReturnsFailureImmediately()
        {
            var resourcesDir = this.WriteFallbackJson(SampleCommandJson);
            var loader = new MagnetSettingsLoader(Path.Combine(this._tempDir, "missing.plist"), resourcesDir);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = loader.Load(cts.Token);

            Assert.False(result.Success);
            Assert.Null(result.RawCatalog);
            Assert.Contains("cancelled", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Load_ValidUserPlist_LoadsCommandsViaPlutilOnMacOS()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return;
            }

            var plistPath = Path.Combine(this._tempDir, MagnetConstants.DefaultPlistFileName);
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SampleCommandJson));
            File.WriteAllText(
                plistPath,
                $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>horizontalCommands</key>
                    <data>{b64}</data>
                </dict>
                </plist>
                """);

            var loader = new MagnetSettingsLoader(plistPath, Path.Combine(this._tempDir, "unused-resources"));

            var result = loader.Load();

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(plistPath, result.SourceDescription);
            Assert.Single(result.RawCatalog!.Commands);
            Assert.Equal("Left", result.RawCatalog.Commands[0].DisplayName);
        }

        [Fact]
        public void Load_UserPlistWithoutCommandKeys_FallsBackToAppDefaultsOnMacOS()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return;
            }

            var plistPath = Path.Combine(this._tempDir, MagnetConstants.DefaultPlistFileName);
            File.WriteAllText(
                plistPath,
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>launchOnLogin</key>
                    <true/>
                </dict>
                </plist>
                """);

            var resourcesDir = this.WriteFallbackJson(SampleCommandJson);
            var loader = new MagnetSettingsLoader(plistPath, resourcesDir);

            var result = loader.Load();

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(resourcesDir, result.SourceDescription);
            Assert.Single(result.RawCatalog!.Commands);
        }

        [Fact]
        public void Load_CorruptUserPlist_ReturnsFailureWithoutFallingBackToAppDefaultsOnMacOS()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return;
            }

            var plistPath = Path.Combine(this._tempDir, MagnetConstants.DefaultPlistFileName);
            File.WriteAllText(plistPath, "<<< not a valid plist >>>");

            var resourcesDir = this.WriteFallbackJson(SampleCommandJson);
            var loader = new MagnetSettingsLoader(plistPath, resourcesDir);

            var result = loader.Load();

            Assert.False(result.Success);
            Assert.Null(result.RawCatalog);
            Assert.Equal(plistPath, result.SourceDescription);
        }

        private String WriteFallbackJson(String json)
        {
            var resourcesDir = Path.Combine(this._tempDir, "Resources");
            Directory.CreateDirectory(resourcesDir);
            File.WriteAllText(Path.Combine(resourcesDir, MagnetConstants.HorizontalCommandsFileName), json);
            return resourcesDir;
        }
    }
}
