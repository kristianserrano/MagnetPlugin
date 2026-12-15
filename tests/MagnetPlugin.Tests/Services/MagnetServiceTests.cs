namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

    public sealed class MagnetServiceTests : IDisposable
    {
        public void Dispose() => ServiceLocator.Reset();

        [Fact]
        public void ReloadAndExecute_ValidCatalog_DispatchesMappedShortcutAndNotifiesSubscribers()
        {
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(catalog, "stub"));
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
            var initial = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
            var callCount = 0;
            var loader = new StubLoader(_ =>
            {
                callCount++;
                return callCount == 1
                    ? MagnetLoadResult.Ok(initial, "stub")
                    : MagnetLoadResult.Fail("stub", "corrupt plist");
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
        public void Reload_AfterDispose_ReturnsFalseWithoutCallingLoaderOrNotifying()
        {
            var loaderCalls = 0;
            var loader = new StubLoader(_ =>
            {
                loaderCalls++;
                return MagnetLoadResult.Ok(MagnetCatalog.Empty, "stub");
            });

            var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            var notified = false;
            service.CatalogChanged += (_, _) => notified = true;
            service.Dispose();
            service.Dispose(); // Idempotent dispose.

            Assert.False(service.Reload());
            Assert.Equal(0, loaderCalls);
            Assert.False(notified);
        }

        [Fact]
        public void Reload_SubscriberThrows_StillNotifiesRemainingSubscribers()
        {
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(catalog, "stub"));

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            MagnetCatalog? secondNotified = null;
            service.CatalogChanged += (_, _) => throw new InvalidOperationException("Subscriber failure");
            service.CatalogChanged += (_, c) => secondNotified = c;

            Assert.True(service.Reload());
            Assert.Same(catalog, secondNotified);
        }

        [Fact]
        public void ReloadAsync_ValidCatalog_LoadsAndNotifiesInBackground()
        {
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(catalog, "stub"));
            using var notifiedEvent = new ManualResetEventSlim(false);

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            service.CatalogChanged += (_, _) => notifiedEvent.Set();

            service.ReloadAsync();

            Assert.True(notifiedEvent.Wait(TimeSpan.FromSeconds(5)));
            Assert.Same(catalog, service.CurrentCatalog);
        }

        [Fact]
        public void StartWatching_MissingDirectory_DoesNotThrow()
        {
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetCatalog.Empty, "stub"))
            {
                PreferencesDirectory = "/nonexistent-magnet-test-directory-" + Guid.NewGuid().ToString("N"),
                PreferencesFileName = MagnetConstants.DefaultPlistFileName,
            };

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: true);
            service.StartWatching();
            service.StartWatching(); // Idempotent.
        }

        [Fact]
        public void TryExecuteCommand_UnknownOrEmptyId_ReturnsFalseWithoutDispatching()
        {
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetCatalog.Empty, "stub"));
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
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(catalog, "stub"));
            var dispatcher = new ThrowingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            service.Reload();

            Assert.False(service.TryExecuteCommand("cmd-left"));
        }

        [Fact]
        public void Reload_PreCancelledToken_ReturnsFalseWithoutCallingLoader()
        {
            var loaderCalls = 0;
            var loader = new StubLoader(_ =>
            {
                loaderCalls++;
                return MagnetLoadResult.Ok(MagnetCatalog.Empty, "stub");
            });

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.False(service.Reload(cts.Token));
            Assert.Equal(0, loaderCalls);
        }

        [Fact]
        public async System.Threading.Tasks.Task Reload_DisposedWhileInFlight_CancelsLoaderAndDoesNotPublishCatalog()
        {
            var catalog = MagnetTestFactory.CreateSingleCommandCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            using var enteredLoader = new ManualResetEventSlim(false);
            using var observedCancellation = new ManualResetEventSlim(false);

            var loader = new StubLoader(token =>
            {
                enteredLoader.Set();
                if (token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    observedCancellation.Set();
                }

                return MagnetLoadResult.Ok(catalog, "stub");
            });

            var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            var notified = false;
            service.CatalogChanged += (_, _) => notified = true;

            var reloadTask = System.Threading.Tasks.Task.Run(() => service.Reload());
            Assert.True(enteredLoader.Wait(TimeSpan.FromSeconds(5)));

            service.Dispose();

            Assert.True(observedCancellation.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(await reloadTask);
            Assert.Same(MagnetCatalog.Empty, service.CurrentCatalog);
            Assert.False(notified);
        }

        [Fact]
        public void ServiceLocator_RegisterReplaceUnregisterAndReset_TracksOwnershipCleanly()
        {
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetCatalog.Empty, "stub"));
            using var first = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            using var second = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);

            Assert.Null(ServiceLocator.RegisterMagnetService(first));
            Assert.Same(first, ServiceLocator.GetMagnetService());

            var replaced = ServiceLocator.RegisterMagnetService(second);
            Assert.Same(first, replaced);
            Assert.Same(second, ServiceLocator.GetMagnetService());

            // Unregistering an older replaced instance must not clear the newer active service.
            ServiceLocator.UnregisterMagnetService(first);
            Assert.Same(second, ServiceLocator.GetMagnetService());

            ServiceLocator.UnregisterMagnetService(second);
            Assert.Null(ServiceLocator.TryGetMagnetService());

            ServiceLocator.RegisterMagnetService(first);
            ServiceLocator.Reset();
            Assert.Null(ServiceLocator.TryGetMagnetService());
            Assert.Throws<InvalidOperationException>(() => ServiceLocator.GetMagnetService());
        }

        private sealed class StubLoader : IMagnetSettingsLoader
        {
            private readonly Func<CancellationToken, MagnetLoadResult> _load;

            public StubLoader(Func<CancellationToken, MagnetLoadResult> load) => this._load = load;

            public String PreferencesDirectory { get; init; } = String.Empty;

            public String PreferencesFileName { get; init; } = String.Empty;

            public MagnetLoadResult Load(CancellationToken cancellationToken = default) => this._load(cancellationToken);
        }

        private sealed class RecordingDispatcher : IShortcutDispatcher
        {
            public List<(VirtualKeyCode KeyCode, ModifierKey ModifierKey)> Sent { get; } = [];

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
