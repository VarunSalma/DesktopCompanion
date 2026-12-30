namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// HLSL shaders for Live2D Cubism drawable rendering (premultiplied alpha, multiply/screen colors,
/// UV V-flip for OpenGL->D3D11 convention, and normal/inverted clipping mask sampling).
/// </summary>
internal static class Live2DShaders
{
    public const string DrawableShaderHlsl = """
        cbuffer DrawConstants : register(b0)
        {
            row_major float4x4 Projection;
            row_major float4x4 ClipMatrix;
            float4 BaseColor;
            float4 MultiplyColor;
            float4 ScreenColor;
            float4 ClipFlags;
        };

        Texture2D Texture0 : register(t0);
        Texture2D MaskTexture : register(t1);
        SamplerState Sampler0 : register(s0);

        struct VSInput
        {
            float2 Position : POSITION;
            float2 Uv : TEXCOORD0;
        };

        struct PSInput
        {
            float4 Position : SV_POSITION;
            float2 Uv : TEXCOORD0;
            float4 ClipPos : TEXCOORD1;
        };

        PSInput VSMain(VSInput input)
        {
            PSInput output;
            float4 pos = float4(input.Position.xy, 0.0f, 1.0f);
            output.Position = mul(pos, Projection);
            output.Uv = input.Uv;
            output.ClipPos = mul(pos, ClipMatrix);
            return output;
        }

        float4 PSMain(PSInput input) : SV_TARGET
        {
            float2 d3dUv = float2(input.Uv.x, 1.0f - input.Uv.y);
            float4 tex = Texture0.Sample(Sampler0, d3dUv);

            float3 rgb = tex.rgb;
            if (tex.a > 0.0001f)
            {
                rgb /= tex.a;
            }

            rgb *= MultiplyColor.rgb;
            rgb = rgb + ScreenColor.rgb - (rgb * ScreenColor.rgb);

            float maskValue = 1.0f;
            if (ClipFlags.x > 0.5f)
            {
                float2 maskUv = input.ClipPos.xy * 0.5f + 0.5f;
                maskUv.y = 1.0f - maskUv.y;
                bool inBounds = maskUv.x >= 0.0f && maskUv.x <= 1.0f && maskUv.y >= 0.0f && maskUv.y <= 1.0f;
                float rawMask = inBounds ? MaskTexture.Sample(Sampler0, maskUv).a : 0.0f;
                maskValue = ClipFlags.y > 0.5f ? (1.0f - rawMask) : rawMask;
            }

            float finalAlpha = saturate(tex.a * BaseColor.a * maskValue);
            return float4(rgb * finalAlpha, finalAlpha);
        }

        float4 PSMaskMain(PSInput input) : SV_TARGET
        {
            float2 d3dUv = float2(input.Uv.x, 1.0f - input.Uv.y);
            float4 tex = Texture0.Sample(Sampler0, d3dUv);
            float maskAlpha = saturate(tex.a * BaseColor.a);
            return float4(0.0f, 0.0f, 0.0f, maskAlpha);
        }
        """;
}
