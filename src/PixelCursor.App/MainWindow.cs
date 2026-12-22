using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PixelCursor.Core;

namespace PixelCursor.App
{
    internal sealed class ThemeCard
    {
        public ThemePackage Package { get; set; }
        public string Name { get { return Package.Manifest.Name; } }
        public ImageSource Cover { get; set; }
    }

    internal sealed class RoleCard
    {
        public ThemeRole Role { get; set; }
        public string Label { get { return Role.Label; } }
        public string Badge { get { return Role.PreviewFrames.Length > 1 ? "动画" : ""; } }
        public ImageSource Image { get; set; }
        public Cursor Cursor { get; set; }
    }

    internal sealed class MainWindow : Window
    {
        private readonly string _themesDirectory;
        private readonly CursorService _service;
        private readonly FrameworkElement _view;
        private readonly ListBox _themeList;
        private readonly ListBox _roleList;
        private readonly ComboBox _sizeBox;
        private readonly DispatcherTimer _animationTimer;
        private readonly Dictionary<string, Cursor> _cursors = new Dictionary<string, Cursor>();
        private readonly Dictionary<string, BitmapSource> _images = new Dictionary<string, BitmapSource>();
        private ThemePackage _theme;
        private ThemeRole _selectedRole;
        private BitmapSource[] _frames = new BitmapSource[0];
        private int _frameIndex;
        private int _size = 48;
        private bool _loading;
        private bool _operating;
        private readonly List<string> _previewErrors = new List<string>();

