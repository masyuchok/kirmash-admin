using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace backend.Services;

/// <summary>
/// Unified shop cover style: square ≤1080 PNG, optional studio cut-out,
/// soft drop shadow. Light/white covers keep their fill and sit on a soft gray
/// canvas so they stay visible on white storefronts.
/// </summary>
public sealed class BookCoverStylizer
{
    public const int OutputSize = 1080;
    private const float CoverMaxFraction = 0.78f;
    private const int ShadowOffsetX = 22;
    private const int ShadowOffsetY = 28;
    private const float ShadowBlurSigma = 18f;
    private const float ShadowOpacity = 0.42f;

    /// <summary>Neutral canvas so white covers don't vanish on white UI.</summary>
    private static readonly Color SoftCanvas = Color.FromRgb( 243, 244, 246 );

    private readonly ILogger<BookCoverStylizer> _logger;

    public BookCoverStylizer( ILogger<BookCoverStylizer> logger )
    {
        _logger = logger;
    }

    /// <summary>
    /// Crop to a cover bounding box given as percentages of the image (0–100).
    /// Used after AI detects where the book sits on a studio backdrop.
    /// </summary>
    public byte[] CropNormalizedPercent(
        byte[] sourceBytes,
        double xPct,
        double yPct,
        double widthPct,
        double heightPct )
    {
        if (sourceBytes is null || sourceBytes.Length == 0)
        {
            throw new InvalidOperationException( "Пустая выява вокладкі." );
        }

        using Image<Rgba32> source = Image.Load<Rgba32>( sourceBytes );
        Rectangle box = NormalizedPercentToRectangle(
            source.Width,
            source.Height,
            xPct,
            yPct,
            widthPct,
            heightPct );
        if (box.Width < 8 || box.Height < 8)
        {
            return sourceBytes;
        }

        using Image<Rgba32> cropped = source.Clone( ctx => ctx.Crop( box ) );
        using MemoryStream ms = new();
        cropped.SaveAsPng( ms );
        _logger.LogInformation(
            "AI cover crop {X},{Y} {W}x{H} from {SrcW}x{SrcH}",
            box.X,
            box.Y,
            box.Width,
            box.Height,
            source.Width,
            source.Height );
        return ms.ToArray();
    }

    public static Rectangle NormalizedPercentToRectangle(
        int imageWidth,
        int imageHeight,
        double xPct,
        double yPct,
        double widthPct,
        double heightPct )
    {
        // Small pad so we don't clip cover edges; still exclude most backdrop.
        const double pad = 1.5;
        double x0 = Math.Clamp( xPct - pad, 0, 100 );
        double y0 = Math.Clamp( yPct - pad, 0, 100 );
        double x1 = Math.Clamp( xPct + widthPct + pad, 0, 100 );
        double y1 = Math.Clamp( yPct + heightPct + pad, 0, 100 );
        if (x1 <= x0 + 1 || y1 <= y0 + 1)
        {
            return new Rectangle( 0, 0, imageWidth, imageHeight );
        }

        int x = (int)Math.Floor( imageWidth * x0 / 100.0 );
        int y = (int)Math.Floor( imageHeight * y0 / 100.0 );
        int w = (int)Math.Ceiling( imageWidth * (x1 - x0) / 100.0 );
        int h = (int)Math.Ceiling( imageHeight * (y1 - y0) / 100.0 );
        x = Math.Clamp( x, 0, Math.Max( 0, imageWidth - 1 ) );
        y = Math.Clamp( y, 0, Math.Max( 0, imageHeight - 1 ) );
        w = Math.Clamp( w, 1, imageWidth - x );
        h = Math.Clamp( h, 1, imageHeight - y );
        return new Rectangle( x, y, w, h );
    }

