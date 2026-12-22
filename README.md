# RVM Core ML Package for Unity

![demo](https://github.com/user-attachments/assets/c5ba4619-9b60-475c-9606-0896ef572131)

This Unity package runs Robust Video Matting (RVM) on macOS and iOS using Core
ML and Metal.

## Running the demo

Open the project with Unity `6000.6.1f1`, then run `Assets/Main.unity`. The
Editor and standalone player require Metal and macOS 14 or newer. The iOS
player requires iOS 17 or newer and runs on devices only, not in the
Simulator.

To use a video file as the source, place it in `Assets/StreamingAssets`. The
demo scans this folder automatically and lists available videos in the source
dropdown.

## Installing the package in your project

The RVM Core ML package (`jp.keijiro.rvm-coreml`) can be installed via the
"Keijiro" scoped registry using Package Manager. To add the registry to your
project, please follow [these instructions].

[these instructions]:
  https://gist.github.com/keijiro/f8c7e8ff29bfe63d86b888901b82644c

## MatteGenerator

Add `Rvm.CoreML.MatteGenerator` to a GameObject to use the inference pipeline.
`ComputeUnits` selects `CpuOnly`, `CpuAndGpu`, `All`, or `CpuAndNeuralEngine`;
changes take effect the next time the component is enabled.

Assign a `Texture` to `Input` in the Inspector or from C# for continuous
processing. The generator center-crops each available frame to the model's
1280 × 720 aspect ratio.

For one-shot input, call `Process` without changing `Input`:

```csharp
if (generator.IsReady && generator.Process(sourceTexture))
    Debug.Log("Frame accepted");
```

`Process` returns `false` while the model is loading, inference or reset is in
progress, or the input is invalid. It copies accepted input immediately and
does not retain the supplied texture reference. After the one-shot frame
completes, a configured continuous `Input` resumes automatically.

`Output` accepts an externally owned `RenderTexture` of any size. If it is
omitted, the component creates and owns a 1280 × 720 alpha-capable output,
available through the same property. An output format with an alpha channel
receives normalized input RGB plus the matte in A. A format without alpha
receives the matte in every available color channel. The component never
destroys an externally supplied output.

Call `Reset()` when changing sources or looping a video to discard pending
frames and clear recurrent state. `InferenceTime` reports the most recently
completed Core ML inference in milliseconds; `IsReady` and `LastError` expose
load and error state.

## Performance

Median `InferenceTime` in milliseconds, measured in a release build of the demo
playing a 1080p 30 fps video with Lock-Step Sync enabled:

| Device | All | CPU + GPU | CPU + Neural Engine |
| --- | --- | --- | --- |
| MacBook Pro (M4 Max), macOS 27.3 | 6.7 | 9.6 | 6.4 |
| iPhone 15 Pro Max (A17 Pro), iOS 27.2.1 | 18.2 | 51.4 | 17.8 |
| iPad (A16), iPadOS 27.2.1 | 15.2 | 74.2 | 15.6 |

Each value averages the medians of two runs of 300 frames, taken after 60
warm-up frames. On iOS, CPU + GPU takes longer than a 30 fps frame interval, so
`All` or `CPU + Neural Engine` is recommended there. These timings are higher
than the back-to-back predictions in [Model/README.md][conversion], probably
because the demo submits only one frame per video frame and shares the GPU with
rendering.

## Model and attribution

The bundled model, `rvm_mobilenetv3_480x270_fp16.mlpackage`, is converted
from the MobileNetV3 checkpoint of [PeterL1n/RobustVideoMatting][rvm], release
`v1.0.0`. It runs the network at 480 × 270 (1280 × 720 at downsample ratio
0.375) as an FP16 ML Program. The full-resolution step of RVM's guided filter
runs in a Unity shader. [Model/README.md][conversion] describes the conversion,
the reasoning behind this split, and measurements against the official Core ML
models.

RVM is described in *Robust High-Resolution Video Matting with Temporal
Guidance* (Lin et al., WACV 2022). See [THIRD_PARTY_NOTICES.md][notices] for
upstream licensing information.

## Demo presentation synchronization

The demo snapshots each accepted source frame so that each completed matte
remains paired with the exact frame used for inference.

With **Lock-Step Sync** enabled (the default), the demo waits for inference
before presenting each matched color and matte, so video advances at the matte
generation rate and intermediate frames are dropped. When disabled, the demo
presents queued color frames at the source cadence while RVM runs
asynchronously. Intermediate frames use the preceding matte, and presentation
does not advance past the frame currently being processed.

[rvm]: https://github.com/PeterL1n/RobustVideoMatting
[notices]: Packages/jp.keijiro.rvm-coreml/THIRD_PARTY_NOTICES.md
[conversion]: Model/README.md
