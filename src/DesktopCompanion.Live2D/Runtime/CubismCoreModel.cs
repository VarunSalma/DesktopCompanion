using System.Runtime.InteropServices;
using DesktopCompanion.Live2D.Interop;

namespace DesktopCompanion.Live2D.Runtime;

public sealed record CubismCanvasInfo(
    float WidthInPixels,
    float HeightInPixels,
    float OriginXInPixels,
    float OriginYInPixels,
    float PixelsPerUnit);

/// <summary>
/// Manages aligned unmanaged memory for a single Live2D Cubism moc and model instance
/// using the exact alignment requirements from Live2DCubismCore.h (64-byte moc, 16-byte model).
/// Provides zero-copy access to vertex, UV, index, color, blend, and flag buffers for the D3D11 pass.
/// </summary>
public sealed unsafe class CubismCoreModel : IDisposable
{
    private void* _mocMemory;
    private void* _modelMemory;
    private nint _modelHandle;
    private readonly Dictionary<string, int> _parameterIndexById;
    private readonly Dictionary<string, int> _partIndexById;
    private readonly Dictionary<string, int> _drawableIndexById;
    private bool _disposed;

    private CubismCoreModel(
        void* mocMemory,
        void* modelMemory,
        nint modelHandle,
        CsmMocVersion mocVersion,
        CubismCanvasInfo canvasInfo)
    {
        _mocMemory = mocMemory;
        _modelMemory = modelMemory;
        _modelHandle = modelHandle;
        MocVersion = mocVersion;
        CanvasInfo = canvasInfo;

        ParameterCount = CubismCoreNative.csmGetParameterCount(modelHandle);
        PartCount = CubismCoreNative.csmGetPartCount(modelHandle);
        DrawableCount = CubismCoreNative.csmGetDrawableCount(modelHandle);
        OffscreenCount = CubismCoreNative.csmGetOffscreenCount(modelHandle);

        _parameterIndexById = new Dictionary<string, int>(ParameterCount, StringComparer.Ordinal);
        var paramIds = CubismCoreNative.csmGetParameterIds(modelHandle);
        if (paramIds != null)
        {
            for (var i = 0; i < ParameterCount; i++)
            {
                var id = Marshal.PtrToStringAnsi(paramIds[i]);
                if (!string.IsNullOrEmpty(id))
                {
                    _parameterIndexById[id] = i;
                }
            }
        }

        _partIndexById = new Dictionary<string, int>(PartCount, StringComparer.Ordinal);
        var partIds = CubismCoreNative.csmGetPartIds(modelHandle);
        if (partIds != null)
        {
            for (var i = 0; i < PartCount; i++)
            {
                var id = Marshal.PtrToStringAnsi(partIds[i]);
                if (!string.IsNullOrEmpty(id))
                {
                    _partIndexById[id] = i;
                }
            }
        }

        _drawableIndexById = new Dictionary<string, int>(DrawableCount, StringComparer.Ordinal);
        var drawableIds = CubismCoreNative.csmGetDrawableIds(modelHandle);
        if (drawableIds != null)
        {
            for (var i = 0; i < DrawableCount; i++)
            {
                var id = Marshal.PtrToStringAnsi(drawableIds[i]);
                if (!string.IsNullOrEmpty(id))
                {
                    _drawableIndexById[id] = i;
                }
            }
        }
    }

    public CsmMocVersion MocVersion { get; }

    public CubismCanvasInfo CanvasInfo { get; }

    public int ParameterCount { get; }

    public int PartCount { get; }

    public int DrawableCount { get; }

    public int OffscreenCount { get; }

