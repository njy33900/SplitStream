using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SplitSteam;

internal static class Menus
{
    public static MenuItem Item(this ItemsControl menu, string label, Action? click = null, bool? check = null)
    {
        var item = new MenuItem { Header = label.Replace("_", "__"), IsChecked = check == true };
        if (click != null) item.Click += (_, _) => click();
        menu.Items.Add(item);
        return item;
    }

    public static void ShowAt(this ContextMenu menu, FrameworkElement target)
    {
        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}

public partial class VideoPane
{
    internal int LoadId;
    internal bool CanSync => ready && Seek.IsEnabled && !Seek.IsMouseCaptureWithin && b == null && speed == 1;
    internal long DurationMs => (long)(Seek.Maximum * 1000);
    readonly Preferences prefs = Preferences.Current;
    readonly List<string> files = [];
    readonly Queue<int> order = new();
    int index, failures, fit;
    bool shuffle;
    double speed = 1;
    long? a, b;
    public event Action<long>? SeekRequested;
    public event Action<VideoPane>? SwapRequested;
    public event Action? SoloRequested;
    public event Action<string>? Message;
    public long CurrentMs => Math.Max(0, session?.Player.Time ?? 0);
    public void Jump(long ms)
    {
        if (session == null || !ready || !Seek.IsEnabled) return;
        resume = 0;
        ms = Math.Clamp(ms, 0, (long)(Seek.Maximum * 1000));
        if (finished) { Play(); resume = ms; return; }
        session.Player.Time = ms;
        updating = true;
        Seek.Value = ms / 1000d;
        updating = false;
        ShowTime(Seek.Value);
    }
    public void ChangeVolume(double delta) => Volume.Value = Math.Clamp(Volume.Value + delta, 0, 1);
    public void SetSpeed(double rate)
    {
        speed = Math.Clamp(rate, .25, 3);
        session?.Player.SetRate((float)speed);
    }
    public void SelectPane(bool active, int n)
    {
        Number.Text = n.ToString("00");
        if (active) Card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        else Card.ClearValue(Border.BorderBrushProperty);
    }
    public void SetSuspended(bool value)
    {
        if (session != null) session.Suspended = value && Playing;
    }
    void Remember()
    {
        if (!prefs.Restore || session == null || path == null || !ready || finished) return;
        if (CurrentMs > 1000 && CurrentMs < session.Player.Length - 1000) prefs.Positions[path] = CurrentMs;
        else prefs.Positions.Remove(path);
        if (prefs.Positions.Count > 300) prefs.Positions.Remove(prefs.Positions.Keys.First());
    }
    public PaneState Save()
    {
        Remember();
        return new PaneState
        {
            Files = prefs.Restore ? files.ToArray() : [],
            Index = index,
            Volume = Volume.Value,
            Muted = Muted,
            Repeat = Repeating,
            Shuffle = shuffle,
            Speed = speed,
            Fit = fit,
            Position = prefs.Restore && !finished ? CurrentMs : 0
        };
    }
    public void Restore(PaneState state, bool load)
    {
        Volume.Value = Math.Clamp(state.Volume, 0, 1);
        Muted = state.Muted;
        SetRepeat(state.Repeat);
        shuffle = state.Shuffle;
        SetSpeed(state.Speed);
        Fit(state.Fit);
        if (load && state.Files.Length > 0)
        {
            files.AddRange(state.Files.Where(f => !string.IsNullOrWhiteSpace(f)));
            if (files.Count == 0) return;
            index = Math.Clamp(state.Index, 0, files.Count - 1);
            Start(files[index], state.Position);
        }
    }
    public void Replace(IEnumerable<string> paths)
    {
        LoadId++;
        var items = paths.ToArray();
        if (items.Length == 0) return;
        files.Clear();
        files.AddRange(items);
        order.Clear();
        index = failures = 0;
        Start(files[0], prefs.Restore ? prefs.Positions.GetValueOrDefault(files[0]) : 0);
    }

    bool Next(bool skip)
    {
        if (files.Count < 2) return false;
        if (shuffle)
        {
            if (order.Count == 0)
                foreach (var i in Enumerable.Range(0, files.Count).Where(i => i != index).Shuffle()) order.Enqueue(i);
            index = order.Dequeue();
        }
        else
        {
            if (index == files.Count - 1 && !skip) return false;
            index = (index + 1) % files.Count;
        }
        Start(files[index]);
        return true;
    }

    void ResetRange() => a = b = null;
    public void Mark(bool first)
    {
        if (!ready) return;
        if (first) { a = CurrentMs; b = null; }
        else if (b != null) { ResetRange(); Message?.Invoke("구간 반복 해제"); return; }
        else if (a.HasValue && CurrentMs > a + 300) { b = CurrentMs; Jump(a.Value); }
        else { Message?.Invoke("A 지점을 먼저 지정하고 0.3초 이상 지난 후 B를 지정하세요."); return; }
        Message?.Invoke($"A {a / 1000d:F1}초" + (b.HasValue ? $"  ~  B {b / 1000d:F1}초 반복" : "  ·  B로 종료 지점 지정"));
    }

