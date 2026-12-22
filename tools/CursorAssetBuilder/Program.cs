using System;
using System.IO;

namespace CursorAssetBuilder
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length < 2 || args.Length > 3)
            {
                Console.Error.WriteLine("Usage: CursorAssetBuilder.exe <approved-source.png> <theme-output-directory> [theme-id]");
                return 2;
            }

            try
            {
                string output = Path.GetFullPath(args[1]);
                string themeId = args.Length == 3 ? args[2] : "blue-maid";
                string contactSheet = FindContactSheetPath(output, themeId);
                ThemeBuilder.Build(args[0], output, contactSheet, themeId);
                Console.WriteLine("Built " + themeId + " theme: " + output);
                Console.WriteLine("Visual QA contact sheet: " + contactSheet);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        private static string FindContactSheetPath(string output, string themeId)
        {
            DirectoryInfo directory = new DirectoryInfo(output);
            if (directory.Parent != null && directory.Parent.Parent != null &&
                String.Equals(directory.Parent.Name, "themes", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(directory.Parent.Parent.FullName, "artifacts", themeId + "-assets-contact-sheet.png");
            return Path.Combine(directory.Parent == null ? directory.FullName : directory.Parent.FullName, "artifacts", themeId + "-assets-contact-sheet.png");
        }
    }
}
