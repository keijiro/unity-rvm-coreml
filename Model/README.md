# RVM model conversion

The package ships `rvm_mobilenetv3_480x270_fp16.mlpackage`, which `convert.py`
produces from the MobileNetV3 PyTorch checkpoint of [Robust Video Matting][rvm]
release v1.0.0. It replaces the official
`rvm_mobilenetv3_1280x720_s0.375_int8.mlmodel` used up to package version 1.0.1.

The network and its weights are unchanged. What changed is the Core ML format and
where the graph is cut between Core ML and Unity. On an Apple M4 Max, inference is
about 2.8 times faster on the GPU and 5.5 times faster on the Neural Engine, and the
alpha matches upstream PyTorch more closely than the official Core ML models do.

[rvm]: https://github.com/PeterL1n/RobustVideoMatting

## Pipeline

At a downsample ratio of 0.375, upstream RVM resizes the 1280 × 720 source to
480 × 270, runs the encoder, recurrent decoder, and projection at that size, and
finishes with a deep guided filter. The filter predicts low-resolution coefficients
`A` and `b` for four channels (foreground RGB and alpha), upsamples them to the
source size, and evaluates `A * fine_x + b`, where `fine_x` is the source RGB plus
its channel mean.

Only the alpha channel is used, and its guide `fine_x[3]` is the mean of the source
RGB. The package therefore splits the pipeline as follows:

| Stage | Where |
| --- | --- |
| Crop to 16:9 and scale to the 1280 × 720 normalized input | `Preprocess.shader`, `PreprocessPass` |
| Bilinear downsample to 480 × 270 | `Preprocess.shader`, `DownsamplePass` |
| Network and the low-resolution guided filter, alpha channel only | Core ML |
| Upsample `A` and `b`, then `alpha = saturate(A * mean(RGB) + b)` | `VisualizeAlpha.shader` |

## Model contract

| Feature | Type | Notes |
| --- | --- | --- |
| `src` | Image, 480 × 270, BGRA | Scaled by 1/255 inside the model. |
| `r1i` … `r4i` | MultiArray, Float16 | Required. Zero for the first frame. |
| `pha_gain` | Image, 480 × 270, `OneComponent16Half` | Guided filter `A` for alpha. |
| `pha_bias` | Image, 480 × 270, `OneComponent16Half` | Guided filter `b` for alpha. |
| `r1o` … `r4o` | MultiArray, Float16 | Fed back as `r1i` … `r4i`. |

The recurrent shapes are `1×16×135×240`, `1×20×68×120`, `1×40×34×60`, and
`1×64×17×30`. The model targets macOS 14 and iOS 17, which FP16 multi-array I/O requires.
`Plugin/RVMModel.mm` validates this contract when the model loads.

## Design decisions

### ML Program instead of NeuralNetwork

The official Core ML models use the NeuralNetwork format (specification version 4,
converted with coremltools 5.0b1). Converting the same graph to an FP16 ML Program
accounts for most of the speedup. The official FP16 and INT8 models run at the same
speed, so the weight precision is not what limits the official models.

### Alpha only

The package never presents the foreground prediction. Dropping it removes the
foreground output image and leaves one channel of `A` and `b` to upsample instead
of four.

### Full-resolution work in Unity

Everything at 1280 × 720 now happens in Unity: the input downsample before the model
and the coefficient upsample and multiply-add after it. Core ML no longer converts
a full-resolution input or output, and the GPU readback shrinks from 3.7 MB to
0.5 MB per frame. The reconstruction costs one multiply-add in the output pass that
already existed. In the NeuralNetwork format, this split alone cut GPU inference by
30%.

### Sampling conventions

Upstream RVM was trained with `F.interpolate(..., align_corners=False)`. The
official export script replaced every resize with `ALIGN_CORNERS` sampling for
iOS 13 compatibility. As a result, the official models' alpha deviates at
silhouette edges, by up to 175/255 on about 0.3% of pixels in the test clip.

The new path follows PyTorch on both sides of the model:

- `DownsamplePass` reproduces bilinear `align_corners=False` interpolation, in
  8-bit encoded space. A mip or box filter is not equivalent: an antialiasing
  downsample raised the alpha error to 135/255 in testing.
- Bilinear sampling of the coefficient textures at output pixel centers is exactly
  `align_corners=False` upsampling.

