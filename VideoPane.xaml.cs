using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SplitSteam;

public partial class VideoPane : UserControl
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    bool updating, finished, ready;
    public event Action<string[]>? FilesDropped;
    public event Action? ZoomRequested;
    public event Action? AudioChanged;
    public event Action? RepeatChanged;
    public bool Repeating { get; private set; }

    public void SetRepeat(bool enabled)
    {
        if (Repeating == enabled) return;
        Repeating = enabled;
        Repeat.Style = (Style)FindResource(enabled ? "PrimaryButtonStyle" : typeof(Button));
        Repeat.ToolTip = enabled ? "이 영상 반복 끄기" : "이 영상 반복 켜기";
        System.Windows.Automation.AutomationProperties.SetName(Repeat, enabled ? "반복 켜짐" : "반복 꺼짐");
        RepeatChanged?.Invoke();
    }

    void ToggleRepeat(object sender, RoutedEventArgs e) => SetRepeat(!Repeating);

    public VideoPane(int number)
    {
        InitializeComponent();
        Number.Text = number.ToString("00");
        timer.Tick += (_, _) => RefreshPosition();
        Muted = false;
        Clear();
        SetupTools();
    }

    public void SetFullscreen(bool enabled)
    {
        Header.Visibility = Controls.Visibility = Overlay.Visibility =
            enabled ? Visibility.Collapsed : Visibility.Visible;
        Card.Margin = enabled ? new Thickness(0) : new Thickness(6);
        if (enabled)
        {
            Card.BorderThickness = new Thickness(0);
            Card.CornerRadius = new CornerRadius(0);
        }
        else
        {
            Card.ClearValue(Border.BorderThicknessProperty);
            Card.ClearValue(Border.CornerRadiusProperty);
        }
    }

    VideoSession? session;
    string? path;
    bool muted;
    public bool Playing { get; private set; }
    public bool Empty => path == null;
    public bool Muted
    {
        get => muted;
        set
        {
            muted = value;
            if (session != null) session.Player.Mute = value;
            Sound.Content = value ? "\uE74F" : "\uE767";
            AudioChanged?.Invoke();
        }
    }

    void ApplyAudio()
    {
        if (session == null) return;
        session.Player.Volume = (int)Math.Round(Volume.Value * 100);
        session.Player.Mute = muted;
    }

    void CloseSession()
    {
        timer.Stop();
        Remember();
        session?.Dispose();
        session = null;
        ready = finished = Seek.IsEnabled = Toggle.IsEnabled = false;
        SetPlaying(false);
        Seek.Value = 0;
        Clock.Text = "00:00 / 00:00";
    }

    public void Clear()
    {
        LoadId++;
        CloseSession();
        path = null;
        files.Clear();
        order.Clear();
        index = 0;
        ResetRange();
        Video.Source = null;
        TitleText.Text = "빈 화면";
        TitleText.ToolTip = null;
        Prompt.Visibility = Visibility.Visible;
        Status.Visibility = Visibility.Collapsed;
        Hint.Text = "영상 열기 또는 끌어 놓기";
    }

    long started;
    long resume;
    bool fallback;
    string codec = "—";
    public void Open(string file) => Replace([file]);

    void Start(string file, long position = 0, bool forceCpu = false)
    {
        LoadId++;
        CloseSession();
        fallback = forceCpu;
        resume = position;
        path = file;
        codec = "—";
        ResetRange();
        ResetView();
        TitleText.Text = (files.Count > 1 ? $"{index + 1}/{files.Count}  " : "") + Path.GetFileName(file);
        TitleText.ToolTip = file;
        Prompt.Visibility = Visibility.Collapsed;
        Status.Text = "불러오는 중…";
        Status.Visibility = Visibility.Visible;
        started = Environment.TickCount64;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        int width = prefs.Native ? 16384 : Math.Max(1280, (int)(Surface.ActualWidth * dpi.DpiScaleX));
        int height = prefs.Native ? 16384 : Math.Max(720, (int)(Surface.ActualHeight * dpi.DpiScaleY));
        try
        {
            session = new VideoSession(file, Dispatcher, frame =>
            {
                if (Video.Source != frame) Video.Source = frame;
                if (ready) return;
                ready = true;
                Status.Visibility = Visibility.Collapsed;
                failures = 0;
                codec = session!.Codec;
                ApplyAudio();
                session!.Player.SetRate((float)speed);
                RefreshPosition();
                if (!Playing)
                {
                    session!.Player.SetPause(true);
                    timer.Stop();
                }
            }, Ended, Failed, width, height, forceCpu ? "none" : prefs.Decoder);
            Toggle.IsEnabled = true;
            ApplyAudio();
            SetPlaying(true);
            if (!session.Player.Play()) Failed();
        }
        catch (Exception ex)
        {
            Preferences.Log(ex.ToString());
            Failed();
        }
    }

    void Failed()
    {
        Preferences.Log($"재생 실패 {Path.GetFileName(path)} decoder={session?.Decoder} elapsed={Environment.TickCount64 - started}ms");
        if (!fallback && session != null && session.Decoder != "none")
        {
            Start(path!, CurrentMs, forceCpu: true);
            return;
        }
        CloseSession();
        Video.Source = null;
        if (++failures < files.Count && prefs.Skip)
        {
            int id = LoadId;
            Dispatcher.InvokeAsync(() => { if (id == LoadId && session == null) Next(true); });
            return;
        }
        Status.Text = "재생 실패 · " + Path.GetFileName(path) + "\n파일을 확인하거나 다른 영상을 열어 주세요.";
        Status.Visibility = Visibility.Visible;
        Toggle.IsEnabled = true;
    }

    void Ended()
    {
        if (!ready) { Failed(); return; }
        if (path != null) prefs.Positions.Remove(path);
        if (Playing && session != null && (Repeating || b != null))
        {
            session.Player.Stop();
            resume = b.HasValue ? a ?? 0 : 0;
            if (!session.Player.Play()) Failed();
            else { session.Player.SetRate((float)speed); ApplyAudio(); }
            return;
        }
        finished = true;
        if (Playing && Next(false)) return;
        SetPlaying(false);
        updating = true;
        Seek.Value = Seek.Maximum;
        updating = false;
        ShowTime(Seek.Maximum);
    }

    void SetPlaying(bool value)
    {
        Playing = value;
        if (session != null) session.BypassLimit = !value;
        Toggle.Content = value ? "\uE769" : "\uE768";
        if (value || (!ready && session != null)) timer.Start();
        else timer.Stop();
    }

    public void Play(bool restart = false)
    {
        if (path == null) return;
        if (session == null || finished) { failures = 0; Start(path); return; }
        if (restart) session.Player.Time = 0;
        if (ready) session.Player.SetPause(false);
        SetPlaying(true);
    }

    public void Pause()
    {
        if (session == null || finished) return;
        if (ready) session.Player.SetPause(true);
        SetPlaying(false);
        if (ready) RefreshPosition();
    }

    static string Stamp(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss");

    void ShowTime(double seconds) =>
        Clock.Text = Stamp(TimeSpan.FromSeconds(seconds)) + " / " +
                     (Seek.IsEnabled ? Stamp(TimeSpan.FromSeconds(Seek.Maximum)) : "--:--");

    void RefreshPosition()
    {
        if (session == null || Seek.IsMouseCaptureWithin) return;
        if (!ready)
        {
            if (Environment.TickCount64 - started > 45000) Failed();
            return;
        }
        var player = session.Player;
        if (resume > 0 && player.IsSeekable && player.Length > 0)
        {
            if (resume < player.Length) player.Time = resume;
            resume = 0;
        }
        if (Playing && b.HasValue && player.Time >= b.Value) player.Time = a ?? 0;
        updating = true;
        Seek.IsEnabled = player.Length > 0 && player.IsSeekable;
        Seek.Maximum = Math.Max(0, player.Length / 1000d);
        Seek.Value = Math.Max(0, player.Time / 1000d);
        updating = false;
        ShowTime(Seek.Value);
    }

    void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (session == null || !ready || updating || !Seek.IsEnabled) return;
        if (finished) { Play(); resume = (long)(e.NewValue * 1000); }
        else session.Player.Time = (long)(e.NewValue * 1000);
        ShowTime(e.NewValue);
        SeekRequested?.Invoke((long)(e.NewValue * 1000));
    }

    void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = MainWindow.Picker(true);
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Replace(dialog.FileNames);
    }
    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(VideoPane)) is VideoPane other) SwapRequested?.Invoke(other);
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) FilesDropped?.Invoke(paths);
    }
    void TogglePlay(object sender, RoutedEventArgs e)
    {
        if (Playing) Pause();
        else Play();
    }
    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyAudio();
    void Mute(object sender, RoutedEventArgs e) => Muted = !Muted;
    void Remove(object sender, RoutedEventArgs e) => Clear();
    void Zoom(object sender, RoutedEventArgs e) => ZoomRequested?.Invoke();
    void VideoClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ZoomRequested?.Invoke();
    }
}
