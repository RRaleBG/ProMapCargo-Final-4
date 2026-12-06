using Microsoft.Maui.Graphics.Platform;

namespace ProMapCargo.Mobile.Views;

/// <summary>
/// The recipient signs with a finger: strokes are drawn as they come and exported as a PNG
/// (dark ink on white, like on paper) for the proof of delivery.
/// </summary>
public sealed class SignaturePad : GraphicsView
{
    private readonly Ink ink = new();

    public SignaturePad()
    {
        Drawable = ink;
        BackgroundColor = Colors.White;
        HeightRequest = 180;
        StartInteraction += (_, e) => { ink.Strokes.Add([e.Touches[0]]); Invalidate(); Changed?.Invoke(this, EventArgs.Empty); };
        DragInteraction += (_, e) => { if (ink.Strokes.Count > 0) { ink.Strokes[^1].Add(e.Touches[0]); Invalidate(); } };
    }

    public event EventHandler? Changed;

    public bool IsEmpty => ink.Strokes.All(s => s.Count < 2);

    public void Clear()
    {
        ink.Strokes.Clear();
        Invalidate();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The signature as PNG, the size of the pad; null when nothing was drawn.</summary>
    public byte[]? ExportPng()
    {
        if (IsEmpty || Width <= 0 || Height <= 0)
        {
            return null;
        }

        using var context = new PlatformBitmapExportService().CreateContext((int)Width, (int)Height, 1);
        ink.Draw(context.Canvas, new RectF(0, 0, (float)Width, (float)Height));
        using var stream = new MemoryStream();
        context.WriteToStream(stream);
        return stream.ToArray();
    }

    private sealed class Ink : IDrawable
    {
        public List<List<PointF>> Strokes { get; } = [];

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Colors.White;
            canvas.FillRectangle(dirtyRect);
            canvas.StrokeColor = Color.FromArgb("#0B1F3A");
            canvas.StrokeSize = 3;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            foreach (var stroke in Strokes.Where(s => s.Count > 1))
            {
                var path = new PathF(stroke[0]);
                foreach (var point in stroke.Skip(1))
                {
                    path.LineTo(point);
                }

                canvas.DrawPath(path);
            }
        }
    }
}
