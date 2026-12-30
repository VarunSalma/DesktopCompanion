using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopCompanion.Live2D.Direct3D11;

[StructLayout(LayoutKind.Sequential)]
internal struct DrawConstants
{
    public Matrix4x4 Projection;
    public Matrix4x4 ClipMatrix;
    public Vector4 BaseColor;
    public Vector4 MultiplyColor;
    public Vector4 ScreenColor;
    public Vector4 ClipFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CubismVertex
{
    public float X;
    public float Y;
    public float U;
    public float V;
}

/// <summary>
/// Holds compiled HLSL shaders, input layout, constant buffer, sampler, rasterizer states,
/// and premultiplied-alpha blend states (Normal, Additive, Multiplicative, Mask).
/// </summary>
internal sealed class D3D11PipelineStates : IDisposable
{
    private bool _disposed;

    public D3D11PipelineStates(ID3D11Device device)
    {
        var sourceBytes = Encoding.UTF8.GetBytes(Live2DShaders.DrawableShaderHlsl);

        var vsBytecode = CompileShader(sourceBytes, "VSMain", "vs_5_0");
        var psBytecode = CompileShader(sourceBytes, "PSMain", "ps_5_0");
        var psMaskBytecode = CompileShader(sourceBytes, "PSMaskMain", "ps_5_0");

        VertexShader = device.CreateVertexShader(vsBytecode);
        PixelShader = device.CreatePixelShader(psBytecode);
        MaskPixelShader = device.CreatePixelShader(psMaskBytecode);

        InputElementDescription[] elements =
        [
            new("POSITION", 0, Format.R32G32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new("TEXCOORD", 0, Format.R32G32_Float, 8, 0, InputClassification.PerVertexData, 0)
        ];

        InputLayout = device.CreateInputLayout(elements, vsBytecode);

        ConstantBuffer = device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)Marshal.SizeOf<DrawConstants>(),
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            CPUAccessFlags = CpuAccessFlags.Write
        });

        SamplerState = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            ComparisonFunc = ComparisonFunction.Never,
            MinLOD = 0,
            MaxLOD = float.MaxValue
        });

        CullNoneState = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            FrontCounterClockwise = false,
            DepthClipEnable = false,
            ScissorEnable = false,
            MultisampleEnable = false
        });

        CullBackState = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.Back,
            FrontCounterClockwise = false,
            DepthClipEnable = false,
            ScissorEnable = false,
            MultisampleEnable = false
        });

        NormalBlendState = CreateBlendState(
            device,
            Blend.One,
            Blend.InverseSourceAlpha,
            Blend.One,
            Blend.InverseSourceAlpha);

        AdditiveBlendState = CreateBlendState(
            device,
            Blend.One,
            Blend.One,
            Blend.Zero,
            Blend.One);

        MultiplicativeBlendState = CreateBlendState(
            device,
            Blend.DestinationColor,
            Blend.InverseSourceAlpha,
            Blend.Zero,
            Blend.One);

        MaskBlendState = CreateBlendState(
            device,
            Blend.One,
            Blend.InverseSourceAlpha,
            Blend.One,
            Blend.InverseSourceAlpha);
    }

    public ID3D11VertexShader VertexShader { get; }

    public ID3D11PixelShader PixelShader { get; }

    public ID3D11PixelShader MaskPixelShader { get; }

    public ID3D11InputLayout InputLayout { get; }

    public ID3D11Buffer ConstantBuffer { get; }

    public ID3D11SamplerState SamplerState { get; }

    public ID3D11RasterizerState CullNoneState { get; }

    public ID3D11RasterizerState CullBackState { get; }

    public ID3D11BlendState NormalBlendState { get; }

    public ID3D11BlendState AdditiveBlendState { get; }

    public ID3D11BlendState MultiplicativeBlendState { get; }

    public ID3D11BlendState MaskBlendState { get; }

    private static ID3D11BlendState CreateBlendState(
        ID3D11Device device,
        Blend srcBlend,
        Blend dstBlend,
        Blend srcAlpha,
        Blend dstAlpha)
    {
        var desc = new BlendDescription
        {
            AlphaToCoverageEnable = false,
            IndependentBlendEnable = false
        };

        desc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = srcBlend,
            DestinationBlend = dstBlend,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = srcAlpha,
            DestinationBlendAlpha = dstAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All
        };

        return device.CreateBlendState(desc);
    }

    private static byte[] CompileShader(byte[] sourceBytes, string entryPoint, string profile)
    {
        var result = Compiler.Compile(
            sourceBytes,
            null!,
            null!,
            entryPoint,
            "Live2DShaders.hlsl",
            profile,
            ShaderFlags.OptimizationLevel3,
            out var codeBlob,
            out var errorBlob);

        using (codeBlob)
        using (errorBlob)
        {
            if (result.Failure || codeBlob is null)
            {
                var errorText = errorBlob is not null
                    ? Marshal.PtrToStringAnsi(errorBlob.BufferPointer) ?? "Unknown HLSL compilation error."
                    : $"Shader compilation failed with HRESULT 0x{result.Code:X8}.";
                throw new InvalidOperationException($"HLSL compilation failed ({entryPoint} / {profile}): {errorText}");
            }

            return codeBlob.AsBytes();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MaskBlendState.Dispose();
        MultiplicativeBlendState.Dispose();
        AdditiveBlendState.Dispose();
        NormalBlendState.Dispose();
        CullBackState.Dispose();
        CullNoneState.Dispose();
        SamplerState.Dispose();
        ConstantBuffer.Dispose();
        InputLayout.Dispose();
        MaskPixelShader.Dispose();
        PixelShader.Dispose();
        VertexShader.Dispose();
    }
}
