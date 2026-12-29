using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SplitSteam;

public partial class VideoPane : UserControl
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    bool updating, finished, ready;
    public event Action<string[]>? FilesDropped;
    public event Action? ZoomRequested;
    public event Action? AudioChanged;
    public bool Playing { get; private set; }
    public bool Empty => Video.Source == null;
    public bool Muted
    {
        get => Video.IsMuted;
        set
        {
            Video.IsMuted = value;
            Sound.Content = value ? "\uE74F" : "\uE767";
            AudioChanged?.Invoke();
        }
    }

    public VideoPane(int number)
    {
        InitializeComponent();
        Number.Text = number.ToString("00");
        timer.Tick += (_, _) => RefreshPosition();
        Muted = false;
        Clear();
    }

    public void Clear()
    {
        timer.Stop();
        Video.Close();
        Video.Source = null;
        ready = finished = Seek.IsEnabled = Toggle.IsEnabled = false;
        SetPlaying(false);
        TitleText.Text = "빈 화면";
        TitleText.ToolTip = null;
        Prompt.Visibility = Visibility.Visible;
        Hint.Text = "영상 열기 또는 끌어 놓기";
        Seek.Value = 0;
        Clock.Text = "00:00 / 00:00";
    }

    public void Open(string file)
    {
        Clear();
        TitleText.Text = Path.GetFileName(file);
        TitleText.ToolTip = file;
        Hint.Text = "불러오는 중…";
        Video.Source = new Uri(Path.GetFullPath(file));
        Toggle.IsEnabled = true;
        Play();
    }

    void Opened(object sender, RoutedEventArgs e)
    {
        if (Empty) return;
        ready = true;
        Prompt.Visibility = Visibility.Collapsed;
        if (Video.NaturalDuration.HasTimeSpan && Video.NaturalDuration.TimeSpan.TotalSeconds > 0)
        {
            Seek.Maximum = Video.NaturalDuration.TimeSpan.TotalSeconds;
            Seek.IsEnabled = true;
        }
        RefreshPosition();
        if (Playing) timer.Start();
    }

    void Failed(object sender, ExceptionRoutedEventArgs e)
    {
        Clear();
        TitleText.Text = "재생 실패";
        TitleText.ToolTip = e.ErrorException.Message;
        Hint.Text = "파일 또는 Windows 코덱을 확인하세요";
    }

    void Ended(object sender, RoutedEventArgs e)
    {
        finished = true;
        SetPlaying(false);
        RefreshPosition();
    }

    void SetPlaying(bool value)
    {
        Playing = value;
        Toggle.Content = value ? "\uE769" : "\uE768";
        if (value && ready) timer.Start();
        else timer.Stop();
    }

    public void Play(bool restart = false)
    {
        if (Empty) return;
        if (restart || finished) Video.Position = TimeSpan.Zero;
        finished = false;
        Video.Play();
        SetPlaying(true);
    }

    public void Pause()
    {
        if (Empty) return;
        Video.Pause();
        SetPlaying(false);
        if (ready) RefreshPosition();
    }

    static string Stamp(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss");

    void RefreshPosition()
    {
        if (Seek.IsMouseCaptureWithin) return;
        updating = true;
        Seek.Value = Video.Position.TotalSeconds;
        updating = false;
        Clock.Text = Stamp(Video.Position) + " / " + (Seek.IsEnabled ? Stamp(TimeSpan.FromSeconds(Seek.Maximum)) : "--:--");
    }

    void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready || updating || !Seek.IsEnabled) return;
        finished = false;
        Video.Position = TimeSpan.FromSeconds(e.NewValue);
        Clock.Text = Stamp(Video.Position) + " / " + Stamp(TimeSpan.FromSeconds(Seek.Maximum));
    }

    void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = MainWindow.Picker(false);
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Open(dialog.FileName);
    }
    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) FilesDropped?.Invoke(files);
    }
    void TogglePlay(object sender, RoutedEventArgs e)
    {
        if (Playing) Pause();
        else Play();
    }
    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Video.Volume = e.NewValue;
    void Mute(object sender, RoutedEventArgs e) => Muted = !Muted;
    void Remove(object sender, RoutedEventArgs e) => Clear();
    void Zoom(object sender, RoutedEventArgs e) => ZoomRequested?.Invoke();
    void VideoClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ZoomRequested?.Invoke();
    }
}
