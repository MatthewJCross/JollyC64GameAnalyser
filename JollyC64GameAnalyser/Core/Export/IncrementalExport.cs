using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace JollyC64GameAnalyser.Core.Export;

internal static class IncrementalExport
{
    private const string IndexName = ".jolly-assets.json";
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static string SafePath(string root, string relative)
    {
        if (!relative.StartsWith("Assets/", StringComparison.Ordinal) || relative.Split('/').Any(p => p is ".." or "." or "") || relative.Contains('\\') || relative.Contains(':')) throw new IOException("Invalid managed path: " + relative);
        string path = root;
        foreach (string part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            if ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked path: " + path);
        }
        return path;
    }
    private static bool IsAnalysisReport(string path)
    {
        return path is "Assets/Data/translation.json" or "Assets/Data/control-flow.json" or "Assets/Data/call-graph.dot" or "Assets/Data/semantic-analysis.json" or "Assets/Data/memory-candidates.json" or "Assets/Data/conversion-review.json";
    }
    public static void Commit(string stage, string target, bool update)
    {
        var next = Directory.GetFiles(Path.Combine(stage, "Assets"), "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(stage, p).Replace('\\', '/'), Hash, StringComparer.OrdinalIgnoreCase);
        string index = Path.Combine(target, IndexName);
        string stagedIndex = Path.Combine(stage, IndexName);
        File.WriteAllText(stagedIndex, JsonSerializer.Serialize(next, ProjectExporter.JsonOptions));
        if (!update)
        {
            Directory.Move(stage, target);
            return;
        }
        if (!File.Exists(index)) throw new IOException("No managed asset index. Generate a new v28 project first; existing projects are not adopted automatically.");
        if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint) || File.GetAttributes(index).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked project or index is not supported.");
        var old = new Dictionary<string, string>(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(index)) ?? throw new IOException("Invalid asset index."), StringComparer.OrdinalIgnoreCase);
        foreach (var item in old)
        {
            string path = SafePath(target, item.Key);
            if (File.Exists(path) && Hash(path) != item.Value) throw new IOException("Modified managed asset: " + item.Key);
        }
        foreach (var item in old)
        {
            if (item.Key.StartsWith("Assets/Data/Runtime/", StringComparison.OrdinalIgnoreCase) || IsAnalysisReport(item.Key))
            {
                string path = SafePath(target, item.Key);
                if (!next.ContainsKey(item.Key) && File.Exists(path))
                {
                    string copy = Path.Combine(stage, item.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(path, copy);
                    next.Add(item.Key, item.Value);
                }
            }
        }
        File.WriteAllText(stagedIndex, JsonSerializer.Serialize(next, ProjectExporter.JsonOptions));
        foreach (string key in next.Keys)
        {
            string path = SafePath(target, key);
            if (Directory.Exists(path) || (File.Exists(path) && !old.ContainsKey(key))) throw new IOException("Unmanaged asset collision: " + key);
        }
        string backup = Path.Combine(stage, "backup");
        Directory.CreateDirectory(backup);
        File.Copy(index, Path.Combine(backup, IndexName));
        var changed = old.Keys.Union(next.Keys, StringComparer.OrdinalIgnoreCase).Where(k => !old.TryGetValue(k, out var a) || !next.TryGetValue(k, out var b) || a != b || !File.Exists(SafePath(target, k))).ToArray();
        foreach (string key in changed)
        {
            string path = SafePath(target, key);
            if (!File.Exists(path)) continue;
            string copy = Path.Combine(backup, key);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(path, copy);
        }
        try
        {
            foreach (string key in changed)
            {
                string path = SafePath(target, key);
                if (next.ContainsKey(key))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Copy(Path.Combine(stage, key), path, true);
                }
                else File.Delete(path);
            }
            File.Copy(stagedIndex, index, true);
        }
        catch
        {
            foreach (string key in changed)
            {
                string path = SafePath(target, key);
                string copy = Path.Combine(backup, key);
                if (File.Exists(copy)) File.Copy(copy, path, true);
                else File.Delete(path);
            }
            File.Copy(Path.Combine(backup, IndexName), index, true);
            throw;
        }
    }
}
