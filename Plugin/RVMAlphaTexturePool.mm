#import "RVMAlphaTexturePool.hpp"

#import "RVMModel.hpp"

#import <Metal/Metal.h>

#include <algorithm>
#include <array>

namespace rvm
{
namespace
{

// Three surfaces allow inference, Unity GPU sampling, and the next available output
// to overlap without Core ML overwriting a texture that Unity still owns.
constexpr int SlotCount = 3;

__strong id<MTLDevice> s_MetalDevice = nil;

enum class SlotState
{
    Free,
    Inferencing,
    Ready,
    GPUInFlight
};

constexpr int CoefficientCount = 2;

struct CoefficientSurface
{
    CVPixelBufferRef pixelBuffer = nullptr;
    CVMetalTextureRef textureView = nullptr;
    __strong id<MTLTexture> texture = nil;
};

struct AlphaSlot
{
    std::array<CoefficientSurface, CoefficientCount> surfaces;
    SlotState state = SlotState::Free;

    // A fence from an older use of this slot must not release storage that has since
    // wrapped around to a newer frame.
    uint64_t generation = 0;
};

} // namespace

struct AlphaTexturePool::Impl
{
    CVMetalTextureCacheRef textureCache = nullptr;
    std::array<AlphaSlot, SlotCount> slots;
    int nextSlot = 0;

    ~Impl()
    {
        for (auto &slot : slots)
        {
            for (auto &surface : slot.surfaces)
            {
                surface.texture = nil;
                if (surface.textureView != nullptr) CFRelease(surface.textureView);
                if (surface.pixelBuffer != nullptr) CFRelease(surface.pixelBuffer);
            }
        }
        if (textureCache != nullptr) CFRelease(textureCache);
    }
};

AlphaTexturePool::AlphaTexturePool() : _impl(std::make_unique<Impl>())
{
}

AlphaTexturePool::~AlphaTexturePool() = default;

bool AlphaTexturePool::Initialize(std::string &error)
{
    // Unity's device must be preferred so the native texture handles belong to the
    // same Metal device as the renderer. The fallback serves iOS, where UnityPluginLoad
    // is never called (see RVMPlugin.mm), and validation tools that create the plugin
    // without invoking it first.
    auto device = s_MetalDevice ?: MTLCreateSystemDefaultDevice();
    if (device == nil)
    {
        error = "Could not obtain a Metal device.";
        return false;
    }

    auto status = CVMetalTextureCacheCreate(
        kCFAllocatorDefault,
        nullptr,
        device,
        nullptr,
        &_impl->textureCache
    );
    if (status != kCVReturnSuccess || _impl->textureCache == nullptr)
    {
        error = "Could not create the Core Video Metal texture cache.";
        return false;
    }

    NSDictionary *attributes = @{
        (id)kCVPixelBufferMetalCompatibilityKey: @YES,
        (id)kCVPixelBufferIOSurfacePropertiesKey: @{}
    };
    for (auto &slot : _impl->slots)
    for (auto &surface : slot.surfaces)
    {
        // The coefficients are signed and unbounded, so they stay in half precision,
        // which is also the format Core ML computes them in.
        status = CVPixelBufferCreate(
            kCFAllocatorDefault,
            InputWidth,
            InputHeight,
            kCVPixelFormatType_OneComponent16Half,
            (__bridge CFDictionaryRef)attributes,
            &surface.pixelBuffer
        );
        if (status != kCVReturnSuccess || surface.pixelBuffer == nullptr ||
            CVPixelBufferGetIOSurface(surface.pixelBuffer) == nullptr)
        {
            error = "Could not create an IOSurface-backed alpha coefficient buffer.";
            return false;
        }

        status = CVMetalTextureCacheCreateTextureFromImage(
            kCFAllocatorDefault,
            _impl->textureCache,
            surface.pixelBuffer,
            nullptr,
            MTLPixelFormatR16Float,
            InputWidth,
            InputHeight,
            0,
            &surface.textureView
        );
        if (status != kCVReturnSuccess || surface.textureView == nullptr)
        {
            error = "Could not create a Metal alpha coefficient texture view.";
            return false;
        }

        // textureView owns the CV-to-Metal relationship. The strong Objective-C
        // reference keeps the exported id<MTLTexture> alive for Unity as well.
        surface.texture = CVMetalTextureGetTexture(surface.textureView);
        if (surface.texture == nil)
        {
            error = "The alpha coefficient texture view did not contain a Metal texture.";
            return false;
        }
    }
    return true;
}

int AlphaTexturePool::GetSlotCount() const
{
    return SlotCount;
}

int AlphaTexturePool::GetTextureInfo(
    int slotIndex,
    int *width,
    int *height,
    void **gainTexture,
    void **biasTexture
) const
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return -1;
    const auto &slot = _impl->slots[static_cast<size_t>(slotIndex)];
    auto gain = slot.surfaces[static_cast<size_t>(AlphaCoefficient::Gain)].texture;
    auto bias = slot.surfaces[static_cast<size_t>(AlphaCoefficient::Bias)].texture;
    if (gain == nil || bias == nil) return -1;
    if (width != nullptr) *width = InputWidth;
    if (height != nullptr) *height = InputHeight;
    if (gainTexture != nullptr) *gainTexture = (__bridge void *)gain;
    if (biasTexture != nullptr) *biasTexture = (__bridge void *)bias;
    return 1;
}

