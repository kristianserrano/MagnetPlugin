namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.Collections.Generic;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;

    public class MagnetServiceTests : IDisposable
    {
        public void Dispose() => ServiceLocator.Reset();

        [Fact]
        public void ReloadAndExecute_ValidCatalog_DispatchesMappedShortcutAndNotifiesSubscribers()
        {
            var catalog = CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
            var loader = new StubLoader(() => new MagnetLoadResult(true, catalog, "stub", null));
            var dispatcher = new RecordingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            MagnetCatalog? notified = null;
            service.CatalogChanged += (_, c) => notified = c;

            Assert.True(service.Reload());
            Assert.Same(catalog, notified);
            Assert.True(service.TryExecuteCommand("cmd-left"));

            Assert.Single(dispatcher.Sent);
            Assert.Equal((VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option), dispatcher.Sent[0]);
        }

        [Fact]
        public void Reload_FailedSubsequentRead_PreservesLastValidCatalog()
        {
            var initial = CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
            var callCount = 0;
            var loader = new StubLoader(() =>
            {
                callCount++;
                return callCount == 1
                    ? new MagnetLoadResult(true, initial, "stub", null)
                    : new MagnetLoadResult(false, null, "stub", "corrupt plist");
            });
            var dispatcher = new RecordingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            Assert.True(service.Reload());
            Assert.False(service.Reload());

            // The previously valid catalog must remain intact so commands keep working.
            Assert.Same(initial, service.CurrentCatalog);
            Assert.True(service.TryExecuteCommand("cmd-left"));
            Assert.Single(dispatcher.Sent);
        }

        [Fact]
        public void TryExecuteCommand_UnknownOrEmptyId_ReturnsFalseWithoutDispatching()
        {
            var loader = new StubLoader(() => new MagnetLoadResult(true, MagnetCatalog.Empty, "stub", null));
            var dispatcher = new RecordingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            service.Reload();

            Assert.False(service.TryExecuteCommand(""));
            Assert.False(service.TryExecuteCommand("missing-id"));
            Assert.Empty(dispatcher.Sent);
        }

        [Fact]
        public void TryExecuteCommand_DispatcherThrows_ReturnsFalseWithoutPropagating()
        {
            var catalog = CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(() => new MagnetLoadResult(true, catalog, "stub", null));
            var dispatcher = new ThrowingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            service.Reload();

            Assert.False(service.TryExecuteCommand("cmd-left"));
        }

        [Fact]
        public void ServiceLocator_RegisterAndReset_ClearsRegisteredService()
        {
            var loader = new StubLoader(() => new MagnetLoadResult(true, MagnetCatalog.Empty, "stub", null));
            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);

            ServiceLocator.RegisterMagnetService(service);
            Assert.Same(service, ServiceLocator.GetMagnetService());

            ServiceLocator.Reset();
            Assert.Null(ServiceLocator.TryGetMagnetService());
            Assert.Throws<InvalidOperationException>(() => ServiceLocator.GetMagnetService());
        }

        private static MagnetCatalog CreateSingleCommandCatalog(
            String id,
            String name,
            VirtualKeyCode keyCode,
            ModifierKey modifiers)
        {
            var cmd = new MagnetCommand(
                Id: id,
                RawName: name,
                DisplayName: name,
                GroupName: "Halves",
                Axis: MagnetAxis.Horizontal,
                Category: "custom",
                SpecialType: null,
                Shortcut: new MagnetShortcut(123, 6144, keyCode, modifiers, "⌃⌥←"),
                TargetRects: new[] { new MagnetRect(0, 0, 12, 12) },
                GridWidth: 24,
                GridHeight: 12,
                GroupOrder: 0,
                OrderInGroup: 0);

            var group = new MagnetGroup("Halves", 0, new[] { cmd });
            return new MagnetCatalog(new[] { cmd }, new[] { group }, "test", 0, 0);
        }

        private sealed class StubLoader : IMagnetSettingsLoader
        {
            private readonly Func<MagnetLoadResult> _load;

            public StubLoader(Func<MagnetLoadResult> load) => this._load = load;

            public String PreferencesDirectory => String.Empty;

            public String PreferencesFileName => String.Empty;

            public MagnetLoadResult Load() => this._load();
        }

        private sealed class RecordingDispatcher : IShortcutDispatcher
        {
            public List<(VirtualKeyCode KeyCode, ModifierKey ModifierKey)> Sent { get; } = new();

            public void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey) =>
                this.Sent.Add((keyCode, modifierKey));
        }

        private sealed class ThrowingDispatcher : IShortcutDispatcher
        {
            public void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey) =>
                throw new InvalidOperationException("Host unavailable");
        }
    }
}
