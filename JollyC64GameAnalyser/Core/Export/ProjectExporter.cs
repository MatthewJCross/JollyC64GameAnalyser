using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JollyC64GameAnalyser.Core.Graphics;

namespace JollyC64GameAnalyser.Core.Export;

public sealed record AssetRange(string Name, string Kind, int Address, int Count, int Foreground = 1, int Multicolour1 = 2, int Multicolour2 = 5, double FramesPerSecond = 0, int[]? FrameOrder = null, byte[]? Snapshot = null);
public sealed record ExportProfile(AssetRange[] Ranges, global::JollyC64GameAnalyser.Core.Analysis.ExtractionTemplate[]? Records = null, ScreenMap[]? Maps = null);

public sealed record AtlasFrame(int Address, int X, int Y, int Width, int Height);
public sealed record AtlasDefinition(string Name, string File, int Width, int Height, double FramesPerSecond, AtlasFrame[] Frames);

public static class ProjectExporter
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static void Generate(byte[] memory, ExportProfile profile, string name, string destination, string engine, int scale, string? audioFolder, bool update = false, global::JollyC64GameAnalyser.Core.Tracing.RuntimeTrace? translationTrace = null, RuntimeSeed? runtimeSeed = null)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") || name.StartsWith("__")) throw new ArgumentException("Use a valid project identifier.");
        if (memory.Length != 65536 || scale is not (1 or 2 or 4 or 8)) throw new ArgumentException("Invalid memory or scale.");
        if (!File.Exists(engine) || Path.GetFileName(engine) is not ("Jolly2DEngine.csproj" or "Jolly2DEngine.dll"))
            throw new ArgumentException("Select Jolly2DEngine.csproj or Jolly2DEngine.dll.");
        var target = Path.Combine(destination, name);
        if (!update && (Directory.Exists(target) || File.Exists(target))) throw new IOException("Destination already exists; choose a new project name or folder.");
        if (update && File.Exists(Path.Combine(target, "Assets", "GameAssets.bin")))
            throw new IOException("Packaged runtime projects require fresh generation; choose a new destination.");
        ValidateProfile(memory, profile);
        var stage = Path.Combine(destination, ".jolly-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var assets = Path.Combine(stage, "Assets");
            Directory.CreateDirectory(assets);
            var textures = Directory.CreateDirectory(Path.Combine(assets, "Textures")).FullName;
            var audio = Directory.CreateDirectory(Path.Combine(assets, "Audio")).FullName;
            var animations = new List<AtlasDefinition>();
            var manifest = new List<object>();
            foreach (var range in profile.Ranges)
            {
                int stride = Stride(range.Kind);
                if (range.Kind == "binary")
                {
                    Directory.CreateDirectory(Path.Combine(assets, "Data"));
                    string binaryFileName = "Data/" + range.Name + ".bin";
                    File.WriteAllBytes(Path.Combine(assets, binaryFileName), memory.AsSpan(range.Address, range.Count).ToArray());
                    manifest.Add(new { range.Name, range.Kind, range.Address, range.Count, File = binaryFileName });
                    continue;
                }
                if (range.FrameOrder is not null && (range.FrameOrder.Length == 0 || range.FrameOrder.Any(i => i < 0 || i >= range.Count))) throw new ArgumentException("Invalid frame order: " + range.Name);
                int width = (range.Kind == "tile" ? 8 : 24) * scale;
                int height = (range.Kind == "tile" ? 8 : 21) * scale;
                int columns = Math.Min(16, range.Count);
                int rows = (range.Count + columns - 1) / columns;
                if (rows * height > 8192 || columns * width > 8192)
                    throw new ArgumentException("Atlas exceeds 8192 pixels: " + range.Name);
                var pixels = new byte[columns * width * rows * height * 4];
                var frames = new List<AtlasFrame>();
                string textureFileName = range.Name + ".png";
                for (int i = 0; i < range.Count; i++)
                {
                    int address = range.Address + i * stride;
                    int x = i % columns * width;
                    int y = i / columns * height;
                    var frame = DecodeImage(range.Snapshot ?? memory, range, range.Snapshot is null ? address : i * stride, scale);
                    for (int row = 0; row < height; row++)
                        Buffer.BlockCopy(frame, row * width * 4, pixels, ((y + row) * columns * width + x) * 4, width * 4);
                    frames.Add(new AtlasFrame(address, x, y, width, height));
                    manifest.Add(new { range.Name, range.Kind, Address = address, Frame = i, Scale = scale, File = "Textures/" + textureFileName, X = x, Y = y, Width = width, Height = height });
                }
                SaveImage(pixels, columns * width, rows * height, Path.Combine(textures, textureFileName));
                animations.Add(new AtlasDefinition(range.Name, textureFileName, columns * width, rows * height, range.FramesPerSecond, range.FrameOrder is null ? frames.ToArray() : range.FrameOrder.Select(i => frames[i]).ToArray()));
            }
            if (profile.Records is { Length: > 0 } || profile.Maps is { Length: > 0 })
            {
                var data = Directory.CreateDirectory(Path.Combine(assets, "Data")).FullName;
                int index = 0;
                foreach (var record in profile.Records ?? [])
                {
                    var rows = global::JollyC64GameAnalyser.Core.Analysis.StructuredExtraction.Extract(memory, record);
                    File.WriteAllText(Path.Combine(data, $"Records_{index++}.json"), JsonSerializer.Serialize(rows, JsonOptions));
                }
                index = 0;
                foreach (var map in profile.Maps ?? [])
                {
                    string mapName = $"Screen_{index++}";
                    File.WriteAllText(Path.Combine(data, mapName + ".json"), JsonSerializer.Serialize(map, JsonOptions));
                    ExportMap(memory, map, mapName, data, textures, scale);
                }
            }
            File.WriteAllText(Path.Combine(textures, "atlases.json"), JsonSerializer.Serialize(animations, JsonOptions));
            if (!string.IsNullOrWhiteSpace(audioFolder))
            {
                foreach (var file in Directory.EnumerateFiles(audioFolder).Where(p => new[] { ".wav", ".mp3" }.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))) File.Copy(file, Path.Combine(audio, Path.GetFileName(file)));
            }
            File.WriteAllText(Path.Combine(assets, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions));
            if (!update)
            {
                ProjectTemplate.Write(stage, name, engine, target);
                RecordCode.Write(stage, name, profile);
                if (translationTrace is not null) CodeTranslation.Write(stage, name, translationTrace);
                if (runtimeSeed is not null && translationTrace is not null) RuntimeProject.Write(stage, name, runtimeSeed, translationTrace);
                if (translationTrace is not null) ConversionReport.Write(stage, runtimeSeed?.Memory ?? memory);
                if (runtimeSeed is not null && translationTrace is not null) PackRuntimeAssets(assets);
            }
            IncrementalExport.Commit(stage, target, update);
            if (update) Directory.Delete(stage, true);
        }
        catch (Exception ex)
        {
            if (Directory.Exists(stage))
            {
                string assets = Path.Combine(stage, "Assets");
                if (!update && Directory.Exists(assets))
                {
                    string recovery = Path.Combine(destination, name + "_RecoveredAssets_" + Guid.NewGuid().ToString("N"));
                    Directory.Move(assets, recovery);
                    Directory.Delete(stage, true);
                    throw new InvalidOperationException(ex.Message + ". Extracted assets preserved at " + recovery, ex);
                }
                Directory.Delete(stage, true);
            }
            throw;
        }
    }

    private static void PackRuntimeAssets(string assets)
    {
        var reports = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Data/translation.json", "Data/control-flow.json", "Data/call-graph.dot",
            "Data/semantic-analysis.json", "Data/memory-candidates.json", "Data/conversion-review.json"
        };
        var files = Directory.GetFiles(assets, "*", SearchOption.AllDirectories)
            .Where(path => !reports.Contains(Path.GetRelativePath(assets, path).Replace('\\', '/'))).ToArray();
        string package = Path.Combine(assets, "GameAssets.bin");
        using (var archive = System.IO.Compression.ZipFile.Open(package, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (string path in files)
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, path, Path.GetRelativePath(assets, path).Replace('\\', '/'), System.IO.Compression.CompressionLevel.Optimal);
        }
        foreach (string path in files)
            File.Delete(path);
    }

    public static void ValidateProfile(byte[] memory, ExportProfile profile)
    {
        if (profile.Ranges is null)
            throw new ArgumentException("Profile must contain a Ranges array.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var range in profile.Ranges)
        {
            int stride = Stride(range.Kind);
            if (range.Snapshot is not null && (range.Kind == "binary" || range.Snapshot.Length != (long)range.Count * stride)) throw new ArgumentException("Invalid snapshot: " + range.Name);
            if (!Regex.IsMatch(range.Name, @"^[A-Za-z_][A-Za-z0-9_]*$") || !names.Add(range.Name) || !double.IsFinite(range.FramesPerSecond) || range.FramesPerSecond < 0 || range.FramesPerSecond > 120 || range.Count <= 0 || range.Address < 0 || (long)range.Address + (long)range.Count * stride > memory.Length) throw new ArgumentException("Invalid or duplicate range: " + range.Name);
        }
        foreach (var range in profile.Ranges)
        {
            if (range.FrameOrder is not null && (range.FrameOrder.Length == 0 || range.FrameOrder.Any(i => i < 0 || i >= range.Count)))
                throw new ArgumentException("Invalid frame order: " + range.Name);
            if (range.Foreground is < 0 or > 15 || range.Multicolour1 is < 0 or > 15 || range.Multicolour2 is < 0 or > 15)
                throw new ArgumentException("Invalid palette index: " + range.Name);
        }
        foreach (var record in profile.Records ?? [])
            global::JollyC64GameAnalyser.Core.Analysis.StructuredExtraction.Extract(memory, record);
        foreach (var map in profile.Maps ?? [])
        {
            if (map.Columns <= 0 || map.Rows <= 0 || (long)map.Columns * map.Rows > 1024 || map.Characters.Length != map.Columns * map.Rows || map.Colours.Length != map.Characters.Length || map.CharacterAddress < 0 || map.CharacterAddress + 2048L > memory.Length || map.Characters.Any(c => c < 0 || c > 255))
                throw new ArgumentException("Invalid screen map.");
        }
    }

    private static void ExportMap(byte[] memory, ScreenMap map, string name, string data, string textures, int scale)
    {
        if (map.Columns <= 0 || map.Rows <= 0 || (long)map.Columns * map.Rows > 1024 || map.Characters.Length != map.Columns * map.Rows || map.Colours.Length != map.Characters.Length || map.CharacterAddress < 0 || map.CharacterAddress + 2048L > memory.Length || map.Characters.Any(c => c < 0 || c > 255)) throw new ArgumentException("Invalid map: " + name);
        int size = 8 * scale;
        int columns = 16;
        var pairs = map.Characters.Select((c, i) => (Character: c, Colour: map.Colours[i] & 15)).Distinct().ToArray();
        int rows = (pairs.Length + columns - 1) / columns;
        var pixels = new byte[columns * size * rows * size * 4];
        var lookup = pairs.Select((pair, i) => (pair, i)).ToDictionary(p => p.pair, p => p.i);
        for (int i = 0; i < pairs.Length; i++)
        {
            var pair = pairs[i];
            var range = new AssetRange(name, "tile", map.CharacterAddress, 1, pair.Colour);
            var tile = DecodeImage(memory, range, map.CharacterAddress + pair.Character * 8, scale);
            for (int y = 0; y < size; y++) Buffer.BlockCopy(tile, y * size * 4, pixels, ((i / columns * size + y) * columns * size + i % columns * size) * 4, size * 4);
        }
        string texture = name + "_map.png";
        string path = Path.Combine(textures, texture);
        if (File.Exists(path)) throw new IOException("Map texture collision: " + texture);
        SaveImage(pixels, columns * size, rows * size, path);
        var tiles = map.Characters.Select((c, i) => lookup[(c, map.Colours[i] & 15)]).ToArray();
        File.WriteAllText(Path.Combine(data, name + "_map.json"), JsonSerializer.Serialize(new { map.Columns, map.Rows, TileSize = size, Texture = texture, Tiles = tiles }, JsonOptions));
    }

    private static int Stride(string kind) => kind switch { "sprite" or "multisprite" => 64, "tile" => 8, "binary" => 1, _ => throw new ArgumentException("Unknown asset kind: " + kind) };

    private static byte[] DecodeImage(byte[] memory, AssetRange range, int address, int scale)
    {
        bool tile = range.Kind == "tile";
        bool multi = range.Kind == "multisprite";
        int width = (tile ? 8 : 24) * scale;
        int height = (tile ? 8 : 21) * scale;
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int sx = x / scale;
            int sy = y / scale;
            int b = memory[address + sy * (tile ? 1 : 3) + sx / 8];
            int v = multi ? (b >> (6 - 2 * (sx % 8 / 2))) & 3 : (b >> (7 - sx % 8)) & 1;
            int colour = multi ? v switch { 1 => range.Multicolour1, 2 => range.Foreground, 3 => range.Multicolour2, _ => 0 } : range.Foreground;
            uint rgb = VicGraphics.Palette[colour & 15];
            int p = (y * width + x) * 4;
            pixels[p] = (byte)rgb;
            pixels[p + 1] = (byte)(rgb >> 8);
            pixels[p + 2] = (byte)(rgb >> 16);
            pixels[p + 3] = v == 0 ? (byte)0 : (byte)255;
        }
        return pixels;
    }

    private static void SaveImage(byte[] pixels, int width, int height, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
