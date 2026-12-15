namespace Loupedeck.MagnetPlugin.Services
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using Loupedeck.MagnetPlugin.Models;

    /// <summary>
    /// Renders anti-aliased Magnet-style rounded-pill tiling glyphs directly to RGBA PNG bytes
    /// (muted slate-blue rounded display pill + flush vibrant Magnet blue active region, matching
    /// Magnet 3.x's sidebar icon language without external graphics dependencies).
    /// </summary>
    internal static class MagnetPillRenderer
    {
        // Colors sampled from Magnet 3.0.7's dark-mode sidebar icon language.
        private static readonly Rgba PillBase = new(35, 84, 138, 255);      // #23548A muted slate-blue pill
        private static readonly Rgba ActiveBlue = new(10, 132, 255, 255);   // #0A84FF vibrant Magnet blue
        private static readonly Rgba SecondaryBlue = new(24, 104, 196, 255);
        private static readonly Rgba DividerTint = new(22, 48, 80, 255);

        private static readonly UInt32[] CrcTable = BuildCrcTable();

        public static Byte[] RenderCommandGlyphPng(MagnetCommand command, Int32 width, Int32 height)
        {
            ArgumentNullException.ThrowIfNull(command);
            ValidateDimensions(width, height);

            var pixels = new Byte[width * height * 4];
            var outerRadius = Math.Max(3.0, Math.Min(width, height) * 0.22);

            if (command.TargetRects.Count > 0)
            {
                RenderGeometricPill(pixels, width, height, outerRadius, command.TargetRects, command.GridWidth, command.GridHeight);
            }
            else
            {
                RenderSpecialPill(pixels, width, height, outerRadius, command.SpecialType);
            }

            return EncodeRgbaPng(pixels, width, height);
        }

        public static Byte[] RenderCategoryGlyphPng(String groupName, Int32 width, Int32 height)
        {
            ValidateDimensions(width, height);

            var pixels = new Byte[width * height * 4];
            var outerRadius = Math.Max(3.0, Math.Min(width, height) * 0.22);

            if (String.Equals(groupName, MagnetSettingsParser.GroupDisplays, StringComparison.OrdinalIgnoreCase))
            {
                RenderDisplayChevronPill(pixels, width, height, outerRadius, pointRight: true);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupHalves, StringComparison.OrdinalIgnoreCase))
            {
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(0, 0, 12, 12) }, 24, 12);
                DrawVerticalSeparator(pixels, width, height, outerRadius, 0.5);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupQuarters, StringComparison.OrdinalIgnoreCase))
            {
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(0, 0, 12, 6) }, 24, 12);
                DrawVerticalSeparator(pixels, width, height, outerRadius, 0.5);
                DrawHorizontalSeparator(pixels, width, height, outerRadius, 0.5);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupThirds, StringComparison.OrdinalIgnoreCase))
            {
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(0, 0, 8, 12) }, 24, 12);
                DrawVerticalSeparator(pixels, width, height, outerRadius, 1.0 / 3.0);
                DrawVerticalSeparator(pixels, width, height, outerRadius, 2.0 / 3.0);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupTwoThirds, StringComparison.OrdinalIgnoreCase))
            {
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(0, 0, 16, 12) }, 24, 12);
                DrawVerticalSeparator(pixels, width, height, outerRadius, 2.0 / 3.0);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupWindow, StringComparison.OrdinalIgnoreCase))
            {
                RenderCenteredWindowPill(pixels, width, height, outerRadius);
            }
            else if (String.Equals(groupName, MagnetSettingsParser.GroupVertical, StringComparison.OrdinalIgnoreCase))
            {
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(0, 0, 12, 12) }, 12, 24);
                DrawHorizontalSeparator(pixels, width, height, outerRadius, 0.5);
            }
            else
            {
                // Custom category: floating rounded window tile inside the Magnet pill
                RenderGeometricPill(pixels, width, height, outerRadius, new[] { new MagnetRect(6, 3, 12, 6) }, 24, 12);
            }

            return EncodeRgbaPng(pixels, width, height);
        }

        private static void RenderGeometricPill(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            IReadOnlyList<MagnetRect> segments,
            Double gridWidth,
            Double gridHeight)
        {
            var innerRadius = Math.Max(1.5, Math.Min(width, height) * 0.11);
            var safeGridW = gridWidth > 0 ? gridWidth : 24.0;
            var safeGridH = gridHeight > 0 ? gridHeight : 12.0;

            var pixelRects = new List<(Double Left, Double Top, Double Right, Double Bottom)>(segments.Count);
            foreach (var seg in segments)
            {
                var left = (seg.X / safeGridW) * width;
                var top = (seg.Y / safeGridH) * height;
                var right = ((seg.X + seg.Width) / safeGridW) * width;
                var bottom = ((seg.Y + seg.Height) / safeGridH) * height;

                // Ensure even tiny custom tiles (like Mini) remain clearly visible.
                if (right - left < 4.0)
                {
                    var mid = (left + right) * 0.5;
                    left = mid - 2.0;
                    right = mid + 2.0;
                }

                if (bottom - top < 4.0)
                {
                    var mid = (top + bottom) * 0.5;
                    top = mid - 2.0;
                    bottom = mid + 2.0;
                }

                // Extend flush edges past the outer pill boundary so the outer pill's SDF cleanly clips
                // them into matching rounded corners (matching Magnet's sidebar icon style).
                var pad = innerRadius + 2.0;
                if (seg.X <= 0.01)
                {
                    left -= pad;
                }

                if (seg.Y <= 0.01)
                {
                    top -= pad;
                }

                if (seg.X + seg.Width >= safeGridW - 0.01)
                {
                    right += pad;
                }

                if (seg.Y + seg.Height >= safeGridH - 0.01)
                {
                    bottom += pad;
                }

                pixelRects.Add((left, top, right, bottom));
            }

            RenderPillWithMask(pixels, width, height, outerRadius, (px, py) =>
            {
                var bestSdf = Double.PositiveInfinity;
                foreach (var r in pixelRects)
                {
                    var radius = Math.Min(innerRadius, Math.Min((r.Right - r.Left) * 0.45, (r.Bottom - r.Top) * 0.45));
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
            String? specialType)
        {
            if (String.Equals(specialType, "nextDisplay", StringComparison.OrdinalIgnoreCase))
            {
                RenderDisplayChevronPill(pixels, width, height, outerRadius, pointRight: true);
                return;
            }

            if (String.Equals(specialType, "previousDisplay", StringComparison.OrdinalIgnoreCase))
            {
                RenderDisplayChevronPill(pixels, width, height, outerRadius, pointRight: false);
                return;
            }

            if (String.Equals(specialType, "center", StringComparison.OrdinalIgnoreCase))
            {
                RenderCenteredWindowPill(pixels, width, height, outerRadius);
                return;
            }

            if (String.Equals(specialType, "restore", StringComparison.OrdinalIgnoreCase))
            {
                RenderRestorePill(pixels, width, height, outerRadius);
                return;
            }

            if (String.Equals(specialType, "stayOnTop", StringComparison.OrdinalIgnoreCase))
            {
                RenderStayOnTopPill(pixels, width, height, outerRadius);
                return;
            }

            RenderCenteredWindowPill(pixels, width, height, outerRadius);
        }

        /// <summary>
        /// Draws Magnet's exact Next/Previous Display sidebar glyph: a rounded display pill where
        /// the vibrant blue region forms a bold directional arrow pointing right or left.
        /// </summary>
        private static void RenderDisplayChevronPill(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            Boolean pointRight)
        {
            var midY = height * 0.5;
            var tipX = pointRight ? width * 0.78 : width * 0.22;
            var shoulderX = pointRight ? width * 0.46 : width * 0.54;
            var slope = (tipX - shoulderX) / midY; // positive for right, negative for left

            RenderPillWithMask(pixels, width, height, outerRadius, (px, py) =>
            {
                var dy = Math.Abs(py - midY);
                var edgeX = tipX - (slope * dy);
                // Signed distance to the angled chevron front (normalized by normal length).
                var invLen = 1.0 / Math.Sqrt(1.0 + (slope * slope));
                var sdf = pointRight ? (px - edgeX) * invLen : (edgeX - px) * invLen;
                return CoverageFromSdf(sdf);
            });
        }

        private static void RenderCenteredWindowPill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius)
        {
            var padX = width * 0.22;
            var padY = height * 0.20;
            var innerRadius = Math.Max(2.0, Math.Min(width, height) * 0.13);

            RenderPillWithMask(pixels, width, height, outerRadius, (px, py) =>
            {
                var d = RoundedRectSdf(px, py, padX, padY, width - padX, height - padY, innerRadius);
                return CoverageFromSdf(d);
            });
        }

        private static void RenderRestorePill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius)
        {
            // Vibrant blue inner window resting in lower-left over muted full-screen pill.
            var innerRadius = Math.Max(2.0, Math.Min(width, height) * 0.12);
            var padX = width * 0.12;
            var padY = height * 0.14;
            var right = width * 0.68;
            var top = height * 0.30;

            RenderPillWithMask(pixels, width, height, outerRadius, (px, py) =>
            {
                var d = RoundedRectSdf(px, py, padX, top, right, height - padY, innerRadius);
                return CoverageFromSdf(d);
            });
        }

        private static void RenderStayOnTopPill(Byte[] pixels, Int32 width, Int32 height, Double outerRadius)
        {
            var innerRadius = Math.Max(2.0, Math.Min(width, height) * 0.12);
            ForEachPillPixel(width, height, outerRadius, (x, y, px, py, outerAlpha) =>
            {
                var backCov = CoverageFromSdf(RoundedRectSdf(px, py, width * 0.10, height * 0.14, width * 0.66, height * 0.72, innerRadius));
                var frontCov = CoverageFromSdf(RoundedRectSdf(px, py, width * 0.32, height * 0.28, width * 0.90, height * 0.86, innerRadius));

                var color = Lerp(PillBase, SecondaryBlue, backCov);
                color = Lerp(color, ActiveBlue, frontCov);
                WritePixel(pixels, width, x, y, color.WithAlpha((Byte)Math.Round(outerAlpha * 255.0)));
            });
        }

        private static void RenderPillWithMask(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            Func<Double, Double, Double> activeCoverage)
        {
            ForEachPillPixel(width, height, outerRadius, (x, y, px, py, outerAlpha) =>
            {
                var cov = activeCoverage(px, py);
                var color = Lerp(PillBase, ActiveBlue, cov);
                WritePixel(pixels, width, x, y, color.WithAlpha((Byte)Math.Round(outerAlpha * 255.0)));
            });
        }

        private static void DrawVerticalSeparator(Byte[] pixels, Int32 width, Int32 height, Double outerRadius, Double fractionX)
        {
            var lineX = width * fractionX;
            BlendSeparator(pixels, width, height, outerRadius, (px, _) => Math.Abs(px - lineX));
        }

        private static void DrawHorizontalSeparator(Byte[] pixels, Int32 width, Int32 height, Double outerRadius, Double fractionY)
        {
            var lineY = height * fractionY;
            BlendSeparator(pixels, width, height, outerRadius, (_, py) => Math.Abs(py - lineY));
        }

        private static void BlendSeparator(
            Byte[] pixels,
            Int32 width,
            Int32 height,
            Double outerRadius,
            Func<Double, Double, Double> distanceToLine)
        {
            const Double HalfWidth = 0.85;
            ForEachPillPixel(width, height, outerRadius, (x, y, px, py, _) =>
            {
                var dist = distanceToLine(px, py);
                var lineCov = Clamp01(HalfWidth + 0.5 - dist);
                if (lineCov <= 0.0)
                {
                    return;
                }

                var idx = (y * width + x) * 4;
                var existing = new Rgba(pixels[idx], pixels[idx + 1], pixels[idx + 2], pixels[idx + 3]);
                var blended = Lerp(existing, DividerTint, lineCov * 0.75);
                WritePixel(pixels, width, x, y, blended.WithAlpha(existing.A));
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

        private static Double Clamp01(Double value) => value < 0.0 ? 0.0 : value > 1.0 ? 1.0 : value;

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
            var idx = (y * width + x) * 4;
            pixels[idx] = color.R;
            pixels[idx + 1] = color.G;
            pixels[idx + 2] = color.B;
            pixels[idx + 3] = color.A;
        }

        private static void ValidateDimensions(Int32 width, Int32 height)
        {
            if (width < 8 || width > 512)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Width must be between 8 and 512 pixels.");
            }

            if (height < 8 || height > 512)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "Height must be between 8 and 512 pixels.");
            }
        }

        private static Byte[] EncodeRgbaPng(Byte[] rgba, Int32 width, Int32 height)
        {
            using var output = new MemoryStream();
            output.Write(new Byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

            var ihdr = new Byte[13];
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 6; // RGBA
            ihdr[10] = 0;
            ihdr[11] = 0;
            ihdr[12] = 0;
            WriteChunk(output, "IHDR"u8, ihdr);

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                var rowBytes = width * 4;
                var row = new Byte[rowBytes + 1];
                row[0] = 0; // filter type None
                for (var y = 0; y < height; y++)
                {
                    Buffer.BlockCopy(rgba, y * rowBytes, row, 1, rowBytes);
                    zlib.Write(row, 0, row.Length);
                }
            }

            WriteChunk(output, "IDAT"u8, compressed.ToArray());
            WriteChunk(output, "IEND"u8, Array.Empty<Byte>());
            return output.ToArray();
        }

        private static void WriteChunk(Stream stream, ReadOnlySpan<Byte> chunkType, Byte[] data)
        {
            Span<Byte> lenBytes = stackalloc Byte[4];
            BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
            stream.Write(lenBytes);
            stream.Write(chunkType);
            if (data.Length > 0)
            {
                stream.Write(data, 0, data.Length);
            }

            var crc = ComputeCrc(chunkType, data);
            Span<Byte> crcBytes = stackalloc Byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
            stream.Write(crcBytes);
        }

        private static UInt32 ComputeCrc(ReadOnlySpan<Byte> chunkType, Byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in chunkType)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            foreach (var b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static UInt32[] BuildCrcTable()
        {
            var table = new UInt32[256];
            for (UInt32 n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }

        private readonly record struct Rgba(Byte R, Byte G, Byte B, Byte A)
        {
            public Rgba WithAlpha(Byte alpha) => new(this.R, this.G, this.B, alpha);
        }
    }
}
