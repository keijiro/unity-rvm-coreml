using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
#if UNITY_6000_7_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Rvm.CoreML.Tests.Editor
{

// ModelFiles is a constant table that nothing mutates, so there is no state for
// Unity to reset between Play Mode sessions.
#if UNITY_6000_7_OR_NEWER
[NoAutoStaticsCleanup]
#endif
public sealed class PackageAssetTests
{
    const string PackagePath = "Packages/jp.keijiro.rvm-coreml";
    const string PreprocessShaderPath = PackagePath + "/Runtime/Shaders/Preprocess.shader";
    const string OutputShaderPath = PackagePath + "/Runtime/Shaders/VisualizeAlpha.shader";
    const string PluginPath = PackagePath + "/Runtime/Plugins/macOS/RVMPlugin.bundle";
    const string IOSPluginPath = PackagePath + "/Runtime/Plugins/iOS/libRVMPlugin.a";
    const string ModelPackagePath =
        "Runtime/Models/rvm_mobilenetv3_480x270_fp16.mlpackage";

    // An .mlpackage is a directory that also receives Unity's .meta files, so the
    // digests cover each Core ML file. Model/README.md explains regenerating them.
    static readonly (string path, string sha256)[] ModelFiles =
    {
        (
            "Manifest.json",
            "df30cb4391b49afd8da9d6260582fddc2f2b5502ed3151b86bef1f60ce975b99"
        ),
        (
            "Data/com.apple.CoreML/model.mlmodel",
            "d9ec9e558eecdbc180c3f07d4b069f6bf523d428f45b6140152f2698edf51a50"
        ),
        (
            "Data/com.apple.CoreML/weights/weight.bin",
            "2d2f27d6a65094071bdf0ad431f7a42e3884364947d9c42a0b714fe7ed1cc559"
        )
    };

    [TestCase(PreprocessShaderPath)]
    [TestCase(OutputShaderPath)]
    public void ShaderCompilesWithoutErrors(string path)
    {
        var shader = LoadAsset<Shader>(path);
        var errors = ShaderUtil.GetShaderMessages(shader)
            .Where(message => message.severity == ShaderCompilerMessageSeverity.Error)
            .Select(message => message.message)
            .ToArray();
        Assert.That(errors, Is.Empty, string.Join("\n", errors));
    }

    [Test]
    public void NativePluginImporterTargetsMacOS()
    {
        var importer = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
        Assert.That(importer, Is.Not.Null);
        Assert.That(importer.GetCompatibleWithAnyPlatform(), Is.False);
        Assert.That(importer.GetCompatibleWithEditor(), Is.True);
        Assert.That(
            importer.GetCompatibleWithPlatform(BuildTarget.StandaloneOSX),
            Is.True
        );
    }

    [Test]
    public void NativePluginImporterTargetsIOS()
    {
        var importer = AssetImporter.GetAtPath(IOSPluginPath) as PluginImporter;
        Assert.That(importer, Is.Not.Null);
        Assert.That(importer.GetCompatibleWithAnyPlatform(), Is.False);
        Assert.That(importer.GetCompatibleWithEditor(), Is.False);
        Assert.That(importer.GetCompatibleWithPlatform(BuildTarget.iOS), Is.True);

        var frameworks = importer
            .GetPlatformData(BuildTarget.iOS, "FrameworkDependencies")
            .Split(';', System.StringSplitOptions.RemoveEmptyEntries);
        Assert.That(
            frameworks,
            Is.SupersetOf(new[] { "CoreML", "CoreVideo", "IOSurface", "Metal" })
        );
    }

    [Test]
    public void ModelMatchesExpectedDigest()
    {
        var package = PackageInfo.FindForAssembly(typeof(MatteGenerator).Assembly);
        Assert.That(package, Is.Not.Null, "The RVM Core ML package could not be resolved.");
        var root = Path.Combine(package.resolvedPath, ModelPackagePath);
        Assert.That(Directory.Exists(root), Is.True, $"The RVM model is missing: {root}");

        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) != ".meta")
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'));
        Assert.That(files, Is.EquivalentTo(ModelFiles.Select(file => file.path)));

        foreach (var (path, sha256) in ModelFiles)
            Assert.That(ComputeSha256(Path.Combine(root, path)), Is.EqualTo(sha256), path);
    }

    static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha256 = SHA256.Create();
        return string.Concat(sha256.ComputeHash(stream).Select(value => value.ToString("x2")));
    }

    static T LoadAsset<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.That(asset, Is.Not.Null, $"{path} could not be loaded as {typeof(T).Name}.");
        return asset;
    }
}

} // namespace Rvm.CoreML.Tests.Editor
