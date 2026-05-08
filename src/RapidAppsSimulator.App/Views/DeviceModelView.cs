using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RapidAppsSimulator.Core.Models;

namespace RapidAppsSimulator.App.Views;

/// <summary>
/// FrameworkElement that renders a GridLayout: the body rectangle and one
/// circle per cell — filled blue for populated balls, dashed gray outline
/// for missing positions. The render math sizes the body so that the entire
/// drawing fits inside ActualWidth × ActualHeight regardless of the grid
/// dimensions.
/// </summary>
public sealed class DeviceModelView : FrameworkElement
{
    public static readonly DependencyProperty LayoutProperty =
        DependencyProperty.Register(
            nameof(Layout), typeof(GridLayout), typeof(DeviceModelView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public GridLayout? Layout
    {
        get => (GridLayout?)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    private static readonly Brush BodyFill = new SolidColorBrush(Color.FromRgb(245, 245, 250));
    private static readonly Brush BodyStroke = new SolidColorBrush(Color.FromRgb(60, 80, 120));
    private static readonly Brush PopulatedFill = new SolidColorBrush(Color.FromRgb(72, 145, 220));
    private static readonly Brush PopulatedStroke = new SolidColorBrush(Color.FromRgb(40, 90, 160));
    private static readonly Brush MissingStroke = new SolidColorBrush(Color.FromRgb(160, 160, 160));
    private static readonly Brush LabelBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60));
    private static readonly Brush A1HighlightStroke = new SolidColorBrush(Color.FromRgb(220, 60, 60));

    static DeviceModelView()
    {
        BodyFill.Freeze();
        BodyStroke.Freeze();
        PopulatedFill.Freeze();
        PopulatedStroke.Freeze();
        MissingStroke.Freeze();
        LabelBrush.Freeze();
        A1HighlightStroke.Freeze();
    }

    public DeviceModelView()
    {
        // Belt-and-braces: anything that miscomputes will be clipped at the bounds.
        ClipToBounds = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var layout = Layout;
        if (layout == null || layout.Rows == 0 || layout.Columns == 0) return;

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 30 || h < 30) return;

        // ---- Layout calculation ----
        // We need to fit, inside (w × h):
        //   - axis labels on the left (row letters) and bottom (column numbers)
        //   - a body rectangle that extends 0.6 × cellPitch beyond the grid on each side
        //   - the grid itself (rows × cols cells of cellPitch × cellPitch each)
        //
        // total drawn width  = labelMargin + bodyMargin*2 + cellPitch * cols ≤ w
        // total drawn height = bodyMargin*2 + cellPitch * rows + labelMargin ≤ h
        //
        // where bodyMargin = cellPitch * 0.6.

        const double labelMargin = 28;       // axis label gutter
        const double bodyMarginRatio = 0.6;  // body rect extends this many cell pitches beyond the grid
        const double pad = 6;                // breathing space between content and the control edge

        double availW = w - labelMargin - pad;
        double availH = h - labelMargin - pad;
        if (availW <= 0 || availH <= 0) return;

        // Solve cellPitch * (cols + 2*bodyMarginRatio) ≤ availW (and same for height).
        double maxPitchW = availW / (layout.Columns + 2 * bodyMarginRatio);
        double maxPitchH = availH / (layout.Rows    + 2 * bodyMarginRatio);
        double cellPitch = Math.Min(maxPitchW, maxPitchH);
        if (cellPitch < 1) return;
        // Don't enforce a minimum — small grids in tiny windows just look small,
        // but they *fit*.

        double bodyMargin = cellPitch * bodyMarginRatio;
        double gridW = cellPitch * layout.Columns;
        double gridH = cellPitch * layout.Rows;
        double bodyW = gridW + 2 * bodyMargin;
        double bodyH = gridH + 2 * bodyMargin;

        // Center the (label-area + body) block inside the control.
        double drawnW = labelMargin + bodyW;
        double drawnH = bodyH + labelMargin;
        double left = (w - drawnW) / 2 + labelMargin;   // body left edge
        double top  = (h - drawnH) / 2;                 // body top edge

        var bodyRect = new Rect(left, top, bodyW, bodyH);
        dc.DrawRectangle(BodyFill, new Pen(BodyStroke, 2), bodyRect);

        double gridLeft = left + bodyMargin;
        double gridTop  = top  + bodyMargin;
        double ballRadius = cellPitch * 0.40;
        var typeface = new Typeface("Segoe UI");
        double labelFontSize = Math.Max(7, Math.Min(14, cellPitch * 0.45));
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Cells.
        var dashedPen = new Pen(MissingStroke, 1) { DashStyle = new DashStyle(new[] { 2.0, 2.0 }, 0) };
        dashedPen.Freeze();
        var populatedPen = new Pen(PopulatedStroke, 1);
        populatedPen.Freeze();
        var a1Pen = new Pen(A1HighlightStroke, 2);
        a1Pen.Freeze();

        foreach (var cell in layout.Cells)
        {
            double cx = gridLeft + (cell.ColumnIndex + 0.5) * cellPitch;
            double cy = gridTop  + (cell.RowIndex    + 0.5) * cellPitch;
            var center = new Point(cx, cy);

            if (cell.State == CellState.Populated)
                dc.DrawEllipse(PopulatedFill, populatedPen, center, ballRadius, ballRadius);
            else
                dc.DrawEllipse(null, dashedPen, center, ballRadius, ballRadius);

            if (cell.Label == "A1")
                dc.DrawEllipse(null, a1Pen, center, ballRadius + 3, ballRadius + 3);
        }

        // Column number labels (below body).
        for (int c = 0; c < layout.Columns; c++)
        {
            double cx = gridLeft + (c + 0.5) * cellPitch;
            var ft = new FormattedText(
                (c + 1).ToString(),
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface, labelFontSize, LabelBrush, pixelsPerDip);
            double labelY = top + bodyH + 2;
            // Don't draw text that would fall outside the control bounds.
            if (labelY + ft.Height <= h)
                dc.DrawText(ft, new Point(cx - ft.Width / 2, labelY));
        }

        // Row letter labels (left of body).
        for (int r = 0; r < layout.Rows; r++)
        {
            var anyCell = System.Linq.Enumerable.FirstOrDefault(layout.Cells, c => c.RowIndex == r);
            string letter = anyCell?.Label.TrimEnd('0','1','2','3','4','5','6','7','8','9') ?? "";
            double cy = gridTop + (r + 0.5) * cellPitch;
            var ft = new FormattedText(
                letter,
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface, labelFontSize, LabelBrush, pixelsPerDip);
            double labelX = left - ft.Width - 4;
            if (labelX >= 0)
                dc.DrawText(ft, new Point(labelX, cy - ft.Height / 2));
        }
    }
}
