using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Uploads and manages GPU texture resources (ID3D11Texture2D + SRV) for the active Live2D model.
/// </summary>
internal sealed class D3D11TextureCache : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ITextureImageDecoder _imageDecoder;
    private readonly List<ID3D11Texture2D> _textures = [];
    private readonly List<ID3D11ShaderResourceView> _views = [];
    private bool _disposed;

    public D3D11TextureCache(ID3D11Device device, ITextureImageDecoder imageDecoder)
    {
        _device = device;
        _imageDecoder = imageDecoder;
    }

    public int Count => _views.Count;

    public ID3D11ShaderResourceView? GetView(int textureIndex) =>
        textureIndex >= 0 && textureIndex < _views.Count ? _views[textureIndex] : null;

    public unsafe void LoadTextures(IReadOnlyList<string> textureFilePaths)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Clear();

        foreach (var path in textureFilePaths)
        {
            var decoded = _imageDecoder.DecodePbgra32(path);

            var desc = new Texture2DDescription
            {
                Width = (uint)decoded.Width,
                Height = (uint)decoded.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Immutable,
                BindFlags = BindFlags.ShaderResource,
                CPUAccessFlags = CpuAccessFlags.None,
                MiscFlags = ResourceOptionFlags.None
            };

            ID3D11Texture2D texture;
            fixed (byte* pixelPtr = decoded.PbgraPixels)
            {
                var subresource = new SubresourceData((nint)pixelPtr, (uint)(decoded.Width * 4));
                texture = _device.CreateTexture2D(desc, [subresource]);
            }

            var srv = _device.CreateShaderResourceView(texture);
            _textures.Add(texture);
            _views.Add(srv);
        }
    }

    public void Clear()
    {
        foreach (var view in _views)
        {
            view.Dispose();
        }

        _views.Clear();

        foreach (var texture in _textures)
        {
            texture.Dispose();
        }

        _textures.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Clear();
    }
}
