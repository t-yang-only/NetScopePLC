using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static NetScopePLC.InventoryTopology;

namespace NetScopePLC;

internal static class TopologyDrawing
{
    private static readonly Typeface Normal = new("Microsoft YaHei UI");
    private static readonly Typeface Bold = new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static SolidColorBrush Color(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush Canvas = Color("#F1F6F6"), Ink = Color("#183852"), Muted = Color("#50677C"),
        Green = Color("#077965"), Amber = Color("#A3530C"), Pale = Color("#E2F3EE"), Warn = Color("#FFF1DB"),
        Line = Color("#D1E0E2"), Teal = Color("#429B90"), Navy = Color("#1C435E");

    private static void Label(DrawingContext dc, string value, int x, int y, int size, Brush ink, int width, bool bold = false)
    {
        var text = new FormattedText(value.Replace('\r', ' ').Replace('\n', ' '), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, bold ? Bold : Normal, size, ink, 1)
            { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(text, new Point(x, y));
    }

    public static DrawingImage Draw(Diagram map)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Canvas, null, new Rect(0, 0, map.Width, map.Height));
            Label(dc, "区域网络拓扑", 24, 15, 20, Ink, 184, true);
            Label(dc, $"台账快照   /   {map.Groups.Count} 个区域     {map.Nodes.Count} 条设备记录     {map.Lines} 条上联",
                24, 46, 12, Muted, 400);
            Label(dc, "连线仅表示台账记录的上联关系", map.Width - 240, 20, 13, Green, 220, true);
            Label(dc, $"待核对 {map.Issues} 条    ·    上联已筛除 {map.Hidden} 条", map.Width - 240, 45, 12, Muted, 220);
            var boxPen = new Pen(Line, 1);
            foreach (var group in map.Groups)
            {
                dc.DrawRoundedRectangle(Brushes.White, boxPen, new Rect(16, group.Y, map.Width - 32, group.Height), 12, 12);
                dc.DrawRoundedRectangle(Green, null, new Rect(40, group.Y + 17, 4, 16), 2, 2);
                Label(dc, group.Label, 54, group.Y + 13, 15, Ink, map.Width - 176, true);
                Label(dc, $"{group.Count} 条记录", map.Width - 110, group.Y + 16, 12, Muted, 90);
            }

            var wire = new Pen(Teal, 2);
            foreach (var parent in map.Nodes.Where(n => n.Children.Count > 0))
            {
                int x = parent.X + CardWidth, mid = parent.Y + CardHeight / 2, branch = x + (StepX - CardWidth) / 2;
                dc.DrawLine(wire, new Point(x, mid), new Point(branch, mid));
                dc.DrawLine(wire, new Point(branch, parent.Children[0].Y + CardHeight / 2),
                    new Point(branch, parent.Children[^1].Y + CardHeight / 2));
                foreach (var child in parent.Children)
                {
                    int y = child.Y + CardHeight / 2;
                    dc.DrawLine(wire, new Point(branch, y), new Point(child.X, y));
                    dc.DrawEllipse(Teal, null, new Point(child.X, y), 3.5, 3.5);
                }
            }

            foreach (var n in map.Nodes)
            {
                var row = n.Row;
                bool issue = n.Note.Length > 0 && !n.HiddenParent;
                bool hub = n.Children.Count > 0;
                var accent = issue ? Amber : hub ? Green : Navy;
                dc.DrawRoundedRectangle(issue ? Warn : hub ? Pale : Canvas, boxPen, new Rect(n.X, n.Y, CardWidth, CardHeight), 8, 8);
                dc.DrawRoundedRectangle(accent, null, new Rect(n.X + 12, n.Y + 13, 7, 14), 2, 2);
                Label(dc, row.Name == "—" ? row.Address : row.Name, n.X + 27, n.Y + 8, 15, Ink, CardWidth - 36, true);
                Label(dc, row.Address, n.X + 12, n.Y + 32, 13, accent, 119, true);
                Label(dc, row.Status, n.X + 136, n.Y + 32, 12, Muted, 72);
                Label(dc, row.Kind, n.X + 12, n.Y + 51, 12, Muted, 192);
                Label(dc, n.Note.Length > 0 ? n.Note + "  " + row.Upstream : $"网段  {row.Subnet}",
                    n.X + 12, n.Y + 69, 11, issue ? Amber : Muted, 194, issue);
            }
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    public static void Export(DrawingImage image, string file)
    {
        // 独立于屏幕缩放比例。限制位图内存开销，避免大图导出挤占 UI 内存。
        double scale = Math.Min(2, Math.Min(12288 / Math.Max(image.Width, image.Height),
            Math.Sqrt(20000000 / (image.Width * image.Height))));
        if (scale < 0.65)
            throw new InvalidOperationException("图幅过大，请先按区域、网段或名称筛选后导出。");
        int width = (int)Math.Ceiling(image.Width * scale), height = (int)Math.Ceiling(image.Height * scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect(0, 0, width, height));
        var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        pixels.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(pixels));
        using var stream = File.Create(file);
        png.Save(stream);
    }
}
