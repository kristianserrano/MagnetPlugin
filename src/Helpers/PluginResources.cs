namespace Loupedeck.MagnetPlugin.Helpers
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;

    /// <summary>
    /// Helper for loading embedded plugin resources using exact file-name boundary matching
    /// (avoids SDK suffix-match collisions where e.g. <c>cancel-foo.png</c> shadows <c>foo.png</c>).
    /// </summary>
    internal static class PluginResources
    {
        private static volatile Assembly? _assembly;

        public static void Init(Assembly assembly)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            PluginResources._assembly = assembly;
        }

        public static String FindFile(String fileName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

            var assembly = PluginResources._assembly
                ?? throw new InvalidOperationException("PluginResources.Init must be called before loading resources.");

            return FindFileInNames(assembly.GetManifestResourceNames(), fileName);
        }

        public static BitmapImage ReadImage(String fileName)
        {
            var assembly = PluginResources._assembly
                ?? throw new InvalidOperationException("PluginResources.Init must be called before loading resources.");

            return assembly.ReadImage(PluginResources.FindFile(fileName));
        }

        public static Byte[] ReadBinaryFile(String fileName)
        {
            var assembly = PluginResources._assembly
                ?? throw new InvalidOperationException("PluginResources.Init must be called before loading resources.");

            using var stream = assembly.GetManifestResourceStream(PluginResources.FindFile(fileName))
                ?? throw new FileNotFoundException($"Embedded resource '{fileName}' could not be opened.", fileName);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }

        internal static String FindFileInNames(IEnumerable<String> resourceNames, String fileName)
        {
            ArgumentNullException.ThrowIfNull(resourceNames);
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

            var suffix = "." + fileName;
            var match = resourceNames.FirstOrDefault(name =>
                String.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

            return match ?? throw new FileNotFoundException($"Embedded resource '{fileName}' was not found.", fileName);
        }
    }
}
