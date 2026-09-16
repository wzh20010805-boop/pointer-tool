using System;
using System.IO;

namespace CursorAssetBuilder
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length != 2)
            {
                Console.Error.WriteLine("Usage: CursorAssetBuilder.exe <approved-source.png> <theme-output-directory>");
                return 2;
            }

            try
            {
                string output = Path.GetFullPath(args[1]);
                string contactSheet = FindContactSheetPath(output);
                ThemeBuilder.Build(args[0], output, contactSheet);
                Console.WriteLine("Built blue-maid theme: " + output);
                Console.WriteLine("Visual QA contact sheet: " + contactSheet);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        private static string FindContactSheetPath(string output)
        {
            DirectoryInfo directory = new DirectoryInfo(output);
            if (directory.Parent != null && directory.Parent.Parent != null &&
                String.Equals(directory.Parent.Name, "themes", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(directory.Parent.Parent.FullName, "artifacts", "blue-maid-assets-contact-sheet.png");
            return Path.Combine(directory.Parent == null ? directory.FullName : directory.Parent.FullName, "artifacts", "blue-maid-assets-contact-sheet.png");
        }
    }
}
