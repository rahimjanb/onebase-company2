using OneBase.Application.Abstractions;
using SkiaSharp;

namespace OneBase.Infrastructure.Storage;

/// <summary>
/// Фото через SkiaSharp: JPEG читается сразу уменьшенным (масштаб декодера), поворот по EXIF. Товары — вписаны целиком без прозрачных полей,
/// WebP с прозрачностью. Огромные по пикселям картинки (не JPEG) не читаются целиком — null.
/// </summary>
public sealed class SkiaImageProcessor : IImageProcessor
{
    private const long MaxPixels = 60_000_000;

    public FittedImage? FitToWebp(byte[] data, IReadOnlyList<int> boxes, int quality)
    {
        if (data.Length == 0 || boxes.Count == 0)
        {
            return null;
        }

        using var encoded = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(encoded);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return null;
        }

        // Большой JPEG читаем уменьшенным, но с запасом на обрезку полей: большая сторона — не меньше полуторного самого крупного квадрата.
        var needed = boxes.Max();
        var size = codec.Info.Size;
        for (var scale = Math.Min(1f, needed * 1.5f / Math.Max(size.Width, size.Height)); scale < 1f; scale += 0.125f)
        {
            var scaled = codec.GetScaledDimensions(scale);
            if (Math.Max(scaled.Width, scaled.Height) >= needed * 1.5f)
            {
                size = scaled;
                break;
            }
        }

        if ((long)size.Width * size.Height > MaxPixels)
        {
            return null;
        }

        using var decoded = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (decoded is null)
        {
            return null;
        }

        using var upright = Orient(decoded, codec.EncodedOrigin);
        var bounds = codec.Info.AlphaType == SKAlphaType.Opaque ? new SKRectI(0, 0, upright.Width, upright.Height) : VisibleBounds(upright);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return null;
        }

        using var image = SKImage.FromBitmap(upright);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        var variants = new List<FittedVariant>(boxes.Count);
        foreach (var box in boxes)
        {
            var scale = Math.Min(1d, (double)box / Math.Max(bounds.Width, bounds.Height));
            var vw = Math.Max(1, (int)Math.Round(bounds.Width * scale));
            var vh = Math.Max(1, (int)Math.Round(bounds.Height * scale));
            using var surface = SKSurface.Create(new SKImageInfo(vw, vh, SKColorType.Rgba8888, SKAlphaType.Premul));
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.DrawImage(image, SKRect.Create(bounds.Left, bounds.Top, bounds.Width, bounds.Height), SKRect.Create(vw, vh), sampling);
            using var snapshot = surface.Snapshot();
            using var webp = snapshot.Encode(SKEncodedImageFormat.Webp, quality);
            if (webp is null)
            {
                return null;
            }

            variants.Add(new FittedVariant(box, vw, vh, webp.ToArray()));
        }

        var largest = variants.MaxBy(v => v.Width * v.Height)!;
        return new FittedImage(largest.Width, largest.Height, variants);
    }

    /// <summary>Рамка видимой части: пиксели заметнее почти прозрачных (альфа больше 8) — по ним обрезаются прозрачные поля вырезки.</summary>
    private static SKRectI VisibleBounds(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan();
        int w = bitmap.Width, h = bitmap.Height, stride = bitmap.RowBytes;
        int left = w, top = h, right = -1, bottom = -1;
        for (var y = 0; y < h; y++)
        {
            var row = pixels.Slice(y * stride, w * 4);
            for (var x = 0; x < w; x++)
            {
                if (row[x * 4 + 3] <= 8)
                {
                    continue;
                }

                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }

        return right < 0 ? SKRectI.Empty : new SKRectI(left, top, right + 1, bottom + 1);
    }

    /// <summary>Поворот и отражение по EXIF: картинка «как снята» → как её видит человек.</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        int w = source.Width, h = source.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(h, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(h, w);
                canvas.Scale(-1, -1);
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, w);
                canvas.RotateDegrees(270);
                break;
        }

        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
