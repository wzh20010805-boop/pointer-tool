using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace CursorAssetBuilder
{
    public static class ContactSheetWriter
    {
        public static void Write(string themeDirectory, RoleDefinition[] roles, string outputPath, string themeName = "Pixel Cursor")
        {
            int columns = 2;
            int tileWidth = 600;
            int tileHeight = 150;
            int header = 64;
            int rows = (roles.Length + columns - 1) / columns;
            using (Bitmap sheet = new Bitmap(columns * tileWidth, header + rows * tileHeight, PixelFormat.Format32bppArgb))
            using (Graphics graphics = Graphics.FromImage(sheet))
            using (Font titleFont = new Font("Microsoft YaHei UI", 20, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font labelFont = new Font("Microsoft YaHei UI", 14, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Brush darkText = new SolidBrush(Color.FromArgb(255, 20, 32, 55)))
            {
                graphics.SmoothingMode = SmoothingMode.None;
                graphics.Clear(Color.FromArgb(255, 230, 235, 244));
                graphics.DrawString(themeName + " · Cursor Asset QA", titleFont, darkText, 20, 18);
                for (int i = 0; i < roles.Length; i++)
                {
                    int x = (i % columns) * tileWidth;
                    int y = header + (i / columns) * tileHeight;
                    RoleDefinition role = roles[i];
                    graphics.FillRectangle(Brushes.White, x + 8, y + 8, tileWidth - 16, tileHeight - 16);
                    graphics.DrawRectangle(Pens.LightGray, x + 8, y + 8, tileWidth - 17, tileHeight - 17);
                    graphics.DrawString(role.Key + "  " + role.Label, labelFont, darkText, x + 18, y + 16);
                    DrawBackground(graphics, Color.White, x + 18, y + 46, 270, 76);
                    DrawBackground(graphics, Color.FromArgb(255, 31, 39, 58), x + 310, y + 46, 270, 76);
                    DrawFrames(graphics, themeDirectory, role, x + 20, y + 52);
                    DrawFrames(graphics, themeDirectory, role, x + 312, y + 52);
                }
                string directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                sheet.Save(outputPath, ImageFormat.Png);
            }
        }

        private static void DrawBackground(Graphics graphics, Color color, int x, int y, int width, int height)
        {
            using (Brush brush = new SolidBrush(color)) graphics.FillRectangle(brush, x, y, width, height);
        }

        private static void DrawFrames(Graphics graphics, string themeDirectory, RoleDefinition role, int x, int y)
        {
            int count = role.Frames.Length;
            int frameSize = 64;
            for (int frame = 0; frame < count; frame++)
            {
                string path = Path.Combine(themeDirectory, "previews", role.Key + "-" + frame.ToString("00") + ".png");
                using (Bitmap preview = new Bitmap(path))
                {
                    int drawX = x + frame * (frameSize + 2);
                    int drawY = y + (64 - frameSize) / 2;
                    graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.DrawImage(preview, new Rectangle(drawX, drawY, frameSize, frameSize), 0, 0, preview.Width, preview.Height, GraphicsUnit.Pixel);
                }
            }
        }
    }
}
