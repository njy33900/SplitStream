using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace SplitSteam;

public partial class MainWindow : Window
{
    readonly VideoPane[] panes = new VideoPane[4];
    VideoPane? focus;
    WindowState previous;

    public MainWindow()
    {
        InitializeComponent();
        for (int i = 0; i < panes.Length; i++)
        {
            var pane = panes[i] = new VideoPane(i + 1);
            Wall.Children.Add(pane);
            pane.FilesDropped += files => LoadFiles(pane, files);
            pane.ZoomRequested += () => Zoom(focus == null ? pane : null);
            pane.AudioChanged += UpdateAudio;
        }
        Closed += (_, _) => Array.ForEach(panes, p => p.Clear());
        var args = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToArray();
        if (args.Length > 0) Loaded += (_, _) => LoadFiles(panes[0], args);
    }

    internal static OpenFileDialog Picker(bool many) => new()
    {
        Multiselect = many,
        Filter = "동영상|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.ts|모든 파일|*.*"
    };

    void OpenMany(object sender, RoutedEventArgs e)
    {
        var dialog = Picker(true);
        if (dialog.ShowDialog(this) == true)
            LoadFiles(panes.FirstOrDefault(p => p.Empty) ?? panes[0], dialog.FileNames);
    }

    void LoadFiles(VideoPane start, string[] paths)
    {
        var files = paths.Where(File.Exists).Take(4).ToArray();
        if (files.Length == 0) return;
        if (files.Length > 1 || focus != start) Zoom(null);
        var targets = panes.OrderBy(p => p == start ? 0 : p.Empty ? 1 : 2).ToArray();
        for (int i = 0; i < files.Length; i++) targets[i].Open(files[i]);
    }

    void Zoom(VideoPane? selected)
    {
        focus = selected;
        Wall.Columns = Wall.Rows = selected == null ? 2 : 1;
        foreach (var pane in panes)
            pane.Visibility = selected == null || pane == selected ? Visibility.Visible : Visibility.Collapsed;
    }

    void PlayAll(object? sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Play());
    void PauseAll(object? sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Pause());
    void RestartAll(object sender, RoutedEventArgs e) => Array.ForEach(panes, p => p.Play(true));
    void MuteAll(object sender, RoutedEventArgs e)
    {
        bool mute = panes.Any(p => !p.Muted);
        foreach (var pane in panes) pane.Muted = mute;
    }
    void UpdateAudio() => Audio.Content = panes.All(p => p.Muted) ? "전체 소리 켜기" : "전체 음소거";

    void Full(object? sender, RoutedEventArgs e)
    {
        if (WindowStyle == WindowStyle.None)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = previous;
        }
        else
        {
            previous = WindowState;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat) return;
        switch (e.Key)
        {
            case Key.Space:
                if (panes.Any(p => p.Playing)) PauseAll(this, e);
                else PlayAll(this, e);
                break;
            case Key.F11: Full(this, e); break;
            case Key.Escape when focus != null: Zoom(null); break;
            case Key.Escape when WindowStyle == WindowStyle.None: Full(this, e); break;
            case Key.O when Keyboard.Modifiers == ModifierKeys.Control: OpenMany(this, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
