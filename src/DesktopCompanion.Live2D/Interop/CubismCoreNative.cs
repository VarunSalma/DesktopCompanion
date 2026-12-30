using System.Runtime.InteropServices;

namespace DesktopCompanion.Live2D.Interop;

/// <summary>
/// P/Invoke bindings matching CubismSdkForNative-5-r.6 Core/include/Live2DCubismCore.h exactly.
/// Call CubismLibraryResolver.Configure(...) before invoking any native method.
/// </summary>
public static unsafe class CubismCoreNative
{
    public const string LibraryName = "Live2DCubismCore";

    // VERSION
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern uint csmGetVersion();

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmMocVersion csmGetLatestMocVersion();

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmMocVersion csmGetMocVersion(void* address, uint size);

    // CONSISTENCY
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int csmHasMocConsistency(void* address, uint size);

    // LOGGING
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint csmGetLogFunction();

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern void csmSetLogFunction(CsmLogFunction? handler);

    // MOC
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint csmReviveMocInPlace(void* address, uint size);

    // MODEL
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern uint csmGetSizeofModel(nint moc);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint csmInitializeModelInPlace(nint moc, void* address, uint size);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern void csmUpdateModel(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetRenderOrders(nint model);

    // CANVAS
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern void csmReadCanvasInfo(
        nint model,
        CsmVector2* outSizeInPixels,
        CsmVector2* outOriginInPixels,
        float* outPixelsPerUnit);

    // PARAMETERS
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int csmGetParameterCount(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint* csmGetParameterIds(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmParameterType* csmGetParameterTypes(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetParameterMinimumValues(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetParameterMaximumValues(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetParameterDefaultValues(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetParameterValues(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetParameterRepeats(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetParameterKeyCounts(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float** csmGetParameterKeyValues(nint model);

    // PARTS
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int csmGetPartCount(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint* csmGetPartIds(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetPartOpacities(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetPartParentPartIndices(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetPartOffscreenIndices(nint model);

    // DRAWABLES
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int csmGetDrawableCount(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern nint* csmGetDrawableIds(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern byte* csmGetDrawableConstantFlags(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern byte* csmGetDrawableDynamicFlags(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableBlendModes(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableTextureIndices(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableDrawOrders(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetDrawableOpacities(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableMaskCounts(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int** csmGetDrawableMasks(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableVertexCounts(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector2** csmGetDrawableVertexPositions(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector2** csmGetDrawableVertexUvs(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableIndexCounts(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern ushort** csmGetDrawableIndices(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector4* csmGetDrawableMultiplyColors(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector4* csmGetDrawableScreenColors(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetDrawableParentPartIndices(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern void csmResetDrawableDynamicFlags(nint model);

    // OFFSCREENS
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int csmGetOffscreenCount(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetOffscreenBlendModes(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern float* csmGetOffscreenOpacities(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetOffscreenOwnerIndices(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector4* csmGetOffscreenMultiplyColors(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern CsmVector4* csmGetOffscreenScreenColors(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int* csmGetOffscreenMaskCounts(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern int** csmGetOffscreenMasks(nint model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    public static extern byte* csmGetOffscreenConstantFlags(nint model);

    public static string FormatVersion(uint version)
    {
        var major = (version >> 24) & 0xFF;
        var minor = (version >> 16) & 0xFF;
        var patch = version & 0xFFFF;
        return $"{major}.{minor}.{patch}";
    }
}
