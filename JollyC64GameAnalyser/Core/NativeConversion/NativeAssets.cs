using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JollyC64GameAnalyser.Core.Graphics;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public sealed record NativeAssetSnapshot(byte[] Ram, byte[] Vic, byte[] Colour, byte[] Character, int Bank);

public static class NativeAssets
{
    public static void Write(ZipArchive archive, NativeAssetSnapshot state)
    {
        if (state.Ram.Length != 65536 || state.Vic.Length < 64 || state.Colour.Length < 1000 || state.Character.Length != 4096 || state.Bank < 0 || state.Bank > 49152 || state.Bank % 16384 != 0)
            throw new ArgumentException("Invalid VIC asset snapshot.");
        var v = state.Vic;
        int bank = state.Bank;
        int screen = bank + (v[24] >> 4) * 1024;
        int chars = bank + ((v[24] >> 1) & 7) * 2048;
        int bitmap = bank + ((v[24] & 8) != 0 ? 8192 : 0);
        bool bm = (v[17] & 32) != 0, mc = (v[22] & 16) != 0, ext = (v[17] & 64) != 0;
        bool valid = !ext || (!bm && !mc);
        byte Read(int address) => address is >= 0x1000 and < 0x2000 or >= 0x9000 and < 0xA000 ? state.Character[address & 4095] : state.Ram[address];
        void Png(string name, int width, int height, Func<int, int, int> pixel)
        {
            var data = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int c = pixel(x, y), p = (y * width + x) * 4;
                    uint rgb = VicGraphics.Palette[c & 15];
                    data[p] = (byte)rgb; data[p + 1] = (byte)(rgb >> 8); data[p + 2] = (byte)(rgb >> 16); data[p + 3] = c < 0 ? (byte)0 : (byte)255;
                }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, data, width * 4)));
            // WPF image encoders require a seekable output stream. ZIP entries are not seekable.
            using var png = new MemoryStream();
            encoder.Save(png);
            png.Position = 0;
            using var stream = archive.CreateEntry(name).Open();
            png.CopyTo(stream);
        }
        // Export visual data separately from executable memory.
        using (var visual = new StreamWriter(archive.CreateEntry("Assets/VisualState.json").Open()))
            visual.Write(JsonSerializer.Serialize(new { Screen = screen, Characters = chars, Bitmap = bitmap, Bank = bank, BankRam = state.Ram.Skip(bank).Take(16384).ToArray(), CharacterRom = state.Character, Vic = v, Colour = state.Colour.Take(1000).ToArray(), Cells = Enumerable.Range(0, 1024).Select(i => Read(screen + i)).ToArray(), Glyphs = Enumerable.Range(0, 2048).Select(i => Read(chars + i)).ToArray(), BitmapBytes = Enumerable.Range(0, 8000).Select(i => Read(bitmap + i)).ToArray(), SpriteBytes = Enumerable.Range(0, 8).Select(i => Enumerable.Range(0, 63).Select(j => Read(bank + Read(screen + 1016 + i) * 64 + j)).ToArray()).ToArray() }));
        var sprites = new List<object>();
        for (int i = 0; i < 8; i++)
        {
            int pointer = Read(screen + 1016 + i), address = bank + pointer * 64;
            bool multi = (v[28] & (1 << i)) != 0;
            int colour = v[39 + i] & 15;
            string file = $"Assets/Sprites/Sprite_{i}_{address:X4}.png";
            Png(file, 24, 21, (x, y) =>
            {
                int bits = Read(address + y * 3 + x / 8);
                int n = multi ? (bits >> (6 - 2 * (x % 8 / 2))) & 3 : (bits >> (7 - x % 8)) & 1;
                return n == 0 ? -1 : !multi ? colour : n == 1 ? v[37] & 15 : n == 2 ? colour : v[38] & 15;
            });
            sprites.Add(new { Slot = i, Pointer = pointer, Address = address, File = file, Enabled = (v[21] & (1 << i)) != 0, Multicolour = multi, Colour = colour, X = v[i * 2] + (((v[16] >> i) & 1) * 256), Y = v[i * 2 + 1], ExpandX = (v[29] & (1 << i)) != 0, ExpandY = (v[23] & (1 << i)) != 0 });
        }
        Png("Assets/Characters/GlyphAtlas.png", 128, 128, (x, y) =>
        {
            int glyph = y / 8 * 16 + x / 8;
            return (Read(chars + glyph * 8 + y % 8) >> (7 - x % 8) & 1) != 0 ? 1 : 0;
        });
        if (valid)
            Png("Assets/Screen/Background.png", 320, 200, (x, y) =>
            {
                int cell = y / 8 * 40 + x / 8, code = Read(screen + cell), colour = state.Colour[cell] & 15;
                int bits = Read(bm ? bitmap + cell * 8 + y % 8 : chars + (ext ? code & 63 : code) * 8 + y % 8);
                bool multi = mc && (bm || (colour & 8) != 0);
                int n = multi ? (bits >> (6 - 2 * (x % 8 / 2))) & 3 : (bits >> (7 - x % 8)) & 1;
                return bm ? (multi ? n switch { 0 => v[33], 1 => code >> 4, 2 => code & 15, _ => colour } : n == 0 ? code & 15 : code >> 4) : (multi ? n switch { 0 => v[33], 1 => v[34], 2 => v[35], _ => colour & 7 } : n == 0 ? v[ext ? 33 + (code >> 6) : 33] : colour);
            });
        using var writer = new StreamWriter(archive.CreateEntry("Assets/Manifest.json").Open());
        writer.Write(JsonSerializer.Serialize(new { Bank = bank, Screen = screen, Characters = chars, Bitmap = bitmap, BitmapMode = bm, Multicolour = mc, ExtendedColour = ext, BackgroundExported = valid, DisplayEnabled = (v[17] & 16) != 0, BorderColour = v[32] & 15, Sprites = sprites, Note = "Single snapshot; glyph atlas is monochrome; background excludes sprites, borders, scrolling and raster effects. Character ROM glyph images may be subject to rights restrictions." }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
