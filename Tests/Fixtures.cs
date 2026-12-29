using System;
using System.IO;
using System.Text;

static class Fixtures
{
    // Uncompressed frames have a known color and deliberately padded rows.
    public static string Create(string dir, int width, int height)
    {
        string path = Path.Combine(dir, $"테스트 {width}.avi");
        using var w = new BinaryWriter(File.Create(path));
        int stride = (width * 3 + 3) & ~3;
        int bytes = stride * height;
        const int count = 40;
        void Tag(string text) => w.Write(Encoding.ASCII.GetBytes(text));
        void Numbers(params int[] values) { foreach (int v in values) w.Write(v); }
        void Chunk(string name, Action body)
        {
            Tag(name);
            long pos = w.BaseStream.Position;
            w.Write(0);
            body();
            long end = w.BaseStream.Position;
            w.BaseStream.Position = pos;
            w.Write((int)(end - pos - 4));
            w.BaseStream.Position = end;
        }
        Chunk("RIFF", () =>
        {
            Tag("AVI ");
            Chunk("LIST", () =>
            {
                Tag("hdrl");
                Chunk("avih", () => Numbers(100000, bytes * 10, 0, 16, count, 0, 1, bytes, width, height, 0, 0, 0, 0));
                Chunk("LIST", () =>
                {
                    Tag("strl");
                    Chunk("strh", () =>
                    {
                        Tag("vidsDIB ");
                        Numbers(0, 0, 0, 1, 10, 0, count, bytes, -1, 0, 0, width | (height << 16));
                    });
                    Chunk("strf", () => Numbers(40, width, height, 1 | (24 << 16), 0, bytes, 0, 0, 0, 0));
                });
            });
            Chunk("LIST", () =>
            {
                Tag("movi");
                var row = new byte[stride];
                for (int i = 0; i < count; i++)
                {
                    for (int x = 0; x < width * 3; x += 3)
                    {
                        row[x] = (byte)(40 + i * 4);
                        row[x + 1] = 120;
                        row[x + 2] = 80;
                    }
                    Tag("00db"); w.Write(bytes);
                    for (int y = 0; y < height; y++) w.Write(row);
                }
            });
            Chunk("idx1", () =>
            {
                for (int i = 0; i < count; i++) { Tag("00db"); Numbers(16, 4 + i * (bytes + 8), bytes); }
            });
        });
        return path;
    }
}
