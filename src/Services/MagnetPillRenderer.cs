namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using Loupedeck.MagnetPlugin.Models;

    internal enum MagnetPillPalette
    {
        /// <summary>Muted slate-blue pill with vibrant Magnet blue active region (for dark key backgrounds).</summary>
        Default,

        /// <summary>Deep blue pill with crisp white active region (for Magnet blue folder key backgrounds).</summary>
        OnBlue,
    }

    /// <summary>
    /// Renders anti-aliased Magnet-style rounded-pill tiling glyphs directly to RGBA PNG bytes
    /// without external graphics dependencies.
    /// </summary>
    internal static class MagnetPillRenderer
    {
        public const Int32 MinDimension = 8;
        public const Int32 MaxDimension = 512;

        private const Int32 BytesPerPixel = 4;
        private const Double OuterRadiusRatio = 0.22;
        private const Double MinOuterRadius = 3.0;
        private const Double InnerRadiusRatio = 0.11;
        private const Double MinInnerRadius = 1.5;
        private const Double SpecialInnerRadiusRatio = 0.12;
        private const Double CenteredInnerRadiusRatio = 0.13;
        private const Double MinSpecialInnerRadius = 2.0;
        private const Double MinTilePixelSize = 4.0;
        private const Double FlushEdgePaddingExtra = 2.0;
        private const Double FlushEdgeEpsilon = 0.01;
        private const Double MaxCornerRadiusFraction = 0.45;

        // Proportional layout coordinates for special-type Magnet glyphs.
        private const Double ChevronRightTipRatio = 0.78;
        private const Double ChevronLeftTipRatio = 0.22;
        private const Double ChevronRightShoulderRatio = 0.46;
        private const Double ChevronLeftShoulderRatio = 0.54;
        private const Double CenterPadXRatio = 0.22;
        private const Double CenterPadYRatio = 0.20;
        private const Double RestorePadXRatio = 0.12;
        private const Double RestorePadYRatio = 0.14;
        private const Double RestoreRightRatio = 0.68;
        private const Double RestoreTopRatio = 0.30;
        private const Double StayOnTopBackLeftRatio = 0.10;
        private const Double StayOnTopBackTopRatio = 0.14;
        private const Double StayOnTopBackRightRatio = 0.66;
        private const Double StayOnTopBackBottomRatio = 0.72;
        private const Double StayOnTopFrontLeftRatio = 0.32;
        private const Double StayOnTopFrontTopRatio = 0.28;
        private const Double StayOnTopFrontRightRatio = 0.90;
        private const Double StayOnTopFrontBottomRatio = 0.86;

        private const Byte PngBitDepth = 8;
        private const Byte PngColorTypeRgba = 6;
        private const Int32 PngIhdrLength = 13;
        private const UInt32 CrcInitial = 0xFFFFFFFFu;
        private const UInt32 CrcPolynomial = 0xEDB88320u;
        private const Int32 CrcTableSize = 256;

        // Default dark-background palette sampled from Magnet 3.0.7's dark-mode sidebar icon language.
        private static readonly PaletteColors DefaultPalette = new(
            PillBase: new Rgba(35, 84, 138, 255),
            Active: new Rgba(MagnetConstants.MagnetBlueR, MagnetConstants.MagnetBlueG, MagnetConstants.MagnetBlueB, 255),
            Secondary: new Rgba(24, 104, 196, 255));

        // High-contrast palette for pills drawn on top of a vibrant Magnet blue (#0A84FF) folder key background.
        private static readonly PaletteColors OnBluePalette = new(
            PillBase: new Rgba(7, 87, 178, 255),
            Active: new Rgba(255, 255, 255, 255),
            Secondary: new Rgba(140, 196, 255, 255));

        private static readonly UInt32[] CrcTable = BuildCrcTable();

        internal static ReadOnlySpan<Byte> PngHeaderSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        public static Byte[] RenderCommandGlyphPng(
            MagnetCommand command,
            Int32 width,
            Int32 height,
            MagnetPillPalette palette = MagnetPillPalette.Default)
        {
            ArgumentNullException.ThrowIfNull(command);
            ValidateDimensions(width, height);

            var colors = palette == MagnetPillPalette.OnBlue ? OnBluePalette : DefaultPalette;
            var pixels = new Byte[width * height * BytesPerPixel];
            var outerRadius = Math.Max(MinOuterRadius, Math.Min(width, height) * OuterRadiusRatio);

            if (command.TargetRects.Count > 0)
            {
                RenderGeometricPill(pixels, width, height, outerRadius, colors, command.TargetRects, command.GridWidth, command.GridHeight);
            }
            else
            {
                RenderSpecialPill(pixels, width, height, outerRadius, colors, command.SpecialType);
            }

            return EncodeRgbaPng(pixels, width, height);
        }

        private static void RenderGeometricPill(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            PaletteColors colors,
            IReadOnlyList<MagnetRect> segments,
            Double gridWidth,
            Double gridHeight)
        {
            var innerRadius = Math.Max(MinInnerRadius, Math.Min(width, height) * InnerRadiusRatio);
            var safeGridW = gridWidth > 0 ? gridWidth : MagnetConstants.HorizontalGridWidth;
            var safeGridH = gridHeight > 0 ? gridHeight : MagnetConstants.HorizontalGridHeight;

            var pixelRects = new List<(Double Left, Double Top, Double Right, Double Bottom)>(segments.Count);
            foreach (var seg in segments)
            {
                var left = (seg.X / safeGridW) * width;
                var top = (seg.Y / safeGridH) * height;
                var right = ((seg.X + seg.Width) / safeGridW) * width;
                var bottom = ((seg.Y + seg.Height) / safeGridH) * height;

                // Ensure even tiny custom tiles (like Mini) remain clearly visible.
                if (right - left < MinTilePixelSize)
                {
                    var mid = (left + right) * 0.5;
                    left = mid - (MinTilePixelSize * 0.5);
                    right = mid + (MinTilePixelSize * 0.5);
                }

                if (bottom - top < MinTilePixelSize)
                {
                    var mid = (top + bottom) * 0.5;
                    top = mid - (MinTilePixelSize * 0.5);
                    bottom = mid + (MinTilePixelSize * 0.5);
                }

                // Extend flush edges past the outer pill boundary so the outer pill's SDF cleanly clips
                // them into matching rounded corners (matching Magnet's sidebar icon style).
                var pad = innerRadius + FlushEdgePaddingExtra;
                if (seg.X <= FlushEdgeEpsilon)
                {
                    left -= pad;
                }

                if (seg.Y <= FlushEdgeEpsilon)
                {
                    top -= pad;
                }

                if (seg.X + seg.Width >= safeGridW - FlushEdgeEpsilon)
                {
                    right += pad;
                }

                if (seg.Y + seg.Height >= safeGridH - FlushEdgeEpsilon)
                {
                    bottom += pad;
                }

                pixelRects.Add((left, top, right, bottom));
            }

            RenderPillWithMask(pixels, width, height, outerRadius, colors, (px, py) =>
            {
                var bestSdf = Double.PositiveInfinity;
                foreach (var r in pixelRects)
                {
                    var radius = Math.Min(
                        innerRadius,
                        Math.Min((r.Right - r.Left) * MaxCornerRadiusFraction, (r.Bottom - r.Top) * MaxCornerRadiusFraction));
                    var d = RoundedRectSdf(px, py, r.Left, r.Top, r.Right, r.Bottom, radius);
                    if (d < bestSdf)
                    {
                        bestSdf = d;
                    }
                }

                return CoverageFromSdf(bestSdf);
            });
        }

        private static void RenderSpecialPill(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            PaletteColors colors,
            String? specialType)
        {
            if (String.Equals(specialType, MagnetConstants.SpecialNextDisplay, StringComparison.OrdinalIgnoreCase))
            {
                RenderDisplayChevronPill(pixels, width, height, outerRadius, colors, pointRight: true);
            }
            else if (String.Equals(specialType, MagnetConstants.SpecialPreviousDisplay, StringComparison.OrdinalIgnoreCase))
            {
                RenderDisplayChevronPill(pixels, width, height, outerRadius, colors, pointRight: false);
            }
            else if (String.Equals(specialType, MagnetConstants.SpecialRestore, StringComparison.OrdinalIgnoreCase))
            {
                RenderRestorePill(pixels, width, height, outerRadius, colors);
            }
            else if (String.Equals(specialType, MagnetConstants.SpecialStayOnTop, StringComparison.OrdinalIgnoreCase))
            {
                RenderStayOnTopPill(pixels, width, height, outerRadius, colors);
            }
            else
            {
                // SpecialCenter and any unrecognized special type default to the centered window glyph.
                RenderCenteredWindowPill(pixels, width, height, outerRadius, colors);
            }
        }

        /// <summary>
        /// Draws Magnet's exact Next/Previous Display sidebar glyph: a rounded display pill where
        /// the active region forms a bold directional arrow pointing right or left.
        /// </summary>
        private static void RenderDisplayChevronPill(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            PaletteColors colors,
            Boolean pointRight)
        {
            var midY = height * 0.5;
            var tipX = pointRight ? width * ChevronRightTipRatio : width * ChevronLeftTipRatio;
            var shoulderX = pointRight ? width * ChevronRightShoulderRatio : width * ChevronLeftShoulderRatio;
            var slope = (tipX - shoulderX) / midY; // positive for right, negative for left
            var invLen = 1.0 / Math.Sqrt(1.0 + (slope * slope));

            RenderPillWithMask(pixels, width, height, outerRadius, colors, (px, py) =>
            {
                var dy = Math.Abs(py - midY);
                var edgeX = tipX - (slope * dy);
                var sdf = pointRight ? (px - edgeX) * invLen : (edgeX - px) * invLen;
                return CoverageFromSdf(sdf);
            });
        }

        private static void RenderCenteredWindowPill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius, PaletteColors colors)
        {
            var padX = width * CenterPadXRatio;
            var padY = height * CenterPadYRatio;
            var innerRadius = Math.Max(MinSpecialInnerRadius, Math.Min(width, height) * CenteredInnerRadiusRatio);

            RenderPillWithMask(pixels, width, height, outerRadius, colors, (px, py) =>
            {
                var d = RoundedRectSdf(px, py, padX, padY, width - padX, height - padY, innerRadius);
                return CoverageFromSdf(d);
            });
        }

        private static void RenderRestorePill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius, PaletteColors colors)
        {
            // Active inner window resting in lower-left over muted full-screen pill.
            var innerRadius = Math.Max(MinSpecialInnerRadius, Math.Min(width, height) * SpecialInnerRadiusRatio);
            var padX = width * RestorePadXRatio;
            var padY = height * RestorePadYRatio;
            var right = width * RestoreRightRatio;
            var top = height * RestoreTopRatio;

            RenderPillWithMask(pixels, width, height, outerRadius, colors, (px, py) =>
            {
                var d = RoundedRectSdf(px, py, padX, top, right, height - padY, innerRadius);
                return CoverageFromSdf(d);
            });
        }

        private static void RenderStayOnTopPill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius, PaletteColors colors)
        {
            var innerRadius = Math.Max(MinSpecialInnerRadius, Math.Min(width, height) * SpecialInnerRadiusRatio);
            ForEachPillPixel(width, height, outerRadius, (x, y, px, py, outerAlpha) =>
            {
                var backCov = CoverageFromSdf(RoundedRectSdf(
                    px,
                    py,
                    width * StayOnTopBackLeftRatio,
                    height * StayOnTopBackTopRatio,
                    width * StayOnTopBackRightRatio,
                    height * StayOnTopBackBottomRatio,
                    innerRadius));
                var frontCov = CoverageFromSdf(RoundedRectSdf(
                    px,
                    py,
                    width * StayOnTopFrontLeftRatio,
                    height * StayOnTopFrontTopRatio,
                    width * StayOnTopFrontRightRatio,
                    height * StayOnTopFrontBottomRatio,
                    innerRadius));

                var color = Lerp(colors.PillBase, colors.Secondary, backCov);
                color = Lerp(color, colors.Active, frontCov);
                WritePixel(pixels, width, x, y, color.WithAlpha((Byte)Math.Round(outerAlpha * 255.0)));
            });
        }

        private static void RenderPillWithMask(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            PaletteColors colors,
            Func<Double, Double, Double> activeCoverage)
        {
            ForEachPillPixel(width, height, outerRadius, (x, y, px, py, outerAlpha) =>
            {
                var cov = activeCoverage(px, py);
                var color = Lerp(colors.PillBase, colors.Active, cov);
                WritePixel(pixels, width, x, y, color.WithAlpha((Byte)Math.Round(outerAlpha * 255.0)));
            });
        }

        private static void ForEachPillPixel(
            Int32 width,
            Int32 height,
            Double outerRadius,
            Action<Int32, Int32, Double, Double, Double> visit)
        {
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var px = x + 0.5;
                    var py = y + 0.5;
                    var outerAlpha = CoverageFromSdf(RoundedRectSdf(px, py, 0.5, 0.5, width - 0.5, height - 0.5, outerRadius));
                    if (outerAlpha > 0.0)
                    {
                        visit(x, y, px, py, outerAlpha);
                    }
                }
            }
        }

        private static Double RoundedRectSdf(
            Double px,
            Double py,
            Double left,
            Double top,
            Double right,
            Double bottom,
            Double radius)
        {
            var cx = (left + right) * 0.5;
            var cy = (top + bottom) * 0.5;
            var halfW = Math.Max(0.0, (right - left) * 0.5);
            var halfH = Math.Max(0.0, (bottom - top) * 0.5);
            var r = Math.Min(radius, Math.Min(halfW, halfH));

            var qx = Math.Abs(px - cx) - (halfW - r);
            var qy = Math.Abs(py - cy) - (halfH - r);

            var outX = Math.Max(qx, 0.0);
            var outY = Math.Max(qy, 0.0);
            var outside = Math.Sqrt((outX * outX) + (outY * outY));
            var inside = Math.Min(Math.Max(qx, qy), 0.0);
            return outside + inside - r;
        }

        private static Double CoverageFromSdf(Double sdf) => Clamp01(0.5 - sdf);

        private static Double Clamp01(Double value) => Math.Clamp(value, 0.0, 1.0);

        private static Rgba Lerp(Rgba a, Rgba b, Double t)
        {
            t = Clamp01(t);
            return new Rgba(
                (Byte)Math.Round(a.R + ((b.R - a.R) * t)),
                (Byte)Math.Round(a.G + ((b.G - a.G) * t)),
                (Byte)Math.Round(a.B + ((b.B - a.B) * t)),
                (Byte)Math.Round(a.A + ((b.A - a.A) * t)));
        }

        private static void WritePixel(Byte[] pixels, Int32 width, Int32 x, Int32 y, Rgba color)
        {
            var idx = (y * width + x) * BytesPerPixel;
            pixels[idx] = color.R;
            pixels[idx + 1] = color.G;
            pixels[idx + 2] = color.B;
            pixels[idx + 3] = color.A;
        }

        private static void ValidateDimensions(Int32 width, Int32 height)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, MinDimension);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxDimension);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, MinDimension);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxDimension);
        }

        private static Byte[] EncodeRgbaPng(Byte[] rgba, Int32 width, Int32 height)
        {
            using var output = new MemoryStream();
            output.Write(PngHeaderSignature);

            Span<Byte> ihdr = stackalloc Byte[PngIhdrLength];
            BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.Slice(4, 4), height);
            ihdr[8] = PngBitDepth;
            ihdr[9] = PngColorTypeRgba;
            ihdr[10] = 0;
            ihdr[11] = 0;
            ihdr[12] = 0;
            WriteChunk(output, "IHDR"u8, ihdr);

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                var rowBytes = width * BytesPerPixel;
                var row = new Byte[rowBytes + 1];
                row[0] = 0; // filter type None
                for (var y = 0; y < height; y++)
                {
                    Buffer.BlockCopy(rgba, y * rowBytes, row, 1, rowBytes);
                    zlib.Write(row, 0, row.Length);
                }
            }

            var idatSpan = compressed.TryGetBuffer(out var buffer)
                ? buffer.AsSpan()
                : compressed.ToArray().AsSpan();
            WriteChunk(output, "IDAT"u8, idatSpan);
            WriteChunk(output, "IEND"u8, ReadOnlySpan<Byte>.Empty);
            return output.ToArray();
        }

        private static void WriteChunk(Stream stream, ReadOnlySpan<Byte> chunkType, ReadOnlySpan<Byte> data)
        {
            Span<Byte> lenBytes = stackalloc Byte[4];
            BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
            stream.Write(lenBytes);
            stream.Write(chunkType);
            if (!data.IsEmpty)
            {
                stream.Write(data);
            }

            var crc = ComputeCrc(chunkType, data);
            Span<Byte> crcBytes = stackalloc Byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
            stream.Write(crcBytes);
        }

        internal static UInt32 ComputeCrc(ReadOnlySpan<Byte> chunkType, ReadOnlySpan<Byte> data)
        {
            var crc = CrcInitial;
            foreach (var b in chunkType)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            foreach (var b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ CrcInitial;
        }

        private static UInt32[] BuildCrcTable()
        {
            var table = new UInt32[CrcTableSize];
            for (UInt32 n = 0; n < CrcTableSize; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? CrcPolynomial ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }

        private readonly record struct PaletteColors(Rgba PillBase, Rgba Active, Rgba Secondary);

        private readonly record struct Rgba(Byte R, Byte G, Byte B, Byte A)
        {
            public Rgba WithAlpha(Byte alpha) => new(this.R, this.G, this.B, alpha);
        }
    }
}
