using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HeePOS.Infrastructure;

/// <summary>
/// Penampil Markdown ringkas untuk dokumen bawaan (riwayat perubahan): judul,
/// daftar, paragraf, **tebal**, dan `kode`. Sintaks lain tampil sebagai teks biasa.
/// </summary>
public static partial class Markdown
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(string), typeof(Markdown), new PropertyMetadata(null, OnSourceChanged));

    public static string? GetSource(DependencyObject o) => (string?)o.GetValue(SourceProperty);

    public static void SetSource(DependencyObject o, string? value) => o.SetValue(SourceProperty, value);

    private static void OnSourceChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is FlowDocumentScrollViewer viewer)
            viewer.Document = ToDocument((string?)e.NewValue ?? "");
    }

    public static FlowDocument ToDocument(string markdown)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            PagePadding = new Thickness(10),
            TextAlignment = TextAlignment.Left
        };
        List? list = null;

        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                if (list is null)
                {
                    list = new List
                    {
                        MarkerStyle = TextMarkerStyle.Disc,
                        Margin = new Thickness(0, 4, 0, 4),
                        Padding = new Thickness(18, 0, 0, 0)
                    };
                    document.Blocks.Add(list);
                }
                list.ListItems.Add(new ListItem(Text(line[2..], new Thickness(0, 0, 0, 3))));
                continue;
            }

            list = null;
            if (line.Length == 0) continue;

            var level = line.TakeWhile(c => c == '#').Count();
            if (level > 0 && level < line.Length && line[level] == ' ')
            {
                var heading = Text(line[(level + 1)..], new Thickness(0, level == 1 ? 0 : 12, 0, 4));
                heading.FontSize = level == 1 ? 18 : level == 2 ? 15 : 13;
                heading.FontWeight = FontWeights.SemiBold;
                document.Blocks.Add(heading);
            }
            else document.Blocks.Add(Text(line, new Thickness(0, 4, 0, 4)));
        }
        return document;
    }

    private static Paragraph Text(string text, Thickness margin)
    {
        var paragraph = new Paragraph { Margin = margin };
        foreach (var part in Emphasis().Split(text))
        {
            if (part.Length > 4 && part.StartsWith("**") && part.EndsWith("**"))
                paragraph.Inlines.Add(new Bold(new Run(part[2..^2])));
            else if (part.Length > 2 && part.StartsWith('`') && part.EndsWith('`'))
                paragraph.Inlines.Add(new Run(part[1..^1]) { FontFamily = new FontFamily("Consolas") });
            else if (part.Length > 0)
                paragraph.Inlines.Add(new Run(part));
        }
        return paragraph;
    }

    [GeneratedRegex(@"(\*\*.+?\*\*|`[^`]+`)")]
    private static partial Regex Emphasis();
}