    /// <param name="addShadow">
    /// When false, only fit/knock-out to square — used after AI already baked shop shadow.
    /// </param>
    public byte[] StyleToSquarePng( byte[] sourceBytes, bool addShadow = true )
    {
        if (sourceBytes is null || sourceBytes.Length == 0)
        {
            throw new InvalidOperationException( "Пустая выява вокладкі." );
        }

        using Image<Rgba32> source = Image.Load<Rgba32>( sourceBytes );
        bool alreadyCutOut = HasSignificantTransparency( source );
        bool knockedOut = KnockOutUniformBackground( source );
        bool cutOut = knockedOut || alreadyCutOut;

        Rectangle content = FindOpaqueBounds( source );
        if (content.Width < 8 || content.Height < 8)
        {
            content = new Rectangle( 0, 0, source.Width, source.Height );
        }

        using Image<Rgba32> cropped = source.Clone( ctx => ctx.Crop( content ) );

        // No successful cut-out → keep a clean resize only (no fake studio shadow
        // around an intact teal/white backdrop).
        if (!cutOut)
        {
            int fit = Math.Min( OutputSize, Math.Max( cropped.Width, cropped.Height ) );
            float plainScale = Math.Min(
                (float)fit / cropped.Width,
                (float)fit / cropped.Height );
            int plainW = Math.Max( 1, (int)Math.Round( cropped.Width * plainScale ) );
            int plainH = Math.Max( 1, (int)Math.Round( cropped.Height * plainScale ) );
            cropped.Mutate( ctx => ctx.Resize( plainW, plainH ) );
            using MemoryStream plainMs = new();
            cropped.SaveAsPng( plainMs );
            _logger.LogInformation(
                "Styled cover PNG skipped cut-out/shadow; plain resize {W}x{H} from {SrcW}x{SrcH}",
                plainW,
                plainH,
                source.Width,
                source.Height );
            return plainMs.ToArray();
        }

        int maxCover = (int)(OutputSize * CoverMaxFraction);
        float scale = Math.Min(
            (float)maxCover / cropped.Width,
            (float)maxCover / cropped.Height );
        int coverW = Math.Max( 1, (int)Math.Round( cropped.Width * scale ) );
        int coverH = Math.Max( 1, (int)Math.Round( cropped.Height * scale ) );

        cropped.Mutate( ctx => ctx.Resize( coverW, coverH ) );

        int coverX = (OutputSize - coverW) / 2;
        int coverY = (OutputSize - coverH) / 2;

        // SoftCanvas only after cut-out — otherwise gray pads a full studio frame.
        Color canvasColor = AverageBrightness( cropped ) >= 210
            ? SoftCanvas
            : Color.Transparent;

        using Image<Rgba32> canvas = new( OutputSize, OutputSize, canvasColor );
        if (addShadow)
        {
            DrawSoftShadow( canvas, cropped, coverX, coverY );
        }

        canvas.Mutate( ctx => ctx.DrawImage( cropped, new Point( coverX, coverY ), 1f ) );

        using MemoryStream ms = new();
        canvas.SaveAsPng( ms );
        _logger.LogInformation(
            "Styled cover PNG {W}x{H} from {SrcW}x{SrcH} ({Bytes} bytes, knockedOut={Knocked}, shadow={Shadow})",
            OutputSize,
            OutputSize,
            source.Width,
            source.Height,
            ms.Length,
            knockedOut,
            addShadow );
        return ms.ToArray();
    }

    /// <summary>
    /// Gallery extras: no cut-out/shadow — only downscale so width ≤ maxWidth.
    /// </summary>
    public byte[] ResizeMaxWidthJpeg( byte[] sourceBytes, int maxWidth = OutputSize )
    {
        if (sourceBytes is null || sourceBytes.Length == 0)
        {
            throw new InvalidOperationException( "Пустая выява." );
        }

        if (maxWidth < 1)
        {
            maxWidth = OutputSize;
        }

        using Image<Rgba32> source = Image.Load<Rgba32>( sourceBytes );
        if (source.Width > maxWidth)
        {
            float scale = (float)maxWidth / source.Width;
            int w = maxWidth;
            int h = Math.Max( 1, (int)Math.Round( source.Height * scale ) );
            source.Mutate( ctx => ctx.Resize( w, h ) );
        }

        using MemoryStream ms = new();
        source.SaveAsJpeg( ms );
        return ms.ToArray();
    }

    /// <summary>
    /// Soft shadow follows the cover's opaque silhouette (not a filled rectangle),
    /// so leftover transparent margins after knock-out don't cast a box shadow.
    /// </summary>
    private static void DrawSoftShadow(
        Image<Rgba32> canvas,
        Image<Rgba32> cover,
        int coverX,
        int coverY )
    {
        using Image<Rgba32> shadowLayer = new( OutputSize, OutputSize, Color.Transparent );
        int sx = coverX + ShadowOffsetX;
        int sy = coverY + ShadowOffsetY;
        int coverW = cover.Width;
        int coverH = cover.Height;

        for (int y = 0; y < coverH; y++)
        {
            int py = sy + y;
            if (py < 0 || py >= OutputSize)
            {
                continue;
            }

            for (int x = 0; x < coverW; x++)
            {
                if (cover[x, y].A < 16)
                {
                    continue;
                }

                int px = sx + x;
                if (px < 0 || px >= OutputSize)
                {
                    continue;
                }

                shadowLayer[px, py] = new Rgba32( 0, 0, 0, 255 );
            }
        }

        shadowLayer.Mutate( ctx => ctx.GaussianBlur( ShadowBlurSigma ) );

        shadowLayer.ProcessPixelRows( accessor =>
        {
            for (int y = 0; y < OutputSize; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan( y );
                for (int x = 0; x < OutputSize; x++)
                {
                    ref Rgba32 p = ref row[x];
                    if (p.A == 0)
                    {
                        continue;
                    }

                    byte a = (byte)Math.Clamp( (int)(p.A * ShadowOpacity), 0, 255 );
                    p = new Rgba32( 0, 0, 0, a );
                }
            }
        } );

        canvas.Mutate( ctx => ctx.DrawImage( shadowLayer, new Point( 0, 0 ), 1f ) );
    }

