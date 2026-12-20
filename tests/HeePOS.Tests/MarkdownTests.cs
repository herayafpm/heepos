using System.Linq;
using System.Windows.Documents;
using HeePOS.Infrastructure;
using Xunit;

namespace HeePOS.Tests;

public sealed class MarkdownTests
{
    private static string PlainText(Block block) => new TextRange(block.ContentStart, block.ContentEnd).Text.Trim();

    [Fact]
    public void Headings_lists_and_emphasis_are_rendered_without_markdown_marks()
    {
        var document = Markdown.ToDocument("## [1.0] - rilis\r\n\r\n- **Tebal** dan `kode`\r\n- dua\r\n\r\nPenutup 2 * 3");

        var blocks = document.Blocks.ToArray();
        Assert.Equal(3, blocks.Length);
        Assert.Equal("[1.0] - rilis", PlainText(blocks[0]));
        var items = Assert.IsType<List>(blocks[1]).ListItems.ToArray();
        Assert.Equal(2, items.Length);
        var first = Assert.IsType<Paragraph>(items[0].Blocks.FirstBlock);
        Assert.EndsWith("\tTebal dan kode", PlainText(first)); // awalan = tanda poin dari daftar
        Assert.IsType<Bold>(first.Inlines.FirstInline);
        Assert.Equal("Penutup 2 * 3", PlainText(blocks[2]));
    }
}
