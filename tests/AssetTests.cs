using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CursorAssetBuilder;

public static class AssetTests
{
    private static int failures;

    public static int Main(string[] args)
    {
        Run("CUR header, pixels, and AND mask", CurHeaderPixelsAndMask);
        Run("CUR rejects out-of-canvas hotspots", CurRejectsInvalidHotspot);
        Run("ANI RIFF chunks, frames, and rates", AniRiffFramesAndRates);
        Run("ANI rejects mismatched frame geometry", AniRejectsMismatchedFrames);
        Run("edge-connected background removal preserves enclosed whites", EdgeBackgroundRemovalPreservesEnclosedWhites);
        Run("contact sheet keeps animation previews at native scale", ContactSheetKeepsAnimationFramesAtNativeScale);
        for (int i = 1; i < args.Length; i++)
        {
            string id = args[i];
            string sheet = Path.Combine(args[0], id + "-cursor-theme-approved.png");
            Run(id + " builds a complete native-loadable theme", delegate { ApprovedSheetBuildsCompleteTheme(sheet, id); });
        }

        Console.WriteLine(failures == 0 ? "PASS: asset tests" : "FAIL: " + failures + " asset test(s)");
        return failures == 0 ? 0 : 1;
    }

    private static void CurHeaderPixelsAndMask()
    {
        string path = TempPath("cur");
        try
        {
            using (Bitmap bitmap = new Bitmap(3, 2))
            {
                bitmap.SetPixel(0, 0, Color.FromArgb(255, 10, 20, 30));
                bitmap.SetPixel(2, 1, Color.FromArgb(128, 40, 50, 60));
                CursorEncoder.WriteCur(bitmap, 2, 1, path);
            }

            byte[] bytes = File.ReadAllBytes(path);
            Equal(0, U16(bytes, 0), "reserved");
            Equal(2, U16(bytes, 2), "cursor type");
            Equal(1, U16(bytes, 4), "image count");
            Equal(3, bytes[6], "directory width");
            Equal(2, bytes[7], "directory height");
            Equal(2, U16(bytes, 10), "hotspot x");
            Equal(1, U16(bytes, 12), "hotspot y");
            Equal(bytes.Length - 22, I32(bytes, 14), "payload byte count");
            Equal(22, I32(bytes, 18), "payload offset");
            Equal(40, I32(bytes, 22), "DIB header size");
            Equal(3, I32(bytes, 26), "DIB width");
            Equal(4, I32(bytes, 30), "doubled DIB height");
            Equal(1, U16(bytes, 34), "planes");
            Equal(32, U16(bytes, 36), "bit depth");

            int xor = 22 + 40;
            // DIB is bottom-up: the source's lower-right semi-transparent pixel is first row, third pixel.
            Equal(60, bytes[xor + 8], "bottom row blue");
            Equal(50, bytes[xor + 9], "bottom row green");
            Equal(40, bytes[xor + 10], "bottom row red");
            Equal(128, bytes[xor + 11], "bottom row alpha");
            int mask = xor + (3 * 2 * 4);
            // Four-byte stride. Bottom row: x0/x1 transparent, x2 visible => 1100 0000.
            Equal(0xC0, bytes[mask], "bottom AND mask");
            // Top row: x0 visible, x1/x2 transparent => 0110 0000.
            Equal(0x60, bytes[mask + 4], "top AND mask");
        }
        finally
        {
            Delete(path);
        }
    }

    private static void CurRejectsInvalidHotspot()
    {
        string path = TempPath("cur");
        try
        {
            using (Bitmap bitmap = new Bitmap(4, 4))
            {
                Throws<ArgumentOutOfRangeException>(delegate { CursorEncoder.WriteCur(bitmap, 4, 0, path); });
                Throws<ArgumentOutOfRangeException>(delegate { CursorEncoder.WriteCur(bitmap, 0, -1, path); });
            }
        }
        finally
        {
            Delete(path);
        }
    }

