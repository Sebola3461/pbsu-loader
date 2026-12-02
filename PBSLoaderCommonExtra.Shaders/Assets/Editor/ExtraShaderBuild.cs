using System.IO;
using UnityEditor;
using UnityEngine.Rendering;

/// <summary>
/// Gera o AssetBundle de shaders do Extra pela linha de comando:
/// Unity.exe -batchmode -quit -projectPath . -executeMethod ExtraShaderBuild.Build
/// Saída em Build/extra_shaders, que a DLL do mod embute.
/// </summary>
public static class ExtraShaderBuild
{
    const string BundleName = "extra_shaders";
    const string ShaderFolder = "Assets/Shaders";

    public static void Build()
    {
        // O jogo abre em Direct3D 11 por padrão e tem um atalho para OpenGL Core; o bundle precisa das duas variantes.
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.OpenGLCore });

        // O jogo roda em espaço de cor linear; compilados num projeto gamma, os shaders recebem UNITY_COLORSPACE_GAMMA e
        // as constantes do BRDF de gamma (refletância de dielétrico 0,22 em vez de 0,04).
        PlayerSettings.colorSpace = UnityEngine.ColorSpace.Linear;

        string[] shaders = AssetDatabase.FindAssets("t:Shader", new[] { ShaderFolder });
        var build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = System.Array.ConvertAll(shaders, AssetDatabase.GUIDToAssetPath),
        };

        Directory.CreateDirectory("Build");
        BuildPipeline.BuildAssetBundles("Build", new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle,
            BuildTarget.StandaloneWindows64);
    }
}