        public MainWindow(string applicationDirectory)
        {
            Title = "像素光标 · Pixel Cursor";
            Rect workArea = SystemParameters.WorkArea;
            Width = Math.Min(1260, workArea.Width);
            Height = Math.Min(870, workArea.Height);
            MinWidth = Math.Min(640, workArea.Width);
            MinHeight = Math.Min(480, workArea.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.White;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            _themesDirectory = Path.Combine(applicationDirectory, "themes");
            string dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelCursor");
            _service = new CursorService(dataDirectory, new WindowsCursorBackend());
            using (var stream = File.OpenRead(Path.Combine(applicationDirectory, "MainView.xaml")))
                _view = (FrameworkElement)XamlReader.Load(stream);
            // Keep the layout readable while making all controls reachable on small/scaled desktops.
            _view.MinWidth = 1060;
            _view.MinHeight = 800;
            Content = new ScrollViewer {
                Content = _view,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                CanContentScroll = false
            };
            _themeList = Find<ListBox>("ThemeList");
            _roleList = Find<ListBox>("RoleList");
            _sizeBox = Find<ComboBox>("SizeBox");
            _animationTimer = new DispatcherTimer(DispatcherPriority.Render);
            _animationTimer.Tick += AdvanceFrame;
            _themeList.SelectionChanged += delegate { if (!_loading) SelectTheme(); };
            _roleList.SelectionChanged += delegate { if (!_loading) SelectRole(); };
            _sizeBox.SelectionChanged += delegate
            {
                if (_loading || _sizeBox.SelectedItem == null) return;
                _size = (int)((ComboBoxItem)_sizeBox.SelectedItem).Tag;
                LoadRoleCards(_selectedRole == null ? "Arrow" : _selectedRole.Key);
                if (_previewErrors.Count == 0) Status("已预览 " + _size + " px。点击「应用这个主题」后，系统光标才会使用这个大小。", false);
            };
            Find<CheckBox>("DarkBackgroundCheck").Checked += delegate { SetPreviewDark(true); };
            Find<CheckBox>("DarkBackgroundCheck").Unchecked += delegate { SetPreviewDark(false); };
            Find<Button>("ApplyButton").Click += delegate { RunOperation(delegate { _service.Apply(_theme, _size); }, "已应用「" + (_theme == null ? "" : _theme.Manifest.Name) + "」· " + _size + " px。关闭程序后仍然有效。"); };
            Find<Button>("RestoreButton").Click += delegate { RunOperation(_service.RestoreOriginal, "已恢复应用主题前的光标方案。"); };
            Find<Button>("DefaultButton").Click += delegate { RunOperation(_service.RestoreWindowsDefault, "已恢复 Windows 默认光标。"); };
            Find<Button>("RefreshThemesButton").Click += delegate { LoadThemes(); };
            Find<Button>("OpenThemesButton").Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _themesDirectory + "\"") { UseShellExecute = true }); }
                catch (Exception ex) { Status("无法打开主题文件夹：" + ex.Message, true); }
            };
            Find<Button>("LinkProbe").Click += delegate { Status("点击成功。这里只试用光标，不会打开网页。", false); };
            Find<Thumb>("ResizeProbe").DragDelta += delegate(object sender, DragDeltaEventArgs e)
            {
                var border = (Border)((FrameworkElement)((Thumb)sender).Parent).Parent;
                double width = double.IsNaN(border.Width) ? border.ActualWidth : border.Width;
                border.Width = Math.Max(125, Math.Min(220, width + e.HorizontalChange));
                border.HorizontalAlignment = HorizontalAlignment.Left;
            };
            Closed += delegate { DisposePreviews(); };
            LoadThemes();
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            T element = _view.FindName(name) as T;
            if (element == null) throw new InvalidOperationException("界面缺少控件：" + name);
            return element;
        }

        private void LoadThemes()
        {
            string previousId = _theme == null ? _service.ActiveThemeId : _theme.Manifest.Id;
            _loading = true;
            try
            {
                _images.Clear();
                List<string> errors;
                List<ThemePackage> packages = ThemeCatalog.Load(_themesDirectory, out errors);
                var cards = new List<ThemeCard>();
                foreach (ThemePackage package in packages)
                {
                    try
                    {
                        // A PNG signature alone does not establish that its pixels can be decoded.
                        // Isolate the entire invalid package before it can enter selection handlers.
                        foreach (ThemeRole role in package.Manifest.Roles)
                            foreach (string preview in package.GetPreviewPaths(role.Key)) LoadImage(preview);
                        cards.Add(new ThemeCard { Package = package, Cover = LoadImage(package.GetPreviewPaths("Arrow")[0]) });
                    }
                    catch (Exception ex) { errors.Add(package.Manifest.Name + "：" + ex.Message); }
                }
                _themeList.ItemsSource = cards;
                _themeList.SelectedItem = cards.FirstOrDefault(c => c.Package.Manifest.Id == previousId) ?? cards.FirstOrDefault();
                _loading = false;
                SelectTheme();
                if (errors.Count > 0) Status("部分主题未加载：" + string.Join("；", errors.ToArray()), true);
                else if (_previewErrors.Count == 0) Status("当前仅预览。点击「应用这个主题」后才会修改系统光标。", false);
            }
            catch (Exception ex) { Status("主题加载失败：" + ex.Message, true); }
            finally { _loading = false; RefreshButtons(); }
        }

        private void SelectTheme()
        {
            var card = _themeList.SelectedItem as ThemeCard;
            _theme = card == null ? null : card.Package;
            if (_theme == null)
            {
                _roleList.ItemsSource = null;
                ClearPreviewResources();
                _previewErrors.Clear();
                _loading = true;
                try { _sizeBox.Items.Clear(); }
                finally { _loading = false; }
                Find<TextBlock>("ThemeHeading").Text = "暂无可用主题";
                Find<TextBlock>("ThemeDescription").Text = "将完整主题包放入 themes 文件夹，然后刷新列表。";
                RefreshButtons();
                return;
            }
            Find<TextBlock>("ThemeHeading").Text = _theme.Manifest.Name;
            Find<TextBlock>("ThemeDescription").Text = _theme.Manifest.Description;
            Icon = card.Cover;
            _loading = true;
            try
            {
                _sizeBox.Items.Clear();
                _size = _service.ActiveThemeId == _theme.Manifest.Id && _theme.Manifest.Sizes.Contains(_service.ActiveSize)
                    ? _service.ActiveSize : _theme.Manifest.DefaultSize;
                foreach (int size in _theme.Manifest.Sizes)
                {
                    var option = new ComboBoxItem { Content = (size <= 32 ? "小巧" : size <= 48 ? "标准" : "清晰") + " · " + size + " px", Tag = size };
                    _sizeBox.Items.Add(option);
                    if (size == _size) _sizeBox.SelectedItem = option;
                }
            }
            finally { _loading = false; }
            LoadRoleCards("Arrow");
            RefreshButtons();
        }

        private void LoadRoleCards(string selectedKey)
        {
            if (_theme == null) return;
            _loading = true;
            _previewErrors.Clear();
            try
            {
                _roleList.ItemsSource = null;
                ClearPreviewResources();
                var cards = new List<RoleCard>();
                foreach (ThemeRole role in _theme.Manifest.Roles)
                {
                    Cursor cursor = null;
                    try
                    {
                        cursor = new Cursor(_theme.GetCursorPath(role.Key, _size));
                        _cursors.Add(role.Key, cursor);
                    }
                    catch (Exception ex) { _previewErrors.Add(role.Label + "：" + ex.Message); }
                    cards.Add(new RoleCard { Role = role, Image = LoadImage(_theme.GetPreviewPaths(role.Key)[0]), Cursor = cursor ?? Cursors.Arrow });
                }
                _roleList.ItemsSource = cards;
                _roleList.SelectedItem = cards.FirstOrDefault(c => c.Role.Key == selectedKey) ?? cards.FirstOrDefault();
                SetProbeCursor(Find<TextBox>("TextProbe"), "IBeam");
                SetProbeCursor(Find<Button>("LinkProbe"), "Hand");
                SetProbeCursor(Find<Thumb>("ResizeProbe"), "SizeWE");
                SelectRole();
            }
            catch (Exception ex)
            {
                _roleList.ItemsSource = null;
                ClearPreviewResources();
                _previewErrors.Add("主题预览未能完整加载：" + ex.Message);
            }
            finally { _loading = false; }
            if (_previewErrors.Count > 0) Status("部分光标不能试用：" + string.Join("；", _previewErrors.ToArray()), true);
            RefreshButtons();
        }

        private void SetProbeCursor(FrameworkElement element, string key)
        {
            Cursor cursor;
            element.Cursor = _cursors.TryGetValue(key, out cursor) ? cursor : Cursors.Arrow;
            element.ForceCursor = true;
        }

        private BitmapSource LoadImage(string path)
        {
            BitmapSource cached;
            if (_images.TryGetValue(path, out cached)) return cached;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(Path.GetFullPath(path));
            image.EndInit();
            image.Freeze();
            _images.Add(path, image);
            return image;
        }

        private void SelectRole()
        {
            var card = _roleList.SelectedItem as RoleCard;
            if (card == null || _theme == null) return;
            _selectedRole = card.Role;
            _animationTimer.Stop();
            _frames = _theme.GetPreviewPaths(card.Role.Key).Select(LoadImage).ToArray();
            _frameIndex = 0;
            Find<TextBlock>("SelectedRoleName").Text = card.Role.Label;
            Find<Border>("HeroBackground").Cursor = card.Cursor;
            Find<Border>("HeroBackground").ForceCursor = true;
            Find<Image>("ActualSizeImage").Cursor = card.Cursor;
            Find<Image>("ActualSizeImage").Width = _size;
            Find<Image>("ActualSizeImage").Height = _size;
            ShowFrame();
            if (_frames.Length > 1) _animationTimer.Start();
        }

        private void AdvanceFrame(object sender, EventArgs args)
        {
            if (_frames.Length == 0) return;
            _frameIndex = (_frameIndex + 1) % _frames.Length;
            ShowFrame();
        }

        private void ShowFrame()
        {
            if (_frames.Length == 0) return;
            Find<Image>("HeroImage").Source = _frames[_frameIndex];
            Find<Image>("ActualSizeImage").Source = _frames[_frameIndex];
            Find<TextBlock>("FrameCaption").Text = _frames.Length > 1 ? "动画预览 · " + (_frameIndex + 1) + " / " + _frames.Length : "静态光标 · " + _theme.Manifest.Name;
            int[] durations = _selectedRole.FrameDurationsMs;
            _animationTimer.Interval = TimeSpan.FromMilliseconds(durations != null && durations.Length > _frameIndex ? Math.Max(16, durations[_frameIndex]) : 200);
        }

        private void RunOperation(Action action, string successMessage)
        {
            if (_operating) return;
            _operating = true;
            RefreshButtons();
            try
            {
                Status("正在检查文件并更新光标方案…", false);
                action();
                Status(successMessage, false);
            }
            catch (Exception ex)
            {
                Status("操作未完成：" + ex.Message, true);
                MessageBox.Show(this, ex.Message, "光标方案未完成更新", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { _operating = false; RefreshButtons(); }
        }

        private void RefreshButtons()
        {
            Find<Button>("ApplyButton").IsEnabled = !_operating && _theme != null && _previewErrors.Count == 0;
            Find<Button>("RestoreButton").IsEnabled = !_operating && _service.HasBackup;
            Find<Button>("DefaultButton").IsEnabled = !_operating;
            Find<Button>("RefreshThemesButton").IsEnabled = !_operating;
            _themeList.IsEnabled = !_operating;
            _sizeBox.IsEnabled = !_operating && _theme != null;
            Find<TextBlock>("AppliedBadge").Text = string.IsNullOrEmpty(_service.ActiveThemeId) ? "尚未应用" : "上次应用 · " + _service.ActiveSize + " px";
        }

        private void Status(string message, bool warning)
        {
            Find<TextBlock>("StatusText").Text = message;
            Find<TextBlock>("StatusText").Foreground = new SolidColorBrush(warning ? Color.FromRgb(173, 88, 45) : Color.FromRgb(113, 133, 159));
        }

        public void SetPreviewDark(bool dark)
        {
            Find<Border>("HeroBackground").Background = dark ? new SolidColorBrush(Color.FromRgb(31, 42, 62)) : (Brush)_view.FindResource("Checker");
            Find<CheckBox>("DarkBackgroundCheck").IsChecked = dark;
        }

        public void ExercisePreview()
        {
            if (_theme == null) throw new InvalidOperationException("No complete theme loaded.");
            var choices = _sizeBox.Items.Cast<ComboBoxItem>().ToArray();
            foreach (ComboBoxItem choice in choices)
            {
                _sizeBox.SelectedItem = choice;
                if (_previewErrors.Count > 0) throw new InvalidOperationException(string.Join("; ", _previewErrors.ToArray()));
                if (_roleList.Items.Count != 17) throw new InvalidOperationException("Expected 17 cursor states.");
                foreach (RoleCard card in _roleList.Items)
                {
                    _roleList.SelectedItem = card;
                    if (_frames.Length != card.Role.PreviewFrames.Length) throw new InvalidOperationException("Preview frame mismatch.");
                    for (int frame = 0; frame < _frames.Length; frame++) AdvanceFrame(this, EventArgs.Empty);
                    if (_frameIndex != 0) throw new InvalidOperationException("Animation does not loop to the first frame.");
                }
            }
            _sizeBox.SelectedItem = choices.First(c => (int)c.Tag == _theme.Manifest.DefaultSize);
            _roleList.SelectedIndex = 0;
        }

        private void ClearPreviewResources()
        {
            _animationTimer.Stop();
            _selectedRole = null;
            _frames = new BitmapSource[0];
            Find<Image>("HeroImage").Source = null;
            Find<Image>("ActualSizeImage").Source = null;
            Find<TextBlock>("SelectedRoleName").Text = "暂无预览";
            Find<TextBlock>("FrameCaption").Text = "";
            // Detach every visual reference before releasing its native cursor handle.
            Find<Border>("HeroBackground").Cursor = Cursors.Arrow;
            Find<Image>("ActualSizeImage").Cursor = Cursors.Arrow;
            Find<TextBox>("TextProbe").Cursor = Cursors.Arrow;
            Find<Button>("LinkProbe").Cursor = Cursors.Arrow;
            Find<Thumb>("ResizeProbe").Cursor = Cursors.Arrow;
            foreach (Cursor cursor in _cursors.Values) cursor.Dispose();
            _cursors.Clear();
        }

        public void DisposePreviews()
        {
            _roleList.ItemsSource = null;
            ClearPreviewResources();
        }
    }
}
