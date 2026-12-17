namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Collections.Concurrent;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using Loupedeck.MagnetPlugin.Helpers;
    using Loupedeck.MagnetPlugin.Models;

    internal enum MagnetIconSurface
    {
        /// <summary>Transparent background controlled by <c>metadata/DefaultIconTemplate.ict</c>.</summary>
        Default,

        /// <summary>Full-bleed Magnet blue (<c>#0A84FF</c>) background for keys inside <c>MagnetFolder</c>.</summary>
        FolderBlue,
    }

    /// <summary>
    /// Renders full-bleed LCD key bitmaps (icon + label or plain text) so Options+ does not draw
    /// a second caption underneath.
    /// </summary>
    internal static class MagnetIconRenderer
    {
        private const String MagnetAppIconResource = "magnet-app-icon.png";
        private const String RefreshIconResource = "refresh.png";

        private const Double GlyphCenterYRatio = 0.36;
        private const Double RefreshIconSizeRatio = 0.44;
        private const Double RefreshIconTopRatio = 0.11;
        private const Int32 MinRefreshIconSize = 22;
        private const Int32 MinFallbackArcRadius = 7;
        private const Int32 FallbackArcRadiusDivisor = 6;
        private const Int32 FallbackArcStartAngle = -45;
        private const Int32 FallbackArcSweepAngle = 290;
        private const Int32 MinFallbackArcStroke = 2;
        private const Int32 FallbackArcStrokeDivisor = 28;

        private const Int32 MinUpChevronArm = 8;
        private const Int32 UpChevronArmDivisor = 6;
        private const Int32 MinUpChevronStroke = 3;
        private const Int32 UpChevronStrokeDivisor = 22;

        private const Int32 MinManageGridSize = 16;
        private const Double ManageGridSizeRatio = 0.34;
        private const Int32 MinManageGridGap = 3;
        private const Int32 ManageGridGapDivisor = 6;
        private const Int32 MinManageGridCell = 6;
        private const Double ManageGridTopRatio = 0.14;

        private const Double PortraitPillHeightRatio = 0.48;
        private const Double PortraitPillAspectRatio = 0.62;
        private const Double PortraitPillTopRatio = 0.08;
        private const Int32 MinPortraitPillHeight = 20;
        private const Int32 MinPortraitPillWidth = 14;

        private const Double LandscapePillWidthRatio = 0.72;
        private const Double LandscapePillHeightRatio = 0.43;
        private const Double LandscapePillTopRatio = 0.12;
        private const Int32 MinLandscapePillWidth = 28;
        private const Int32 MinLandscapePillHeight = 18;

        private const Int32 MinPadding = 4;
        private const Int32 TextPaddingDivisor = 20;
        private const Double AxisFontHeightRatio = 0.20;
        private const Double GroupFontHeightRatio = 0.25;
        private const Double TextMaxFontHeightRatio = 0.23;
        private const Double TextApproxCharWidthRatio = 0.52;
        private const Double TextLineHeightRatio = 1.12;
        private const Int32 MinTextFontSize = 10;
        private const Int32 MaxTextFontSize = 36;
        private const Double NavActionLabelTopRatio = 0.53;
        private const Double BackLabelFontHeightRatio = 0.215;
        private const Double RefreshLabelFontHeightRatio = 0.19;
        private const Double BottomLabelTopRatio = 0.60;
        private const Double BottomLabelFontHeightRatio = 0.165;
        private const Int32 MinBottomLabelFontSize = 9;
        private const Int32 MaxBottomLabelFontSize = 26;
        private const Int32 MinBottomLabelHeight = 16;
        private const Int32 MinBottomLabelPadX = 3;
        private const Int32 BottomLabelMargin = 2;

        private static readonly BitmapColor FolderBackgroundColor = new(
            MagnetConstants.MagnetBlueR,
            MagnetConstants.MagnetBlueG,
            MagnetConstants.MagnetBlueB);

        private static readonly Lock ResourceLock = new();
        private static readonly ConcurrentDictionary<String, Byte[]> GlyphPngCache = new(StringComparer.Ordinal);
        private static BitmapImage? _magnetAppIcon;
        private static Boolean _magnetAppIconLoaded;
        private static BitmapImage? _refreshIcon;
        private static Boolean _refreshIconLoaded;

        public static void ClearGlyphCache() => GlyphPngCache.Clear();

        public static BitmapImage RenderCommandIcon(
            MagnetCommand command,
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default)
        {
            ArgumentNullException.ThrowIfNull(command);

            var palette = surface == MagnetIconSurface.FolderBlue
                ? MagnetPillPalette.OnBlue
                : MagnetPillPalette.Default;

            return RenderCanvas(imageSize, surface, (builder, w, h) =>
            {
                var frame = GetPillFrame(w, h, portrait: command.GridHeight > command.GridWidth);
                var cacheKey = BuildCommandGlyphCacheKey(command, frame, palette);
                var glyphPng = GlyphPngCache.GetOrAdd(
                    cacheKey,
                    _ => MagnetPillRenderer.RenderCommandGlyphPng(command, frame.Width, frame.Height, palette));

                builder.DrawImage(BitmapImage.FromArray(glyphPng), frame.X, frame.Y);
                DrawBottomLabel(builder, w, h, command.DisplayName);
            });
        }

        public static BitmapImage RenderFolderButtonIcon(PluginImageSize imageSize)
        {
            var icon = LoadEmbeddedImage(MagnetAppIconResource, ref _magnetAppIcon, ref _magnetAppIconLoaded);
            if (icon is null)
            {
                return RenderTextIcon(MagnetConstants.PluginDisplayName, imageSize);
            }

            return RenderCanvas(imageSize, MagnetIconSurface.Default, (builder, w, h) => builder.DrawImage(icon, 0, 0, w, h));
        }

        public static BitmapImage RenderUpIcon(
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default)
        {
            return RenderCanvas(imageSize, surface, (builder, w, h) =>
            {
                var cx = w / 2;
                var cy = (Int32)(h * GlyphCenterYRatio);
                var arm = Math.Max(MinUpChevronArm, w / UpChevronArmDivisor);
                var stroke = Math.Max(MinUpChevronStroke, w / UpChevronStrokeDivisor);

                builder.DrawLine(cx - arm, cy + (arm / 2), cx, cy - (arm / 2), BitmapColor.White, stroke);
                builder.DrawLine(cx, cy - (arm / 2), cx + arm, cy + (arm / 2), BitmapColor.White, stroke);

                DrawBottomLabel(builder, w, h, MagnetConstants.LabelBack, NavActionLabelTopRatio, BackLabelFontHeightRatio);
            });
        }

        public static BitmapImage RenderTextIcon(
            String text,
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default)
        {
            return RenderCanvas(imageSize, surface, (builder, w, h) =>
            {
                var pad = Math.Max(MinPadding, w / TextPaddingDivisor);
                var usableW = Math.Max(1, w - (pad * 2));
                var usableH = Math.Max(1, h - (pad * 2));
                var (formattedText, fontSize) = FormatTextAndSize(text, usableW, h);
                var lineHeight = (Int32)Math.Round(fontSize * TextLineHeightRatio);
                builder.DrawText(formattedText, pad, pad, usableW, usableH, BitmapColor.White, fontSize, lineHeight);
            });
        }

        internal static (String Text, Int32 FontSize) FormatTextAndSize(String? text, Int32 usableWidth, Int32 canvasHeight)
        {
            var raw = text ?? String.Empty;

            // Keep sibling axis labels ("Horizontal" and "Vertical") at one consistent font size.
            if (MagnetConstants.TryParseAxisName(raw, out _))
            {
                var axisSize = Math.Clamp(
                    (Int32)Math.Round(canvasHeight * AxisFontHeightRatio),
                    MinTextFontSize,
                    MaxTextFontSize);
                return (raw, axisSize);
            }

            // Stack "Group N" onto two lines so every group button ("Group 1".."Group 9") has identical geometry.
            if (raw.StartsWith(MagnetConstants.GroupNamePrefix, StringComparison.Ordinal)
                && raw.Length > MagnetConstants.GroupNamePrefix.Length)
            {
                var numberPart = raw[MagnetConstants.GroupNamePrefix.Length..].Trim();
                var stacked = $"{MagnetConstants.GroupNamePrefix.TrimEnd()}\n{numberPart}";
                var groupSize = ComputeFittedFontSize(
                    stacked,
                    usableWidth,
                    (Int32)Math.Round(canvasHeight * GroupFontHeightRatio),
                    MinTextFontSize,
                    MaxTextFontSize);
                return (stacked, groupSize);
            }

            var defaultSize = ComputeFittedFontSize(
                raw,
                usableWidth,
                (Int32)Math.Round(canvasHeight * TextMaxFontHeightRatio),
                MinTextFontSize,
                MaxTextFontSize);
            return (raw, defaultSize);
        }

        internal static Int32 ComputeFittedFontSize(
            String? text,
            Int32 usableWidth,
            Int32 preferredSize,
            Int32 minSize,
            Int32 maxSize)
        {
            var clampedPreferred = Math.Clamp(preferredSize, minSize, maxSize);
            if (String.IsNullOrWhiteSpace(text))
            {
                return clampedPreferred;
            }

            var maxWordLength = 0;
            var currentWordLength = 0;
            foreach (var ch in text)
            {
                if (Char.IsWhiteSpace(ch))
                {
                    currentWordLength = 0;
                }
                else
                {
                    currentWordLength++;
                    if (currentWordLength > maxWordLength)
                    {
                        maxWordLength = currentWordLength;
                    }
                }
            }

            if (maxWordLength == 0)
            {
                return clampedPreferred;
            }

            var maxByWordWidth = (Int32)Math.Floor(usableWidth / (maxWordLength * TextApproxCharWidthRatio));
            return Math.Clamp(Math.Min(clampedPreferred, maxByWordWidth), minSize, maxSize);
        }

        public static BitmapImage RenderMissingIcon(
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default) =>
            RenderTextIcon(MagnetConstants.LabelMissing, imageSize, surface);

        public static BitmapImage RenderRefreshIcon(
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default)
        {
            return RenderCanvas(imageSize, surface, (builder, w, h) =>
            {
                var icon = LoadEmbeddedImage(RefreshIconResource, ref _refreshIcon, ref _refreshIconLoaded);
                if (icon is not null)
                {
                    var size = Math.Max(MinRefreshIconSize, (Int32)(Math.Min(w, h) * RefreshIconSizeRatio));
                    var x = (w - size) / 2;
                    var y = Math.Max(MinPadding, (Int32)(h * RefreshIconTopRatio));
                    builder.DrawImage(icon, x, y, size, size);
                }
                else
                {
                    var cx = w / 2;
                    var cy = (Int32)(h * GlyphCenterYRatio);
                    var radius = Math.Max(MinFallbackArcRadius, Math.Min(w, h) / FallbackArcRadiusDivisor);
                    builder.DrawArc(cx, cy, radius, FallbackArcStartAngle, FallbackArcSweepAngle, BitmapColor.White, Math.Max(MinFallbackArcStroke, w / FallbackArcStrokeDivisor));
                }

                DrawBottomLabel(builder, w, h, MagnetConstants.LabelRefresh, NavActionLabelTopRatio, RefreshLabelFontHeightRatio);
            });
        }

        public static BitmapImage RenderManageGroupsIcon(
            PluginImageSize imageSize,
            MagnetIconSurface surface = MagnetIconSurface.Default)
        {
            return RenderCanvas(imageSize, surface, (builder, w, h) =>
            {
                // Draw a 2x2 tile grid glyph representing group organization above the label.
                var gridSize = Math.Max(MinManageGridSize, (Int32)(Math.Min(w, h) * ManageGridSizeRatio));
                var gap = Math.Max(MinManageGridGap, gridSize / ManageGridGapDivisor);
                var cell = Math.Max(MinManageGridCell, (gridSize - gap) / 2);
                var total = (cell * 2) + gap;
                var startX = (w - total) / 2;
                var startY = Math.Max(MinPadding, (Int32)(h * ManageGridTopRatio));

                builder.FillRectangle(startX, startY, cell, cell, BitmapColor.White);
                builder.FillRectangle(startX + cell + gap, startY, cell, cell, BitmapColor.White);
                builder.FillRectangle(startX, startY + cell + gap, cell, cell, BitmapColor.White);
                builder.DrawRectangle(startX + cell + gap, startY + cell + gap, cell, cell, BitmapColor.White);

                DrawBottomLabel(builder, w, h, MagnetConstants.LabelManageGroups, NavActionLabelTopRatio, RefreshLabelFontHeightRatio);
            });
        }

        private static BitmapImage RenderCanvas(
            PluginImageSize imageSize,
            MagnetIconSurface surface,
            Action<BitmapBuilder, Int32, Int32> draw)
        {
            using var builder = new BitmapBuilder(imageSize);
            builder.Clear(surface == MagnetIconSurface.FolderBlue ? FolderBackgroundColor : BitmapColor.Transparent);
            draw(builder, builder.Width, builder.Height);
            return builder.ToImage();
        }

        private static String BuildCommandGlyphCacheKey(MagnetCommand command, PillFrame frame, MagnetPillPalette palette)
        {
            // Key on rendered geometry/type and palette (not just command.Id) so a concurrent render from a prior
            // catalog or a different surface cannot poison the cache for another view of the same command.
            var sb = new StringBuilder(72);
            sb.Append("cmd:")
                .Append((Int32)palette).Append(':')
                .Append(frame.Width).Append('x').Append(frame.Height)
                .Append('|').Append(command.GridWidth.ToString("R", CultureInfo.InvariantCulture))
                .Append('x').Append(command.GridHeight.ToString("R", CultureInfo.InvariantCulture))
                .Append('|').Append(command.SpecialType ?? String.Empty);

            foreach (var rect in command.TargetRects)
            {
                sb.Append('|')
                    .Append(rect.X.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(rect.Y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(rect.Width.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(rect.Height.ToString("R", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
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

        private static PillFrame GetPillFrame(Int32 canvasW, Int32 canvasH, Boolean portrait)
        {
            if (portrait)
            {
                var fh = Math.Max(MinPortraitPillHeight, (Int32)(canvasH * PortraitPillHeightRatio));
                var fw = Math.Max(MinPortraitPillWidth, (Int32)(fh * PortraitPillAspectRatio));
                var fx = (canvasW - fw) / 2;
                var fy = Math.Max(MinPadding, (Int32)(canvasH * PortraitPillTopRatio));
                return new PillFrame(fx, fy, fw, fh);
            }

            var w = Math.Max(MinLandscapePillWidth, (Int32)(canvasW * LandscapePillWidthRatio));
            var h = Math.Max(MinLandscapePillHeight, (Int32)(canvasH * LandscapePillHeightRatio));
            var x = (canvasW - w) / 2;
            var y = Math.Max(MinPadding, (Int32)(canvasH * LandscapePillTopRatio));
            return new PillFrame(x, y, w, h);
        }

        private static void DrawBottomLabel(
            BitmapBuilder builder,
            Int32 canvasW,
            Int32 canvasH,
            String text,
            Double topRatio = BottomLabelTopRatio,
            Double fontHeightRatio = BottomLabelFontHeightRatio)
        {
            var padX = Math.Max(MinBottomLabelPadX, canvasW / TextPaddingDivisor);
            var usableW = Math.Max(1, canvasW - (padX * 2));
            var labelY = (Int32)(canvasH * topRatio);
            var labelH = Math.Max(MinBottomLabelHeight, canvasH - labelY - BottomLabelMargin);
            var fontSize = ComputeFittedFontSize(
                text,
                usableW,
                (Int32)Math.Round(canvasH * fontHeightRatio),
                MinBottomLabelFontSize,
                MaxBottomLabelFontSize);
            var lineHeight = (Int32)Math.Round(fontSize * TextLineHeightRatio);
            builder.DrawText(text, padX, labelY, usableW, labelH, BitmapColor.White, fontSize, lineHeight);
        }

        private readonly record struct PillFrame(Int32 X, Int32 Y, Int32 Width, Int32 Height);
    }
}
