using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PixelCursor.App;

internal static class UiTests
{
    private static string releaseDirectory;
    private static string workDirectory;
    private static int failures;

    [STAThread]
    private static int Main(string[] args)
    {
        releaseDirectory = Path.GetFullPath(args[0]);
        workDirectory = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(workDirectory);
        var application = new Application();
        Run("bundled themes switch between maid and dragon", BundledThemesSwitch);
        Run("corrupt non-cover PNG excludes only its theme", CorruptThemeIsIsolated);
        Run("empty refreshed catalog clears stale preview cursors", EmptyCatalogClearsPreviews);
        Run("small viewport scrolls to every action", SmallViewportCanReachActions);
        Run("size selection updates preview and prompts application", SizeSelectionPromptsApplication);
        Console.WriteLine(failures == 0 ? "PASS: UI regression tests" : "FAIL: " + failures + " UI regression test(s)");
        application.Shutdown();
        return failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try { test(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }

    private static string Fixture()
    {
        string root = Path.Combine(workDirectory, "ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.Copy(Path.Combine(releaseDirectory, "MainView.xaml"), Path.Combine(root, "MainView.xaml"));
        CopyDirectory(Path.Combine(releaseDirectory, "themes", "blue-maid"), Path.Combine(root, "themes", "blue-maid"));
        return root;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (string child in Directory.GetDirectories(source)) CopyDirectory(child, Path.Combine(target, Path.GetFileName(child)));
    }

    private static T Find<T>(MainWindow window, string name) where T : FrameworkElement
    {
        var root = (FrameworkElement)window.Content;
        var scroll = root as ScrollViewer;
        if (scroll != null) root = (FrameworkElement)scroll.Content;
        return (T)root.FindName(name);
    }

    private static void SelectSize(ComboBox choices, int size)
    {
        foreach (ComboBoxItem item in choices.Items)
        {
            if ((int)item.Tag == size) { choices.SelectedItem = item; return; }
        }
        throw new Exception("Missing size option: " + size);
    }

    private static void BundledThemesSwitch()
    {
        string root = Fixture();
        CopyDirectory(Path.Combine(releaseDirectory, "themes", "white-dragon"), Path.Combine(root, "themes", "white-dragon"));
        var window = new MainWindow(root);
        try
        {
            var themes = Find<ListBox>(window, "ThemeList");
            if (themes.Items.Count != 2) throw new Exception("Expected both built-in themes.");
            var heading = Find<TextBlock>(window, "ThemeHeading");
            var caption = Find<TextBlock>(window, "FrameCaption");
            themes.SelectedIndex = 0;
            string first = heading.Text;
            if (caption.Text != "静态光标 · " + first) throw new Exception("Wrong first preview caption.");
            themes.SelectedIndex = 1;
            if (first == heading.Text || !(first + heading.Text).Contains("白色小龙娘"))
                throw new Exception("Theme selection did not update the heading.");
            if (caption.Text != "静态光标 · " + heading.Text) throw new Exception("Stale preview caption after switch.");
            if (!Find<Button>(window, "ApplyButton").IsEnabled) throw new Exception("Second theme unavailable.");
            window.ExercisePreview();
            themes.SelectedIndex = 0;
            if (first != heading.Text) throw new Exception("Failed to switch back.");
            window.ExercisePreview();
        }
        finally { window.DisposePreviews(); window.Close(); }
    }

    private static void CorruptThemeIsIsolated()
    {
        string root = Fixture();
        string invalid = Path.Combine(root, "themes", "invalid-preview");
        CopyDirectory(Path.Combine(root, "themes", "blue-maid"), invalid);
        string manifest = Path.Combine(invalid, "theme.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("blue-maid", "invalid-preview"));
        // Valid PNG signature passes the lightweight catalog header check; WPF must reject the missing image data.
        File.WriteAllBytes(Path.Combine(invalid, "previews", "IBeam-00.png"), new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var window = new MainWindow(root);
        try
        {
            if (Find<ListBox>(window, "ThemeList").Items.Count != 1) throw new Exception("Broken preview package was not excluded.");
            if (!Find<Button>(window, "ApplyButton").IsEnabled) throw new Exception("Valid remaining theme should remain usable.");
            if (!Find<TextBlock>(window, "StatusText").Text.Contains("部分主题未加载")) throw new Exception("Missing invalid-theme warning.");
            window.ExercisePreview();
        }
        finally { window.DisposePreviews(); window.Close(); }
    }

    private static void EmptyCatalogClearsPreviews()
    {
        string root = Fixture();
        var window = new MainWindow(root);
        try
        {
            // This is a disposable fixture created above, never the bundled theme.
            File.Delete(Path.Combine(root, "themes", "blue-maid", "theme.json"));
            Find<Button>(window, "RefreshThemesButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Find<ListBox>(window, "ThemeList").Items.Count != 0) throw new Exception("Catalog did not refresh.");
            if (Find<Button>(window, "ApplyButton").IsEnabled) throw new Exception("Apply is enabled without a theme.");
            if (Find<Image>(window, "HeroImage").Source != null) throw new Exception("Stale hero image remains.");
            if (Find<TextBox>(window, "TextProbe").Cursor != Cursors.Arrow) throw new Exception("Stale theme cursor remains on text probe.");
            if (Find<Border>(window, "HeroBackground").Cursor != Cursors.Arrow) throw new Exception("Stale theme cursor remains on hero.");
        }
        finally { window.DisposePreviews(); window.Close(); }
    }

    private static void SmallViewportCanReachActions()
    {
        var window = new MainWindow(Fixture());
        try
        {
            var viewport = window.Content as ScrollViewer;
            if (viewport == null) throw new Exception("Small windows have no scrolling fallback.");
            viewport.Measure(new Size(960, 600));
            viewport.Arrange(new Rect(0, 0, 960, 600));
            viewport.UpdateLayout();
            if (viewport.ScrollableHeight <= 0 || viewport.ScrollableWidth <= 0) throw new Exception("Overflow is not reachable by scrolling.");
            viewport.ScrollToBottom();
            viewport.UpdateLayout();
            var apply = Find<Button>(window, "ApplyButton");
            Point position = apply.TransformToAncestor(viewport).Transform(new Point(0, 0));
            if (position.Y < 0 || position.Y + apply.ActualHeight > 600) throw new Exception("Apply remains outside the scrolled viewport.");
        }
        finally { window.DisposePreviews(); window.Close(); }
    }

    private static void SizeSelectionPromptsApplication()
    {
        var window = new MainWindow(Fixture());
        try
        {
            var choices = Find<ComboBox>(window, "SizeBox");
            foreach (int initialSize in new[] { 32, 48, 64 })
            {
                // Exercise the assertion from every possible persisted starting selection. Always
                // select 64 first so the final 64 -> 32 assignment raises SelectionChanged.
                SelectSize(choices, initialSize);
                SelectSize(choices, 64);
                SelectSize(choices, 32);
                var preview = Find<Image>(window, "ActualSizeImage");
                if (preview.Width != 32 || preview.Height != 32) throw new Exception("Size selection did not update the preview size from initial " + initialSize + ".");
                string status = Find<TextBlock>(window, "StatusText").Text;
                if (!status.Contains("32") || !status.Contains("应用")) throw new Exception("Size change from initial " + initialSize + " does not explain that the 32px preview must be applied.");
            }
        }
        finally { window.DisposePreviews(); window.Close(); }
    }
}
