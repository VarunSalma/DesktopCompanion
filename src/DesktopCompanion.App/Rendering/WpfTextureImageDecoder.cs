using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopCompanion.Live2D.Direct3D11;

namespace DesktopCompanion.App.Rendering;

/// <summary>
/// Decodes PNG/JPEG/BMP character texture atlases into premultiplied BGRA8 bytes
/// using WPF's built-in WIC imaging pipeline (zero extra NuGet dependencies).
/// </summary>
public sealed class WpfTextureImageDecoder : ITextureImageDecoder
{
    public DecodedTextureData DecodePbgra32(string imageFilePath)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(imageFilePath, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();

        BitmapSource source = bitmap;
        if (source.Format != PixelFormats.Pbgra32)
        {
            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = source;
            converted.DestinationFormat = PixelFormats.Pbgra32;
            converted.EndInit();
            converted.Freeze();
            source = converted;
        }

        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        return new DecodedTextureData(width, height, pixels);
    }
}