    private static void AniRiffFramesAndRates()
    {
        string path = TempPath("ani");
        Bitmap[] frames = new Bitmap[4];
        try
        {
            for (int i = 0; i < frames.Length; i++)
            {
                frames[i] = new Bitmap(3, 2);
                frames[i].SetPixel(i % 3, i % 2, Color.FromArgb(255, 10 + i, 20 + i, 30 + i));
            }
            AniEncoder.WriteAni(frames, 1, 1, new int[] { 350, 120, 120, 350 }, path);

            byte[] bytes = File.ReadAllBytes(path);
            Equal("RIFF", Ascii(bytes, 0, 4), "RIFF signature");
            Equal(bytes.Length - 8, I32(bytes, 4), "RIFF length");
            Equal("ACON", Ascii(bytes, 8, 4), "ANI form type");

            Dictionary<string, Chunk> chunks = ReadTopLevelChunks(bytes, 12, bytes.Length);
            True(chunks.ContainsKey("anih"), "anih chunk exists");
            True(chunks.ContainsKey("rate"), "rate chunk exists");
            True(chunks.ContainsKey("LIST"), "LIST chunk exists");
            Chunk anih = chunks["anih"];
            Equal(36, anih.Size, "anih size");
            Equal(4, I32(bytes, anih.DataOffset + 4), "anih frame count");
            Equal(4, I32(bytes, anih.DataOffset + 8), "anih step count");
            Equal(3, I32(bytes, anih.DataOffset + 12), "anih width");
            Equal(2, I32(bytes, anih.DataOffset + 16), "anih height");
            Equal(7, I32(bytes, anih.DataOffset + 28), "anih default rate");
            Equal(1, I32(bytes, anih.DataOffset + 32), "anih icon flag");

            Chunk rate = chunks["rate"];
            Equal(16, rate.Size, "rate size");
            int[] wantedRates = new int[] { 21, 7, 7, 21 };
            for (int i = 0; i < wantedRates.Length; i++)
                Equal(wantedRates[i], I32(bytes, rate.DataOffset + i * 4), "rate " + i);

            Chunk list = chunks["LIST"];
            Equal("fram", Ascii(bytes, list.DataOffset, 4), "LIST type");
            List<Chunk> icons = ReadChunks(bytes, list.DataOffset + 4, list.DataOffset + list.Size);
            Equal(4, icons.Count, "icon frame count");
            for (int i = 0; i < icons.Count; i++)
            {
                Equal("icon", icons[i].Id, "frame chunk id");
                Equal(2, U16(bytes, icons[i].DataOffset + 2), "embedded CUR type");
                Equal(1, U16(bytes, icons[i].DataOffset + 10), "embedded hotspot x");
                Equal(1, U16(bytes, icons[i].DataOffset + 12), "embedded hotspot y");
            }
        }
        finally
        {
            for (int i = 0; i < frames.Length; i++) if (frames[i] != null) frames[i].Dispose();
            Delete(path);
        }
    }

    private static void AniRejectsMismatchedFrames()
    {
        string path = TempPath("ani");
        using (Bitmap first = new Bitmap(4, 4))
        using (Bitmap second = new Bitmap(5, 4))
        {
            Throws<ArgumentException>(delegate
            {
                AniEncoder.WriteAni(new Bitmap[] { first, second }, 1, 1, new int[] { 100, 100 }, path);
            });
        }
        Delete(path);
    }

    private static void EdgeBackgroundRemovalPreservesEnclosedWhites()
    {
        Color background = Color.FromArgb(255, 225, 248, 252);
        using (Bitmap source = new Bitmap(5, 5))
        {
            using (Graphics graphics = Graphics.FromImage(source)) graphics.Clear(background);
            for (int x = 1; x <= 3; x++) { source.SetPixel(x, 1, Color.Black); source.SetPixel(x, 3, Color.Black); }
            source.SetPixel(1, 2, Color.Black);
            source.SetPixel(3, 2, Color.Black);
            source.SetPixel(2, 2, Color.FromArgb(255, 248, 252, 253));
            source.SetPixel(0, 2, Color.FromArgb(255, 18, 80, 190));

            using (Bitmap result = SpriteExtractor.RemoveEdgeConnectedBackground(source))
            {
                Equal(0, result.GetPixel(0, 0).A, "edge background alpha");
                Equal(255, result.GetPixel(2, 2).A, "enclosed white alpha");
                Equal(Color.FromArgb(255, 248, 252, 253).ToArgb(), result.GetPixel(2, 2).ToArgb(), "enclosed white RGB");
                Equal(Color.FromArgb(255, 18, 80, 190).ToArgb(), result.GetPixel(0, 2).ToArgb(), "edge foreground RGB");
            }
        }
    }

