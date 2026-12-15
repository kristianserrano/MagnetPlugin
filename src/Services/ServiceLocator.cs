namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Process-wide service registry for shared MagnetPlugin services with explicit test reset support.
    /// </summary>
    internal static class ServiceLocator
    {
        private static readonly Object SyncRoot = new();
        private static readonly Dictionary<Type, Object> Services = new();

        public static void RegisterMagnetService(IMagnetService service) => Register(service);

        public static IMagnetService? TryGetMagnetService() => TryGet<IMagnetService>();

        public static IMagnetService GetMagnetService() =>
            TryGet<IMagnetService>()
            ?? throw new InvalidOperationException("IMagnetService has not been registered in ServiceLocator.");

        public static void RegisterPluginEventService(IPluginEventService service) => Register(service);

        public static IPluginEventService? TryGetPluginEventService() => TryGet<IPluginEventService>();

        public static void Reset()
        {
            lock (SyncRoot)
            {
                Services.Clear();
            }
        }

        private static void Register<T>(T service) where T : class
        {
            ArgumentNullException.ThrowIfNull(service);
            lock (SyncRoot)
            {
                Services[typeof(T)] = service;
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
