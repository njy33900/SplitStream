using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SplitSteam;

public partial class MainWindow
{
    readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Process process = Process.GetCurrentProcess();
    TimeSpan lastCpu;
    bool closing, shutdownReady;
    void SetupWindow()
    {
        Topmost = prefs.Top;
        ApplyTheme();
        MouseMove += (_, e) =>
        {
            if (!fullscreen) return;
            Cursor = null;
            idle.Stop();
            idle.Start();
            Floating.Visibility = e.GetPosition(this).Y > ActualHeight - 88 ? Visibility.Visible : Visibility.Collapsed;
        };
        idle.Tick += (_, _) =>
        {
            idle.Stop();
            if (!fullscreen || Floating.IsMouseOver) return;
            Floating.Visibility = Visibility.Collapsed;
            Cursor = Cursors.None;
        };
        lastCpu = process.TotalProcessorTime;
        tick.Tick += (_, _) =>
        {
            if (sync && selected.Playing && selected.CanSync)
            {
                long target = selected.CurrentMs;
                foreach (var p in panes)
                    if (p != selected && p.Playing && p.CanSync && Math.Abs(p.CurrentMs - target) > 500 && p.DurationMs > target + 500)
                        p.Jump(target);
            }
            foreach (var pane in pool) pane.SetSuspended(WindowState == WindowState.Minimized || !pane.IsVisible);
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            if (stats) Metrics.Text = $"CPU {(cpu - lastCpu).TotalSeconds * 100 / Environment.ProcessorCount:F1}%   RAM {process.WorkingSet64 / 1048576} MiB\n"
                + string.Join("\n", panes.Select((p, i) => $"{i + 1}   {p.Info()}"));
            lastCpu = cpu;
        };
        tick.Start();
        Closing += async (_, e) =>
        {
            if (closing) { e.Cancel = !shutdownReady; return; }
            e.Cancel = true;
            closing = true;
            tick.Stop();
            idle.Stop();
            Hide();
            prefs.Panes = pool.Select(p => p.Save()).ToArray();
            foreach (var pane in pool) pane.Clear();
            if (!prefs.Restore) prefs.Positions.Clear();
            prefs.Save();
            await Task.Yield();
            await Task.WhenAny(VideoSession.Drain(), Task.Delay(5000));
            process.Dispose();
            shutdownReady = true;
            Close();
        };
    }

    void Notify(string text) { Notice.Text = text; Notice.ToolTip = text; }
    void Select(VideoPane pane)
    {
        selected = pane;
        for (int i = 0; i < panes.Length; i++) panes[i].SelectPane(panes[i] == pane, i + 1);
    }
    void SetSplit(int count, bool stacked)
    {
        prefs.Stacked = stacked;
        Layout(count);
    }

    void Layout(int count)
    {
        prefs.Count = count;
        foreach (var p in panes.Skip(count)) p.Pause();
        Wall.Children.Clear();
        panes = pool.Take(count).ToArray();
        foreach (var pane in panes) Wall.Children.Add(pane);
        Zoom(null);
        Select(panes.Contains(selected) ? selected : panes[0]);
        UpdateAudio();
        UpdateRepeat();
    }
    void Swap(VideoPane p, VideoPane q)
    {
        int x = Array.IndexOf(panes, p), y = Array.IndexOf(panes, q);
        if (x < 0 || y < 0 || x == y) return;
        (pool[x], pool[y]) = (pool[y], pool[x]);
        Layout(panes.Length);
        Select(q);
    }