    /// <summary>
    /// Detect book vs studio backdrop: matching corner color + clearly different cover
    /// in the middle → flood-fill remove backdrop (white paper, blue/black cyclorama, etc.).
    /// Full-bleed covers (center ≈ corners) are left untouched.
    /// </summary>
    /// <returns>True when backdrop pixels were cleared to transparent.</returns>
    private static bool KnockOutUniformBackground( Image<Rgba32> image )
    {
        int w = image.Width;
        int h = image.Height;
        Rgba32 c0 = image[0, 0];
        Rgba32 c1 = image[w - 1, 0];
        Rgba32 c2 = image[0, h - 1];
        Rgba32 c3 = image[w - 1, h - 1];
        if (!ColorsClose( c0, c1, 18 )
            || !ColorsClose( c0, c2, 18 )
            || !ColorsClose( c0, c3, 18 ))
        {
            return false;
        }

        // Opaque uniform corner — white paper or solid color cyclorama (e.g. blue).
        if (c0.A < 200 || !IsLikelyUniformBackdrop( c0 ))
        {
            return false;
        }

        // Book must be visible in the middle — otherwise this is a full-bleed cover.
        if (!HasDistinctCoverInCenter( image, c0 ))
        {
            return false;
        }

        // Colored backdrops (blue etc.) need a slightly looser match than white paper.
        int threshold = IsNeutralLightBackdrop( c0 ) ? 28 : 36;
        int total = w * h;
        int matchCount = CountMatchingPixels( image, c0, threshold );
        int matchPct = matchCount * 100 / Math.Max( 1, total );
        // Studio shots often have large margins around a smaller cover
        // (matchPct can be 85–92%). Only bail when almost nothing is backdrop.
        if (matchPct < 5)
        {
            return false;
        }

        bool[] visited = new bool[total];
        Queue<int> queue = new();
        void Enqueue( int x, int y )
        {
            if (x < 0 || y < 0 || x >= w || y >= h)
            {
                return;
            }

            int i = y * w + x;
            if (visited[i])
            {
                return;
            }

            Rgba32 px = image[x, y];
            if (px.A < 16 || !ColorsClose( px, c0, threshold ))
            {
                return;
            }

            visited[i] = true;
            queue.Enqueue( i );
        }

        Enqueue( 0, 0 );
        Enqueue( w - 1, 0 );
        Enqueue( 0, h - 1 );
        Enqueue( w - 1, h - 1 );
        Enqueue( w / 2, 0 );
        Enqueue( w / 2, h - 1 );
        Enqueue( 0, h / 2 );
        Enqueue( w - 1, h / 2 );

        List<int> clear = new();
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            clear.Add( i );
            int x = i % w;
            int y = i / w;
            Enqueue( x + 1, y );
            Enqueue( x - 1, y );
            Enqueue( x, y + 1 );
            Enqueue( x, y - 1 );
        }

        // Must remove a meaningful backdrop; abort if almost nothing or the whole image.
        int clearPct = clear.Count * 100 / Math.Max( 1, total );
        if (clearPct < 5 || clearPct > 94)
        {
            return false;
        }

        // After cut-out, a solid cover remnant should remain (small books OK).
        int remainPct = 100 - clearPct;
        if (remainPct < 6)
        {
            return false;
        }

        // Abort if flood-fill ate into the central book area (e.g. blue cover touching edges).
        if (FloodAteCenter( visited, w, h ))
        {
            return false;
        }

        foreach (int i in clear)
        {
            int x = i % w;
            int y = i / w;
            image[x, y] = new Rgba32( 0, 0, 0, 0 );
        }

