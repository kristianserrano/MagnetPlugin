namespace Loupedeck.MagnetPlugin.Helpers
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;

    /// <summary>
    /// Helper for loading embedded plugin resources using exact file-name boundary matching
    /// (avoids SDK suffix-match collisions where e.g. <c>cancel-foo.png</c> shadows <c>foo.png</c>).
    /// </summary>
    internal static class PluginResources
    {
        private static Assembly? _assembly;

        public static void Init(Assembly assembly)
        {
            assembly.CheckNullArgument(nameof(assembly));
            PluginResources._assembly = assembly;
        }

        public static String FindFile(String fileName)
        {
            if (String.IsNullOrWhiteSpace(fileName))
            {
                throw new ArgumentException("Resource file name cannot be empty.", nameof(fileName));
            }

            var assembly = PluginResources._assembly
                ?? throw new InvalidOperationException("PluginResources.Init must be called before loading resources.");

            var suffix = "." + fileName;
            var match = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(name =>
                    String.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

            return match ?? throw new FileNotFoundException($"Embedded resource '{fileName}' was not found.", fileName);
        }

        public static BitmapImage ReadImage(String fileName)
        {
            var assembly = PluginResources._assembly
                ?? throw new InvalidOperationException("PluginResources.Init must be called before loading resources.");

            return assembly.ReadImage(PluginResources.FindFile(fileName));
        }
    }
}
