using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace CursorAssetBuilder
{
    public static class SpriteExtractor
    {
        public static Bitmap Extract(Bitmap sheet, Rectangle sourceRectangle, int outputSize, int outputYAt64, bool dragon)
        {
            if (sheet == null) throw new ArgumentNullException("sheet");
            if (outputSize <= 0) throw new ArgumentOutOfRangeException("outputSize");
            if (sourceRectangle.X < 0 || sourceRectangle.Y < 0 || sourceRectangle.Right > sheet.Width || sourceRectangle.Bottom > sheet.Height)
                throw new ArgumentOutOfRangeException("sourceRectangle");

            using (Bitmap crop = sheet.Clone(sourceRectangle, PixelFormat.Format32bppArgb))
            using (Bitmap foreground = RemoveEdgeConnectedBackground(crop, dragon))
            {
                Bitmap result = new Bitmap(outputSize, outputSize, PixelFormat.Format32bppArgb);
                int outputY = (outputYAt64 * outputSize + 32) / 64;
                int outputHeight = Math.Min(outputSize - outputY, (sourceRectangle.Height * outputSize + 100) / 200);
                for (int y = 0; y < outputHeight; y++)
                {
                    int sourceY = Math.Min(foreground.Height - 1, y * foreground.Height / outputHeight);
                    for (int x = 0; x < outputSize; x++)
                    {
                        int sourceX = Math.Min(foreground.Width - 1, x * foreground.Width / outputSize);
                        Color pixel = dragon
                            ? SampleArea(foreground, sourceX, sourceY, (x + 1) * foreground.Width / outputSize, (y + 1) * foreground.Height / outputHeight)
                            : foreground.GetPixel(sourceX, sourceY);
                        result.SetPixel(x, outputY + y, pixel);
                    }
                }
                return result;
            }
        }

        // A single nearest sample can skip thin lavender outlines at 32px.
        // Average covered pixels only, keeping a hard alpha edge for pixel art.
        private static Color SampleArea(Bitmap source, int left, int top, int right, int bottom)
        {
            int r = 0, g = 0, b = 0, count = 0;
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    Color c = source.GetPixel(x, y);
                    if (c.A == 0) continue;
                    r += c.R; g += c.G; b += c.B; count++;
                }
            if (count == 0 || count * 4 < (right - left) * (bottom - top)) return Color.FromArgb(0);
            return Color.FromArgb(r / count, g / count, b / count);
        }

        // On the approved dragon sheet the top-left symbol interrupts the hair
        // outline and the white collar is open at the bottom. Stop the flood
        // across those two gaps without changing any of the source colors.
        private static bool ProtectDragonDetails(int x, int y, bool animation)
        {
            bool hair = x >= (animation ? 59 : 47) && x < 94 && Math.Abs(x + y - (animation ? 125 : 148)) <= 2;
            bool collar = x >= 82 && x <= 133 && y == (animation ? 143 : 172);
            return hair || collar;
        }

        public static Bitmap RemoveEdgeConnectedBackground(Bitmap source, bool dragon = false)
        {
            if (source == null) throw new ArgumentNullException("source");
            int width = source.Width;
            int height = source.Height;
            bool[] remove = new bool[width * height];
            Queue<Point> queue = new Queue<Point>();

            for (int x = 0; x < width; x++)
            {
                Seed(source, x, 0, remove, queue);
                Seed(source, x, height - 1, remove, queue);
            }
            for (int y = 1; y < height - 1; y++)
            {
                Seed(source, 0, y, remove, queue);
                Seed(source, width - 1, y, remove, queue);
            }

            int[] dx = new int[] { -1, 1, 0, 0 };
            int[] dy = new int[] { 0, 0, -1, 1 };
            while (queue.Count > 0)
            {
                Point point = queue.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    int x = point.X + dx[i];
                    int y = point.Y + dy[i];
                    if (x < 0 || y < 0 || x >= width || y >= height) continue;
                    if (dragon && ProtectDragonDetails(x, y, height == 147)) continue;
                    Seed(source, x, y, remove, queue);
                }
            }

            Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!remove[y * width + x]) result.SetPixel(x, y, source.GetPixel(x, y));
                }
            }
            return result;
        }

        private static void Seed(Bitmap source, int x, int y, bool[] remove, Queue<Point> queue)
        {
            int index = y * source.Width + x;
            if (remove[index]) return;
            if (!IsLightBackground(source.GetPixel(x, y))) return;
            remove[index] = true;
            queue.Enqueue(new Point(x, y));
        }

        private static bool IsLightBackground(Color color)
        {
            if (color.A == 0) return true;
            return color.R >= 155 && color.G >= 198 && color.B >= 205 &&
                   color.G - color.R <= 100 && color.B - color.R <= 115;
        }
    }
}
