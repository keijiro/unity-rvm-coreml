using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine.Scripting.APIUpdating;

namespace Rvm.CoreML
{

[MovedFrom(true, "Rvm", "Rvm.Runtime")]
public enum ComputeUnits
{
    CpuOnly = 0,
    CpuAndGpu = 1,
    All = 2,
    CpuAndNeuralEngine = 3
}

internal static class NativePlugin
{
    // Keep these declarations aligned with RVMPlugin's C ABI. In particular, the
    // integer return values encode success, retry, and error states rather than bools.
#if UNITY_IOS && !UNITY_EDITOR
    // The iOS build links the static library into the app itself.
    const string LibraryName = "__Internal";
#else
    const string LibraryName = "RVMPlugin";
#endif
    const int ErrorCapacity = 1024;

    internal readonly struct CreationResult
    {
        public IntPtr Handle { get; }
        public string Error { get; }

        public CreationResult(IntPtr handle, string error)
        {
            Handle = handle;
            Error = error;
        }
    }

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX || (UNITY_IOS && !UNITY_EDITOR)
    [DllImport(
        LibraryName,
        EntryPoint = "RVMCreateWithComputeUnits",
        CallingConvention = CallingConvention.Cdecl
    )]
    static extern IntPtr RvmCreateWithComputeUnits(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string modelPath,
        ComputeUnits computeUnits,
        StringBuilder errorBuffer,
        int errorCapacity
    );

    [DllImport(
        LibraryName,
        EntryPoint = "RVMDestroy",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern void RvmDestroy(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMResetState",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern void RvmResetState(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMGetInputWidth",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmGetInputWidth(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMGetInputHeight",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmGetInputHeight(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMGetAlphaSlotCount",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmGetAlphaSlotCount(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMGetAlphaCoefficientTextures",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmGetAlphaCoefficientTextures(
        IntPtr handle,
        int slotIndex,
        out int width,
        out int height,
        out IntPtr gainTexture,
        out IntPtr biasTexture
    );

    [DllImport(
        LibraryName,
        EntryPoint = "RVMCanSubmit",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmCanSubmit(IntPtr handle);

    [DllImport(
        LibraryName,
        EntryPoint = "RVMSubmitBGRA",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmSubmitBgra(
        IntPtr handle,
        IntPtr bgra,
        int width,
        int height,
        int rowBytes
    );

    [DllImport(
        LibraryName,
        EntryPoint = "RVMTryGetOutputInfoEx",
        CallingConvention = CallingConvention.Cdecl
    )]
    static extern int RvmTryGetOutputInfoEx(
        IntPtr handle,
        out int width,
        out int height,
        out double inferenceMilliseconds,
        out int slotIndex,
        out ulong generation,
        out ulong frameNumber,
        StringBuilder errorBuffer,
        int errorCapacity
    );

    [DllImport(
        LibraryName,
        EntryPoint = "RVMMarkAlphaSlotGPUInFlight",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmMarkAlphaSlotGpuInFlight(
        IntPtr handle,
        int slotIndex,
        ulong generation
    );

    [DllImport(
        LibraryName,
        EntryPoint = "RVMReleaseAlphaSlot",
        CallingConvention = CallingConvention.Cdecl
    )]
    internal static extern int RvmReleaseAlphaSlot(
        IntPtr handle,
        int slotIndex,
        ulong generation
    );

    internal static CreationResult Create(string modelPath, ComputeUnits computeUnits)
    {
        var error = new StringBuilder(ErrorCapacity);
        var handle = RvmCreateWithComputeUnits(
            modelPath,
            computeUnits,
            error,
            error.Capacity
        );
        return new CreationResult(handle, error.ToString());
    }

    internal static void EnsureLoaded() => RvmGetAlphaSlotCount(IntPtr.Zero);

    internal static int TryGetOutputInfo(
        IntPtr handle,
        out int width,
        out int height,
        out double inferenceMilliseconds,
        out int slotIndex,
        out ulong generation,
        out ulong frameNumber,
        out string message
    )
    {
        var error = new StringBuilder(ErrorCapacity);
        var result = RvmTryGetOutputInfoEx(
            handle,
            out width,
            out height,
            out inferenceMilliseconds,
            out slotIndex,
            out generation,
            out frameNumber,
            error,
            error.Capacity
        );
        message = error.ToString();
        return result;
    }
#else
    // Stubs for other platforms keep callers platform-agnostic and let the same
    // scenes and assemblies import on unsupported build targets.
    internal static void EnsureLoaded() { }

    internal static CreationResult Create(string modelPath, ComputeUnits computeUnits) =>
        new(IntPtr.Zero, "RVM inference is supported only on macOS and iOS.");

    internal static void RvmDestroy(IntPtr handle) { }
    internal static void RvmResetState(IntPtr handle) { }
    internal static int RvmGetInputWidth(IntPtr handle) => 0;
    internal static int RvmGetInputHeight(IntPtr handle) => 0;
    internal static int RvmGetAlphaSlotCount(IntPtr handle) => 0;

    internal static int RvmGetAlphaCoefficientTextures(
        IntPtr handle,
        int slotIndex,
        out int width,
        out int height,
        out IntPtr gainTexture,
        out IntPtr biasTexture
    )
    {
        width = 0;
        height = 0;
        gainTexture = IntPtr.Zero;
        biasTexture = IntPtr.Zero;
        return -1;
    }

    internal static int RvmCanSubmit(IntPtr handle) => 0;

    internal static int RvmSubmitBgra(
        IntPtr handle,
        IntPtr bgra,
        int width,
        int height,
        int rowBytes
    ) => -1;

    internal static int RvmMarkAlphaSlotGpuInFlight(
        IntPtr handle,
        int slotIndex,
        ulong generation
    ) => -1;

    internal static int RvmReleaseAlphaSlot(
        IntPtr handle,
        int slotIndex,
        ulong generation
    ) => -1;

    internal static int TryGetOutputInfo(
        IntPtr handle,
        out int width,
        out int height,
        out double inferenceMilliseconds,
        out int slotIndex,
        out ulong generation,
        out ulong frameNumber,
        out string message
    )
    {
        width = 0;
        height = 0;
        inferenceMilliseconds = 0;
        slotIndex = -1;
        generation = 0;
        frameNumber = 0;
        message = "RVM inference is supported only on macOS and iOS.";
        return -1;
    }
#endif
}

} // namespace Rvm.CoreML
