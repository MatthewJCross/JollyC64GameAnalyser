using System.IO;

namespace JollyC64GameAnalyser.Core.Export;

internal static class BundledEngine
{
    public static string Resolve()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Libraries");
        string engine = Path.Combine(root, "Jolly2DEngine.dll");
        string[] required = ["Jolly2DEngine.dll", "Jolly2DEngine.deps.json", "Rendering/DirectX/Shaders/ImagePS.cso", "Rendering/DirectX/Shaders/ImageVS.cso", "Rendering/DirectX/Shaders/LinePS.cso", "Rendering/DirectX/Shaders/LineVS.cso", "Rendering/DirectX/Shaders/SpritePS.cso", "Rendering/DirectX/Shaders/SpriteVS.cso", "Rendering/DirectX/Shaders/TrianglePS.cso", "Rendering/DirectX/Shaders/TriangleVS.cso"];
        foreach (string file in required)
        {
            if (!File.Exists(Path.Combine(root, file)))
                throw new FileNotFoundException("Bundled engine file missing. Restore the analyser Libraries folder: " + file, Path.Combine(root, file));
        }
        return engine;
    }
}