    public static CubismCoreModel LoadFromBytes(ReadOnlySpan<byte> mocBytes)
    {
        if (mocBytes.IsEmpty)
        {
            throw new InvalidDataException("The .moc3 file is empty.");
        }

        var mocSize = (uint)mocBytes.Length;
        var mocMemory = NativeMemory.AlignedAlloc(mocSize, CubismCoreConstants.AlignofMoc);
        void* modelMemory = null;

        try
        {
            mocBytes.CopyTo(new Span<byte>(mocMemory, mocBytes.Length));

            var mocVersion = CubismCoreNative.csmGetMocVersion(mocMemory, mocSize);
            if (mocVersion == CsmMocVersion.Unknown)
            {
                throw new InvalidDataException("Unrecognized or unsupported .moc3 format version.");
            }

            if (CubismCoreNative.csmHasMocConsistency(mocMemory, mocSize) == 0)
            {
                throw new InvalidDataException("The .moc3 data failed Cubism Core consistency validation.");
            }

            var mocHandle = CubismCoreNative.csmReviveMocInPlace(mocMemory, mocSize);
            if (mocHandle == 0)
            {
                throw new InvalidDataException("csmReviveMocInPlace returned null for the supplied .moc3 file.");
            }

            var modelSize = CubismCoreNative.csmGetSizeofModel(mocHandle);
            if (modelSize == 0)
            {
                throw new InvalidDataException("csmGetSizeofModel returned 0.");
            }

            modelMemory = NativeMemory.AlignedAlloc(modelSize, CubismCoreConstants.AlignofModel);
            var modelHandle = CubismCoreNative.csmInitializeModelInPlace(mocHandle, modelMemory, modelSize);
            if (modelHandle == 0)
            {
                throw new InvalidDataException("csmInitializeModelInPlace returned null.");
            }

            CubismCoreNative.csmUpdateModel(modelHandle);

            CsmVector2 sizeInPixels = default;
            CsmVector2 originInPixels = default;
            float pixelsPerUnit = 0f;
            CubismCoreNative.csmReadCanvasInfo(modelHandle, &sizeInPixels, &originInPixels, &pixelsPerUnit);

            var canvasInfo = new CubismCanvasInfo(
                sizeInPixels.X,
                sizeInPixels.Y,
                originInPixels.X,
                originInPixels.Y,
                pixelsPerUnit);

            return new CubismCoreModel(mocMemory, modelMemory, modelHandle, mocVersion, canvasInfo);
        }
        catch
        {
            if (modelMemory != null)
            {
                NativeMemory.AlignedFree(modelMemory);
            }

            NativeMemory.AlignedFree(mocMemory);
            throw;
        }
    }

