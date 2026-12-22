using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace CursorAssetBuilder
{
    public static class SpriteExtractor
    {
        public static Bitmap Extract(Bitmap sheet, Rectangle sourceRectangle, int outputSize, int outputYAt64, bool dragon, bool animation)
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
                if (!dragon) TrimMaidFringe(result);
                FinishOutline(result, dragon, animation);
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

        private static int VisibleNeighbors(Bitmap frame, int x, int y)
        {
            return (frame.GetPixel(x - 1, y).A > 0 ? 1 : 0) + (frame.GetPixel(x + 1, y).A > 0 ? 1 : 0) +
                   (frame.GetPixel(x, y - 1).A > 0 ? 1 : 0) + (frame.GetPixel(x, y + 1).A > 0 ? 1 : 0);
        }

        // Nearest-neighbor sampling can leave pale gray spurs around the maid.
        // Decide from the original mask so removal cannot eat into a thin line.
        private static void TrimMaidFringe(Bitmap frame)
        {
            var remove = new List<Point>();
            for (int y = 1; y < frame.Height - 1; y++)
            {
                for (int x = 1; x < frame.Width - 1; x++)
                {
                    Color pixel = frame.GetPixel(x, y);
                    if (pixel.A == 0 || pixel.R < 128 || pixel.B - pixel.R > 45) continue;
                    if (VisibleNeighbors(frame, x, y) < 2) remove.Add(new Point(x, y));
                }
            }
            foreach (Point p in remove) frame.SetPixel(p.X, p.Y, Color.FromArgb(0));
        }

        // Re-ink only the inside boundary, never expanding the cursor silhouette.
        private static void FinishOutline(Bitmap frame, bool dragon, bool animation)
        {
            Color ink = dragon ? Color.FromArgb(50, 31, 76) : Color.FromArgb(10, 15, 38);
            for (int y = 1; y < frame.Height - 1; y++)
            {
                for (int x = 1; x < frame.Width - 1; x++)
                {
                    Color pixel = frame.GetPixel(x, y);
                    if (pixel.A == 0) continue;
                    // At 32px the spinning beads can be just two pixels wide.
                    bool beadColor = dragon ? pixel.B - pixel.G > 60 : pixel.B - pixel.R > 45;
                    if (animation && x <= frame.Width / 2 && y <= frame.Height * 7 / 16 && beadColor)
                        continue;
                    if (VisibleNeighbors(frame, x, y) < 4) frame.SetPixel(x, y, ink);
                }
            }
        }

        // On the approved dragon sheet the top-left symbol interrupts the hair
        // outline and the white collar is open at the bottom. Stop the flood
        // across those two gaps without changing any of the source colors.
        private static bool ProtectDragonDetails(int x, int y, bool animation, int baseline)
        {
            bool hair = x >= (animation ? 59 : 47) && x < 94 && Math.Abs(x + y - (animation ? 125 : 148)) <= 2;
            bool collar = x >= 74 && x <= 139 && y == baseline;
            return hair || collar;
        }

        public static Bitmap RemoveEdgeConnectedBackground(Bitmap source, bool dragon = false)
        {
            if (source == null) throw new ArgumentNullException("source");
            int width = source.Width;
            int height = source.Height;
            bool animation = height == 147;
            // The last collar row is also the bottom of the sprite. Faint
            // shadows below it otherwise become stray pixels under the wings.
            int baseline = dragon ? Math.Min(height - 1, animation ? 143 : 172) : height - 1;
            bool[] remove = new bool[width * height];
            Queue<Point> queue = new Queue<Point>();

            for (int x = 0; x < width; x++)
            {
                Seed(source, x, 0, remove, queue, dragon);
                Seed(source, x, height - 1, remove, queue, dragon);
            }
            for (int y = 1; y < height - 1; y++)
            {
                Seed(source, 0, y, remove, queue, dragon);
                Seed(source, width - 1, y, remove, queue, dragon);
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
                    if (dragon && ProtectDragonDetails(x, y, animation, baseline)) continue;
                    Seed(source, x, y, remove, queue, dragon);
                }
            }

            Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            for (int y = 0; y <= baseline; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!remove[y * width + x]) result.SetPixel(x, y, source.GetPixel(x, y));
                }
            }
            return result;
        }

        private static void Seed(Bitmap source, int x, int y, bool[] remove, Queue<Point> queue, bool dragon)
        {
            int index = y * source.Width + x;
            if (remove[index]) return;
            Color color = source.GetPixel(x, y);
            // The lavender sheet leaves a gray fringe. Only follow it from
            // the outside, keeping the more saturated purple horn and wings.
            bool background = dragon
                ? color.A == 0 || color.G >= 198 || (color.G >= 130 && color.B - color.G < 48)
                : IsLightBackground(color);
            if (!background) return;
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
