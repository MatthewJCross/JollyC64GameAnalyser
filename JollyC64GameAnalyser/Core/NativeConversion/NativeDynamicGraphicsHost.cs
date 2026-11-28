namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeDynamicGraphicsHost
{
    public static void Write(Action<string, string> add) => add("NativeHost/Graphics/DynamicScreen.cs", Source);

    private const string Source = """
        using System.IO;
        using System.Text.Json;
        using Jolly2DEngine.Graphics;
        using Jolly2DEngine.Rendering.DirectX;
        namespace NativeHost;

        internal sealed class DynamicScreen
        {
            private readonly NativeExecution _execution;
            private readonly GraphicsAdapter _graphics;
            private readonly State _state;
            private JollyTexture? _background;
            private readonly JollyTexture?[] _textures = new JollyTexture?[8];
            private readonly byte[]?[] _previous = new byte[9][];
            private static readonly uint[] Palette = [0x000000,0xFFFFFF,0x813338,0x75CEC8,0x8E3C97,0x56AC4D,0x2E2C9B,0xEDF171,0x8E5029,0x553800,0xC46C71,0x4A4A4A,0x7B7B7B,0xA9FF9F,0x706DEB,0xB2B2B2];
            public sealed class State
            {
                public int Screen { get; set; }
                public int Characters { get; set; }
                public int Bitmap { get; set; }
                public int Bank { get; set; }
                public byte[] BankRam { get; set; } = [];
                public byte[] CharacterRom { get; set; } = [];
                public byte[] Vic { get; set; } = [];
                public byte[] Colour { get; set; } = [];
                public byte[] Cells { get; set; } = [];
                public byte[] Glyphs { get; set; } = [];
                public byte[] BitmapBytes { get; set; } = [];
                public byte[][] SpriteBytes { get; set; } = [];
            }
            public DynamicScreen(string path, NativeExecution execution, GraphicsAdapter graphics)
            {
                _execution = execution; _graphics = graphics;
                _state = JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? throw new InvalidDataException("Missing visual state.");
                if (!execution.IsLive) Array.Copy(_state.Vic, graphics.Vic, 64);
                if (_state.BankRam.Length == 16384) Seed(_state.Bank, _state.BankRam);
                else Seed(_state.Screen, _state.Cells);
                if (!IsCharacterRom(_state.Characters)) Seed(_state.Characters, _state.Glyphs);
                if ((_state.Vic[17] & 32) != 0) Seed(_state.Bitmap, _state.BitmapBytes);
                for (int i = 0; i < 8; i++) Seed(_state.Bank + _state.Cells[1016 + i] * 64, _state.SpriteBytes[i]);
            }
            private static bool IsCharacterRom(int address) => address is >= 0x1000 and < 0x2000 or >= 0x9000 and < 0xA000;
            private void Seed(int address, byte[] data)
            {
                for (int i = 0; i < data.Length; i++) _execution.SeedVisual(address + i, data[i]);
            }
            private byte ReadVic(int address)
            {
                if (IsCharacterRom(address) && _state.CharacterRom.Length == 4096) return _state.CharacterRom[address & 4095];
                if (_execution.IsLive) return _execution.ReadVisual(address, 0);
                if (_state.BankRam.Length != 16384) throw new InvalidDataException("Full VIC bank snapshot required.");
                return _execution.ReadVisual(address, _state.BankRam[address - _state.Bank]);
            }
            private static void Pixel(byte[] pixels, int index, int colour)
            {
                uint rgb = Palette[colour & 15]; int p = index * 4;
                pixels[p] = (byte)rgb; pixels[p+1] = (byte)(rgb >> 8); pixels[p+2] = (byte)(rgb >> 16); pixels[p+3] = colour < 0 ? (byte)0 : (byte)255;
            }
            private void Refresh(DirectXJollyRenderer renderer, ref JollyTexture? texture, ref JollySprite? sprite, byte[] pixels, int width, int height, int slot)
            {
                if (texture == null)
                {
                    texture = renderer.CreateTextureFromBgraPixels(width, height, pixels);
                    sprite = renderer.CreateSprite(texture);
                }
                else if (_previous[slot] == null || !pixels.AsSpan().SequenceEqual(_previous[slot])) renderer.UpdateTextureFromBgraPixels(texture, pixels);
                _previous[slot] = pixels;
            }
            public void Update(DirectXJollyRenderer renderer, ref JollySprite? background, JollySprite?[] sprites)
            {
                var v = _graphics.Vic;
                int bank = _execution.ReadBank(_state.Bank);
                int screen = bank + (v[24] >> 4) * 1024;
                int chars = bank + ((v[24] >> 1) & 7) * 2048;
                int bitmap = bank + ((v[24] & 8) != 0 ? 8192 : 0);
                bool bm = (v[17] & 32) != 0, mc = (v[22] & 16) != 0, ext = (v[17] & 64) != 0;
                if (ext && (bm || mc)) throw new NotSupportedException("Unsupported VIC display mode.");
                var pixels = new byte[320 * 200 * 4];
                for (int y = 0; y < 200; y++) for (int x = 0; x < 320; x++)
                {
                    int cell = y / 8 * 40 + x / 8;
                    int code = ReadVic(screen + cell);
                    int colour = _execution.ReadColour(cell, _state.Colour[cell]) & 15;
                    int glyph = (ext ? code & 63 : code) * 8 + y % 8;
                    int bits = bm ? ReadVic(bitmap + cell * 8 + y % 8) : ReadVic(chars + glyph);
                    bool multi = mc && (bm || (colour & 8) != 0);
                    int n = multi ? (bits >> (6 - 2 * (x % 8 / 2))) & 3 : (bits >> (7 - x % 8)) & 1;
                    int c = bm ? (multi ? n switch { 0 => v[33], 1 => code >> 4, 2 => code & 15, _ => colour } : n == 0 ? code & 15 : code >> 4) : (multi ? n switch { 0 => v[33], 1 => v[34], 2 => v[35], _ => colour & 7 } : n == 0 ? v[ext ? 33 + (code >> 6) : 33] : colour);
                    Pixel(pixels, y * 320 + x, c);
                }
                Refresh(renderer, ref _background, ref background, pixels, 320, 200, 8);
                background!.X = 192; background.Y = 136; background.Width = 320; background.Height = 200;
                for (int i = 0; i < 8; i++)
                {
                    if (!_graphics.Enabled(i)) continue;
                    int pointer = ReadVic(screen + 1016 + i);
                    bool multi = (v[28] & (1 << i)) != 0;
                    var spritePixels = new byte[24 * 21 * 4];
                    for (int y = 0; y < 21; y++) for (int x = 0; x < 24; x++)
                    {
                        int offset = y * 3 + x / 8;
                        int bits = ReadVic(bank + pointer * 64 + offset);
                        int n = multi ? (bits >> (6 - 2 * (x % 8 / 2))) & 3 : (bits >> (7 - x % 8)) & 1;
                        Pixel(spritePixels, y * 24 + x, n == 0 ? -1 : !multi ? v[39+i] : n == 1 ? v[37] : n == 2 ? v[39+i] : v[38]);
                    }
                    Refresh(renderer, ref _textures[i], ref sprites[i], spritePixels, 24, 21, i);
                }
            }
        }
        """;
}