        return true;
    }

    /// <summary>
    /// True when ≥8% of pixels are already transparent — image was pre-cut.
    /// </summary>
    private static bool HasSignificantTransparency( Image<Rgba32> image )
    {
        int total = image.Width * image.Height;
        if (total <= 0)
        {
            return false;
        }

        int transparent = 0;
        image.ProcessPixelRows( accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan( y );
                for (int x = 0; x < row.Length; x++)
                {
                    if (row[x].A < 16)
                    {
                        transparent++;
                    }
                }
            }
        } );

        return transparent * 100 / total >= 8;
    }

    /// <summary>
    /// Any opaque solid corner color can be a product backdrop once center differs.
    /// Soft rejection of noisy mid-tones is unnecessary — clearPct / center guards decide.
    /// </summary>
    private static bool IsLikelyUniformBackdrop( Rgba32 c ) => c.A >= 200;

    private static bool IsNeutralLightBackdrop( Rgba32 c )
    {
        int brightness = (c.R + c.G + c.B) / 3;
        if (brightness < 200)
        {
            return false;
        }

        int max = Math.Max( c.R, Math.Max( c.G, c.B ) );
        int min = Math.Min( c.R, Math.Min( c.G, c.B ) );
        return max - min <= 22;
    }

    /// <summary>
    /// True when flood-fill visited a large share of the central 40% — book was eaten.
    /// </summary>
    private static bool FloodAteCenter( bool[] visited, int w, int h )
    {
        int x0 = w * 30 / 100;
        int x1 = Math.Max( x0 + 1, w * 70 / 100 );
        int y0 = h * 30 / 100;
        int y1 = Math.Max( y0 + 1, h * 70 / 100 );
        int stepX = Math.Max( 1, (x1 - x0) / 24 );
        int stepY = Math.Max( 1, (y1 - y0) / 24 );
        int samples = 0;
        int hits = 0;
        for (int y = y0; y < y1; y += stepY)
        {
            for (int x = x0; x < x1; x += stepX)
            {
                samples++;
                if (visited[(y * w) + x])
                {
                    hits++;
                }
            }
        }

        return samples > 0 && (hits * 100 / samples) > 25;
    }

    /// <summary>
    /// True when the middle of the image looks like a book (not the same as corner paper).
    /// </summary>
    private static bool HasDistinctCoverInCenter( Image<Rgba32> image, Rgba32 backdrop )
    {
        int w = image.Width;
        int h = image.Height;
        int different = 0;
        int samples = 0;
        // 3×3 grid in the central 50% of the image.
        for (int gy = 0; gy < 3; gy++)
        {
            for (int gx = 0; gx < 3; gx++)
            {
                int x = (w / 4) + (gx * w / 4);
                int y = (h / 4) + (gy * h / 4);
                x = Math.Clamp( x, 0, w - 1 );
                y = Math.Clamp( y, 0, h - 1 );
                Rgba32 p = image[x, y];
                samples++;
                if (!ColorsClose( p, backdrop, 36 )
                    || ColorDistance( p, backdrop ) >= 40)
                {
                    different++;
                }
            }
        }

        // Majority of center samples must differ from the backdrop.
        return different * 2 >= samples;
    }

    private static int ColorDistance( Rgba32 a, Rgba32 b )
    {
        int dr = a.R - b.R;
        int dg = a.G - b.G;
        int db = a.B - b.B;
        return (int)Math.Sqrt( (dr * dr) + (dg * dg) + (db * db) );
    }

    private static int AverageBrightness( Image<Rgba32> image )
    {
        long sum = 0;
        int count = 0;
        image.ProcessPixelRows( accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan( y );
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 p = row[x];
                    if (p.A < 16)
                    {
                        continue;
                    }

                    sum += (p.R + p.G + p.B) / 3;
                    count++;
                }
            }
        } );

        return count == 0 ? 0 : (int)(sum / count);
    }

    private static int CountMatchingPixels( Image<Rgba32> image, Rgba32 sample, int threshold )
    {
        int count = 0;
        image.ProcessPixelRows( accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan( y );
                for (int x = 0; x < row.Length; x++)
                {
                    if (row[x].A >= 16 && ColorsClose( row[x], sample, threshold ))
                    {
                        count++;
                    }
                }
            }
        } );
        return count;
    }

    private static bool ColorsClose( Rgba32 a, Rgba32 b, int threshold )
    {
        return Math.Abs( a.R - b.R ) <= threshold
            && Math.Abs( a.G - b.G ) <= threshold
            && Math.Abs( a.B - b.B ) <= threshold;
    }

    private static Rectangle FindOpaqueBounds( Image<Rgba32> image )
    {
        int minX = image.Width;
        int minY = image.Height;
        int maxX = -1;
        int maxY = -1;

        image.ProcessPixelRows( accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                Span<Rgba32> row = accessor.GetRowSpan( y );
                for (int x = 0; x < row.Length; x++)
                {
                    if (row[x].A < 16)
                    {
                        continue;
                    }

                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }
        } );

        if (maxX < minX || maxY < minY)
        {
            return new Rectangle( 0, 0, image.Width, image.Height );
        }

        return new Rectangle( minX, minY, maxX - minX + 1, maxY - minY + 1 );
    }
}
