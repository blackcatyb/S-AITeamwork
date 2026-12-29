using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AITeam.Services;

namespace AITeam.Views;

/// <summary>
/// Hiện câu trả lời của AI bằng thành phần WPF. Khi chữ về dần, chỉ vẽ lại các đoạn thay đổi.
/// Mỗi MdBlock ứng với đúng một Block của tài liệu.
/// </summary>
public sealed class MarkdownView : RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MarkdownView),
        new PropertyMetadata("", (view, _) => ((MarkdownView)view).Update()));

    private static readonly FontFamily CodeFont = new("Consolas");
    private List<MdBlock> _shown = [];

    public MarkdownView()
    {
        IsReadOnly = true;
        IsUndoEnabled = false;
        IsDocumentEnabled = true; // để nút Sao chép bấm được
        Document = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 14 };
        Document.SetResourceReference(FlowDocument.ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private void Update()
    {
        var next = Markdown.Parse(Text ?? "");
        var same = 0;
        while (same < next.Count && same < _shown.Count && next[same] == _shown[same]) same++;
        while (Document.Blocks.Count > same) Document.Blocks.Remove(Document.Blocks.LastBlock);
        foreach (var block in next.Skip(same)) Document.Blocks.Add(Draw(block));
        _shown = next;
    }

    private static Block Draw(MdBlock block) => block.Kind switch
    {
        MdKind.Code => DrawCode(block),
        MdKind.Table => DrawTable(block),
        MdKind.Image => DrawImage(block),
        MdKind.Heading => DrawText(block.Text, new Thickness(0, 10, 0, 4), block.Level <= 2 ? 17 : 15, bold: true),
        MdKind.ListItem => DrawItem(block),
        _ => DrawText(block.Text, new Thickness(0, 4, 0, 4))
    };

    private static Block DrawImage(MdBlock block)
    {
        using var source = typeof(MarkdownView).Assembly.GetManifestResourceStream("images/" + block.Marker);
        if (source is null) return DrawText(block.Text, new Thickness(0, 4, 0, 4));
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.StreamSource = source;
        picture.EndInit();
        var image = new Image { Source = picture, MaxWidth = Math.Min(picture.PixelWidth, 600), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        var open = new Button { Content = image, Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand, ToolTip = T("Bấm để xem ảnh to") };
        AutomationProperties.SetName(open, T($"Xem ảnh to: {block.Text}"));
        open.Click += (_, _) => new ImageWindow(block.Text, picture) { Owner = Window.GetWindow(open) }.ShowDialog();
        return new BlockUIContainer(open) { Margin = new Thickness(4, 8, 0, 8) };
    }

    private static Paragraph DrawText(string text, Thickness margin, double size = 14, bool bold = false)
    {
        var paragraph = new Paragraph { Margin = margin, FontSize = size };
        if (bold) paragraph.FontWeight = FontWeights.SemiBold;
        paragraph.Inlines.AddRange(DrawSpans(text));
        return paragraph;
    }

    private static Paragraph DrawItem(MdBlock block)
    {
        var paragraph = new Paragraph(new Run(block.Marker + "  ")) { Margin = new Thickness(20 + 18 * block.Level, 2, 0, 2), TextIndent = -16 };
        paragraph.Inlines.AddRange(DrawSpans(block.Text));
        return paragraph;
    }

    private static IEnumerable<Inline> DrawSpans(string text)
    {
        foreach (var span in Markdown.Spans(text))
        {
            var run = new Run(span.Text);
            if (span.Bold) run.FontWeight = FontWeights.SemiBold;
            if (span.Code)
            {
                run.FontFamily = CodeFont;
                run.SetResourceReference(TextElement.BackgroundProperty, "ControlFillColorSecondaryBrush");
            }
            yield return run;
        }
    }

    private static BlockUIContainer DrawCode(MdBlock block)
    {
        var copy = new Button { Content = T("Sao chép"), FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(block.Text);
                copy.Content = T("Đã sao chép");
            }
            catch (COMException) { copy.Content = T("Chưa sao chép được, bấm lại"); } // ứng dụng khác đang giữ bộ nhớ tạm
        };
        var label = new TextBlock { Text = block.Marker, FontSize = 12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        header.Children.Add(label);

        var code = new TextBlock { Text = block.Text, FontFamily = CodeFont, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        var box = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 10),
            Child = new StackPanel { Children = { header, code } }
        };
        box.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
        return new BlockUIContainer(box) { Margin = new Thickness(0, 6, 0, 6) };
    }

    private static Table DrawTable(MdBlock block)
    {
        var rows = Markdown.Rows(block);
        var columns = rows.Max(r => r.Length);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 6, 0, 6) };
        for (var i = 0; i < columns; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        foreach (var (row, index) in rows.Select((r, i) => (r, i)))
        {
            var line = new TableRow();
            foreach (var text in row)
            {
                var cell = new TableCell(DrawText(text, new Thickness(0), bold: index == 0))
                {
                    Padding = new Thickness(8, 5, 8, 5),
                    BorderThickness = new Thickness(0, 0, 0, 1)
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "ControlStrongStrokeColorDefaultBrush");
                line.Cells.Add(cell);
            }
            group.Rows.Add(line);
        }
        table.RowGroups.Add(group);
        return table;
    }
}
