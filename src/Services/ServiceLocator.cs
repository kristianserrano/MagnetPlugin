namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    /// <summary>
    /// Process-wide service registry for shared MagnetPlugin services with explicit test reset support.
    /// </summary>
    internal static class ServiceLocator
    {
        private static readonly Lock SyncRoot = new();
        private static readonly Dictionary<Type, Object> Services = [];

        /// <summary>
        /// Registers <paramref name="service"/> as the active <see cref="IMagnetService"/> and
        /// returns any previously registered instance so callers can dispose it on hot reload.
        /// </summary>
        public static IMagnetService? RegisterMagnetService(IMagnetService service) => Register(service);

        public static IMagnetService? TryGetMagnetService() => TryGet<IMagnetService>();

        public static IMagnetService GetMagnetService() =>
            TryGet<IMagnetService>()
            ?? throw new InvalidOperationException("IMagnetService has not been registered in ServiceLocator.");

        /// <summary>
        /// Unregisters <paramref name="service"/> only if it is still the active registered instance,
        /// preventing an older unloading plugin instance from clearing a newer replacement's service.
        /// </summary>
        public static void UnregisterMagnetService(IMagnetService service)
        {
            ArgumentNullException.ThrowIfNull(service);
            lock (SyncRoot)
            {
                if (Services.TryGetValue(typeof(IMagnetService), out var existing)
                    && Object.ReferenceEquals(existing, service))
                {
                    Services.Remove(typeof(IMagnetService));
                }
            }
        }

        public static void Reset()
        {
            lock (SyncRoot)
            {
                Services.Clear();
            }
        }

        private static T? Register<T>(T service) where T : class
        {
            ArgumentNullException.ThrowIfNull(service);
            lock (SyncRoot)
            {
                var previous = Services.TryGetValue(typeof(T), out var existing) ? (T)existing : null;
                Services[typeof(T)] = service;
                return previous;
            }
        }

        private static T? TryGet<T>() where T : class
        {
            lock (SyncRoot)
            {
                return Services.TryGetValue(typeof(T), out var instance) ? (T)instance : null;
            }
        }
    }
}
