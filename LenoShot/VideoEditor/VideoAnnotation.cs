using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace LenoShot.VideoEditor;

public enum VideoTool
{
    Pen,
    Rectangle,
    Arrow,
    Blur,
    Pixelate,
    Text,
}

/// <summary>
/// Anotação sobre o vídeo: aparece só entre <see cref="Start"/> e <see cref="End"/> (segundos do
/// vídeo original). As coordenadas estão em pixels do vídeo, então valem na pré-visualização e na
/// exportação, qualquer que seja o tamanho da janela.
/// </summary>
public sealed class VideoAnnotation
{
    public VideoTool Tool { get; init; }
    public Color Color { get; set; }
    public double Thickness { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public string Text { get; set; } = "";

    /// <summary>Pen: todos os pontos do traço. Texto: o canto superior esquerdo. Demais: início e fim do arrasto.</summary>
    public List<Point> Points { get; } = [];

    /// <summary>Elementos desenhados por cima (o resto é efeito sobre o vídeo: desfoque e pixelização).</summary>
    public bool IsDrawing => Tool is not (VideoTool.Blur or VideoTool.Pixelate);
    public bool IsEffect => !IsDrawing;

    public bool VisibleAt(double t) => t >= Start && t <= End;

    /// <summary>Duração do fade-in e do fade-out (fixa; menor em elementos muito curtos).</summary>
    public double FadeLength => Math.Min(0.25, Math.Max(0, End - Start) / 3);

    /// <summary>Opacidade (0 a 1) no instante t: aparece e some suavemente nas pontas.</summary>
    public double FadeAt(double t)
    {
        var f = FadeLength;
        if (f <= 0)
            return 1;
        return Math.Clamp(Math.Min((t - Start) / f, (End - t) / f), 0, 1);
    }

    public double FontSize => Thickness * 5 + 4;

    public string Label => Tool switch
    {
        VideoTool.Pen => "Caneta",
        VideoTool.Rectangle => "Retângulo",
        VideoTool.Arrow => "Seta",
        VideoTool.Blur => "Desfoque",
        VideoTool.Pixelate => "Pixelado",
        _ => "Texto",
    };

    public VideoAnnotation Clone()
    {
        var c = new VideoAnnotation
        {
            Tool = Tool, Color = Color, Thickness = Thickness, Start = Start, End = End, Text = Text,
        };
        c.Points.AddRange(Points);
        return c;
    }

    private FormattedText? MakeText() =>
        string.IsNullOrEmpty(Text)
            ? null
            : new FormattedText(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default,
                FontSize, new SolidColorBrush(Color));

    /// <summary>Retângulo do elemento: o arrasto (retângulo, efeitos) ou o espaço do texto.</summary>
    public Rect Bounds
    {
        get
        {
            if (Tool == VideoTool.Text)
            {
                if (Points.Count == 0)
                    return default;
                var t = MakeText();
                return new Rect(Points[0], new Size(t?.Width ?? FontSize, t?.Height ?? FontSize));
            }
            if (Points.Count < 2)
                return default;
            var a = Points[0];
            var b = Points[^1];
            return new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }
    }

    /// <summary>
    /// Região do efeito dentro do vídeo, em pixels pares e dentro dos limites
    /// (o crop do ffmpeg exige tamanho válido).
    /// </summary>
    public (int X, int Y, int W, int H) EffectRegion(int videoW, int videoH)
    {
        var r = Bounds;
        // Mínimo de 16 px: o boxblur recusa regiões menores que o dobro do raio
        var minW = Math.Min(16, videoW & ~1);
        var minH = Math.Min(16, videoH & ~1);
        var w = Math.Clamp((int)Math.Ceiling(r.Width) & ~1, minW, videoW & ~1);
        var h = Math.Clamp((int)Math.Ceiling(r.Height) & ~1, minH, videoH & ~1);
        var x = Math.Clamp((int)r.X, 0, videoW - w) & ~1;
        var y = Math.Clamp((int)r.Y, 0, videoH - h) & ~1;
        return (x, y, w, h);
    }

    /// <summary>Desenha a anotação; o contexto já está na escala do vídeo. Efeitos só têm contorno aqui.</summary>
    public void Draw(DrawingContext ctx, bool preview, bool selected)
    {
        var pen = new Pen(new SolidColorBrush(Color), Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        switch (Tool)
        {
            case VideoTool.Pen when Points.Count > 1:
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(Points[0], false);
                    for (var i = 1; i < Points.Count; i++)
                        g.LineTo(Points[i]);
                    g.EndFigure(false);
                }
                ctx.DrawGeometry(null, pen, geometry);
                break;
            case VideoTool.Pen when Points.Count == 1:
                ctx.DrawEllipse(pen.Brush, null, Points[0], Thickness / 2, Thickness / 2);
                break;

            case VideoTool.Rectangle when Points.Count > 1:
                ctx.DrawRectangle(null, pen, Bounds);
                break;

            case VideoTool.Arrow when Points.Count > 1:
                DrawArrow(ctx, pen, Points[0], Points[^1]);
                break;

            case VideoTool.Text when Points.Count > 0 && MakeText() is { } text:
                // Sombra leve para o texto não sumir em fundos da mesma cor
                var luma = 0.299 * Color.R + 0.587 * Color.G + 0.114 * Color.B;
                var shadow = new FormattedText(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default,
                    FontSize, new SolidColorBrush(luma > 140 ? Color.FromArgb(170, 0, 0, 0) : Color.FromArgb(150, 255, 255, 255)));
                var off = Math.Max(1, FontSize / 18);
                ctx.DrawText(shadow, new Point(Points[0].X + off, Points[0].Y + off));
                ctx.DrawText(text, Points[0]);
                break;

            case VideoTool.Blur or VideoTool.Pixelate when preview && Points.Count > 1:
                // O efeito em si é desenhado pela superfície (usa o quadro); aqui só o contorno
                ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1.5,
                    dashStyle: DashStyle.Dash), Bounds);
                break;
        }

