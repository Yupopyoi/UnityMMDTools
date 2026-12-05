// A TGA reader written for Virtual Vessel Studio from the Truevision TGA File Format Specification 2.0,
// in place of the loader this package bundled, which had no license. It keeps that loader's class and
// method names so the package's callers stay as they are. MIT, as the rest of this package.

using System;
using System.IO;
using UnityEngine;

namespace UMT.ThirdParty
{
    /// <summary>
    /// Reads TGA images: true-color (15, 16, 24, 32 bits), grayscale (8 bits, or 16 with alpha), and
    /// color-mapped (8 or 16-bit indices), plain or run-length encoded, from any of the four corners.
    /// Pixels come out bottom-up and left to right, as <see cref="Texture2D.SetPixels32(Color32[])"/>
    /// takes them. A file that cannot be read gives null, never an exception, so one bad image does not
    /// stop a model from loading.
    /// </summary>
    public static class TGALoader
    {
        /// <summary>The largest side Unity takes for a texture; larger images are refused before any allocation.</summary>
        public const int MaxSide = 16384;

        private const int HeaderSize = 18;

        private const int ColorMapped = 1;
        private const int TrueColor = 2;
        private const int Grayscale = 3;
        private const int RunLengthEncoded = 8;

        // Image descriptor (header byte 17): the low bits count alpha bits; bits 4 and 5 give the first pixel's corner.
        private const int AttributeBitsMask = 0x0F;
        private const int RightToLeft = 0x10;
        private const int TopToBottom = 0x20;

        /// <summary>Reads the TGA file at <paramref name="fileName"/>; null when it cannot be read as one.</summary>
        public static Texture2D LoadTGA(string fileName)
        {
            return ToTexture(File.ReadAllBytes(fileName));
        }

        /// <summary>Reads a TGA image from the start of <paramref name="TGAStream"/>; null when it cannot be read as one.</summary>
        public static Texture2D LoadTGA(Stream TGAStream)
        {
            return ToTexture(ReadAll(TGAStream));
        }

        /// <summary>
        /// Reads a TGA image from the start of <paramref name="TGAStream"/> into bottom-up pixels; null when
        /// it cannot be read as one.
        /// </summary>
        public static Color32[] LoadTGA(Stream TGAStream, out int width, out int height, out int bitDepth)
        {
            return Decode(ReadAll(TGAStream), out width, out height, out bitDepth);
        }

        /// <summary>
        /// Decodes a whole TGA file into bottom-up, left-to-right pixels. Null, with the sizes 0, when the
        /// data is not a TGA image this reads, is cut short, or is larger than <see cref="MaxSide"/>. Pure.
        /// </summary>
        public static Color32[] Decode(byte[] data, out int width, out int height, out int bitDepth)
        {
            width = 0;
            height = 0;
            bitDepth = 0;
            if (data == null || data.Length < HeaderSize)
            {
                return null;
            }

            int idLength = data[0];
            int colorMapType = data[1];
            int imageType = data[2];
            int mapFirst = UInt16(data, 3);
            int mapLength = UInt16(data, 5);
            int mapEntryBits = data[7];
            int w = UInt16(data, 12);
            int h = UInt16(data, 14);
            int depth = data[16];
            int descriptor = data[17];

            bool rle = imageType > RunLengthEncoded;
            int kind = rle ? imageType - RunLengthEncoded : imageType;
            if (w == 0 || h == 0 || w > MaxSide || h > MaxSide || !IsSupported(kind, depth, colorMapType))
            {
                return null;
            }

            long offset = HeaderSize + idLength;
            Color32[] palette = null;
            if (colorMapType == 1)
            {
                int entryBytes = (mapEntryBits + 7) / 8;
                long mapBytes = (long)mapLength * entryBytes;
                if (offset + mapBytes > data.Length)
                {
                    return null;
                }

                if (kind == ColorMapped)
                {
                    palette = ReadPalette(data, (int)offset, mapLength, mapEntryBits);
                    if (palette == null)
                    {
                        return null;
                    }
                }

                // A color map on an image that does not use it is skipped, as the specification allows.
                offset += mapBytes;
            }

            var format = new PixelFormat(kind, depth, descriptor & AttributeBitsMask, palette, mapFirst);
            var pixels = new Color32[w * h];
            var cursor = new Cursor(w, h, (descriptor & RightToLeft) != 0, (descriptor & TopToBottom) != 0);
            bool read = rle
                ? ReadRunLength(data, (int)offset, format, pixels, ref cursor)
                : ReadPlain(data, (int)offset, format, pixels, ref cursor);
            if (!read)
            {
                return null;
            }

            if (depth == 32)
            {
                MakeOpaqueIfAllTransparent(pixels);
            }

            width = w;
            height = h;
            bitDepth = depth;
            return pixels;
        }

        private static bool IsSupported(int kind, int depth, int colorMapType)
        {
            switch (kind)
            {
                case ColorMapped:
                    return colorMapType == 1 && (depth == 8 || depth == 16);
                case TrueColor:
                    return colorMapType <= 1 && (depth == 15 || depth == 16 || depth == 24 || depth == 32);
                case Grayscale:
                    return colorMapType <= 1 && (depth == 8 || depth == 16);
                default:
                    return false;
            }
        }

