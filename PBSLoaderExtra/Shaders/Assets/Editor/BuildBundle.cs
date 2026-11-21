using System.IO;
using UnityEditor;
using UnityEngine.Rendering;

// Gera o pacote de shaders da Fase Extra (Build/extra_shaders), que o PBSLoaderExtra embute ou lê no modo
// desenvolvedor (contrato-materiais).
// Uso: Unity.exe -batchmode -nographics -quit -projectPath Shaders -executeMethod BuildBundle.Build
public static class BuildBundle
{
    public static void Build()
    {
        string output = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Build"));
        Directory.CreateDirectory(output);
        // O jogo abre em DX11, mas os atalhos dele também usam OpenGL e Vulkan: sem as três APIs o shader sai rosa nesses
        // modos.
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
            new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.OpenGLCore, GraphicsDeviceType.Vulkan });
        var files = Directory.GetFiles("Assets/Shaders", "*.shader");
        for (int i = 0; i < files.Length; i++) files[i] = files[i].Replace('\\', '/');
        var bundle = new AssetBundleBuild { assetBundleName = "extra_shaders", assetNames = files };
        BuildPipeline.BuildAssetBundles(output, new[] { bundle }, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
        // Sobra do BuildAssetBundles que o Extra não usa.
        foreach (var f in new[] { "Build", "Build.manifest", "extra_shaders.manifest" })
            if (File.Exists(Path.Combine(output, f))) File.Delete(Path.Combine(output, f));
    }
}
