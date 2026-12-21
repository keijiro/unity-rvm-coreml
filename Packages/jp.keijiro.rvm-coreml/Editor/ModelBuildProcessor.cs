using System.IO;
using UnityEditor.Build;
using UnityEditor.PackageManager;

namespace Rvm.CoreML.Editor
{

internal sealed class ModelBuildProcessor : BuildPlayerProcessor
{
    // The model is an .mlpackage directory. Core ML ignores the .meta files Unity
    // places inside it, so the whole directory is copied as is.
    const string ModelPackagePath =
        "Runtime/Models/rvm_mobilenetv3_480x270_fp16.mlpackage";
    const string ModelStreamingAssetsPath =
        "Models/rvm_mobilenetv3_480x270_fp16.mlpackage";

    public override void PrepareForBuild(BuildPlayerContext buildPlayerContext)
    {
        var package = PackageInfo.FindForAssembly(
            typeof(ModelBuildProcessor).Assembly
        );
        var sourcePath = Path.Combine(package.resolvedPath, ModelPackagePath);
        buildPlayerContext.AddAdditionalPathToStreamingAssets(
            sourcePath,
            ModelStreamingAssetsPath
        );
    }
}

} // namespace Rvm.CoreML.Editor
