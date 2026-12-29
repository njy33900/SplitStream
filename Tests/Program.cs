using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using SplitSteam;
using System.Threading.Tasks;
using System.Reflection;
class Test
{
    [STAThread]
    static void Main()
    {
        string dir = System.IO.Directory.CreateTempSubdirectory("SplitSteamTest").FullName;
        AppContext.SetData("SplitSteam.LocalData", dir);
        var file = Fixtures.Create(dir, 642, 358);
        var wide = Fixtures.Create(dir, 1922, 178);
        var bad = System.IO.Path.Combine(dir, "bad.mp4");
        System.IO.File.WriteAllText(bad, "broken");
        var app = new App(); app.Resources = new ResourceDictionary { Source = new Uri("/SplitSteam;component/Themes/Light.xaml", UriKind.Relative) };
        var w = new MainWindow();
        w.Loaded += async (_, _) =>
        {
            try
            {
                var wall = (Panel)w.FindName("Wall");
                void Invoke(string name, params object[] args) => typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, args);
                var panes = wall.Children.Cast<VideoPane>().ToArray();
                var p = panes[0];
                void Assert(bool ok, string name) { Console.WriteLine(name + " " + ok); if (!ok) Environment.ExitCode = 1; }
                bool Valid(VideoPane p)
                {
                    var bitmap = (WriteableBitmap?)((Image)p.FindName("Video")).Source;
                    if (bitmap == null) return false;
                    byte[] data = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                    bitmap.CopyPixels(data, bitmap.PixelWidth * 4, 0);
                    for (int k = 0; k < data.Length; k += 4) if (Math.Abs(data[k + 1] - 120) > 5 || Math.Abs(data[k + 2] - 80) > 5 || data[k] != data[0]) return false;
                    return true;
                }
                foreach (var n in new[] { 1, 2, 6, 9, 4 }) { Invoke("Layout", n); Assert(wall.Children.Count == n, "layout " + n); }
                Invoke("LoadFiles", p, Enumerable.Repeat(file, 9).ToArray());
                Assert(p.Save().Index == 0 && ((TextBlock)p.FindName("TitleText")).Text.StartsWith("1/3"), "9 files");
                foreach (var pane in panes) pane.SetRepeat(true);
                for (int i = 0; i < 6; i++) p.Open(file);
                await Task.Delay(1700);
                Assert(panes.All(Valid), "pixels after rapid open");
                Console.WriteLine(p.Info());
                Invoke("Full", w, new RoutedEventArgs());
                await Task.Delay(250);
                Assert(panes.All(q => !((FrameworkElement)q.FindName("Header")).IsVisible), "fullscreen");
                Invoke("Full", w, new RoutedEventArgs());
                p.Mark(true);
                await Task.Delay(850); p.Mark(false);
                await Task.Delay(2500);
                Console.WriteLine(string.Join(",", panes.Select(t => t.CurrentMs)));
                Assert(p.CurrentMs < 3200 && p.Playing, "AB");
                Assert(panes.Skip(1).All(t => t.Playing && t.CurrentMs < 3100 && Valid(t)), "repeat");
                p.Open(bad); await Task.Delay(900);
                Assert(((Image)p.FindName("Video")).Source == null && !p.Playing, "bad clears");
                p.Replace([bad, file]); await Task.Delay(1300);
                Assert(Valid(p) && p.Playing, "skip to valid");
                p.Pause(); await Task.Delay(250); p.Jump(2400); await Task.Delay(400);
                Assert(!p.Playing && Valid(p), "paused seek");
                p.Play(); p.SetSpeed(2);
                await Task.Delay(500);
                Assert(p.Playing, "resume");
                p.Open(wide); await Task.Delay(1250);
                Assert(Valid(p) && ((Image)p.FindName("Video")).Source.Width < 1922, "scaled pixels");
                Invoke("Swap", p, panes[1]); Assert(wall.Children[1] == p, "swap");
                p.SetSpeed(1.5); p.Muted = true; p.SetRepeat(true);
                var settings = typeof(MainWindow).GetField("prefs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
                settings.GetType().GetProperty("Restore")!.SetValue(settings, true);
                VideoPane other = panes[3];
                other.Clear(); other.Restore(p.Save(), true);
                await Task.Delay(1050);
                Assert(Valid(other) && other.Muted && other.Repeating && other.Save().Speed == 1.5, "restore");
                Invoke("ShowOptions", w, new RoutedEventArgs());
                await Task.Delay(200);
            }
            catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 2; }
            finally { w.Close(); }
        };
        app.Run(w);
        if (!System.IO.File.Exists(System.IO.Path.Combine(dir, "settings.json"))) Environment.ExitCode = 3;
        foreach (var path in new[] { file, wide, bad }) System.IO.File.Delete(path);
    }
}