    async void Expand(VideoPane pane, string[] paths)
    {
        int id = ++pane.LoadId;
        try
        {
            var items = await Task.Run(() => paths.SelectMany(f => Directory.Exists(f)
                ? Directory.EnumerateFiles(f).Where(path => PickerExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)).OrderBy(s => s).AsEnumerable()
                : new[] { f }).Where(File.Exists).ToArray());
            if (closing || id != pane.LoadId || !panes.Contains(pane)) return;
            if (items.Length == 0) { Notify("재생할 영상이 없습니다."); return; }
            if (paths.Any(Directory.Exists)) { pane.Replace(items); Select(pane); Notify($"폴더 재생목록 · {items.Length}개"); }
            else LoadFiles(pane, items);
        }
        catch (Exception ex) { Notify(ex.Message); Preferences.Log(ex.Message); }
    }
    static readonly string[] PickerExtensions = ".mp4 .m4v .mov .wmv .avi .mkv .webm .mpg .mpeg .ts .m2ts .flv".Split(' ');

    bool HandleKey(Key key, bool repeat)
    {
        if (repeat && key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return false;
        int n = (int)key - (int)Key.D1;
        if (key == Key.Tab) n = (Array.IndexOf(panes, selected) + 1) % panes.Length;
        if (n >= 0 && n < panes.Length)
        {
            if (focus != null) Zoom(panes[n]);
            Select(panes[n]);
            Notify($"{n + 1}번 화면 선택");
            return true;
        }
        switch (key)
        {
            case Key.Left:
            case Key.Right:
                var ms = selected.CurrentMs + (key == Key.Left ? -5000 : 5000);
                if (sync) foreach (var pane in panes) pane.Jump(ms);
                else selected.Jump(ms);
                break;
            case Key.Up: case Key.Down: selected.ChangeVolume(key == Key.Up ? .05 : -.05); break;
            case Key.M: selected.Muted = !selected.Muted; break;
            case Key.A: case Key.B: selected.Mark(key == Key.A); break;
            case Key.S: selected.Snapshot(); break;
            case Key.F12: stats = !stats; Metrics.Visibility = stats ? Visibility.Visible : Visibility.Collapsed; break;
            default: return false;
        }
        return true;
    }

    void CaptureGrid()
    {
        var dpi = VisualTreeHelper.GetDpi(Wall);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(Wall.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(Wall.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(Wall);
        Notify(VideoPane.Capture(bitmap));
    }

    void ApplyTheme()
    {
        var resources = Application.Current.Resources;
        var palette = new ResourceDictionary { Source = new Uri("/SplitSteam;component/Themes/Light.xaml", UriKind.Relative) };
        var keys = new[] { "BackgroundBrush", "PanelBrush", "RaisedBrush", "PreviewBrush", "ControlBrush", "BorderBrush", "ForegroundBrush", "SecondaryBrush", "AccentBrush", "HoverBrush", "SelectionBrush" };
        string[] dark = ["#10151E", "#1B2432", "#253044", "#121A26", "#192231", "#394960", "#EFF5FF", "#B1C4DE", "#77ADFF", "#2B3D58", "#354B6B"];
        for (int i = 0; i < keys.Length; i++) resources[keys[i]] = prefs.Dark ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark[i])) : palette[keys[i]];
    }

    void ShowOptions(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Item("선택 화면에 폴더 열기…", () =>
        {
            var d = new OpenFolderDialog();
            if (d.ShowDialog(this) == true) Expand(selected, [d.FolderName]);
        });
        var grid = menu.Item("화면 분할");
        grid.Item("1분할", () => Layout(1), panes.Length == 1);
        foreach (int count in new[] { 2, 3 })
        {
            grid.Item($"{count}분할 · 좌우 나란히 ({count}열)", () => SetSplit(count, false), panes.Length == count && !prefs.Stacked);
            grid.Item($"{count}분할 · 위아래로 ({count}행)", () => SetSplit(count, true), panes.Length == count && prefs.Stacked);
        }
        foreach (int count in new[] { 4, 6, 9 }) grid.Item($"{count}분할", () => Layout(count), panes.Length == count);
        menu.Item("동기 재생 · 선택 화면 기준", () =>
        {
            sync = !sync;
            if (sync) foreach (var pane in panes) if (pane != selected) pane.Jump(selected.CurrentMs);
        }, sync);
        var rate = menu.Item("전체 재생 속도");
        foreach (double r in new[] { .25, .5, .75, 1, 1.25, 1.5, 2, 2.5, 3 }) rate.Item($"{r}×", () => Array.ForEach(panes, p => p.SetSpeed(r)));
        menu.Item("전체 화면 캡처", CaptureGrid);
        menu.Item("이전 목록과 위치 복원", () => prefs.Restore = !prefs.Restore, prefs.Restore);
        menu.Item("실패한 파일 건너뛰기", () => prefs.Skip = !prefs.Skip, prefs.Skip);
        MonitorOptions(menu);
        menu.Item("항상 위", () => Topmost = prefs.Top = !prefs.Top, Topmost);
        menu.Item("다크 테마", () => { prefs.Dark = !prefs.Dark; ApplyTheme(); }, prefs.Dark);
        var engine = menu.Item("디코더 · 다음 파일부터");
        foreach (var (id, label) in new[] { ("none", "CPU · 호환 모드"), ("any", "자동"), ("d3d11va", "GPU · D3D11") })
            engine.Item(label, () => prefs.Decoder = id, prefs.Decoder == id);
        menu.Item("원본 해상도 출력 · 다음 파일부터", () => prefs.Native = !prefs.Native, prefs.Native);
        var limit = menu.Item("표시 프레임 제한");
        foreach (int fps in new[] { 30, 60, 0 }) limit.Item(fps == 0 ? "원본" : $"{fps} fps", () => prefs.Limit = fps, prefs.Limit == fps);
        menu.Item("진단 보고서 저장", () =>
        {
            Preferences.Log($"SplitSteam {Environment.OSVersion} RAM {process.WorkingSet64 / 1048576} MiB\n" + string.Join("\n", panes.Select(p => p.Info())));
            Notify(Path.Combine(Preferences.Root, "playback.log"));
        });
        menu.Item("단축키 안내", () => MessageBox.Show(this, "숫자 1~9 / Tab    화면 선택\n← →    5초 이동     ↑ ↓    음량     M    음소거\nA / B    구간 지정     B 다시 누르기    해제\nSpace    전체 재생 전환     R    전체 반복\nS    선택 영상 캡처     F12    성능 정보\n휠    확대·축소     드래그    확대 영역 이동\n화면 번호 끌기    위치 교환     우클릭    재생목록\nF11    전체 화면     Esc    복원", "SplitSteam"));
        menu.ShowAt(Options);
    }
}