        private static Color32[] ReadPalette(byte[] data, int offset, int length, int entryBits)
        {
            if (length == 0 || !(entryBits == 15 || entryBits == 16 || entryBits == 24 || entryBits == 32))
            {
                return null;
            }

            var format = new PixelFormat(TrueColor, entryBits, 0, null, 0);
            var palette = new Color32[length];
            for (int i = 0; i < length; i++)
            {
                palette[i] = format.Read(data, offset + (i * format.BytesPerPixel));
            }

            return palette;
        }

        private static bool ReadPlain(byte[] data, int offset, PixelFormat format, Color32[] pixels, ref Cursor cursor)
        {
            int count = pixels.Length;
            if (offset + ((long)count * format.BytesPerPixel) > data.Length)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                pixels[cursor.Next()] = format.Read(data, offset);
                offset += format.BytesPerPixel;
            }

            return true;
        }

        // Each packet starts with a byte: the high bit set means one pixel repeated, clear means raw pixels;
        // the low 7 bits are the count less one. Packets may run across rows, as many writers do.
        private static bool ReadRunLength(byte[] data, int offset, PixelFormat format, Color32[] pixels, ref Cursor cursor)
        {
            int count = pixels.Length;
            int size = format.BytesPerPixel;
            int done = 0;
            while (done < count)
            {
                if (offset >= data.Length)
                {
                    return false;
                }

                int header = data[offset++];
                int run = Math.Min((header & 0x7F) + 1, count - done);
                if ((header & 0x80) != 0)
                {
                    if (offset + size > data.Length)
                    {
                        return false;
                    }

                    Color32 color = format.Read(data, offset);
                    offset += size;
                    for (int i = 0; i < run; i++)
                    {
                        pixels[cursor.Next()] = color;
                    }
                }
                else
                {
                    if (offset + ((long)run * size) > data.Length)
                    {
                        return false;
                    }

                    for (int i = 0; i < run; i++)
                    {
                        pixels[cursor.Next()] = format.Read(data, offset);
                        offset += size;
                    }
                }

                done += run;
            }

            return true;
        }

        // Some writers store 32-bit images with every alpha left at 0; such an image is meant to be seen.
        private static void MakeOpaqueIfAllTransparent(Color32[] pixels)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a != 0)
                {
                    return;
                }
            }

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i].a = 255;
            }
        }

        private static Texture2D ToTexture(byte[] data)
        {
            Color32[] pixels = Decode(data, out int width, out int height, out int _);
            if (pixels == null)
            {
                return null;
            }

            var texture = new Texture2D(width, height);
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        // Callers may hand over a stream that was read before, so it is read from its start.
        private static byte[] ReadAll(Stream stream)
        {
            if (stream == null)
            {
                return null;
            }

            if (stream.CanSeek)
            {
                stream.Position = 0;
            }

            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        private static int UInt16(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8);
        }

        private static byte Expand5(int value)
        {
            return (byte)((value << 3) | (value >> 2));
        }

        /// <summary>How one stored pixel turns into a color.</summary>
        private readonly struct PixelFormat
        {
            private readonly int _kind;
            private readonly int _depth;
            private readonly bool _alphaBit;
            private readonly Color32[] _palette;
            private readonly int _mapFirst;

            public PixelFormat(int kind, int depth, int attributeBits, Color32[] palette, int mapFirst)
            {
                _kind = kind;
                _depth = depth;
                _alphaBit = attributeBits > 0;
                _palette = palette;
                _mapFirst = mapFirst;
                BytesPerPixel = (depth + 7) / 8;
            }

            public int BytesPerPixel { get; }

            public Color32 Read(byte[] data, int offset)
            {
                if (_kind == ColorMapped)
                {
                    int index = (_depth == 8 ? data[offset] : UInt16(data, offset)) - _mapFirst;
                    return index >= 0 && index < _palette.Length ? _palette[index] : default;
                }

                if (_kind == Grayscale)
                {
                    byte gray = data[offset];
                    return new Color32(gray, gray, gray, _depth == 16 ? data[offset + 1] : (byte)255);
                }

                return ReadTrueColor(data, offset);
            }

            // Stored blue, green, red, then alpha; 15 and 16-bit pixels are A1R5G5B5, little-endian.
            private Color32 ReadTrueColor(byte[] data, int offset)
            {
                switch (_depth)
                {
                    case 32:
                        return new Color32(data[offset + 2], data[offset + 1], data[offset], data[offset + 3]);
                    case 24:
                        return new Color32(data[offset + 2], data[offset + 1], data[offset], 255);
                    default:
                        int value = UInt16(data, offset);
                        byte alpha = _depth == 16 && _alphaBit && (value & 0x8000) == 0 ? (byte)0 : (byte)255;
                        return new Color32(Expand5((value >> 10) & 0x1F), Expand5((value >> 5) & 0x1F), Expand5(value & 0x1F), alpha);
                }
            }
        }

        /// <summary>Where each pixel, in the order the file stores them, goes in the bottom-up output.</summary>
        private struct Cursor
        {
            private readonly int _width;
            private readonly int _height;
            private readonly bool _rightToLeft;
            private readonly bool _topToBottom;
            private int _x;
            private int _y;

            public Cursor(int width, int height, bool rightToLeft, bool topToBottom)
            {
                _width = width;
                _height = height;
                _rightToLeft = rightToLeft;
                _topToBottom = topToBottom;
                _x = 0;
                _y = 0;
            }

            public int Next()
            {
                int x = _rightToLeft ? _width - 1 - _x : _x;
                int y = _topToBottom ? _height - 1 - _y : _y;
                if (++_x == _width)
                {
                    _x = 0;
                    _y++;
                }

                return (y * _width) + x;
            }
        }
    }
}
