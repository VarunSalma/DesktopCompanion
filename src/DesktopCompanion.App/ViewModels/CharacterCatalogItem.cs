using System.IO;
using System.Windows.Media.Imaging;
using DesktopCompanion.App.Mvvm;
using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.App.ViewModels;

/// <summary>
/// Presentation wrapper around <see cref="CharacterDefinition"/> that loads an unlocked
/// preview thumbnail image (from thumbnailFile or standard preview filenames inside the pack folder).
/// </summary>
public sealed class CharacterCatalogItem : ObservableObject
{
    private static readonly string[] AutoThumbnailNames =
    [
        "thumbnail.png",
        "preview.png",
        "icon.png",
        "thumbnail.jpg",
        "preview.jpg",
        "icon.jpg"
    ];

    private BitmapSource? _thumbnailImage;

    public CharacterCatalogItem(CharacterDefinition character)
    {
        Character = character;
        RefreshThumbnail();
    }

    public CharacterDefinition Character { get; }

    public string Id => Character.Id;

    public string DisplayName => Character.DisplayName;

    public string Version => Character.Version;

    public string SourceBadge => Character.IsBuiltIn ? "Built-in" : Character.Tier.ToString();

    public string Monogram =>
        string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName.Trim()[..1].ToUpperInvariant();

    public BitmapSource? ThumbnailImage
    {
        get => _thumbnailImage;
        private set
        {
            if (SetProperty(ref _thumbnailImage, value))
            {
                OnPropertyChanged(nameof(HasThumbnail));
            }
        }
    }

    public bool HasThumbnail => _thumbnailImage is not null;

    public void RefreshThumbnail()
    {
        var path = ResolveThumbnailPath(Character);
        ThumbnailImage = path is not null ? LoadUnlockedThumbnail(path) : null;
    }

    public static string? ResolveThumbnailPath(CharacterDefinition character)
    {
        if (string.IsNullOrWhiteSpace(character.RootDirectory) || !Directory.Exists(character.RootDirectory))
        {
            return null;
        }

        var normalizedRoot = Path.GetFullPath(character.RootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (!string.IsNullOrWhiteSpace(character.ThumbnailFile))
        {
            var explicitPath = ResolveContained(normalizedRoot, character.ThumbnailFile);
            if (explicitPath is not null && File.Exists(explicitPath))
            {
                return explicitPath;
            }
        }

        foreach (var fileName in AutoThumbnailNames)
        {
            var candidate = ResolveContained(normalizedRoot, fileName);
            if (candidate is not null && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? ResolveContained(string normalizedRoot, string relativePath)
    {
        try
        {
            var fullPath = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath));
            return fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                ? fullPath
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? LoadUnlockedThumbnail(string imagePath)
    {
        try
        {
            var bytes = File.ReadAllBytes(imagePath);
            using var stream = new MemoryStream(bytes);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 112;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
