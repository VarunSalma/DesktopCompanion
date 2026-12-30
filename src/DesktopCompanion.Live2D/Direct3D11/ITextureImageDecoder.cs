namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Decodes character texture image files (PNG/JPEG/BMP) into premultiplied-alpha BGRA8 bytes.
/// Keeps DesktopCompanion.Live2D decoupled from WPF and third-party imaging packages.
/// </summary>
public interface ITextureImageDecoder
{
    DecodedTextureData DecodePbgra32(string imageFilePath);
}

public sealed record DecodedTextureData(int Width, int Height, byte[] PbgraPixels);
