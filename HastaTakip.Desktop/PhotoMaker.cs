using HastaTakip.Core;
using SkiaSharp;

namespace HastaTakip.Desktop;

/// <summary>
/// Seçilen fotoğrafı vesikalık yapar: telefonun yan çektiği düzeltilir, 35x45 oranında ortadan kırpılır, 350x450'ye küçültülüp JPEG olarak
/// sıkıştırılır (yaklaşık 30-60 KB). Sunucuya bu küçük hâli gider.
/// </summary>
public static class PhotoMaker
{
    public const int Width = 350, Height = 450;

    /// <summary>Büyük fotoğraf (telefonun 50 MP'si) baştan küçültülerek açılır: bellek dolmasın, program donmasın.</summary>
    private const int DecodeSide = 1200;

    public static byte[] Prepare(Stream input)
    {
        try { return Make(input); }
        catch (Exception e) when (e is not UserException and not IOException and not UnauthorizedAccessException) { throw Unreadable(); }
    }

    private static byte[] Make(Stream input)
    {
        using var data = SKData.Create(input) ?? throw Unreadable();
        using var codec = SKCodec.Create(data) ?? throw Unreadable();
        using var raw = Decode(codec);
        using var upright = Upright(raw, codec.EncodedOrigin);
        using var image = SKImage.FromBitmap(upright);

        // Geniş fotoğraf ortadan, uzun fotoğraf üstten üçte birden kırpılır (baş üstte kalsın).
        var (w, h) = (upright.Width, upright.Height);
        var source = (long)w * Height > (long)h * Width
            ? SKRect.Create((w - h * Width / (float)Height) / 2, 0, h * Width / (float)Height, h)
            : SKRect.Create(0, (h - w * Height / (float)Width) / 3, w, w * Height / (float)Width);

        using var surface = SKSurface.Create(new SKImageInfo(Width, Height)) ?? throw Unreadable();
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(image, source, SKRect.Create(0, 0, Width, Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var snapshot = surface.Snapshot();
        using var jpeg = snapshot.Encode(SKEncodedImageFormat.Jpeg, 88);
        return jpeg.ToArray();
    }

    /// <summary>JPEG kodu çözerken küçültür (1/2, 1/4, 1/8); PNG gibi küçültülemeyenler tam açılır.</summary>
    private static SKBitmap Decode(SKCodec codec)
    {
        var info = codec.Info;
        var shorter = Math.Max(1, Math.Min(info.Width, info.Height));
        var size = codec.GetScaledDimensions(Math.Min(1f, DecodeSide / (float)shorter));
        if (size.Width < 1 || size.Height < 1) size = info.Size;
        var target = info.WithSize(size.Width, size.Height);
        if (target.AlphaType == SKAlphaType.Unpremul) target = target.WithAlphaType(SKAlphaType.Premul);
        var bitmap = new SKBitmap(target);
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;
        bitmap.Dispose();
        throw Unreadable();
    }

    private static UserException Unreadable() => new("Bu dosya fotoğraf olarak açılamadı. JPEG ya da PNG seçin.");

    /// <summary>Telefon fotoğrafı yan (ön kamerada aynalı) kaydeder, yönünü ayrıca yazar: düzeltilmiş yeni bir kopya döner.</summary>
    private static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        var (w, h) = (source.Width, source.Height);
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        // x' = a·x + b·y + c, y' = d·x + e·y + f
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),     // aynalı
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), // ters
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),   // ters, aynalı
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // yan, aynalı
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),     // sağa yatık
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), // yan, aynalı
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),   // sola yatık
            _ => SKMatrix.Identity,
        };
        var result = new SKBitmap(swap ? h : w, swap ? w : h);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
