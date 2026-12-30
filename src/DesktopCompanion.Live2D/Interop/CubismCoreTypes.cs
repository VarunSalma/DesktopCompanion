using System.Runtime.InteropServices;

namespace DesktopCompanion.Live2D.Interop;

/// <summary>
/// Exact alignment constants, flags, enums, and structs matching
/// CubismSdkForNative-5-r.6 Core/include/Live2DCubismCore.h.
/// </summary>
public static class CubismCoreConstants
{
    public const int AlignofMoc = 64;
    public const int AlignofModel = 16;
}

[Flags]
public enum CsmConstantDrawableFlags : byte
{
    None = 0,
    BlendAdditive = 1 << 0,
    BlendMultiplicative = 1 << 1,
    IsDoubleSided = 1 << 2,
    IsInvertedMask = 1 << 3
}

[Flags]
public enum CsmDynamicDrawableFlags : byte
{
    None = 0,
    IsVisible = 1 << 0,
    VisibilityDidChange = 1 << 1,
    OpacityDidChange = 1 << 2,
    DrawOrderDidChange = 1 << 3,
    RenderOrderDidChange = 1 << 4,
    VertexPositionsDidChange = 1 << 5,
    BlendColorDidChange = 1 << 6
}

public enum CsmMocVersion : uint
{
    Unknown = 0,
    Version30 = 1,
    Version33 = 2,
    Version40 = 3,
    Version42 = 4,
    Version50 = 5,
    Version53 = 6
}

public enum CsmParameterType
{
    Normal = 0,
    BlendShape = 1
}

public enum CsmColorBlendType
{
    Normal = 0,
    AddCompatible = 1,
    MultiplyCompatible = 2,
    Add = 3,
    AddGlow = 4,
    Darken = 5,
    Multiply = 6,
    ColorBurn = 7,
    LinearBurn = 8,
    Lighten = 9,
    Screen = 10,
    ColorDodge = 11,
    Overlay = 12,
    SoftLight = 13,
    HardLight = 14,
    LinearLight = 15,
    Hue = 16,
    Color = 17
}

public enum CsmAlphaBlendType
{
    Over = 0,
    Atop = 1,
    Out = 2,
    ConjointOver = 3,
    DisjointOver = 4
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct CsmVector2
{
    public readonly float X;
    public readonly float Y;
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct CsmVector4
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly float W;
}

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
public delegate void CsmLogFunction(nint messagePtr);
