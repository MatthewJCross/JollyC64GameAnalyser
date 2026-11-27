using System.IO;
using System.Runtime.Loader;

namespace JollyC64GameAnalyser.Analysers
{
    public static class AssetRegistry
    {
        public static IReadOnlyList<IAssetAnalyser> LoadTrusted(string path) => AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path)).GetExportedTypes().Where(t => !t.IsAbstract && !t.IsInterface && typeof(IAssetAnalyser).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null).Select(t => (IAssetAnalyser)Activator.CreateInstance(t)!).ToArray();
        public sealed class RawRange : IAssetAnalyser
        {
            public string Name => "Raw memory range";
            public bool Detect(ReadOnlyMemory<byte> memory) => memory.Length == 65536;
            public IReadOnlyList<ExtractedAsset> Extract(ReadOnlyMemory<byte> memory, int start, int end) => [new("range", "binary", start, memory.Slice(start, end - start + 1).ToArray())];
        }
    }
}
