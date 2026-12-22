# Changelog

## [1.2.0] - 2026-12-22

- Added iOS support. The iOS player requires iOS 17 or newer and runs on
  devices only.
- Fixed a warning about releasing the active render texture when
  `MatteGenerator` is disabled, for example to change `ComputeUnits`.

## [1.1.0] - 2026-12-22

- Replaced the official INT8 Core ML model with an FP16 ML Program converted
  from the upstream PyTorch checkpoint. Inference is about 2.8 times faster on
  the GPU and 5.5 times faster on the Neural Engine, and the alpha matches
  upstream RVM more closely.
- The model now runs at 480 × 270. The package downsamples its input and
  reconstructs full-resolution alpha in a shader.
- macOS 14 or newer is now required.
- Added the model conversion script and its documentation under `Model/`.

## [1.0.1] - 2026-11-23

- Added the missing `CHANGELOG.md.meta` file.

## [1.0.0] - 2026-09-21

- Initial release.
