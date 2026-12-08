using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PiSmtLite.Core.Models;

namespace PiSmtLite.App.Controls;

/// <summary>Lightweight trend renderer for PI values (no charting dependency).</summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<PiValue>), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDigitalProperty = DependencyProperty.Register(
        nameof(IsDigital), typeof(bool), typeof(TrendChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(Brushes.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<PiValue>? Values
    {
        get => (IReadOnlyList<PiValue>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public bool IsDigital
    {
        get => (bool)GetValue(IsDigitalProperty);
        set => SetValue(IsDigitalProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var values = Values;
        if (values is null || values.Count < 2 || ActualWidth < 120 || ActualHeight < 80)
        {
            DrawCentered(dc, "Нет данных для графика");
            return;
        }

        const double left = 64;
        const double right = 16;
        const double top = 14;
        const double bottom = 26;
        var width = ActualWidth - left - right;
        var height = ActualHeight - top - bottom;
        if (width <= 10 || height <= 10)
        {
            return;
        }

        var gridPen = new Pen(GridBrush, 1);
        var start = values[0].Timestamp;
        var end = values[^1].Timestamp;
        if (end <= start)
        {
            end = start.AddSeconds(1);
        }

        if (IsDigital)
        {
            DrawDigital(dc, values, left, top, width, height, gridPen);
        }
        else
        {
            DrawNumeric(dc, values, start, end, left, top, width, height, gridPen);
        }

        // Time labels.
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        DrawText(dc, start.ToString("dd.MM HH:mm"), new Point(left, top + height + 6), 10, TextBrush, pixelsPerDip);
        var midText = new DateTime((start.Ticks + end.Ticks) / 2).ToString("dd.MM HH:mm");
        DrawText(dc, midText, new Point(left + width / 2 - 34, top + height + 6), 10, TextBrush, pixelsPerDip);
        DrawText(dc, end.ToString("dd.MM HH:mm"), new Point(left + width - 62, top + height + 6), 10, TextBrush, pixelsPerDip);
    }

    private void DrawNumeric(DrawingContext dc, IReadOnlyList<PiValue> values, DateTime start, DateTime end,
        double left, double top, double width, double height, Pen gridPen)
    {
        var numbers = new List<double>(values.Count);
        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var value in values)
        {
            if (TryNumber(value.Raw, out var number))
            {
                numbers.Add(number);
                min = Math.Min(min, number);
                max = Math.Max(max, number);
            }
            else
            {
                numbers.Add(double.NaN);
            }
        }

        if (numbers.All(double.IsNaN))
        {
            DrawCentered(dc, "Нет числовых значений");
            return;
        }

        if (Math.Abs(max - min) < 1e-9)
        {
            var pad = Math.Abs(max) * 0.05 + 1;
            min -= pad;
            max += pad;
        }
        else
        {
            var pad = (max - min) * 0.08;
            min -= pad;
            max += pad;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Horizontal grid + labels.
        for (var i = 0; i <= 4; i++)
        {
            var y = top + height * i / 4;
            dc.DrawLine(gridPen, new Point(left, y), new Point(left + width, y));
            var label = (max - (max - min) * i / 4).ToString("0.##", CultureInfo.CurrentCulture);
            DrawText(dc, label, new Point(4, y - 7), 10, TextBrush, pixelsPerDip);
        }

        var span = (end - start).Ticks;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var started = false;
            var firstPoint = new Point();
            var lastPoint = new Point();
            for (var i = 0; i < numbers.Count; i++)
            {
                if (double.IsNaN(numbers[i]))
                {
                    continue;
                }

                var x = left + width * (values[i].Timestamp - start).Ticks / span;
                var y = top + height * (max - numbers[i]) / (max - min);
                var point = new Point(x, y);
                if (!started)
                {
                    ctx.BeginFigure(point, false, false);
                    firstPoint = point;
                    started = true;
                }
                else
                {
                    ctx.LineTo(point, true, false);
                }

                lastPoint = point;
            }

            if (started && Fill is not null && Fill is not SolidColorBrush { Color.A: 0 })
            {
                var area = new StreamGeometry();
                using (var actx = area.Open())
                {
                    actx.BeginFigure(new Point(firstPoint.X, top + height), true, false);
                    for (var i = 0; i < numbers.Count; i++)
                    {
                        if (double.IsNaN(numbers[i]))
                        {
                            continue;
                        }

                        var x = left + width * (values[i].Timestamp - start).Ticks / span;
                        var y = top + height * (max - numbers[i]) / (max - min);
                        actx.LineTo(new Point(x, y), true, false);
                    }

                    actx.LineTo(new Point(lastPoint.X, top + height), true, false);
                }

                area.Freeze();
                dc.DrawGeometry(Fill, null, area);
            }
        }

        geometry.Freeze();
        var pen = new Pen(Stroke, 1.6);
        dc.DrawGeometry(null, pen, geometry);
    }

    private void DrawDigital(DrawingContext dc, IReadOnlyList<PiValue> values, double left, double top, double width, double height, Pen gridPen)
    {
        var states = values.Select(v => v.Display).Where(s => !string.IsNullOrEmpty(s)).Distinct().Take(6).ToList();
        if (states.Count == 0)
        {
            DrawCentered(dc, "Нет состояний");
            return;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var levels = states.Count;
        for (var i = 0; i < levels; i++)
        {
            var y = top + height - (height * (i + 0.5) / levels);
            dc.DrawLine(gridPen, new Point(left, y), new Point(left + width, y));
            DrawText(dc, states[i], new Point(4, y - 7), 10, TextBrush, pixelsPerDip);
        }

        var span = Math.Max(1, (values[^1].Timestamp - values[0].Timestamp).Ticks);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var previousY = double.NaN;
            var x = left;
            for (var i = 0; i < values.Count; i++)
            {
                var level = states.IndexOf(values[i].Display);
                if (level < 0)
                {
                    level = 0;
                }

                var y = top + height - (height * (level + 0.5) / levels);
                var nextX = i == values.Count - 1
                    ? left + width
                    : left + width * (values[i + 1].Timestamp - values[0].Timestamp).Ticks / span;

                if (double.IsNaN(previousY))
                {
                    ctx.BeginFigure(new Point(x, y), false, false);
                }
                else
                {
                    ctx.LineTo(new Point(x, previousY), true, false);
                    ctx.LineTo(new Point(x, y), true, false);
                }

                ctx.LineTo(new Point(nextX, y), true, false);
                previousY = y;
                x = nextX;
            }
        }

        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(Stroke, 1.6), geometry);
    }

    private void DrawCentered(DrawingContext dc, string text)
    {
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, TextBrush, pixelsPerDip);
        dc.DrawText(formatted, new Point((ActualWidth - formatted.Width) / 2, (ActualHeight - formatted.Height) / 2));
    }

    private static void DrawText(DrawingContext dc, string text, Point origin, double size, Brush brush, double pixelsPerDip)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, pixelsPerDip);
        dc.DrawText(formatted, origin);
    }

    private static bool TryNumber(object? raw, out double number)
    {
        switch (raw)
        {
            case double d:
                number = d;
                return true;
            case float f:
                number = f;
                return true;
            case int i:
                number = i;
                return true;
            case long l:
                number = l;
                return true;
            case short s:
                number = s;
                return true;
            case byte b:
                number = b;
                return true;
            case decimal m:
                number = (double)m;
                return true;
            default:
                number = 0;
                return false;
        }
    }
}
