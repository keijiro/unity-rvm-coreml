#pragma once

#import <CoreVideo/CoreVideo.h>

#include "RVMContext.hpp"

#include <cstdint>
#include <memory>
#include <string>

namespace rvm
{

// The model runs at RVM's internal resolution: 1280 x 720 at downsample ratio 0.375.
// Its alpha coefficient outputs share this size; Unity upsamples them to the output.
constexpr int InputWidth = 480;
constexpr int InputHeight = 270;

class Model final
{
public:
    Model();
    ~Model();

    Model(const Model &) = delete;
    Model &operator=(const Model &) = delete;

    bool Load(const char *path, ComputeUnits computeUnits, std::string &error);
    bool Predict(
        CVPixelBufferRef input,
        CVPixelBufferRef gainOutput,
        CVPixelBufferRef biasOutput,
        double &inferenceMilliseconds,
        std::string &error
    );
    void ResetState();

private:
    struct Impl;
    std::unique_ptr<Impl> _impl;
};

CVPixelBufferRef CreateInputPixelBuffer(
    const uint8_t *bgra,
    int width,
    int height,
    int rowBytes
);

} // namespace rvm
