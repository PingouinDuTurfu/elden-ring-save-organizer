using System.Windows;
using System.Windows.Media;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

/// <summary>Couleurs des branches : or pour la partie principale, puis une couleur par branche.</summary>
public static class LaneColors
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0xD4, 0xAF, 0x5F), // or : partie principale
        Color.FromRgb(0x5F, 0xA8, 0xD4), // bleu
        Color.FromRgb(0xA7, 0x84, 0xE0), // violet
        Color.FromRgb(0x62, 0xC9, 0x95), // vert
        Color.FromRgb(0xE0, 0x86, 0x5F), // orange
        Color.FromRgb(0xE0, 0x6F, 0xA8), // rose
        Color.FromRgb(0x5F, 0xD0, 0xC9), // turquoise
    ];

    private static readonly SolidColorBrush[] Brushes = Palette.Select(c =>
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }).ToArray();

    public static Color ColorOf(int lane) => Palette[lane % Palette.Length];
    public static SolidColorBrush BrushOf(int lane) => Brushes[lane % Brushes.Length];

    public static SolidColorBrush SoftBrushOf(int lane)
    {
        var c = ColorOf(lane);
        var b = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
}

/// <summary>Dessine la portion du graphe de branches correspondant à une ligne de la liste.</summary>
public sealed class GraphCell : FrameworkElement
{
    public const double LaneWidth = 18;
    private const double Pad = 16;

    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(GraphRow), typeof(GraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public GraphRow? Row
    {
        get => (GraphRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    private static readonly Brush Background = Freeze(new SolidColorBrush(Color.FromRgb(0x18, 0x16, 0x0F)));

    private static double X(int lane) => Pad + lane * LaneWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        int lanes = Row?.LaneCount ?? 1;
        return new Size(Pad * 2 + (lanes - 1) * LaneWidth, 0);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var row = Row;
        if (row == null) return;
        double h = ActualHeight, mid = h / 2;

        // Zone cliquable sur toute la cellule.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, h));

        foreach (var s in row.Upper)
            DrawSegment(dc, X(s.FromLane), 0, X(s.ToLane), mid, s.Color, dashed: false);
        foreach (var s in row.Lower)
            DrawSegment(dc, X(s.FromLane), mid, X(s.ToLane), h, s.Color,
                dashed: row.IsHead && s.FromLane == row.Lane);

        var center = new Point(X(row.Lane), mid);
        var color = LaneColors.BrushOf(row.Color);

        if (row.IsHead)
        {
            // « Tu es ici » : anneau lumineux.
            dc.DrawEllipse(LaneColors.SoftBrushOf(row.Color), null, center, 11, 11);
            dc.DrawEllipse(Background, new Pen(color, 2.5), center, 7, 7);
            dc.DrawEllipse(color, null, center, 3, 3);
        }
        else if (row.Entry is { } e)
        {
            var outline = new Pen(Background, 3);
            if (!e.IsValid)
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE0, 0x69, 0x5E)), outline, center, 6, 6);
            else if (e.Kind == SaveKind.Manual)
                dc.DrawEllipse(color, outline, center, 6.5, 6.5);
            else
                dc.DrawEllipse(Background, new Pen(color, 2), center, 4.5, 4.5); // copie automatique : point creux
        }
    }

    private static void DrawSegment(DrawingContext dc, double x1, double y1, double x2, double y2, int colorLane, bool dashed)
    {
        var pen = new Pen(LaneColors.BrushOf(colorLane), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashed) pen.DashStyle = new DashStyle([2, 2.5], 0);

        if (Math.Abs(x1 - x2) < 0.1)
        {
            dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
            return;
        }
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            double dy = y2 - y1;
            ctx.BeginFigure(new Point(x1, y1), false, false);
            ctx.BezierTo(new Point(x1, y1 + dy * 0.75), new Point(x2, y1 + dy * 0.25), new Point(x2, y2), true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
