"""Convert the upstream RVM MobileNetV3 checkpoint into the package's Core ML model.

The converted network stops at the low-resolution half of the deep guided filter.
Unity performs the full-resolution half in a shader; see README.md for the model
contract and the measurements behind this split.

Usage:
    python convert.py --rvm RobustVideoMatting --checkpoint rvm_mobilenetv3.pth \
        --output rvm_mobilenetv3_480x270_fp16.mlpackage [--verify FRAME ...]
"""

import argparse
import sys

import coremltools as ct
import numpy as np
import torch
from torch import nn

# The model runs at 1280 x 720 times the upstream downsample ratio of 0.375. The
# recurrent shapes follow from the encoder strides (2, 4, 8, 16) at that size.
FULL_WIDTH, FULL_HEIGHT = 1280, 720
DOWNSAMPLE_RATIO = 0.375
WIDTH, HEIGHT = 480, 270
STATE_SHAPES = [
    (1, 16, 135, 240),
    (1, 20, 68, 120),
    (1, 40, 34, 60),
    (1, 64, 17, 30),
]


def load_network(rvm_path, checkpoint_path):
    sys.path.insert(0, rvm_path)
    from model import MattingNetwork
    from model import decoder

    # Upstream crops each upsampled feature with x[:, :, :s.size(2), :s.size(3)].
    # Traced, the sizes become aten::Int ops that coremltools cannot fold. Every
    # shape is fixed here, so the bounds are frozen as Python integers instead.
    def upsampling_forward(self, x, f, s, r):
        x = self.upsample(x)[:, :, :int(s.shape[2]), :int(s.shape[3])]
        x = self.conv(torch.cat([x, f, s], dim=1))
        a, b = x.split(self.out_channels // 2, dim=1)
        b, r = self.gru(b, r)
        return torch.cat([a, b], dim=1), r

    def output_forward(self, x, s):
        x = self.upsample(x)[:, :, :int(s.shape[2]), :int(s.shape[3])]
        return self.conv(torch.cat([x, s], dim=1))

    decoder.UpsamplingBlock.forward_single_frame = upsampling_forward
    decoder.OutputBlock.forward_single_frame = output_forward

    network = MattingNetwork("mobilenetv3").eval()
    state = torch.load(checkpoint_path, map_location="cpu", weights_only=True)
    network.load_state_dict(state)
    network.requires_grad_(False)
    return network


class LowResolutionMatting(nn.Module):
    """RVM up to the low-resolution guided filter coefficients for alpha.

    The upstream refiner computes out = A * fine_x + b for four channels, upsamples
    A and b to the source resolution, and keeps channel 3 as alpha. fine_x[3] is
    the mean of the source RGB, so alpha needs only A[3] and b[3]. The foreground
    channels are dropped because the package never presents them.
    """

    def __init__(self, network):
        super().__init__()
        self.network = network

    def forward(self, src, r1, r2, r3, r4):
        net = self.network
        f1, f2, f3, f4 = net.backbone(src)
        f4 = net.aspp(f4)
        hid, r1, r2, r3, r4 = net.decoder(src, f1, f2, f3, f4, r1, r2, r3, r4)
        fgr_residual, pha = net.project_mat(hid).split([3, 1], dim=-3)

        # Low-resolution half of DeepGuidedFilterRefiner.forward_single_frame.
        refiner = net.refiner
        base_x = torch.cat([src, src.mean(1, keepdim=True)], dim=1)
        base_y = torch.cat([fgr_residual, pha], dim=1)
        mean_x = refiner.box_filter(base_x)
        mean_y = refiner.box_filter(base_y)
        cov_xy = refiner.box_filter(base_x * base_y) - mean_x * mean_y
        var_x = refiner.box_filter(base_x * base_x) - mean_x * mean_x
        a = refiner.conv(torch.cat([cov_xy, var_x, hid], dim=1))
        b = mean_y - a * mean_x
        return a[:, 3:4], b[:, 3:4], r1, r2, r3, r4


def convert(network):
    module = LowResolutionMatting(network).eval()
    example = (torch.rand(1, 3, HEIGHT, WIDTH), *[torch.zeros(s) for s in STATE_SHAPES])
    with torch.no_grad():
        traced = torch.jit.trace(module, example, check_trace=False)

    # FP16 tensors keep the recurrent state in the precision every compute unit
    # uses internally; they require macOS 14. Float16 grayscale images let Unity
    # sample the signed, unbounded coefficients directly as R16Float textures.
    inputs = [ct.ImageType(
        name="src",
        shape=(1, 3, HEIGHT, WIDTH),
        scale=1 / 255,
        color_layout=ct.colorlayout.RGB,
    )]
    inputs += [
        ct.TensorType(name=f"r{i}i", shape=s, dtype=np.float16)
        for i, s in enumerate(STATE_SHAPES, 1)
    ]
    outputs = [
        ct.ImageType(name="pha_gain", color_layout=ct.colorlayout.GRAYSCALE_FLOAT16),
        ct.ImageType(name="pha_bias", color_layout=ct.colorlayout.GRAYSCALE_FLOAT16),
    ]
    outputs += [ct.TensorType(name=f"r{i}o", dtype=np.float16) for i in range(1, 5)]

    model = ct.convert(
        traced,
        inputs=inputs,
        outputs=outputs,
        convert_to="mlprogram",
        compute_precision=ct.precision.FLOAT16,
        minimum_deployment_target=ct.target.macOS14,
    )

    model.author = "Shanchuan Lin (conversion: jp.keijiro.rvm-coreml)"
    model.license = "GNU General Public License v3.0"
    model.version = "1.0.0"
    model.short_description = (
        "Robust Video Matting (MobileNetV3) at 480 x 270, ending at the "
        "low-resolution deep guided filter. Full-resolution alpha is "
        "clamp(pha_gain * mean(RGB) + pha_bias, 0, 1) with both coefficients "
        "bilinearly upsampled (align_corners=False)."
    )
    model.input_description["src"] = (
        "Source frame downsampled to 480 x 270 with bilinear filtering."
    )
    model.output_description["pha_gain"] = "Guided filter gain for alpha (A)."
    model.output_description["pha_bias"] = "Guided filter bias for alpha (b)."
    for i in range(1, 5):
        model.input_description[f"r{i}i"] = (
            f"Recurrent state {i}. Zero for the first frame."
        )
        model.output_description[f"r{i}o"] = (
            f"Recurrent state {i} for the next frame's r{i}i."
        )
    return model


def resize_bilinear(image, height, width):
    """F.interpolate(mode="bilinear", align_corners=False) for an H x W (x C) array.

    The package's DownsamplePass and coefficient sampling implement the same
    mapping on the GPU.
    """
    source_height, source_width = image.shape[:2]
    def axis(size, source_size):
        position = np.maximum((np.arange(size) + 0.5) * source_size / size - 0.5, 0)
        index = np.minimum(np.floor(position).astype(int), source_size - 1)
        return index, np.minimum(index + 1, source_size - 1), position - index
    y0, y1, fy = axis(height, source_height)
    x0, x1, fx = axis(width, source_width)
    fx = fx.reshape((1, -1) + (1,) * (image.ndim - 2))
    fy = fy.reshape((-1, 1) + (1,) * (image.ndim - 2))
    top = image[y0][:, x0] * (1 - fx) + image[y0][:, x1] * fx
    bottom = image[y1][:, x0] * (1 - fx) + image[y1][:, x1] * fx
    return top * (1 - fy) + bottom * fy


def verify(network, model, frame_paths):
    """Compare the package's alpha path with upstream PyTorch over a frame sequence.

    Each frame goes through the same steps as in Unity: an 8-bit downsample, Core ML
    inference, and the full-resolution reconstruction. The reference is upstream
    RVM in FP32 at downsample ratio 0.375. Use footage with a person; on synthetic
    or empty frames the network's output is meaningless and so is the comparison.
    """
    from PIL import Image

    torch_state = [None] * 4
    coreml_state = {
        f"r{i}i": np.zeros(s, np.float16) for i, s in enumerate(STATE_SHAPES, 1)
    }
    for path in frame_paths:
        frame = Image.open(path).convert("RGB")
        if frame.size != (FULL_WIDTH, FULL_HEIGHT):
            raise ValueError(f"{path} is not {FULL_WIDTH} x {FULL_HEIGHT}.")
        rgb = np.asarray(frame, np.float32)

        src = torch.from_numpy(rgb / 255).permute(2, 0, 1)[None]
        with torch.no_grad():
            _, expected, *torch_state = network(
                src, *torch_state, downsample_ratio=DOWNSAMPLE_RATIO
            )

        small = np.clip(np.round(resize_bilinear(rgb, HEIGHT, WIDTH)), 0, 255)
        small = Image.fromarray(small.astype(np.uint8))
        out = model.predict({"src": small, **coreml_state})
        coreml_state = {f"r{i}i": out[f"r{i}o"] for i in range(1, 5)}

    def upsample(name):
        coefficient = np.asarray(out[name], np.float32)
        return resize_bilinear(coefficient, FULL_HEIGHT, FULL_WIDTH)

    guide = rgb.mean(-1) / 255
    actual = upsample("pha_gain") * guide + upsample("pha_bias")
    actual = np.round(np.clip(actual, 0, 1) * 255)
    expected = np.round(expected[0, 0].numpy() * 255)
    error = np.abs(actual - expected)
    print(f"Final frame alpha vs PyTorch: mean |error| {error.mean():.4f}/255, "
          f"max {error.max():.0f}/255, {(error > 8).mean():.4%} of pixels over 8/255")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--rvm", required=True, help="RobustVideoMatting checkout")
    parser.add_argument("--checkpoint", required=True, help="rvm_mobilenetv3.pth")
    parser.add_argument("--output", required=True, help="output .mlpackage path")
    parser.add_argument("--verify", nargs="+", metavar="FRAME",
                        help="1280 x 720 frames, in order, to compare against "
                             "PyTorch (macOS)")
    args = parser.parse_args()

    network = load_network(args.rvm, args.checkpoint)
    model = convert(network)
    model.save(args.output)
    print(f"Saved {args.output}")
    if args.verify: verify(network, model, args.verify)


if __name__ == "__main__":
    main()