    public void Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CubismCoreNative.csmUpdateModel(_modelHandle);
    }

    public void ResetDrawableDynamicFlags()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CubismCoreNative.csmResetDrawableDynamicFlags(_modelHandle);
    }

    public bool TrySetParameterValue(string parameterId, float value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        var mins = CubismCoreNative.csmGetParameterMinimumValues(_modelHandle);
        var maxs = CubismCoreNative.csmGetParameterMaximumValues(_modelHandle);
        if (values == null || mins == null || maxs == null)
        {
            return false;
        }

        values[index] = Math.Clamp(value, mins[index], maxs[index]);
        return true;
    }

    public bool TrySetParameterValue(string parameterId, float value, float weight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        var mins = CubismCoreNative.csmGetParameterMinimumValues(_modelHandle);
        var maxs = CubismCoreNative.csmGetParameterMaximumValues(_modelHandle);
        if (values == null || mins == null || maxs == null)
        {
            return false;
        }

        var clampedWeight = Math.Clamp(weight, 0f, 1f);
        var blended = values[index] * (1f - clampedWeight) + value * clampedWeight;
        values[index] = Math.Clamp(blended, mins[index], maxs[index]);
        return true;
    }

    public bool TryGetParameterValue(string parameterId, out float value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        value = 0f;
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        if (values == null)
        {
            return false;
        }

        value = values[index];
        return true;
    }

    public bool TryGetParameterBounds(string parameterId, out float min, out float max, out float defaultValue)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        min = 0f;
        max = 0f;
        defaultValue = 0f;
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var mins = CubismCoreNative.csmGetParameterMinimumValues(_modelHandle);
        var maxs = CubismCoreNative.csmGetParameterMaximumValues(_modelHandle);
        var defaults = CubismCoreNative.csmGetParameterDefaultValues(_modelHandle);
        if (mins == null || maxs == null || defaults == null)
        {
            return false;
        }

        min = mins[index];
        max = maxs[index];
        defaultValue = defaults[index];
        return true;
    }

    public bool TryAddParameterValue(string parameterId, float delta, float weight = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        var mins = CubismCoreNative.csmGetParameterMinimumValues(_modelHandle);
        var maxs = CubismCoreNative.csmGetParameterMaximumValues(_modelHandle);
        if (values == null || mins == null || maxs == null)
        {
            return false;
        }

        values[index] = Math.Clamp(values[index] + (delta * weight), mins[index], maxs[index]);
        return true;
    }

    public bool TryMultiplyParameterValue(string parameterId, float multiplier, float weight = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_parameterIndexById.TryGetValue(parameterId, out var index))
        {
            return false;
        }

        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        var mins = CubismCoreNative.csmGetParameterMinimumValues(_modelHandle);
        var maxs = CubismCoreNative.csmGetParameterMaximumValues(_modelHandle);
        if (values == null || mins == null || maxs == null)
        {
            return false;
        }

        var factor = 1f + (multiplier - 1f) * Math.Clamp(weight, 0f, 1f);
        values[index] = Math.Clamp(values[index] * factor, mins[index], maxs[index]);
        return true;
    }

    public void ResetParametersToDefaults()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var values = CubismCoreNative.csmGetParameterValues(_modelHandle);
        var defaults = CubismCoreNative.csmGetParameterDefaultValues(_modelHandle);
        if (values == null || defaults == null)
        {
            return;
        }

        for (var i = 0; i < ParameterCount; i++)
        {
            values[i] = defaults[i];
        }
    }

    public bool TrySetPartOpacity(string partId, float opacity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_partIndexById.TryGetValue(partId, out var index))
        {
            return false;
        }

        var opacities = CubismCoreNative.csmGetPartOpacities(_modelHandle);
        if (opacities == null)
        {
            return false;
        }

        opacities[index] = Math.Clamp(opacity, 0f, 1f);
        return true;
    }

    public ReadOnlySpan<int> GetRenderOrders()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetRenderOrders(_modelHandle);
        return ptr == null ? ReadOnlySpan<int>.Empty : new ReadOnlySpan<int>(ptr, DrawableCount);
    }

    public ReadOnlySpan<float> GetDrawableOpacities()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableOpacities(_modelHandle);
        return ptr == null ? ReadOnlySpan<float>.Empty : new ReadOnlySpan<float>(ptr, DrawableCount);
    }

    public ReadOnlySpan<int> GetDrawableTextureIndices()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableTextureIndices(_modelHandle);
        return ptr == null ? ReadOnlySpan<int>.Empty : new ReadOnlySpan<int>(ptr, DrawableCount);
    }

    public ReadOnlySpan<byte> GetDrawableConstantFlags()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableConstantFlags(_modelHandle);
        return ptr == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(ptr, DrawableCount);
    }

    public ReadOnlySpan<byte> GetDrawableDynamicFlags()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableDynamicFlags(_modelHandle);
        return ptr == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(ptr, DrawableCount);
    }

    public ReadOnlySpan<CsmVector2> GetDrawableVertices(int drawableIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateDrawableIndex(drawableIndex);

        var counts = CubismCoreNative.csmGetDrawableVertexCounts(_modelHandle);
        var vertices = CubismCoreNative.csmGetDrawableVertexPositions(_modelHandle);
        if (counts == null || vertices == null || vertices[drawableIndex] == null)
        {
            return ReadOnlySpan<CsmVector2>.Empty;
        }

        return new ReadOnlySpan<CsmVector2>(vertices[drawableIndex], counts[drawableIndex]);
    }

    public ReadOnlySpan<CsmVector2> GetDrawableUvs(int drawableIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateDrawableIndex(drawableIndex);

        var counts = CubismCoreNative.csmGetDrawableVertexCounts(_modelHandle);
        var uvs = CubismCoreNative.csmGetDrawableVertexUvs(_modelHandle);
        if (counts == null || uvs == null || uvs[drawableIndex] == null)
        {
            return ReadOnlySpan<CsmVector2>.Empty;
        }

        return new ReadOnlySpan<CsmVector2>(uvs[drawableIndex], counts[drawableIndex]);
    }

    public ReadOnlySpan<ushort> GetDrawableIndices(int drawableIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateDrawableIndex(drawableIndex);

        var counts = CubismCoreNative.csmGetDrawableIndexCounts(_modelHandle);
        var indices = CubismCoreNative.csmGetDrawableIndices(_modelHandle);
        if (counts == null || indices == null || indices[drawableIndex] == null)
        {
            return ReadOnlySpan<ushort>.Empty;
        }

        return new ReadOnlySpan<ushort>(indices[drawableIndex], counts[drawableIndex]);
    }

    public ReadOnlySpan<int> GetDrawableBlendModes()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableBlendModes(_modelHandle);
        return ptr == null ? ReadOnlySpan<int>.Empty : new ReadOnlySpan<int>(ptr, DrawableCount);
    }

    public ReadOnlySpan<int> GetDrawableMasks(int drawableIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateDrawableIndex(drawableIndex);

        var counts = CubismCoreNative.csmGetDrawableMaskCounts(_modelHandle);
        var masks = CubismCoreNative.csmGetDrawableMasks(_modelHandle);
        if (counts == null || masks == null || counts[drawableIndex] <= 0 || masks[drawableIndex] == null)
        {
            return ReadOnlySpan<int>.Empty;
        }

        return new ReadOnlySpan<int>(masks[drawableIndex], counts[drawableIndex]);
    }

    public ReadOnlySpan<CsmVector4> GetDrawableMultiplyColors()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableMultiplyColors(_modelHandle);
        return ptr == null ? ReadOnlySpan<CsmVector4>.Empty : new ReadOnlySpan<CsmVector4>(ptr, DrawableCount);
    }

    public ReadOnlySpan<CsmVector4> GetDrawableScreenColors()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ptr = CubismCoreNative.csmGetDrawableScreenColors(_modelHandle);
        return ptr == null ? ReadOnlySpan<CsmVector4>.Empty : new ReadOnlySpan<CsmVector4>(ptr, DrawableCount);
    }

    public bool TryGetDrawableIndex(string drawableId, out int index)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _drawableIndexById.TryGetValue(drawableId, out index);
    }

    public bool HitTestDrawableId(string drawableId, float modelX, float modelY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _drawableIndexById.TryGetValue(drawableId, out var index) &&
               HitTestDrawable(index, modelX, modelY);
    }

    public bool HitTestDrawable(int drawableIndex, float modelX, float modelY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateDrawableIndex(drawableIndex);

        var vertices = GetDrawableVertices(drawableIndex);
        if (vertices.IsEmpty)
        {
            return false;
        }

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        for (var i = 0; i < vertices.Length; i++)
        {
            var vx = vertices[i].X;
            var vy = vertices[i].Y;
            if (vx < minX) minX = vx;
            if (vy < minY) minY = vy;
            if (vx > maxX) maxX = vx;
            if (vy > maxY) maxY = vy;
        }

        return modelX >= minX && modelX <= maxX && modelY >= minY && modelY <= maxY;
    }

    private void ValidateDrawableIndex(int drawableIndex)
    {
        if (drawableIndex < 0 || drawableIndex >= DrawableCount)
        {
            throw new ArgumentOutOfRangeException(nameof(drawableIndex));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Free model memory first since it references the revived moc buffer.
        if (_modelMemory != null)
        {
            NativeMemory.AlignedFree(_modelMemory);
            _modelMemory = null;
            _modelHandle = 0;
        }

        if (_mocMemory != null)
        {
            NativeMemory.AlignedFree(_mocMemory);
            _mocMemory = null;
        }
    }
}
