using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// Packs the shader the horde is drawn with.
public static class Make
{
    public static void Run()
    {
        AssetDatabase.Refresh();
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Crowd.shader");
        if (!shader || ShaderUtil.ShaderHasError(shader))
            throw new Exception("The shader does not compile.");
        // A material that uses it, or the instanced variants would be left out.
        var m = new Material(shader) { enableInstancing = true };
        AssetDatabase.CreateAsset(m, "Assets/Crowd.mat");
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory("Build");
        var pack = new AssetBundleBuild { assetBundleName = "zombiecore.bundle", assetNames = new[] { "Assets/Crowd.shader", "Assets/Crowd.mat" } };
        if (!BuildPipeline.BuildAssetBundles("Build", new[] { pack }, BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64))
            throw new Exception("No bundle.");
        File.Copy("Build/zombiecore.bundle", "../Module/ZombieCore/Bundles/zombiecore.bundle", true);
        Debug.Log("[Make] done " + new FileInfo("Build/zombiecore.bundle").Length);
    }
}