    readonly ScaleTransform scale = new();
    readonly TranslateTransform pan = new();
    Point? drag;
    void ResetView() { scale.ScaleX = scale.ScaleY = 1; pan.X = pan.Y = 0; }
    void Fit(int mode)
    {
        fit = mode;
        Video.Stretch = mode switch { 1 => Stretch.UniformToFill, 2 => Stretch.Fill, _ => Stretch.Uniform };
        ResetView();
    }

    void SetupTools()
    {
        Video.RenderTransformOrigin = new Point(.5, .5);
        Video.RenderTransform = new TransformGroup { Children = { scale, pan } };
        Surface.MouseWheel += (_, e) =>
        {
            scale.ScaleX = scale.ScaleY = Math.Clamp(scale.ScaleX + Math.Sign(e.Delta) * .25, 1, 5);
            if (scale.ScaleX == 1) ResetView();
        };
        Surface.MouseLeftButtonDown += (_, e) =>
        {
            if (scale.ScaleX > 1 && e.ClickCount == 1) { drag = e.GetPosition(Surface); Surface.CaptureMouse(); }
        };
        Surface.MouseMove += (_, e) =>
        {
            if (drag is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            var pos = e.GetPosition(Surface);
            var dx = Video.ActualWidth * (scale.ScaleX - 1) / 2;
            var dy = Video.ActualHeight * (scale.ScaleY - 1) / 2;
            pan.X = Math.Clamp(pan.X + pos.X - start.X, -dx, dx);
            pan.Y = Math.Clamp(pan.Y + pos.Y - start.Y, -dy, dy);
            drag = pos;
        };
        Surface.MouseLeftButtonUp += (_, _) => { drag = null; Surface.ReleaseMouseCapture(); };
        Number.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragDrop.DoDragDrop(Number, new DataObject(typeof(VideoPane), this), DragDropEffects.Move);
        };
        More.Click += (_, _) => Menu().ShowAt(More);
        Surface.MouseRightButtonUp += (_, _) => Menu().IsOpen = true;
        SizeChanged += (_, _) =>
        {
            Volume.Visibility = ActualWidth < 440 ? Visibility.Collapsed : Visibility.Visible;
            Clock.Visibility = ActualWidth < 340 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    ContextMenu Menu()
    {
        var menu = new ContextMenu();
        menu.Item("재생목록에 추가…", () =>
        {
            var d = MainWindow.Picker(true);
            if (d.ShowDialog(Window.GetWindow(this)) != true) return;
            if (Empty) Replace(d.FileNames);
            else { files.AddRange(d.FileNames); order.Clear(); TitleText.Text = $"{index + 1}/{files.Count}  {Path.GetFileName(path)}"; }
        });
        var list = menu.Item($"재생목록 ({files.Count})");
        for (int j = 0; j < files.Count; j++)
        {
            int i = j;
            list.Item($"{i + 1}. {Path.GetFileName(files[i])}", () => { index = i; order.Clear(); failures = 0; Start(files[i]); }, i == index);
        }
        menu.Item("다음 영상", () => Next(true));
        menu.Item("무작위 순서", () => { shuffle = !shuffle; order.Clear(); }, shuffle);
        menu.Item("이 화면만 소리 켜기", () => SoloRequested?.Invoke());
        var rates = menu.Item($"재생 속도  {speed}×");
        foreach (double rate in new[] { .25, .5, .75, 1, 1.25, 1.5, 2, 2.5, 3 }) rates.Item($"{rate}×", () => SetSpeed(rate), speed == rate);
        menu.Item("시작 지점 지정    A", () => Mark(true));
        menu.Item(b == null ? "종료 지점 지정    B" : "구간 반복 해제    B", () => Mark(false));
        var view = menu.Item("화면 맞춤");
        view.Item("비율 유지", () => Fit(0), fit == 0);
        view.Item("꽉 채우기", () => Fit(1), fit == 1);
        view.Item("늘리기", () => Fit(2), fit == 2);
        view.Item("확대 초기화", ResetView);
        menu.Item("영상 캡처    S", () => { if (Video.Source is BitmapSource image) Message?.Invoke(Capture(image)); });
        if (session != null) menu.Item(Info()).IsEnabled = false;
        return menu;
    }

    public static string Capture(BitmapSource image)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SplitSteam");
            Directory.CreateDirectory(dir);
            var name = Path.Combine(dir, $"SplitSteam-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            using var output = File.Create(name);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            png.Save(output);
            return name;
        }
        catch (Exception ex) { return ex.Message; }
    }
    public string Info() => session == null ? "대기" :
        $"{session.SourceWidth}×{session.SourceHeight} · {codec} · {session.Player.Fps:F1} fps · {session.Decoder} · 표시 생략 {session.Skipped}";
    public void Snapshot() { if (Video.Source is BitmapSource image) Message?.Invoke(Capture(image)); }
}
