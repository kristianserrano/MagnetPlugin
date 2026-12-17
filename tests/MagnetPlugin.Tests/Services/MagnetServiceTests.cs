namespace MagnetPlugin.Tests.Services
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using Loupedeck;
    using Loupedeck.MagnetPlugin.Models;
    using Loupedeck.MagnetPlugin.Services;
    using MagnetPlugin.Tests.TestSupport;

using StubLoader = MagnetPlugin.Tests.TestSupport.StubMagnetSettingsLoader;
    using RecordingDispatcher = MagnetPlugin.Tests.TestSupport.RecordingShortcutDispatcher;

    public sealed class MagnetServiceTests : IDisposable
    {
        public void Dispose() => ServiceLocator.Reset();

        [Fact]
        public void ReloadAndExecute_ValidCatalog_DispatchesMappedShortcutAndNotifiesSubscribers()
        {
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
            var dispatcher = new RecordingDispatcher();

            using var service = new MagnetService(loader, dispatcher, watchSettings: false);
            MagnetCatalog? notified = null;
            service.CatalogChanged += (_, c) => notified = c;

            Assert.True(service.Reload());
            Assert.NotNull(notified);
            Assert.Same(notified, service.CurrentCatalog);
            Assert.True(service.CurrentCatalog.ById.ContainsKey("cmd-left"));
            Assert.True(service.TryExecuteCommand("cmd-left"));

            Assert.Single(dispatcher.Sent);
            Assert.Equal((VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option), dispatcher.Sent[0]);
        }

        [Fact]
        public void Reload_FailedSubsequentRead_PreservesLastValidCatalog()
        {
            var initial = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control | ModifierKey.Option);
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
            var previousCatalog = service.CurrentCatalog;
            Assert.False(service.Reload());

            // The previously valid catalog must remain intact so commands keep working.
            Assert.Same(previousCatalog, service.CurrentCatalog);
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
                return MagnetLoadResult.Ok(MagnetRawCatalog.Empty, "stub");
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
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            MagnetCatalog? secondNotified = null;
            service.CatalogChanged += (_, _) => throw new InvalidOperationException("Subscriber failure");
            service.CatalogChanged += (_, c) => secondNotified = c;

            Assert.True(service.Reload());
            Assert.NotNull(secondNotified);
            Assert.Same(secondNotified, service.CurrentCatalog);
        }

        [Fact]
        public void ReloadAsync_ValidCatalog_LoadsAndNotifiesInBackground()
        {
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
            using var notifiedEvent = new ManualResetEventSlim(false);

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            service.CatalogChanged += (_, _) => notifiedEvent.Set();

            service.ReloadAsync();

            Assert.True(notifiedEvent.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(service.CurrentCatalog.ById.ContainsKey("cmd-left"));
        }

        [Fact]
        public void ApplyLayout_ValidLayout_SavesResolvesAndRaisesCatalogChanged()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
            var store = new InMemoryMagnetLayoutStore();

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false, layoutStore: store);
            Assert.True(service.Reload());

            MagnetCatalog? changed = null;
            service.CatalogChanged += (_, c) => changed = c;

            var customLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout(
                    [new MagnetGroupDefinition("g_halves", "Halves", ["h-right", "h-left"])],
                    ["h-top-left"],
                    []),
                new MagnetAxisLayout([], [], ["v-top-third"]));

            var result = service.ApplyLayout(customLayout);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Same(result.Catalog, service.CurrentCatalog);
            Assert.Same(result.Catalog, changed);

            var halves = Assert.Single(result.Catalog!.Groups);
            Assert.Equal("Halves", halves.Name);
            Assert.Equal(["h-right", "h-left"], [halves.Commands[0].Id, halves.Commands[1].Id]);

            var ungrouped = Assert.Single(result.Catalog.UngroupedByAxis[MagnetAxis.Horizontal]);
            Assert.Equal("h-top-left", ungrouped.Id);
            Assert.Equal("Horizontal", ungrouped.PickerGroupName);

            // Hidden vertical command removes vertical axis and prevents execution.
            Assert.False(result.Catalog.ById.ContainsKey("v-top-third"));
            Assert.Equal([MagnetAxis.Horizontal], result.Catalog.ActiveAxes);
            Assert.False(service.TryExecuteCommand("v-top-third"));
        }

        [Fact]
        public void ApplyLayout_InvalidOrFailingSave_DoesNotOverwriteActiveCatalog()
        {
            var raw = MagnetTestFactory.CreateDualAxisRawCatalog();
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
            var failingStore = new FailingSaveLayoutStore();

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false, layoutStore: failingStore);
            Assert.True(service.Reload());
            var before = service.CurrentCatalog;

            var badLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g1", "Hidden", ["h-left"])], [], []),
                MagnetAxisLayout.Empty);

            var invalidResult = service.ApplyLayout(badLayout);
            Assert.False(invalidResult.Success);
            Assert.Same(before, service.CurrentCatalog);

            var validLayout = MagnetLayoutResolver.CreateSeedLayout(raw);
            var saveFailResult = service.ApplyLayout(validLayout);
            Assert.False(saveFailResult.Success);
            Assert.Same(before, service.CurrentCatalog);
        }

        [Fact]
        public void ApplyLayout_WhileShortcutDisabledInMagnet_PreservesPlacementWhenShortcutReEnabled()
        {
            var hLeft = MagnetTestFactory.CreateCommand("h-left", "Left", null, MagnetAxis.Horizontal);
            var hRight = MagnetTestFactory.CreateCommand("h-right", "Right", null, MagnetAxis.Horizontal);
            var bothRaw = new MagnetRawCatalog([hLeft, hRight], [new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [hLeft, hRight])], "stub", 0, 0);
            var onlyLeftRaw = new MagnetRawCatalog([hLeft], [new MagnetRawGroup(MagnetAxis.Horizontal, "Group 1", [hLeft])], "stub", 0, 0);

            var activeRaw = bothRaw;
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(activeRaw, "stub"));
            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false);
            Assert.True(service.Reload());

            var initialLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_halves", "Halves", ["h-left", "h-right"])], [], []),
                MagnetAxisLayout.Empty);
            Assert.True(service.ApplyLayout(initialLayout).Success);

            // Disable h-right in Magnet, then rename "Halves" -> "Side Splits" in the UI (which only sends live IDs).
            activeRaw = onlyLeftRaw;
            Assert.True(service.Reload());

            var uiRenameLayout = new MagnetLayout(
                MagnetConstants.LayoutSchemaVersion,
                new MagnetAxisLayout([new MagnetGroupDefinition("g_halves", "Side Splits", ["h-left"])], [], []),
                MagnetAxisLayout.Empty);
            Assert.True(service.ApplyLayout(uiRenameLayout).Success);

            // Re-enable h-right in Magnet: it returns to "Side Splits" instead of falling out to Ungrouped.
            activeRaw = bothRaw;
            Assert.True(service.Reload());
            Assert.Equal("Side Splits", service.CurrentCatalog.ById["h-right"].GroupName);
        }

        [Fact]
        public void ApplyLayout_WhenExistingLayoutUnreadableOnDisk_RefusesToOverwrite()
        {
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("h-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
            var unreadableStore = new UnreadableLayoutStore();

            using var service = new MagnetService(loader, new RecordingDispatcher(), watchSettings: false, layoutStore: unreadableStore);
            Assert.True(service.Reload());

            var result = service.ApplyLayout(MagnetLayoutResolver.CreateSeedLayout(raw));
            Assert.False(result.Success);
            Assert.False(unreadableStore.SaveAttempted);
        }

        [Fact]
        public void StartWatching_MissingDirectory_DoesNotThrow()
        {
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetRawCatalog.Empty, "stub"))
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
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetRawCatalog.Empty, "stub"));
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
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(raw, "stub"));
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
                return MagnetLoadResult.Ok(MagnetRawCatalog.Empty, "stub");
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
            var raw = MagnetTestFactory.CreateSingleCommandRawCatalog("cmd-left", "Left", VirtualKeyCode.ArrowLeft, ModifierKey.Control);
            using var enteredLoader = new ManualResetEventSlim(false);
            using var observedCancellation = new ManualResetEventSlim(false);

            var loader = new StubLoader(token =>
            {
                enteredLoader.Set();
                if (token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    observedCancellation.Set();
                }

                return MagnetLoadResult.Ok(raw, "stub");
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
            var loader = new StubLoader(_ => MagnetLoadResult.Ok(MagnetRawCatalog.Empty, "stub"));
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

        private sealed class FailingSaveLayoutStore : IMagnetLayoutStore
        {
            public MagnetLayoutLoadResult Load() => new(MagnetLayoutLoadStatus.Missing, null, null);

            public Boolean Save(MagnetLayout layout, out String? errorMessage)
            {
                errorMessage = "Disk full";
                return false;
            }
        }

        private sealed class UnreadableLayoutStore : IMagnetLayoutStore
        {
            public Boolean SaveAttempted { get; private set; }

            public MagnetLayoutLoadResult Load() => new(MagnetLayoutLoadStatus.Unreadable, null, "Permission denied");

            public Boolean Save(MagnetLayout layout, out String? errorMessage)
            {
                this.SaveAttempted = true;
                errorMessage = null;
                return true;
            }
        }

        private sealed class ThrowingDispatcher : IShortcutDispatcher
        {
            public void SendKeyboardShortcut(VirtualKeyCode keyCode, ModifierKey modifierKey) =>
                throw new InvalidOperationException("Host unavailable");
        }
    }
}
