using System;
using System.IO;
using System.Linq;
using UnityEditor;

public static class KitBundle
{
    public static void Build()
    {
        var paths = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith("Assets/Content/") && File.Exists(p))
            .OrderBy(p => p).ToArray();
        if (paths.Length == 0) throw new Exception("No imported assets");
        var job = new AssetBundleBuild { assetBundleName = "content.unity3d", assetNames = paths };
        Directory.CreateDirectory("Output");
        if (BuildPipeline.BuildAssetBundles("Output", new[] { job },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
            BuildTarget.StandaloneWindows64) == null) throw new Exception("Bundle failed");
    }
}
