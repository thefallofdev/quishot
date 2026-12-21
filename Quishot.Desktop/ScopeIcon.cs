using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Quishot.Desktop;

// The same four monochrome illustrations and selected colors as the Windows capture bar.
internal sealed class ScopeIcon : Control
{
    private readonly Scope scope;
    internal bool Selected { get; set; }

    public ScopeIcon(Scope scope)
    {
        this.scope = scope;
        Width = 54;
        Height = 36;
    }

    public override void Render(DrawingContext c)
    {
        var edge = SolidColorBrush.Parse(Selected ? ThemeTokens.TextStrong : ThemeTokens.ScopeIdle);
        var outline = new Pen(edge, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        uint rgb = edge.Color.ToUInt32() & 0xFFFFFF;
        var surface = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(.4, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(.6, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromUInt32(((uint)(Selected ? 42 : 22) << 24) | rgb), 0),
                new GradientStop(Color.FromUInt32(((uint)(Selected ? 8 : 4) << 24) | rgb), 1)
            }
        };
        switch (scope)
        {
            case Scope.Region:
                var dashes = new Pen(edge, 1.5, new DashStyle([2.35, 2.35], 0), PenLineCap.Round);
                c.DrawRectangle(surface, dashes, new Rect(6, 3, 39, 27), 4, 4);
                c.DrawGeometry(Selected ? Brushes.White : edge, new Pen(Brushes.Black, 1.5),
                    Geometry.Parse("M33,15 L49,24 42,26 46,32 42,35 38,28 33,33 Z"));
                break;
            case Scope.Window:
                c.DrawRectangle(surface, new Pen(SolidColorBrush.Parse(ThemeTokens.ScopeBack), 1.35), new Rect(6, 3, 32, 23), 4, 4);
                c.DrawRectangle(SolidColorBrush.Parse("#0B0B0D"), outline, new Rect(15, 9, 34, 24), 4, 4);
                c.DrawRectangle(surface, null, new Rect(16, 10, 32, 22), 3, 3);
                c.DrawLine(new Pen(edge, 1), new Point(15, 16.5), new Point(49, 16.5));
                for (int i = 0; i < 3; i++) c.DrawEllipse(edge, null, new Point(20 + i * 4, 13), 1, 1);
                break;
            case Scope.App:
                for (int i = 0; i < 4; i++)
                    c.DrawRectangle(surface, outline, new Rect(13 + i % 2 * 16, 4 + i / 2 * 16, 12, 12), 3.5, 3.5);
                break;
            case Scope.Screen:
                c.DrawRectangle(surface, outline, new Rect(6, 3, 42, 25), 4, 4);
                c.DrawLine(outline, new Point(27, 28), new Point(27, 33));
                c.DrawLine(outline, new Point(19, 33), new Point(35, 33));
                c.DrawGeometry(SolidColorBrush.Parse(Selected ? "#38DEDEE4" : "#1AFFFFFF"), null,
                    Geometry.Parse("M7 22 Q19 12 29 18 Q40 23 47 13 V24 Q47 27 44 27 H10 Q7 27 7 24 Z"));
                break;
        }
    }
}
