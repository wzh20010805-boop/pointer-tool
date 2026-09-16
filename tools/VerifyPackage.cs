using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using PixelCursor.Core;

internal static class VerifyPackage
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool Icon;
        public uint X;
        public uint Y;
        public IntPtr Mask;
        public IntPtr Color;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr obj);

    private static int Main(string[] args)
    {
        try
        {
            ThemePackage theme = ThemeCatalog.LoadPackage(Path.GetFullPath(args[0]));
            int cursorCount = 0, previewCount = 0;
            foreach (ThemeRole role in theme.Manifest.Roles)
            {
                foreach (int size in theme.Manifest.Sizes)
                {
                    string path = theme.GetCursorPath(role.Key, size);
                    IntPtr handle = LoadImage(IntPtr.Zero, path, 2, size, size, 0x10);
                    if (handle == IntPtr.Zero) throw new Exception(role.Key + " / " + size + " native load failed: " + Marshal.GetLastWin32Error());
                    IconInfo info = new IconInfo();
                    try
                    {
                        if (!GetIconInfo(handle, out info)) throw new Exception("GetIconInfo failed for " + role.Key);
                        if (info.X >= size || info.Y >= size) throw new Exception("Hotspot outside canvas: " + role.Key);
                        if (info.Color == IntPtr.Zero) throw new Exception("Expected color cursor: " + role.Key);
                        using (Bitmap bitmap = Bitmap.FromHbitmap(info.Color))
                            if (bitmap.Width != size || bitmap.Height != size) throw new Exception("Native size mismatch: " + role.Key);
                        if (path.EndsWith(".cur", StringComparison.OrdinalIgnoreCase))
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            if (BitConverter.ToUInt16(bytes, 10) != info.X || BitConverter.ToUInt16(bytes, 12) != info.Y)
                                throw new Exception("Native hotspot differs from encoded hotspot: " + role.Key);
                        }
                    }
                    finally
                    {
                        if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
                        if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
                        DestroyCursor(handle);
                    }
                    cursorCount++;
                }
                string[] frames = theme.GetPreviewPaths(role.Key);
                if (frames.Length != (role.Key == "Wait" || role.Key == "AppStarting" ? 4 : 1)) throw new Exception("Unexpected frame count: " + role.Key);
                foreach (string path in frames)
                {
                    using (var bitmap = new Bitmap(path))
                    {
                        if (bitmap.Width != 64 || bitmap.Height != 64) throw new Exception("Preview size mismatch: " + role.Key);
                        if (bitmap.GetPixel(0, 0).A != 0) throw new Exception("Preview background not transparent: " + role.Key);
                        int opaque = 0;
                        for (int y = 0; y < bitmap.Height; y++)
                            for (int x = 0; x < bitmap.Width; x++) if (bitmap.GetPixel(x, y).A > 0) opaque++;
                        if (opaque < 100 || opaque > 3700) throw new Exception("Unexpected visible sprite extent: " + role.Key);
                    }
                    previewCount++;
                }
            }
            Console.WriteLine("PASS: " + cursorCount + " native cursor loads/dimensions/hotspots; " + previewCount + " transparent PNG previews. No system settings changed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
