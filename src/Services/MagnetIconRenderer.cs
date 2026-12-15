namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Renders full-bleed LCD key bitmaps (icon + label on transparent background) so
    /// <c>metadata/DefaultIconTemplate.ict</c> controls the key background and foreground colors
    /// without Options+ drawing a second caption underneath.
    /// </summary>
    internal static class MagnetIconRenderer
    {
        private const String MagnetAppIconResource = "magnet-app-icon.png";
        private const String RefreshIconResource = "refresh.png";

        private static readonly Object ResourceLock = new();
        private static BitmapImage? _magnetAppIcon;
        private static Boolean _magnetAppIconLoaded;
        private static BitmapImage? _refreshIcon;
        private static Boolean _refreshIconLoaded;

        public static BitmapImage RenderCommandIcon(MagnetCommand command, PluginImageSize imageSize)
        {
            ArgumentNullException.ThrowIfNull(command);

            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var w = builder.Width;
            var h = builder.Height;
            var frame = GetPillFrame(w, h, portrait: command.Axis == MagnetAxis.Vertical);
            var glyphPng = MagnetPillRenderer.RenderCommandGlyphPng(command, frame.Width, frame.Height);
            builder.DrawImage(BitmapImage.FromArray(glyphPng), frame.X, frame.Y);

            DrawBottomLabel(builder, w, h, command.DisplayName);
            return builder.ToImage();
        }

        public static BitmapImage RenderCategoryIcon(String groupName, PluginImageSize imageSize)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var w = builder.Width;
            var h = builder.Height;
            var portrait = String.Equals(groupName, MagnetSettingsParser.GroupVertical, StringComparison.OrdinalIgnoreCase);
            var frame = GetPillFrame(w, h, portrait);
            var glyphPng = MagnetPillRenderer.RenderCategoryGlyphPng(groupName, frame.Width, frame.Height);
            builder.DrawImage(BitmapImage.FromArray(glyphPng), frame.X, frame.Y);

            DrawBottomLabel(builder, w, h, groupName);
            return builder.ToImage();
        }

        public static BitmapImage RenderFolderButtonIcon(PluginImageSize imageSize)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var w = builder.Width;
            var h = builder.Height;
            var icon = LoadEmbeddedImage(MagnetAppIconResource, ref _magnetAppIcon, ref _magnetAppIconLoaded);

            if (icon != null)
            {
                builder.DrawImage(icon, 0, 0, w, h);
            }
            else
            {
                var frame = GetPillFrame(w, h, portrait: false);
                var glyphPng = MagnetPillRenderer.RenderCategoryGlyphPng(MagnetSettingsParser.GroupHalves, frame.Width, frame.Height);
                builder.DrawImage(BitmapImage.FromArray(glyphPng), frame.X, frame.Y);
            }

            return builder.ToImage();
        }

        public static BitmapImage RenderUpIcon(PluginImageSize imageSize)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var w = builder.Width;
            var h = builder.Height;
            var cx = w / 2;
            var cy = (Int32)(h * 0.34);
            var arm = Math.Max(7, w / 7);
            var stroke = Math.Max(2, w / 26);

            builder.DrawLine(cx - arm, cy + (arm / 2), cx, cy - (arm / 2), BitmapColor.White, stroke);
            builder.DrawLine(cx, cy - (arm / 2), cx + arm, cy + (arm / 2), BitmapColor.White, stroke);

            DrawBottomLabel(builder, w, h, "Groups");
            return builder.ToImage();
        }

        public static BitmapImage RenderHeaderIcon(String title, PluginImageSize imageSize)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var pad = Math.Max(4, builder.Width / 12);
            builder.DrawText(title, pad, pad, builder.Width - (pad * 2), builder.Height - (pad * 2), BitmapColor.White);
            return builder.ToImage();
        }

        public static BitmapImage RenderMissingIcon(PluginImageSize imageSize) =>
            RenderHeaderIcon("Missing", imageSize);

        public static BitmapImage RenderRefreshIcon(PluginImageSize imageSize)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(BitmapColor.Transparent);

            var w = builder.Width;
            var h = builder.Height;
            var icon = LoadEmbeddedImage(RefreshIconResource, ref _refreshIcon, ref _refreshIconLoaded);

            if (icon != null)
            {
                var size = Math.Max(22, (Int32)(Math.Min(w, h) * 0.48));
                var x = (w - size) / 2;
                var y = Math.Max(4, (Int32)(h * 0.09));
                builder.DrawImage(icon, x, y, size, size);
            }
            else
            {
                var cx = w / 2;
                var cy = (Int32)(h * 0.34);
                var radius = Math.Max(7, Math.Min(w, h) / 6);
                builder.DrawArc(cx, cy, radius, -45, 290, BitmapColor.White, Math.Max(2, w / 28));
            }

            DrawBottomLabel(builder, w, h, "Refresh");
            return builder.ToImage();
        }

        private static BitmapImage? LoadEmbeddedImage(String fileName, ref BitmapImage? cache, ref Boolean loaded)
        {
            lock (ResourceLock)
            {
                if (loaded)
                {
                    return cache;
                }

                loaded = true;
                try
                {
                    cache = PluginResources.ReadImage(fileName);
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, $"Could not load embedded icon resource '{fileName}'; falling back to procedural glyph.");
                    cache = null;
                }

                return cache;
            }
        }

        private static (Int32 X, Int32 Y, Int32 Width, Int32 Height) GetPillFrame(Int32 canvasW, Int32 canvasH, Boolean portrait)
        {
            if (portrait)
            {
                var fh = Math.Max(20, (Int32)(canvasH * 0.48));
                var fw = Math.Max(14, (Int32)(fh * 0.62));
                var fx = (canvasW - fw) / 2;
                var fy = Math.Max(4, (Int32)(canvasH * 0.08));
                return (fx, fy, fw, fh);
            }

            var w = Math.Max(28, (Int32)(canvasW * 0.72));
            var h = Math.Max(18, (Int32)(canvasH * 0.43));
            var x = (canvasW - w) / 2;
            var y = Math.Max(4, (Int32)(canvasH * 0.12));
            return (x, y, w, h);
        }

        private static void DrawBottomLabel(BitmapBuilder builder, Int32 canvasW, Int32 canvasH, String text)
        {
            var padX = Math.Max(3, canvasW / 20);
            var labelY = (Int32)(canvasH * 0.60);
            var labelH = Math.Max(16, canvasH - labelY - 2);
            builder.DrawText(text, padX, labelY, canvasW - (padX * 2), labelH, BitmapColor.White);
        }
    }
}
