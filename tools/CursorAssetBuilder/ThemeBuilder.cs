using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CursorAssetBuilder
{
    public static class ThemeBuilder
    {
        private static readonly int[] Sizes = new int[] { 32, 48, 64 };
        private static readonly int[] AnimationDurations = new int[] { 350, 120, 120, 350 };

        public static void Build(string sourcePath, string outputDirectory, string contactSheetPath)
        {
            if (String.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Approved source path is required.", "sourcePath");
            if (String.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentException("Theme output directory is required.", "outputDirectory");
            if (!File.Exists(sourcePath)) throw new FileNotFoundException("Approved source image was not found.", sourcePath);

            string fullSource = Path.GetFullPath(sourcePath);
            string fullOutput = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(fullOutput);
            Directory.CreateDirectory(Path.Combine(fullOutput, "previews"));
            foreach (int size in Sizes) Directory.CreateDirectory(Path.Combine(fullOutput, size.ToString()));

            RoleDefinition[] roles = Definitions();
            using (Bitmap sheet = new Bitmap(fullSource))
            {
                if (sheet.Width != 1254 || sheet.Height != 1254)
                    throw new InvalidDataException("Approved sheet must be exactly 1254x1254 pixels.");

                foreach (RoleDefinition role in roles)
                {
                    WritePreviews(sheet, fullOutput, role);
                    foreach (int size in Sizes) WriteCursor(sheet, fullOutput, role, size);
                }
            }

            File.WriteAllText(Path.Combine(fullOutput, "theme.json"), BuildManifest(roles), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(fullOutput, "source-definitions.json"), BuildSourceDefinitions(fullSource, roles), new UTF8Encoding(false));
            if (!String.IsNullOrWhiteSpace(contactSheetPath)) ContactSheetWriter.Write(fullOutput, roles, contactSheetPath);
        }

        private static void WritePreviews(Bitmap sheet, string outputDirectory, RoleDefinition role)
        {
            for (int frame = 0; frame < role.Frames.Length; frame++)
            {
                using (Bitmap preview = SpriteExtractor.Extract(sheet, role.Frames[frame].Source, 64, role.Frames[frame].OutputYAt64))
                {
                    string path = Path.Combine(outputDirectory, "previews", role.Key + "-" + frame.ToString("00") + ".png");
                    preview.Save(path, ImageFormat.Png);
                }
            }
        }

        private static void WriteCursor(Bitmap sheet, string outputDirectory, RoleDefinition role, int size)
        {
            int hotspotX = ScaleHotspot(role.HotspotX64, size);
            int hotspotY = ScaleHotspot(role.HotspotY64, size);
            if (role.Frames.Length == 1)
            {
                using (Bitmap frame = SpriteExtractor.Extract(sheet, role.Frames[0].Source, size, role.Frames[0].OutputYAt64))
                    CursorEncoder.WriteCur(frame, hotspotX, hotspotY, Path.Combine(outputDirectory, size.ToString(), role.Key + ".cur"));
                return;
            }

            Bitmap[] frames = new Bitmap[role.Frames.Length];
            try
            {
                for (int i = 0; i < frames.Length; i++)
                    frames[i] = SpriteExtractor.Extract(sheet, role.Frames[i].Source, size, role.Frames[i].OutputYAt64);
                AniEncoder.WriteAni(frames, hotspotX, hotspotY, AnimationDurations, Path.Combine(outputDirectory, size.ToString(), role.Key + ".ani"));
            }
            finally
            {
                for (int i = 0; i < frames.Length; i++) if (frames[i] != null) frames[i].Dispose();
            }
        }

        private static int ScaleHotspot(int valueAt64, int size)
        {
            int value = (valueAt64 * size + 32) / 64;
            return Math.Max(0, Math.Min(size - 1, value));
        }

        private static RoleDefinition[] Definitions()
        {
            string[] keys = new string[] { "Arrow", "IBeam", "Hand", "Help", "No", "Crosshair", "NWPen", "SizeAll", "SizeWE", "SizeNS", "SizeNWSE", "SizeNESW", "UpArrow", "Pin", "Person" };
            string[] labels = new string[] { "普通选择", "文本选择", "链接选择", "帮助选择", "不可用", "精确选择", "手写", "移动", "水平调整", "垂直调整", "对角调整 ↖↘", "对角调整 ↗↙", "候选选择", "位置选择", "人员选择" };
            int[] hotspotX = new int[] { 12, 21, 19, 10, 19, 19, 30, 21, 21, 24, 20, 22, 20, 21, 22 };
            int[] hotspotY = new int[] { 8, 17, 9, 11, 18, 18, 25, 19, 20, 19, 18, 17, 12, 28, 17 };
            int[] columnX = new int[] { 40, 281, 526, 771, 1012 };
            int[] rowY = new int[] { 112, 363, 619 };
            List<RoleDefinition> roles = new List<RoleDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                int row = i / 5;
                int column = i % 5;
                roles.Add(new RoleDefinition(keys[i], labels[i], hotspotX[i], hotspotY[i], new FrameDefinition[] {
                    new FrameDefinition(new Rectangle(columnX[column], rowY[row], 200, 190), 1)
                }));
            }

            int[] animationX = new int[] { 247, 496, 751, 1006 };
            FrameDefinition[] wait = new FrameDefinition[4];
            FrameDefinition[] appStarting = new FrameDefinition[4];
            for (int i = 0; i < 4; i++)
            {
                wait[i] = new FrameDefinition(new Rectangle(animationX[i], 873, 200, 147), 9);
                appStarting[i] = new FrameDefinition(new Rectangle(animationX[i], 1053, 200, 145), 9);
            }
            roles.Add(new RoleDefinition("Wait", "等待", 23, 21, wait));
            roles.Add(new RoleDefinition("AppStarting", "后台运行", 14, 18, appStarting));
            return roles.ToArray();
        }

        private static string BuildManifest(RoleDefinition[] roles)
        {
            StringBuilder json = new StringBuilder();
            json.Append("{\"id\":\"blue-maid\",\"name\":\"蓝发女仆\",\"version\":\"1.0.0\",\"description\":\"蓝色像素女仆，17 种光标状态\",\"defaultSize\":48,\"sizes\":[32,48,64],\"roles\":[");
            for (int i = 0; i < roles.Length; i++)
            {
                RoleDefinition role = roles[i];
                if (i > 0) json.Append(',');
                string extension = role.Frames.Length == 1 ? ".cur" : ".ani";
                json.Append("{\"key\":\"").Append(Escape(role.Key)).Append("\",\"label\":\"").Append(Escape(role.Label));
                json.Append("\",\"file\":\"{size}/").Append(Escape(role.Key)).Append(extension).Append("\",\"previewFrames\":[");
                for (int frame = 0; frame < role.Frames.Length; frame++)
                {
                    if (frame > 0) json.Append(',');
                    json.Append("\"previews/").Append(Escape(role.Key)).Append('-').Append(frame.ToString("00")).Append(".png\"");
                }
                json.Append("],\"frameDurationsMs\":[");
                if (role.Frames.Length == 1) json.Append("200");
                else for (int frame = 0; frame < AnimationDurations.Length; frame++) { if (frame > 0) json.Append(','); json.Append(AnimationDurations[frame]); }
                json.Append("]}");
            }
            json.Append("]}");
            return json.ToString();
        }

        private static string BuildSourceDefinitions(string sourcePath, RoleDefinition[] roles)
        {
            StringBuilder json = new StringBuilder();
            json.Append("{\"source\":\"").Append(Escape(Path.GetFileName(sourcePath))).Append("\",\"sourceSha256\":\"").Append(HashFile(sourcePath));
            json.Append("\",\"sheetWidth\":1254,\"sheetHeight\":1254,\"normalization\":\"edge-connected light background removal; nearest-neighbor projection from 200px-wide source viewport\",\"roles\":[");
            for (int i = 0; i < roles.Length; i++)
            {
                RoleDefinition role = roles[i];
                if (i > 0) json.Append(',');
                json.Append("{\"key\":\"").Append(Escape(role.Key)).Append("\",\"hotspot64\":{");
                json.Append("\"x\":").Append(role.HotspotX64).Append(",\"y\":").Append(role.HotspotY64).Append("},\"frames\":[");
                for (int frame = 0; frame < role.Frames.Length; frame++)
                {
                    if (frame > 0) json.Append(',');
                    Rectangle rect = role.Frames[frame].Source;
                    json.Append("{\"x\":").Append(rect.X).Append(",\"y\":").Append(rect.Y).Append(",\"width\":").Append(rect.Width).Append(",\"height\":").Append(rect.Height);
                    json.Append(",\"outputY64\":").Append(role.Frames[frame].OutputYAt64).Append('}');
                }
                json.Append("]}");
            }
            json.Append("]}");
            return json.ToString();
        }

        private static string HashFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }

    public sealed class RoleDefinition
    {
        public readonly string Key;
        public readonly string Label;
        public readonly int HotspotX64;
        public readonly int HotspotY64;
        public readonly FrameDefinition[] Frames;
        public RoleDefinition(string key, string label, int hotspotX64, int hotspotY64, FrameDefinition[] frames)
        {
            Key = key; Label = label; HotspotX64 = hotspotX64; HotspotY64 = hotspotY64; Frames = frames;
        }
    }

    public sealed class FrameDefinition
    {
        public readonly Rectangle Source;
        public readonly int OutputYAt64;
        public FrameDefinition(Rectangle source, int outputYAt64) { Source = source; OutputYAt64 = outputYAt64; }
    }
}