Both shaders convert sampled colors back to sRGB-encoded values before use,
because the network was trained on 8-bit encoded RGB and a linear-space project
decodes the sRGB normalized input on sampling.

### Precision

The recurrent states and the coefficients stay in FP16 end to end. The Neural
Engine computes in FP16 regardless of the model, and the GPU and Neural Engine
produce the same accuracy (see below). Over 193 consecutive frames the recurrent
state did not drift. The coefficients are signed and unbounded, so they travel
through half-float IOSurfaces that Unity samples as `R16Float` textures.

### Alternatives measured and rejected

- Stateful model with `MLState` (macOS 15): no faster on the GPU, and it failed to
  load for the Neural Engine.
- FP32 recurrent state I/O: no measurable difference in speed or accuracy.
- INT8 and FP16 weights in the NeuralNetwork format: no speed difference.

## Measurements

All numbers were measured on an Apple M4 Max running macOS 27.3.

### Inference time

Median milliseconds per synchronous Core ML prediction over 300 frames:

| Model | CPU + GPU | All | CPU + Neural Engine |
| --- | --- | --- | --- |
| Official INT8, NeuralNetwork | 14.2 | 11.9 | 16.0 |
| Official FP16, NeuralNetwork | 14.2 | 12.3 | 15.7 |
| FP16 ML Program, 1280 × 720 I/O | 5.6 | 7.3 | 6.4 |
| FP16 ML Program, 480 × 270 I/O (shipped) | 5.0 | 2.9 | 2.9 |

Measured through the native plugin, including input buffer creation, the shipped
model's medians are 2.9 ms on All and CPU + Neural Engine, and 4.5 to 5.6 ms on
CPU + GPU depending on the run. GPU timings vary more than the others: the 90th
percentile reached 7 to 9 ms in some runs.

### Accuracy

The reference is upstream PyTorch in FP32. The comparison runs an 8-second,
193-frame clip of a person on a plain backdrop and compares the final frame's
8-bit alpha:

| Model | Mean error | Max error | Pixels > 8/255 |
| --- | --- | --- | --- |
| Official INT8, CPU + Neural Engine | 0.097 | 84 | 0.38% |
| Official FP16, CPU + GPU | 0.093 | 122 | 0.34% |
| Shipped model through the plugin, CPU + GPU | 0.005 | 10 | 0.0005% |
| Shipped model through the plugin, CPU + Neural Engine | 0.005 | 9 | 0.0005% |

Errors are in 1/255 units. For the shipped model, the downsample and reconstruction
were emulated exactly on the CPU. The remaining error comes mostly from rounding the
downsampled input to 8 bits. One clip is a narrow test; scenes with cluttered
backgrounds or low light have not been compared yet.

## Reproducing the conversion

Use Python 3.12 on macOS:

```sh
python3.12 -m venv .venv
.venv/bin/pip install -r Model/requirements.txt
git clone https://github.com/PeterL1n/RobustVideoMatting.git
git -C RobustVideoMatting checkout 53d74c6826735f01f4406b5ca9075eee27bec094
curl -LO https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/rvm_mobilenetv3.pth
.venv/bin/python Model/convert.py \
    --rvm RobustVideoMatting \
    --checkpoint rvm_mobilenetv3.pth \
    --output Packages/jp.keijiro.rvm-coreml/Runtime/Models/rvm_mobilenetv3_480x270_fp16.mlpackage \
    --verify frames/*.png
```

The checkpoint's SHA-256 is
`3c7c1d92033f7c38d6577c481d13a195d7d80a159b960f4f3119ac7b534cf4f8`.

`--verify` takes consecutive 1280 × 720 frames of footage with a person. It runs
them through the package's alpha path (8-bit downsample, Core ML, reconstruction)
and through upstream PyTorch, then compares the final frame's alpha. Synthetic or
empty frames do not give a meaningful comparison. To extract frames from a clip:

```sh
mkdir frames
ffmpeg -i clip.mp4 -vf "scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720" frames/%03d.png
```

On the clip described above, the result should be close to a mean error of
0.005/255, as in the accuracy table.

After replacing the model:

- Update the digests in `PackageAssetTests`. Each conversion writes new identifiers
  into `Manifest.json`.
- Delete the plugin's compiled model cache in
  `~/Library/Caches/jp.keijiro.rvm-coreml/CoreML`. The cache is keyed by filename.