    private static void ContactSheetKeepsAnimationFramesAtNativeScale()
    {
        string root = Path.Combine(Path.GetTempPath(), "blue-maid-contact-test-" + Guid.NewGuid().ToString("N"));
        string previews = Path.Combine(root, "previews");
        string output = Path.Combine(root, "contact.png");
        Directory.CreateDirectory(previews);
        Color[] colors = new Color[] { Color.Magenta, Color.Lime, Color.Red, Color.Blue };
        try
        {
            for (int frame = 0; frame < 4; frame++)
            {
                using (Bitmap preview = new Bitmap(64, 64))
                using (Graphics graphics = Graphics.FromImage(preview))
                {
                    graphics.Clear(colors[frame]);
                    preview.Save(Path.Combine(previews, "TestAnim-" + frame.ToString("00") + ".png"));
                }
            }
            FrameDefinition[] frames = new FrameDefinition[4];
            for (int i = 0; i < frames.Length; i++) frames[i] = new FrameDefinition(new Rectangle(0, 0, 200, 150), 0);
            ContactSheetWriter.Write(root, new RoleDefinition[] { new RoleDefinition("TestAnim", "测试", 0, 0, frames) }, output);
            int magenta = 0;
            using (Bitmap contact = new Bitmap(output))
                for (int y = 0; y < contact.Height; y++)
                    for (int x = 0; x < contact.Width; x++)
                        if (contact.GetPixel(x, y).ToArgb() == Color.Magenta.ToArgb()) magenta++;
            Equal(64 * 64 * 2, magenta, "first animation frame is native-size on light and dark panels");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void ApprovedSheetBuildsCompleteTheme(string sourcePath, string id)
    {
        string output = Path.Combine(Path.GetTempPath(), id + "-theme-test-" + Guid.NewGuid().ToString("N"));
        byte[] before = Sha256(sourcePath);
        try
        {
            ThemeBuilder.Build(sourcePath, output, null, id);
            Equal(Hex(before), Hex(Sha256(sourcePath)), "approved source hash");

            string manifestPath = Path.Combine(output, "theme.json");
            True(File.Exists(manifestPath), "theme.json exists");
            string manifest = File.ReadAllText(manifestPath);
            True(manifest.Contains("\"id\":\"" + id + "\""), "matching theme id");
            Equal(17, Regex.Matches(manifest, "\\\"key\\\"").Count, "role count");
            Equal(17, Regex.Matches(manifest, "\\\"previewFrames\\\"").Count, "previewFrames field count");
            Equal(17, Regex.Matches(manifest, "\\\"frameDurationsMs\\\"").Count, "duration field count");
            True(manifest.Contains("\"defaultSize\":48"), "default size");
            True(manifest.Contains("\"sizes\":[32,48,64]"), "sizes");

            string[] staticKeys = new string[] { "Arrow", "IBeam", "Hand", "Help", "No", "Crosshair", "NWPen", "SizeAll", "SizeWE", "SizeNS", "SizeNWSE", "SizeNESW", "UpArrow", "Pin", "Person" };
            string[] animatedKeys = new string[] { "Wait", "AppStarting" };
            int[] sizes = new int[] { 32, 48, 64 };
            foreach (int size in sizes)
            {
                foreach (string key in staticKeys)
                {
                    string path = Path.Combine(output, size.ToString(), key + ".cur");
                    True(File.Exists(path), path + " exists");
                    byte[] data = File.ReadAllBytes(path);
                    Equal(size == 256 ? 0 : size, (int)data[6], key + " width");
                    Equal(size == 256 ? 0 : size, (int)data[7], key + " height");
                    ValidateNativeCursor(path, size, U16(data, 10), U16(data, 12));
                    if (id == "white-dragon")
                    {
                        int x = U16(data, 10), y = U16(data, 12);
                        int pixel = I32(data, 18) + 40 + 4 * ((size - 1 - y) * size + x);
                        True(data[pixel + 3] > 0, key + " " + size + "px hotspot lands on the symbol");
                    }
                }
                foreach (string key in animatedKeys)
                {
                    string path = Path.Combine(output, size.ToString(), key + ".ani");
                    True(File.Exists(path), path + " exists");
                    ValidateNativeCursor(path, size, null, null);
                }
            }

            foreach (string key in staticKeys) ValidatePreview(Path.Combine(output, "previews", key + "-00.png"));
            foreach (string key in animatedKeys)
                for (int frame = 0; frame < 4; frame++) ValidatePreview(Path.Combine(output, "previews", key + "-" + frame.ToString("00") + ".png"));
            foreach (string key in animatedKeys) ValidateAnimationGeometry(output, key);
            ValidateHandHotspotTouchesFingertip(output);
            foreach (string file in Directory.GetFiles(Path.Combine(output, "previews"), "*.png"))
                ValidatePreviewEdges(file);
            True(File.Exists(Path.Combine(output, "source-definitions.json")), "source definitions exist");
        }
        finally
        {
            if (Directory.Exists(output)) Directory.Delete(output, true);
        }
    }

    private static void ValidatePreviewEdges(string path)
    {
        string name = Path.GetFileName(path);
        bool animated = name.StartsWith("Wait-") || name.StartsWith("AppStarting-");
        using (Bitmap image = new Bitmap(path))
        {
            Equal(255, image.GetPixel(32, 28).A, "hair retained in " + name);
            int spinnerHighlights = 0;
            for (int y = 1; y < image.Height - 1; y++)
            for (int x = 1; x < image.Width - 1; x++)
            {
                Color pixel = image.GetPixel(x, y);
                if (pixel.A == 0) continue;
                int neighbors = (image.GetPixel(x - 1, y).A + image.GetPixel(x + 1, y).A +
                                 image.GetPixel(x, y - 1).A + image.GetPixel(x, y + 1).A) / 255;
                True(neighbors > 0, "isolated pixel in " + name);
                if (animated && x <= 32 && y <= 28 && pixel.B - Math.Min(pixel.R, pixel.G) > 45)
                {
                    spinnerHighlights++;
                    continue;
                }
                if (neighbors == 4) continue;
                True(pixel.G < 100, "pale edge in " + name + " at " + x + "," + y);
            }
            if (animated) True(spinnerHighlights > 0, "spinner highlights retained in " + name);
        }
    }

    private static void ValidatePreview(string path)
    {
        True(File.Exists(path), path + " exists");
        using (Bitmap preview = new Bitmap(path))
        {
            Equal(64, preview.Width, path + " width");
            Equal(64, preview.Height, path + " height");
            Equal(0, preview.GetPixel(0, 0).A, path + " transparent corner");
            for (int y = 0; y < preview.Height; y++)
            {
                int opaque = 0;
                for (int x = 0; x < preview.Width; x++) if (preview.GetPixel(x, y).A > 0) opaque++;
                True(opaque < preview.Width, path + " contains no full-width source divider");
            }
        }
    }

    private static void ValidateAnimationGeometry(string output, string key)
    {
        Rectangle first = Rectangle.Empty;
        for (int frame = 0; frame < 4; frame++)
        {
            string path = Path.Combine(output, "previews", key + "-" + frame.ToString("00") + ".png");
            Rectangle bounds;
            using (Bitmap preview = new Bitmap(path)) bounds = OpaqueBounds(preview);
            True(bounds.Width >= 35 && bounds.Width <= 55, key + " frame " + frame + " visible width is comparable to static sprites");
            True(bounds.Height >= 40 && bounds.Height <= 55, key + " frame " + frame + " visible height is comparable to static sprites");
            if (frame == 0) first = bounds;
            else
            {
                True(Math.Abs(bounds.Width - first.Width) <= 3, key + " frame widths share geometry");
                True(Math.Abs(bounds.Height - first.Height) <= 3, key + " frame heights share geometry");
            }
        }
    }

    private static Rectangle OpaqueBounds(Bitmap bitmap)
    {
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                if (bitmap.GetPixel(x, y).A > 0)
                {
                    left = Math.Min(left, x); top = Math.Min(top, y);
                    right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                }
        return right < left ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    private static void ValidateHandHotspotTouchesFingertip(string output)
    {
        byte[] cursor = File.ReadAllBytes(Path.Combine(output, "64", "Hand.cur"));
        int hotspotX = U16(cursor, 10);
        int hotspotY = U16(cursor, 12);
        using (Bitmap preview = new Bitmap(Path.Combine(output, "previews", "Hand-00.png")))
        {
            int firstVisibleFingerRow = preview.Height;
            for (int y = 0; y < preview.Height; y++)
            {
                bool visible = false;
                for (int x = hotspotX - 2; x <= hotspotX + 2; x++) if (preview.GetPixel(x, y).A > 0) visible = true;
                if (visible) { firstVisibleFingerRow = y; break; }
            }
            Equal(firstVisibleFingerRow, hotspotY, "Hand hotspot y is the first visible fingertip row");
            True(preview.GetPixel(hotspotX, hotspotY).A > 0, "Hand hotspot lies on the visible fingertip");
        }
    }

    private static void ValidateNativeCursor(string path, int size, int? hotspotX, int? hotspotY)
    {
        IntPtr cursor = LoadImage(IntPtr.Zero, path, 2, size, size, 0x10);
        if (cursor == IntPtr.Zero) throw new Exception("LoadImageW rejected " + path + "; Win32=" + Marshal.GetLastWin32Error());
        try
        {
            if (hotspotX.HasValue)
            {
                IconInfo info;
                True(GetIconInfo(cursor, out info), "GetIconInfo " + path);
                try
                {
                    Equal(hotspotX.Value, (int)info.xHotspot, path + " native hotspot x");
                    Equal(hotspotY.Value, (int)info.yHotspot, path + " native hotspot y");
                }
                finally
                {
                    if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
                    if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
                }
            }
        }
        finally { DestroyIcon(cursor); }
    }

    private static byte[] Sha256(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream stream = File.OpenRead(path)) return sha.ComputeHash(stream);
    }

    private static string Hex(byte[] data) { return BitConverter.ToString(data).Replace("-", ""); }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    private static Dictionary<string, Chunk> ReadTopLevelChunks(byte[] data, int start, int end)
    {
        Dictionary<string, Chunk> result = new Dictionary<string, Chunk>();
        foreach (Chunk chunk in ReadChunks(data, start, end)) result[chunk.Id] = chunk;
        return result;
    }

    private static List<Chunk> ReadChunks(byte[] data, int start, int end)
    {
        List<Chunk> chunks = new List<Chunk>();
        int offset = start;
        while (offset + 8 <= end)
        {
            string id = Ascii(data, offset, 4);
            int size = I32(data, offset + 4);
            if (size < 0 || offset + 8 + size > end) throw new Exception("Malformed chunk " + id);
            chunks.Add(new Chunk(id, offset + 8, size));
            offset += 8 + size + (size & 1);
        }
        Equal(end, offset, "chunk boundary");
        return chunks;
    }

    private sealed class Chunk
    {
        public readonly string Id;
        public readonly int DataOffset;
        public readonly int Size;
        public Chunk(string id, int dataOffset, int size) { Id = id; DataOffset = dataOffset; Size = size; }
    }

    private static string TempPath(string extension)
    {
        return Path.Combine(Path.GetTempPath(), "blue-maid-asset-test-" + Guid.NewGuid().ToString("N") + "." + extension);
    }

    private static void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static ushort U16(byte[] data, int offset) { return BitConverter.ToUInt16(data, offset); }
    private static int I32(byte[] data, int offset) { return BitConverter.ToInt32(data, offset); }
    private static string Ascii(byte[] data, int offset, int count) { return System.Text.Encoding.ASCII.GetString(data, offset, count); }

    private static void Run(string name, Action test)
    {
        try { test(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + ex.Message); }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception(name + ": expected " + expected + ", got " + actual);
    }

    private static void True(bool value, string name)
    {
        if (!value) throw new Exception(name + ": expected true");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        catch (Exception ex) { throw new Exception("expected " + typeof(T).Name + ", got " + ex.GetType().Name); }
        throw new Exception("expected " + typeof(T).Name + ", but no exception was thrown");
    }
}