        if (selected && preview)
        {
            var box = Tool == VideoTool.Pen ? PointsBounds() : Bounds;
            ctx.DrawRectangle(null, new Pen(Brushes.White, 1, dashStyle: DashStyle.Dash), box.Inflate(Tool == VideoTool.Text ? 4 : Thickness + 3));
        }
    }

    private Rect PointsBounds()
    {
        if (Points.Count == 0)
            return default;
        double x0 = Points.Min(p => p.X), y0 = Points.Min(p => p.Y);
        double x1 = Points.Max(p => p.X), y1 = Points.Max(p => p.Y);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    private static void DrawArrow(DrawingContext ctx, Pen pen, Point a, Point b)
    {
        ctx.DrawLine(pen, a, b);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1)
            return;
        var head = Math.Max(12, pen.Thickness * 4);
        var ux = dx / len;
        var uy = dy / len;
        // Duas hastes a ±28° da direção da seta
        foreach (var angle in new[] { 0.49, -0.49 })
        {
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            var hx = -(ux * cos - uy * sin) * head;
            var hy = -(ux * sin + uy * cos) * head;
            ctx.DrawLine(pen, b, new Point(b.X + hx, b.Y + hy));
        }
    }
}

/// <summary>Trecho do vídeo; os removidos não entram no arquivo exportado.</summary>
public sealed class Segment(double start, double end, bool removed = false, double speed = 1)
{
    public double Start { get; set; } = start;
    public double End { get; set; } = end;
    public bool Removed { get; set; } = removed;
    /// <summary>Velocidade só deste trecho (1 = normal).</summary>
    public double Speed { get; set; } = speed;
    public Segment Clone() => new(Start, End, Removed, Speed);
}
