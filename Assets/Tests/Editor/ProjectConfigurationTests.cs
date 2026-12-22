using System;
using System.Linq;
using NUnit.Framework;
using Rvm.CoreML;
using Rvm.CoreML.Demo;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace Rvm.CoreML.Tests.Editor
{

public sealed class ProjectConfigurationTests
{
    const string MainScenePath = "Assets/Main.unity";
    const string MainUIPath = "Assets/UI/Main.uxml";
    const string PanelSettingsPath = "Assets/UI/DefaultSettings.asset";
    const string OutputTexturePath = "Assets/RVM/Runtime/RVMMatte.renderTexture";
    const string CompositeShaderPath = "Assets/RVM/Runtime/TintedComposite.shader";
    const string PackagePath = "Packages/jp.keijiro.rvm-coreml";
    const string PreprocessShaderPath = PackagePath + "/Runtime/Shaders/Preprocess.shader";
    const string OutputShaderPath = PackagePath + "/Runtime/Shaders/VisualizeAlpha.shader";
    const int InputWidth = 1280;
    const int InputHeight = 720;

    [Test]
    public void MainUIHasExpectedElements()
    {
        var root = LoadAsset<VisualTreeAsset>(MainUIPath).Instantiate();
        AssertElement<DropdownField>(root, "sourceDropdown");
        AssertElement<Image>(root, "cameraImage");
        AssertElement<Image>(root, "alphaImage");
        AssertElement<Image>(root, "compositeImage");
        AssertElement<Label>(root, "statusLabel");
        AssertElement<Toggle>(root, "matteTriggeredSyncToggle");
    }

    [Test]
    public void CompositeShaderCompilesWithoutErrors()
    {
        var shader = LoadAsset<Shader>(CompositeShaderPath);
        var errors = ShaderUtil.GetShaderMessages(shader)
            .Where(message => message.severity == ShaderCompilerMessageSeverity.Error)
            .Select(message => message.message)
            .ToArray();
        Assert.That(errors, Is.Empty, string.Join("\n", errors));
    }

    [Test]
    public void MainSceneIsEnabledForBuild()
    {
        Assert.That(
            EditorBuildSettings.scenes.Any(scene =>
                scene.enabled && scene.path == MainScenePath),
            Is.True,
            $"{MainScenePath} is not enabled in the build settings."
        );
    }

    [Test]
    public void MainSceneHasCompleteDemoController()
    {
        var controller = OpenDemoController();
        var source = GetControllerReference<RvmInputSource>(
            controller,
            "_source"
        );
        var presentation = GetControllerReference<RvmPresentationPipeline>(
            controller,
            "_presentation"
        );
        var display = GetControllerReference<RvmOutputDisplay>(
            controller,
            "_display"
        );
        var view = GetControllerReference<RvmDemoView>(controller, "_view");

        Assert.That(controller.isActiveAndEnabled, Is.True);
        Assert.That(controller.name, Is.EqualTo("RVM Demo"));
        Assert.That(controller.GetComponents<Component>(), Has.Length.EqualTo(2));
        Assert.That(controller.transform.childCount, Is.EqualTo(4));

        Assert.That(source.name, Is.EqualTo("Input"));
        Assert.That(source.transform.parent, Is.EqualTo(controller.transform));
        Assert.That(source.GetComponent<VideoPlayer>(), Is.Not.Null);

        Assert.That(presentation.name, Is.EqualTo("Inference"));
        Assert.That(presentation.transform.parent, Is.EqualTo(controller.transform));
        Assert.That(presentation.GetComponent<MatteGenerator>(), Is.Not.Null);
        Assert.That(presentation.GetComponent<MatteGenerator>().enabled, Is.True);

        Assert.That(display.name, Is.EqualTo("Output"));
        Assert.That(display.transform.parent, Is.EqualTo(controller.transform));

        Assert.That(view.name, Is.EqualTo("UI"));
        Assert.That(view.transform.parent, Is.EqualTo(controller.transform));
        Assert.That(view.GetComponent<PanelRenderer>(), Is.Not.Null);
    }

    [Test]
    public void DemoControllerReferencesExpectedAssets()
    {
        var controller = OpenDemoController();
        var displayComponent = GetControllerReference<RvmOutputDisplay>(
            controller,
            "_display"
        );
        var presentation = GetControllerReference<RvmPresentationPipeline>(
            controller,
            "_presentation"
        );
        var view = GetControllerReference<RvmDemoView>(controller, "_view");
        var display = new SerializedObject(displayComponent);
        var panel = new SerializedObject(view.GetComponent<PanelRenderer>());
        var generator = new SerializedObject(
            presentation.GetComponent<MatteGenerator>()
        );

        AssertAssetReference(display, "_compositeShader", CompositeShaderPath);
        AssertAssetReference(display, "_preprocessShader", PreprocessShaderPath);
        AssertAssetReference(panel, "sourceAsset", MainUIPath);
        AssertAssetReference(panel, "m_PanelSettings", PanelSettingsPath);
        AssertAssetReference(generator, "_preprocessShader", PreprocessShaderPath);
        AssertAssetReference(generator, "_outputShader", OutputShaderPath);
    }

    [Test]
    public void DemoOutputMatchesDisplayContract()
    {
        var controller = OpenDemoController();
        var presentation = GetControllerReference<RvmPresentationPipeline>(
            controller,
            "_presentation"
        );
        var output = presentation.GetComponent<MatteGenerator>().Output;
        Assert.That(output, Is.Not.Null);
        Assert.That(AssetDatabase.GetAssetPath(output), Is.EqualTo(OutputTexturePath));
        Assert.That(output.width, Is.EqualTo(InputWidth));
        Assert.That(output.height, Is.EqualTo(InputHeight));

        // All three demo panes derive from this paired RGB/alpha result so their
        // color and matte always belong to the same submitted frame.
        Assert.That(GraphicsFormatUtility.HasAlphaChannel(output.graphicsFormat), Is.True);
    }

    [Test]
    public void MainSceneHasActiveCamera()
    {
        var scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
        var camera = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Camera>())
            .FirstOrDefault();
        Assert.That(camera, Is.Not.Null, $"{MainScenePath} has no active camera.");
    }

    [Test]
    public void MacOSPlayerSettingsMatchRuntimeRequirements()
    {
        var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneOSX);
        Assert.That(
            EditorUserBuildSettings.activeBuildTarget,
            Is.EqualTo(BuildTarget.StandaloneOSX)
        );
        Assert.That(apis, Is.EqualTo(new[] { GraphicsDeviceType.Metal }));
        Assert.That(
            Version.TryParse(PlayerSettings.macOS.targetOSVersion, out var version) &&
            version >= new Version(14, 0),
            Is.True,
            "The macOS deployment target must be 14.0 or later."
        );
        Assert.That(PlayerSettings.macOS.cameraUsageDescription, Is.Not.Empty);
    }

    [Test]
    public void IOSPlayerSettingsMatchRuntimeRequirements()
    {
        var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.iOS);
        Assert.That(apis, Is.EqualTo(new[] { GraphicsDeviceType.Metal }));
        Assert.That(
            Version.TryParse(PlayerSettings.iOS.targetOSVersionString, out var version) &&
            version >= new Version(17, 0),
            Is.True,
            "The iOS deployment target must be 17.0 or later."
        );
        Assert.That(PlayerSettings.iOS.cameraUsageDescription, Is.Not.Empty);

        // The demo UI is laid out for a landscape display.
        Assert.That(PlayerSettings.allowedAutorotateToPortrait, Is.False);
        Assert.That(PlayerSettings.allowedAutorotateToPortraitUpsideDown, Is.False);
    }

    [Test]
    public void EditorUsesProjectRenderingConfiguration()
    {
        Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Metal));
        Assert.That(
            GraphicsSettings.currentRenderPipeline,
            Is.InstanceOf<UniversalRenderPipelineAsset>()
        );
    }

    static RvmDemoController OpenDemoController()
    {
        var scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
        var controllers = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RvmDemoController>(true))
            .ToArray();
        Assert.That(
            controllers,
            Has.Length.EqualTo(1),
            $"{MainScenePath} must contain exactly one RVM demo controller."
        );
        return controllers[0];
    }

    static T LoadAsset<T>(string path) where T : UnityEngine.Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        Assert.That(asset, Is.Not.Null, $"{path} could not be loaded as {typeof(T).Name}.");
        return asset;
    }

    static T GetControllerReference<T>(
        RvmDemoController controller,
        string propertyName
    ) where T : UnityEngine.Object
    {
        var property = new SerializedObject(controller).FindProperty(propertyName);
        var reference = property?.objectReferenceValue as T;
        Assert.That(
            reference,
            Is.Not.Null,
            $"{nameof(RvmDemoController)}.{propertyName} is not assigned."
        );
        return reference;
    }

    static void AssertElement<T>(VisualElement root, string name) where T : VisualElement
    {
        Assert.That(root.Q(name), Is.InstanceOf<T>(), $"UI element '{name}' has the wrong type.");
    }

    static void AssertAssetReference(
        SerializedObject serializedObject,
        string propertyName,
        string expectedPath
    )
    {
        var property = serializedObject.FindProperty(propertyName);
        var actualPath = property == null ? null :
            AssetDatabase.GetAssetPath(property.objectReferenceValue);
        Assert.That(
            actualPath,
            Is.EqualTo(expectedPath),
            $"{serializedObject.targetObject.GetType().Name}.{propertyName} has the wrong asset."
        );
    }
}

} // namespace Rvm.CoreML.Tests.Editor
