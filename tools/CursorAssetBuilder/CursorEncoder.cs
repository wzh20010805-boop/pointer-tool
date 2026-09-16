using System;
using System.Drawing;
using System.IO;

namespace CursorAssetBuilder
{
    public static class CursorEncoder
    {
        public static void WriteCur(Bitmap bitmap, int hotspotX, int hotspotY, string path)
        {
            if (bitmap == null) throw new ArgumentNullException("bitmap");
            byte[] data = BuildCur(bitmap, hotspotX, hotspotY);
            File.WriteAllBytes(path, data);
        }

        public static byte[] BuildCur(Bitmap bitmap, int hotspotX, int hotspotY)
        {
            if (bitmap == null) throw new ArgumentNullException("bitmap");
            ValidateGeometry(bitmap.Width, bitmap.Height, hotspotX, hotspotY);

            byte[] payload = BuildDib(bitmap);
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((ushort)0);
                writer.Write((ushort)2);
                writer.Write((ushort)1);
                writer.Write((byte)(bitmap.Width == 256 ? 0 : bitmap.Width));
                writer.Write((byte)(bitmap.Height == 256 ? 0 : bitmap.Height));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)hotspotX);
                writer.Write((ushort)hotspotY);
                writer.Write(payload.Length);
                writer.Write(22);
                writer.Write(payload);
                return stream.ToArray();
            }
        }

        internal static void ValidateGeometry(int width, int height, int hotspotX, int hotspotY)
        {
            if (width < 1 || width > 256) throw new ArgumentOutOfRangeException("width");
            if (height < 1 || height > 256) throw new ArgumentOutOfRangeException("height");
            if (hotspotX < 0 || hotspotX >= width) throw new ArgumentOutOfRangeException("hotspotX");
            if (hotspotY < 0 || hotspotY >= height) throw new ArgumentOutOfRangeException("hotspotY");
        }

        private static byte[] BuildDib(Bitmap bitmap)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;
            int xorBytes = checked(width * height * 4);
            int maskStride = ((width + 31) / 32) * 4;
            int maskBytes = checked(maskStride * height);

            using (MemoryStream stream = new MemoryStream(40 + xorBytes + maskBytes))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(40);
                writer.Write(width);
                writer.Write(height * 2);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(0);
                writer.Write(xorBytes);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);

                for (int y = height - 1; y >= 0; y--)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Color pixel = bitmap.GetPixel(x, y);
                        writer.Write(pixel.B);
                        writer.Write(pixel.G);
                        writer.Write(pixel.R);
                        writer.Write(pixel.A);
                    }
                }

                byte[] row = new byte[maskStride];
                for (int y = height - 1; y >= 0; y--)
                {
                    Array.Clear(row, 0, row.Length);
                    for (int x = 0; x < width; x++)
                    {
                        if (bitmap.GetPixel(x, y).A == 0)
                            row[x / 8] |= (byte)(0x80 >> (x & 7));
                    }
                    writer.Write(row);
                }
                return stream.ToArray();
            }
        }
    }
}
