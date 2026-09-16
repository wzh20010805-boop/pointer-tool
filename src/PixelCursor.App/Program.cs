using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PixelCursor.App
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                bool render = args.Length >= 2 && args[0] == "--render-preview";
                bool smoke = args.Length >= 1 && args[0] == "--smoke-test";
                bool mutexCreated;
                using (var mutex = new Mutex(true, "Local\\PixelCursor.App.v1", out mutexCreated))
                {
                    if (!mutexCreated && !render && !smoke)
                    {
                        MessageBox.Show("像素光标已经打开，请切换到已有窗口。", "像素光标");
                        return 0;
                    }
                    var app = new Application();
                    app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    var window = new MainWindow(AppDomain.CurrentDomain.BaseDirectory);
                    if (render || smoke)
                    {
                        string output = render ? Path.GetFullPath(args[1]) : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "smoke-preview.png");
                        if (args.Length > 2 && args[2] == "dark") window.SetPreviewDark(true);
                        window.ExercisePreview();
                        var content = (FrameworkElement)window.Content;
                        content.Measure(new Size(1240, 800));
                        content.Arrange(new Rect(0, 0, 1240, 800));
                        content.UpdateLayout();
                        var bitmap = new RenderTargetBitmap(1240, 800, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(content);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        Directory.CreateDirectory(Path.GetDirectoryName(output));
                        using (var stream = File.Create(output)) encoder.Save(stream);
                        window.DisposePreviews();
                        return 0;
                    }
                    app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                    {
                        ReportError(e.Exception);
                        e.Handled = true;
                    };
                    app.Run(window);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (args.Length > 0)
                {
                    // Diagnostic mode is noninteractive and must return a failing exit code.
                    string errorPath = args.Length >= 2 && args[0] == "--render-preview" ? Path.GetFullPath(args[1]) + ".error.txt" : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "diagnostic-error.txt");
                    try { File.WriteAllText(errorPath, ex.ToString()); } catch { }
                }
                else ReportError(ex);
                return 1;
            }
        }

        private static void ReportError(Exception ex)
        {
            string log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelCursor", "error.log");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log));
                File.AppendAllText(log, DateTime.Now.ToString("u") + "\r\n" + ex + "\r\n\r\n");
            }
            catch { log = "无法写入错误日志"; }
            MessageBox.Show("操作未完成：" + ex.Message + "\n\n" + log, "像素光标", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