bool AlphaTexturePool::HasFreeSlot() const
{
    return std::any_of(
        _impl->slots.begin(),
        _impl->slots.end(),
        [](const auto &slot) { return slot.state == SlotState::Free; }
    );
}

int AlphaTexturePool::Acquire()
{
    // Start after the previous allocation so a fast producer does not repeatedly
    // favor the lowest numbered slot once several GPU fences complete together.
    for (auto offset = 0; offset < SlotCount; offset++)
    {
        auto index = (_impl->nextSlot + offset) % SlotCount;
        auto &slot = _impl->slots[static_cast<size_t>(index)];
        if (slot.state != SlotState::Free) continue;
        slot.state = SlotState::Inferencing;
        slot.generation++;
        _impl->nextSlot = (index + 1) % SlotCount;
        return index;
    }
    return -1;
}

void AlphaTexturePool::Cancel(int slotIndex)
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return;
    _impl->slots[static_cast<size_t>(slotIndex)].state = SlotState::Free;
}

void AlphaTexturePool::MarkReady(int slotIndex)
{
    _impl->slots[static_cast<size_t>(slotIndex)].state = SlotState::Ready;
}

CVPixelBufferRef AlphaTexturePool::GetPixelBuffer(
    int slotIndex,
    AlphaCoefficient coefficient
) const
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return nullptr;
    const auto &slot = _impl->slots[static_cast<size_t>(slotIndex)];
    return slot.surfaces[static_cast<size_t>(coefficient)].pixelBuffer;
}

uint64_t AlphaTexturePool::GetGeneration(int slotIndex) const
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return 0;
    return _impl->slots[static_cast<size_t>(slotIndex)].generation;
}

int AlphaTexturePool::MarkGPUInFlight(int slotIndex, uint64_t generation)
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return -1;
    auto &slot = _impl->slots[static_cast<size_t>(slotIndex)];
    if (slot.generation != generation || slot.state != SlotState::Ready) return 0;
    slot.state = SlotState::GPUInFlight;
    return 1;
}

int AlphaTexturePool::Release(int slotIndex, uint64_t generation)
{
    if (slotIndex < 0 || slotIndex >= SlotCount) return -1;
    auto &slot = _impl->slots[static_cast<size_t>(slotIndex)];
    if (slot.generation != generation) return -1;
    if (slot.state != SlotState::Ready && slot.state != SlotState::GPUInFlight) return 0;
    slot.state = SlotState::Free;
    return 1;
}

void SetMetalDevice(id<MTLDevice> device)
{
    s_MetalDevice = device;
}

} // namespace rvm
