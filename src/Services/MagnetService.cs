namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Owns the live <see cref="MagnetCatalog"/>, watches Magnet's preferences for changes,
    /// and dispatches keyboard shortcuts when commands run.
    /// </summary>
    internal sealed class MagnetService : IMagnetService
    {
        private const Int32 ReloadDebounceMs = 350;

        private readonly IMagnetSettingsLoader _loader;
        private readonly IShortcutDispatcher _dispatcher;
        private readonly Lock _syncRoot = new();
        private readonly Lock _reloadLock = new();
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly Boolean _watchSettings;

        private volatile MagnetCatalog _currentCatalog = MagnetCatalog.Empty;
        private volatile Boolean _disposed;
        private FileSystemWatcher? _watcher;
        private Timer? _debounceTimer;

        public MagnetService(
            IMagnetSettingsLoader loader,
            IShortcutDispatcher dispatcher,
            Boolean watchSettings = true)
        {
            ArgumentNullException.ThrowIfNull(loader);
            ArgumentNullException.ThrowIfNull(dispatcher);

            this._loader = loader;
            this._dispatcher = dispatcher;
            this._watchSettings = watchSettings;
        }

        public MagnetCatalog CurrentCatalog => this._currentCatalog;

        public event EventHandler<MagnetCatalog>? CatalogChanged;

        public void StartWatching()
        {
            if (!this._watchSettings)
            {
                return;
            }

            lock (this._syncRoot)
            {
                if (this._disposed || this._watcher is not null)
                {
                    return;
                }

                var dir = this._loader.PreferencesDirectory;
                var fileName = this._loader.PreferencesFileName;
                if (String.IsNullOrWhiteSpace(dir) || String.IsNullOrWhiteSpace(fileName) || !Directory.Exists(dir))
                {
                    PluginLog.Info($"Magnet preferences directory '{dir}' not found; file watcher not started.");
                    return;
                }

                try
                {
                    this._debounceTimer = new Timer(this.OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
                    // Watch the directory (macOS cfprefsd writes to a temp file and renames over the plist).
                    this._watcher = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    };
                    this._watcher.Changed += this.OnPreferenceFileEvent;
                    this._watcher.Created += this.OnPreferenceFileEvent;
                    this._watcher.Renamed += this.OnPreferenceFileRenamed;
                    this._watcher.Error += this.OnWatcherError;
                    this._watcher.EnableRaisingEvents = true;

                    PluginLog.Info($"Watching Magnet preferences in '{dir}' for '{fileName}'.");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, $"Could not start FileSystemWatcher on '{dir}'. Manual refresh remains available.");
                    this.DisposeWatcherLocked();
                }
            }
        }

        public Boolean Reload(CancellationToken cancellationToken = default)
        {
            if (this._disposed || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            using var linkedCts = this.TryCreateLinkedReloadTokenSource(cancellationToken);
            if (linkedCts is null)
            {
                return false;
            }

            var token = linkedCts.Token;

            lock (this._reloadLock)
            {
                if (this._disposed || token.IsCancellationRequested)
                {
                    return false;
                }

                var result = this._loader.Load(token);
                if (this._disposed || token.IsCancellationRequested)
                {
                    return false;
                }

                if (!result.Success || result.Catalog is null)
                {
                    // Preserve the last known valid catalog rather than overwriting it with empty data.
                    PluginLog.Warning($"Failed to load Magnet shortcuts from '{result.SourceDescription}': {result.ErrorMessage}");
                    return false;
                }

                var catalog = result.Catalog;
                this._currentCatalog = catalog;
                MagnetIconRenderer.ClearGlyphCache();

                PluginLog.Info(
                    $"Loaded {catalog.Commands.Count} Magnet shortcut(s) across {catalog.Groups.Count} group(s) " +
                    $"from '{catalog.SourceDescription}' " +
                    $"(skipped {catalog.SkippedWithoutShortcutCount} without shortcut, {catalog.SkippedInvalidCount} invalid).");

                PluginLog.Debug(() =>
                    $"Groups: {String.Join(", ", catalog.Groups.Select(g => $"{MagnetConstants.GetAxisName(g.Axis)}/{g.Name}({g.Commands.Count})"))}");

                this.RaiseCatalogChanged(catalog);
                return true;
            }
        }

        public void ReloadAsync()
        {
            if (this._disposed)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    this.Reload();
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Unexpected error during asynchronous Magnet shortcut reload.");
                }
            });
        }

        public Boolean TryGetCommand(String commandId, out MagnetCommand? command)
        {
            if (String.IsNullOrWhiteSpace(commandId))
            {
                command = null;
                return false;
            }

            return this._currentCatalog.ById.TryGetValue(commandId, out command);
        }

        public Boolean TryExecuteCommand(String commandId)
        {
            if (String.IsNullOrWhiteSpace(commandId))
            {
                PluginLog.Warning("Cannot execute Magnet command: empty command ID.");
                return false;
            }

            if (!this._currentCatalog.ById.TryGetValue(commandId, out var command))
            {
                PluginLog.Warning($"Magnet command '{commandId}' was not found in the active catalog.");
                return false;
            }

            var shortcut = command.Shortcut;
            try
            {
                PluginLog.Debug(() =>
                    $"Executing Magnet command '{command.DisplayName}' ({command.Id}): " +
                    $"{shortcut.DisplayShortcut} -> {shortcut.ModifierKey}+{shortcut.VirtualKeyCode} " +
                    $"(carbon key={shortcut.CarbonKeyCode}, mods={shortcut.CarbonModifiers}).");

                this._dispatcher.SendKeyboardShortcut(shortcut.VirtualKeyCode, shortcut.ModifierKey);
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Failed to dispatch shortcut {shortcut.DisplayShortcut} for Magnet command '{command.DisplayName}'.");
                return false;
            }
        }

        public void Dispose()
        {
            lock (this._syncRoot)
            {
                if (this._disposed)
                {
                    return;
                }

                this._disposed = true;
                this.DisposeWatcherLocked();

                try
                {
                    this._disposeCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Already disposed.
                }

                this._disposeCts.Dispose();
            }
        }

        private CancellationTokenSource? TryCreateLinkedReloadTokenSource(CancellationToken externalToken)
        {
            lock (this._syncRoot)
            {
                if (this._disposed)
                {
                    return null;
                }

                return CancellationTokenSource.CreateLinkedTokenSource(externalToken, this._disposeCts.Token);
            }
        }

        private void OnPreferenceFileEvent(Object sender, FileSystemEventArgs e)
        {
            if (this.IsTargetFile(e.Name))
            {
                this.ScheduleDebouncedReload();
            }
        }

        private void OnPreferenceFileRenamed(Object sender, RenamedEventArgs e)
        {
            if (this.IsTargetFile(e.Name) || this.IsTargetFile(e.OldName))
            {
                this.ScheduleDebouncedReload();
            }
        }

        private void OnWatcherError(Object sender, ErrorEventArgs e)
        {
            PluginLog.Warning(e.GetException(), "Magnet preferences FileSystemWatcher reported an error.");
        }

        private Boolean IsTargetFile(String? name)
        {
            return !String.IsNullOrEmpty(name)
                && String.Equals(name, this._loader.PreferencesFileName, StringComparison.OrdinalIgnoreCase);
        }

        private void ScheduleDebouncedReload()
        {
            lock (this._syncRoot)
            {
                if (this._disposed || this._debounceTimer is null)
                {
                    return;
                }

                this._debounceTimer.Change(ReloadDebounceMs, Timeout.Infinite);
            }
        }

        private void OnDebounceElapsed(Object? state)
        {
            try
            {
                PluginLog.Debug("Magnet preferences change detected; reloading shortcuts.");
                this.Reload();
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Unhandled error during debounced Magnet shortcut reload.");
            }
        }

        private void RaiseCatalogChanged(MagnetCatalog catalog)
        {
            var handlers = this.CatalogChanged;
            if (handlers is null)
            {
                return;
            }

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((EventHandler<MagnetCatalog>)handler)(this, catalog);
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Unhandled exception in MagnetService.CatalogChanged subscriber.");
                }
            }
        }

        private void DisposeWatcherLocked()
        {
            if (this._watcher is not null)
            {
                this._watcher.EnableRaisingEvents = false;
                this._watcher.Changed -= this.OnPreferenceFileEvent;
                this._watcher.Created -= this.OnPreferenceFileEvent;
                this._watcher.Renamed -= this.OnPreferenceFileRenamed;
                this._watcher.Error -= this.OnWatcherError;
                this._watcher.Dispose();
                this._watcher = null;
            }

            if (this._debounceTimer is not null)
            {
                this._debounceTimer.Dispose();
                this._debounceTimer = null;
            }
        }
    }
}
