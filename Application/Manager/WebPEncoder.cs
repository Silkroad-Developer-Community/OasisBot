using SkiaSharp;

namespace RSBot.Manager;

internal static class WebPEncoder
{
    public const int DefaultQuality = 80;

    public static byte[] Encode(byte[] rgba, int width, int height, int quality = DefaultQuality)
    {
        if (rgba == null || width <= 0 || height <= 0 || rgba.Length != width * height * 4)
            return null;

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var image = SKImage.FromPixelCopy(info, rgba);
        if (image == null)
            return null;
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality);
        return data?.ToArray();
    }
}
