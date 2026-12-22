# RVM native plugin

This directory contains the native half of the RVM integration for macOS and iOS. It
loads and runs the fixed-shape Core ML model, exposes its alpha coefficient outputs as
Metal textures, and presents a C ABI that Unity calls through `NativePlugin.cs`. See
[`Model/README.md`](../Model/README.md) for the model contract and for how Unity
turns the coefficients into full-resolution alpha.

## Structure

The implementation is split into a C entry point and three internal components:

- `RVMPlugin.mm` is the exported C ABI. It receives Unity's Metal device and converts
  opaque `void *` handles into the internal API without exposing C++ or Objective-C
  types to managed code.
- `RVMContext.hpp` and `RVMContext.mm` coordinate the asynchronous request lifecycle.
  A context owns one model, one texture pool, a serial inference queue, and the
  result mailbox polled by Unity.
- `RVMModel.hpp` and `RVMModel.mm` own Core ML loading, signature validation,
  recurrent tensors, prediction, and conversion of Unity's BGRA input into a Core
  Video pixel buffer.
- `RVMAlphaTexturePool.hpp` and `RVMAlphaTexturePool.mm` own the IOSurface-backed
  coefficient buffers and their Metal texture views. Each slot holds one alpha
  result as a gain and a bias surface. The pool prevents Core ML from overwriting
  a slot while Unity's GPU is still sampling it.

`Info.plist` supplies the bundle metadata used when the compiled binary is installed
under `Packages/jp.keijiro.rvm-coreml/Runtime/Plugins/macOS/RVMPlugin.bundle`. iOS
uses the same sources as a static library, which Unity links into the app, so
`NativePlugin.cs` binds to `__Internal` there.

## Frame lifecycle

Unity first checks `RVMCanSubmit`, then passes a 480 x 270 BGRA frame, already
downsampled from its 1280 x 720 normalized input, to `RVMSubmitBGRA`. The context
copies the caller-owned pixels and schedules Core ML on its serial queue.
Serialization is required because RVM carries four recurrent tensors from one
successful prediction into the next.

Core ML writes the alpha gain and bias planes directly into one of three
IOSurface-backed pool slots. Unity wraps every slot's two `R16Float` Metal textures
from `RVMGetAlphaCoefficientTextures` once at startup. It then polls
`RVMTryGetOutputInfoEx` until it receives the slot index and its generation token.
After queuing render work, Unity marks the slot as GPU-in-flight and releases it only
after the graphics fence completes.

`RVMResetState` drains the inference queue, discards an unpublished result, and resets
the four recurrent tensors to zero before another source or video loop begins. Slots already
owned by Unity's GPU are still released through their normal fence and generation
tokens before the reset call.

The pool state machine is:

```text
Free -> Inferencing -> Ready -> GPUInFlight -> Free
                       +------------------------> Free
```

The direct `Ready -> Free` path handles results Unity elects not to render. A
generation token distinguishes successive uses of the same slot, preventing a late
fence callback from releasing a newer frame.

The polling API uses `1` for success, `0` when work or a result is not currently
available, and `-1` for invalid input or an inference error. A successful poll does
not consume the result; ownership changes only through
`RVMMarkAlphaSlotGPUInFlight` or `RVMReleaseAlphaSlot`.

## Ownership and threading

The serial dispatch queue is the sole caller of `Model::Predict` and therefore the
sole mutator of recurrent model state. Unity calls submission, polling, and slot
release functions from outside that queue. `Context::mutex` makes its mailbox and
the texture-pool state one atomic unit; pool methods deliberately do not lock on
their own.

Core Foundation objects are released explicitly, while Objective-C references use
ARC. `DestroyContext` drains the inference queue before deleting the context because
queued blocks retain raw pointers to context-owned state.

## Building

From the repository root, run:

```sh
./Plugin/build.sh
```

The script reads the Unity version from `ProjectSettings/ProjectVersion.txt`, uses
that Editor's native plugin headers, and builds two binaries:

- A universal arm64/x86_64 bundle for macOS 14 or newer, ad-hoc signed and installed
  at `Packages/jp.keijiro.rvm-coreml/Runtime/Plugins/macOS/RVMPlugin.bundle`.
- An arm64 static library for iOS 17 or newer devices, installed at
  `Packages/jp.keijiro.rvm-coreml/Runtime/Plugins/iOS/libRVMPlugin.a`. Its importer
  lists the frameworks below, because a static library does not carry them into the
  Xcode project.

The source is Objective-C++17 compiled with ARC and links Foundation, Core ML, Core
Video, IOSurface, and Metal. Loading a source `.mlpackage` or `.mlmodel` compiles it
into the user's cache at `~/Library/Caches/jp.keijiro.rvm-coreml/CoreML` (the app's
Caches directory on iOS); remove the matching cached `.mlmodelc` directory when
replacing a model without changing its filename. On iOS this compilation runs on the
first launch after installation.
