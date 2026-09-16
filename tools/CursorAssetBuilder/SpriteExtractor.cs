using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace CursorAssetBuilder
{
    public static class SpriteExtractor
    {
        public static Bitmap Extract(Bitmap sheet, Rectangle sourceRectangle, int outputSize, int outputYAt64)
        {
            if (sheet == null) throw new ArgumentNullException("sheet");
            if (outputSize <= 0) throw new ArgumentOutOfRangeException("outputSize");
            if (sourceRectangle.X < 0 || sourceRectangle.Y < 0 || sourceRectangle.Right > sheet.Width || sourceRectangle.Bottom > sheet.Height)
                throw new ArgumentOutOfRangeException("sourceRectangle");

            using (Bitmap crop = sheet.Clone(sourceRectangle, PixelFormat.Format32bppArgb))
            using (Bitmap foreground = RemoveEdgeConnectedBackground(crop))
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
                        result.SetPixel(x, outputY + y, foreground.GetPixel(sourceX, sourceY));
                    }
                }
                return result;
            }
        }

        public static Bitmap RemoveEdgeConnectedBackground(Bitmap source)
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
