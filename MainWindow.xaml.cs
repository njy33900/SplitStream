using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace SplitSteam;

public partial class MainWindow : Window
{
    readonly VideoPane[] pool = new VideoPane[9];
    VideoPane[] panes = [];
    readonly Preferences prefs = Preferences.Current;
    VideoPane selected = null!;
    bool sync, stats;
    VideoPane? focus;
    WindowState previous;
    VideoPane? previousFocus;
    bool fullscreen;

    public MainWindow()
    {
        InitializeComponent();
        for (int i = 0; i < pool.Length; i++)
        {
            var pane = pool[i] = new VideoPane(i + 1);
            pane.PreviewMouseDown += (_, _) => Select(pane);
            pane.Message += Notify;
            pane.SwapRequested += other => Swap(pane, other);
            pane.SoloRequested += () => { foreach (var item in panes) item.Muted = item != pane; };
            pane.SeekRequested += time =>
            {
                if (sync) foreach (var item in panes) if (item != pane) item.Jump(time);
            };
            pane.FilesDropped += paths => Expand(pane, paths);
            pane.ZoomRequested += () =>
            {
                if (fullscreen) Full(this, new RoutedEventArgs());
                else Zoom(focus == null ? pane : null);
            };
            pane.AudioChanged += UpdateAudio;
            pane.RepeatChanged += UpdateRepeat;
        }
        selected = pool[0];
        Layout(prefs.Count);
        SetupWindow();
        var args = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToArray();
        Loaded += (_, _) =>
        {
            for (int i = 0; i < Math.Min(pool.Length, prefs.Panes.Length); i++)
            {
                var state = prefs.Panes[i];
                pool[i].Restore(state, args.Length == 0 && prefs.Restore);
                if (i >= panes.Length) pool[i].Pause();
            }
            if (args.Length > 0) LoadFiles(panes[0], args);
        };
    }

    internal static OpenFileDialog Picker(bool many) => new()
    {
        Multiselect = many,
        Filter = "동영상|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.ts;*.m2ts;*.flv|모든 파일|*.*"
    };

    void OpenMany(object sender, RoutedEventArgs e)
    {
        var dialog = Picker(true);
        if (dialog.ShowDialog(this) == true)
            LoadFiles(panes.FirstOrDefault(p => p.Empty) ?? panes[0], dialog.FileNames);
    }

    void LoadFiles(VideoPane start, string[] paths)
    {
        var files = paths.Where(File.Exists).ToArray();
        if (files.Length == 0) return;
        if (files.Length > 1 || focus != start) Zoom(null);
        var targets = panes.OrderBy(p => p == start ? 0 : p.Empty ? 1 : 2).ToArray();
        for (int i = 0; i < Math.Min(targets.Length, files.Length); i++)
            targets[i].Replace(files.Where((_, n) => n % targets.Length == i));
        Select(start);
        Notify($"{files.Length}개 영상 · {Math.Min(files.Length, targets.Length)}개 화면에 배치");
    }

    void Zoom(VideoPane? selected)
    {
        focus = selected;
        Wall.Columns = selected != null ? 1 : panes.Length switch
        {
            1 => 1,
            2 or 3 => prefs.Stacked ? 1 : panes.Length,
            6 or 9 => 3,
            _ => 2
        };
        Wall.Rows = selected != null ? 1 : panes.Length / Wall.Columns;
        if (selected != null) Select(selected);
        foreach (var pane in panes)
            pane.Visibility = selected == null || pane == selected ? Visibility.Visible : Visibility.Collapsed;
    }

    void PlayAll(object? sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Play());
    void PauseAll(object? sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Pause());
    void RestartAll(object sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Play(true));
    void ToggleRepeatAll(object sender, RoutedEventArgs e)
    {
        bool enable = panes.Any(p => !p.Repeating);
        foreach (var pane in panes) pane.SetRepeat(enable);
    }

    void UpdateRepeat()
    {
        int count = panes.Count(p => p.Repeating);
        bool all = count == panes.Length;
        RepeatAll.Content = all ? "전체 반복 켜짐" : count == 0 ? "전체 반복 꺼짐" : $"반복 {count}/{panes.Length}";
        RepeatAll.Style = (Style)FindResource(all ? "PrimaryButtonStyle" : typeof(System.Windows.Controls.Button));
    }

    void MuteAll(object sender, RoutedEventArgs e)
    {
        bool mute = panes.Any(p => !p.Muted);
        foreach (var pane in panes) pane.Muted = mute;
    }
    void UpdateAudio() => Audio.Content = panes.All(p => p.Muted) ? "전체 소리 켜기" : "전체 음소거";

    void Full(object? sender, RoutedEventArgs e)
    {
        fullscreen = !fullscreen;
        Floating.Visibility = Visibility.Collapsed;
        Cursor = null;
        idle.Stop();
        if (fullscreen) idle.Start();
        Toolbar.Visibility = Footer.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        Wall.Margin = fullscreen ? new Thickness(0) : new Thickness(12, 8, 12, 8);
        foreach (var pane in panes) pane.SetFullscreen(fullscreen);

        if (fullscreen)
        {
            previousFocus = focus;
            Zoom(null);
            previous = WindowState;
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = previous;
            Zoom(previousFocus);
        }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && HandleKey(e.Key, e.IsRepeat)) { e.Handled = true; return; }
        if (e.IsRepeat) return;
        switch (e.Key)
        {
            case Key.Space:
                if (panes.Any(p => p.Playing)) PauseAll(this, e);
                else PlayAll(this, e);
                break;
            case Key.R when Keyboard.Modifiers == ModifierKeys.None: ToggleRepeatAll(this, e); break;
            case Key.F11: Full(this, e); break;
            case Key.Escape when focus != null: Zoom(null); break;
            case Key.Escape when fullscreen: Full(this, e); break;
            case Key.O when Keyboard.Modifiers == ModifierKeys.Control: OpenMany(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
