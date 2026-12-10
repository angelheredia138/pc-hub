using PcHubAgent.Pc;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace PcHubAgent.Local;

/// <summary>
/// Clip thumbnails from Windows' own thumbnail cache: the picture Explorer shows for the
/// video, shrunk to a small JPEG.
/// </summary>
public sealed class WindowsClipThumbnails : IClipThumbnails
{
    /// <summary>The thumbnail's longest side, in pixels: sharp in the hub's 80 px-tall toast, and small on the wire.</summary>
    public const uint Size = 256;

    /// <inheritdoc />
    public async Task<string?> MakeAsync(string path, CancellationToken cancellationToken)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken);
        using var thumbnail = await file
            .GetThumbnailAsync(ThumbnailMode.VideosView, Size, ThumbnailOptions.ResizeThumbnail)
            .AsTask(cancellationToken);

        // Without a decoded frame Windows hands back the file type's icon: not worth showing.
        if (thumbnail == null || thumbnail.Type != ThumbnailType.Image || thumbnail.Size == 0)
        {
            return null;
        }

        return await JpegShrinker.ShrinkAsync(thumbnail, Size);
    }
}
