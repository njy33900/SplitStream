using System.IO;
using System.Text.Json;

namespace SplitSteam;

public sealed class PaneState
{
    public string[] Files { get; set; } = [];
    public int Index { get; set; }
    public double Volume { get; set; } = .5;
    public bool Muted { get; set; }
    public bool Repeat { get; set; }
    public bool Shuffle { get; set; }
    public double Speed { get; set; } = 1;
    public long Position { get; set; }
    public int Fit { get; set; }
}

internal sealed class Preferences
{
    public static readonly string Root = AppContext.GetData("SplitSteam.LocalData") as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SplitSteam");
    static readonly string FileName = Path.Combine(Root, "settings.json");
    public static readonly Preferences Current = Load();
    public bool Restore { get; set; }
    public bool Dark { get; set; }
    public bool Top { get; set; }
    public bool Native { get; set; }
    public bool Skip { get; set; } = true;
    public int Limit { get; set; } = 60;
    public string Decoder { get; set; } = "none";
    public int Count { get; set; } = 4;
    public bool Stacked { get; set; }
    public PaneState[] Panes { get; set; } = [];
    public Dictionary<string, long> Positions { get; set; } = new();

    static Preferences Load()
    {
        try
        {
            if (File.Exists(FileName))
            {
                var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName));
                if (p?.Panes != null && p.Positions != null && p.Count is 1 or 2 or 3 or 4 or 6 or 9
                    && p.Panes.All(x => x?.Files != null)) return p;
            }
        }
        catch (Exception ex) { Log(ex.Message); }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception ex) { Log(ex.Message); }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Root);
            string file = Path.Combine(Root, "playback.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1000000) File.Move(file, file + ".old", true);
            File.AppendAllText(file, $"{DateTime.Now:O} {message}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
