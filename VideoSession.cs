using LibVLCSharp.Shared;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SplitSteam;

// One session per file. VLC callbacks never wait for the WPF dispatcher.
internal sealed class VideoSession : IDisposable
{
    static readonly Lazy<LibVLC> Engine = new(() =>
    {
        Core.Initialize();
        return new LibVLC("--no-video-title-show", "--no-snapshot-preview");
    });

    readonly object gate = new();
    readonly Dispatcher ui;
    readonly Action<WriteableBitmap> present;
    readonly Action ended, failed;
    readonly Media media;
    public MediaPlayer Player { get; }
    WriteableBitmap? bitmap;
    IntPtr front, back;
    int width, height, stride, size;
    bool pending;
    long lastFrame;
    readonly int maxWidth, maxHeight;
    public int SourceWidth { get; private set; }
    public int SourceHeight { get; private set; }
    public string Codec
    {
        get
        {
            uint code = media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video).Codec;
            return code == 0 ? "—" : System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(code)).TrimEnd('\0');
        }
    }
    public int Skipped;
    public volatile bool Suspended;
    public volatile bool BypassLimit;
    public string Decoder { get; }
    static readonly SemaphoreSlim ShutdownSlots = new(2);
    static readonly List<Task> Closing = new();
    public static Task Drain() => Task.WhenAll(Closing.ToArray());
    volatile bool closed;

    public VideoSession(string path, Dispatcher dispatcher, Action<WriteableBitmap> frame,
                        Action onEnd, Action onFailure, int targetWidth, int targetHeight, string decoder)
    {
        maxWidth = targetWidth;
        maxHeight = targetHeight;
        Decoder = decoder;
        ui = dispatcher;
        present = frame;
        ended = onEnd;
        failed = onFailure;
        media = new Media(Engine.Value, path, FromType.FromPath);
        media.AddOption(":avcodec-hw=" + decoder);
        Player = new MediaPlayer(Engine.Value) { EnableHardwareDecoding = decoder != "none", Media = media };
        Player.SetVideoFormatCallbacks(Format, null);
        Player.SetVideoCallbacks(LockFrame, null, Display);
        Player.EndReached += OnEnd;
        Player.EncounteredError += OnError;
    }

    void OnEnd(object? sender, EventArgs args) => Post(ended);
    void OnError(object? sender, EventArgs args) => Post(failed);
    void Post(Action action)
    {
        if (!closed) ui.InvokeAsync(() => { if (!closed) action(); });
    }

    uint Format(ref IntPtr opaque, IntPtr chroma, ref uint w, ref uint h,
                ref uint pitches, ref uint lines)
    {
        if (w == 0 || h == 0 || w > 16384 || h > 16384 || (long)w * h > 36000000) return 0;
        SourceWidth = (int)w;
        SourceHeight = (int)h;
        double scale = Math.Min((double)maxWidth / w, (double)maxHeight / h);
        if (scale < 1)
        {
            w = (uint)Math.Max(2, Math.Round(w * scale / 2) * 2);
            h = (uint)Math.Max(2, Math.Round(h * scale / 2) * 2);
        }
        Marshal.WriteInt32(chroma, 0x32335652); // RV32, BGRX on Windows
        pitches = (w * 4 + 31) & ~31u;
        lines = (h + 31) & ~31u;
        lock (gate)
        {
            ReleaseFrames();
            width = (int)w;
            height = (int)h;
            stride = (int)pitches;
            size = stride * (int)lines;
            try
            {
                front = Marshal.AllocHGlobal(size + 31);
                back = Marshal.AllocHGlobal(size + 31);
            }
            catch (OutOfMemoryException)
            {
                ReleaseFrames();
                return 0;
            }
            return 1;
        }
    }

    static IntPtr Aligned(IntPtr p) => (p + 31) & (nint)(-32);

    IntPtr LockFrame(IntPtr opaque, IntPtr planes)
    {
        lock (gate) Marshal.WriteIntPtr(planes, Aligned(back));
        return IntPtr.Zero;
    }

    void Display(IntPtr opaque, IntPtr picture)
    {
        lock (gate)
        {
            if (closed) return;
            hasFrame = true;
            (front, back) = (back, front);
            long now = Stopwatch.GetTimestamp();
            int fps = Preferences.Current.Limit;
            if (pending || (bitmap != null && !BypassLimit && (Suspended ||
                (fps > 0 && Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds < .90 / fps))))
            {
                Interlocked.Increment(ref Skipped);
                return;
            }
            lastFrame = now;
            pending = true;
        }
        Post(Render);
    }

    void Render()
    {
        lock (gate)
        {
            pending = false;
            if (front == IntPtr.Zero || !hasFrame) return;
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
                bitmap = new WriteableBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null);
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), Aligned(front), size, stride);
        }
        present(bitmap);
    }

    bool hasFrame;
    void ReleaseFrames()
    {
        hasFrame = false;
        Marshal.FreeHGlobal(front);
        Marshal.FreeHGlobal(back);
        front = back = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        Player.EndReached -= OnEnd;
        Player.EncounteredError -= OnError;
        Closing.RemoveAll(t => t.IsCompleted);
        Closing.Add(Task.Run(async () =>
        {
            await ShutdownSlots.WaitAsync();
            try
            {
                Player.Stop();
                Player.Dispose();
                media.Dispose();
                lock (gate) ReleaseFrames();
            }
            catch (Exception ex) { Preferences.Log(ex.Message); }
            finally { ShutdownSlots.Release(); }
        }));
    }
}
