using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PcHubAgent.Pc;

/// <summary>
/// Shrinks a picture to a small JPEG for the hub: media artwork, clip thumbnails.
/// </summary>
public static class JpegShrinker
{
    /// <summary>
    /// Decodes a picture, scales it so its longest side is at most <paramref name="maxSize"/>
    /// (never up), and encodes it as a JPEG.
    /// </summary>
    /// <param name="source">The picture, in any format Windows decodes.</param>
    /// <param name="maxSize">The longest side, in pixels.</param>
    /// <returns>The JPEG as base64.</returns>
    public static async Task<string> ShrinkAsync(IRandomAccessStream source, uint maxSize)
    {
        var decoder = await BitmapDecoder.CreateAsync(source);

        var scale = Math.Min(1.0, (double)maxSize / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1u, (uint)Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1u, (uint)Math.Round(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant
        };

        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);

        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            transform.ScaledWidth,
            transform.ScaledHeight,
            96,
            96,
            pixels.DetachPixelData());
        await encoder.FlushAsync();

        var bytes = new byte[output.Size];
        using (var reader = new DataReader(output.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)output.Size);
            reader.ReadBytes(bytes);
        }

        return Convert.ToBase64String(bytes);
    }
}
