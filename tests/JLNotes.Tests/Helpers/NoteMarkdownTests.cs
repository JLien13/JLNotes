using JLNotes.Helpers;

namespace JLNotes.Tests.Helpers;

// The one reading of a note body's markdown. Whatever it reads, nothing is dropped or
// invented: blocks give the body back line for line, and pieces give each line back.
public class NoteMarkdownTests
{
    private static string Joined(IReadOnlyList<MdBlock> blocks) =>
        string.Join("\n", blocks.SelectMany(b => b.SourceLines));

    private static string Joined(IReadOnlyList<MdSpan> spans) => string.Concat(spans.Select(s => s.Text));

    private static MdLine Line(string body) => ((MdLineBlock)NoteMarkdown.Read(body).Single()).Line;

    // A note shaped like the ones Claude writes, with every kind of line in it.
    private const string Everything = """
        ## Where it stands
        **Seen:** 2026-12-09 on the *Dev* PC, `VasoGuard 1.2.9`.

        - Not the agent. See https://example.com/x.
          - nested **bold** point
        1. First
        2) Second
        - [ ] open task
        - [X] done task
        > quoted line
        ---
        | Bars | On screen | Words |
        |---|:---:|--:|
        | 0 | The photo, `untouched` | "V10" |
        | 1 | a \| pipe | |
        ```csharp
        var x = "**not bold**"; // [[not-a-link]]
        ```
        ~~~
        tilde code
        ~~~
        Trailing line with [[2026-01-02-b|a link]] and {{picture.png}}
        """;

    [Theory]
    [InlineData("")]
    [InlineData("one line")]
    [InlineData("line one\n\nline three\n")]
    [InlineData("```\nnever closed\n# not a heading")]
    [InlineData("| only a pipe line\nno separator")]
    [InlineData("a\r\nb\r\n")]
    [InlineData(Everything)]
    public void Read_GivesTheBodyBackExactly(string body)
    {
        Assert.Equal(body, Joined(NoteMarkdown.Read(body)));
    }

    [Fact]
    public void Read_KnowsEachKindOfLine()
    {
        var kinds = NoteMarkdown.Read(Everything).Select(b => b switch
        {
            MdTable => "table",
            MdLineBlock l => l.Line.Kind.ToString(),
            _ => "?"
        }).ToList();

        Assert.Equal(
        [
            "Heading", "Text", "Text", "Bullet", "Bullet", "Numbered", "Numbered", "Task", "Task", "Quote", "Rule",
            "table", "Fence", "Code", "Fence", "Fence", "Code", "Fence", "Text"
        ], kinds);
    }

    [Fact]
    public void Line_SplitsMarksFromContent()
    {
        var heading = Line("### Third level");
        Assert.Equal((MdLineKind.Heading, 3, "### ", "Third level"), (heading.Kind, heading.Level, heading.Prefix, heading.Content));

        var nested = Line("  - nested");
        Assert.Equal((MdLineKind.Bullet, 2, "  - "), (nested.Kind, nested.Level, nested.Prefix));

        var task = Line("    - [x] done");
        Assert.Equal((MdLineKind.Task, 4, true, "done"), (task.Kind, task.Level, task.Checked, task.Content));
    }

    [Theory]
    [InlineData("#hashtag")]          // a heading needs a space
    [InlineData("**Seen:** today")]   // bold, not a list
    [InlineData("2 * 3 * 4")]
    [InlineData("not a task - [ ] mid-line")]
    [InlineData("-- dashes")]
    public void Line_OrdinaryTextStaysText(string line)
    {
        Assert.Equal(MdLineKind.Text, Line(line).Kind);
    }

    [Theory]
    [InlineData("---")]
    [InlineData("***")]
    [InlineData("- - -")]
    public void Line_Rules(string line)
    {
        Assert.Equal(MdLineKind.Rule, Line(line).Kind);
    }

    [Fact]
    public void Table_ReadsCellsAlignmentAndKeepsItsLines()
    {
        var table = NoteMarkdown.Read("| A | B | C |\n|:--|:-:|--:|\n| 1 | two \\| more | `x` |").OfType<MdTable>().Single();

        Assert.Equal(["A", "B", "C"], table.Rows[0].Cells);
        Assert.Equal(["1", "two \\| more", "`x`"], table.Rows[1].Cells);
        Assert.Equal([MdAlign.Left, MdAlign.Center, MdAlign.Right], table.Aligns);
        Assert.Equal("|:--|:-:|--:|", table.SeparatorSource);
    }

    [Fact]
    public void Table_NeedsItsSeparatorLine()
    {
        Assert.Empty(NoteMarkdown.Read("| a | b |\n| c | d |").OfType<MdTable>());
    }

    [Fact]
    public void WriteRow_KeepsATypedPipeInItsCell()
    {
        Assert.Equal("| a \\| b | c |", NoteMarkdown.WriteRow(["a | b", "c"]));
        Assert.Equal(["a \\| b", "c"], NoteMarkdown.SplitCells(NoteMarkdown.WriteRow(["a | b", "c"])));
    }

    [Theory]
    [InlineData("plain words")]
    [InlineData("**bold** and *italic* and __also__ and _this_")]
    [InlineData("`code` and ``a ` tick`` and an unclosed ` tick")]
    [InlineData("an unclosed **bold and *star")]
    [InlineData("see https://example.com/x. and www.corvascular.com")]
    [InlineData("**https://example.com/in-bold**")]
    [InlineData("[[2026-01-02-b]] and [[c|label]] and {{pic.png}} and {{companyName}}")]
    [InlineData("escaped \\*not italic\\* here")]
    [InlineData("***both***")]
    [InlineData("snake_case_name and file_name.md")]
    public void Inline_GivesTheLineBackExactly(string text)
    {
        Assert.Equal(text, Joined(NoteMarkdown.Inline(text)));
    }

    [Fact]
    public void Inline_FindsBoldItalicAndCode()
    {
        var spans = NoteMarkdown.Inline("**Seen:** the *Dev* PC, `1.2.9`");

        Assert.Contains(spans, s => s is { Kind: MdSpanKind.Text, Text: "Seen:", Bold: true });
        Assert.Contains(spans, s => s is { Kind: MdSpanKind.Text, Text: "Dev", Italic: true });
        Assert.Contains(spans, s => s is { Kind: MdSpanKind.Code, Text: "1.2.9" });
        Assert.Equal(6, spans.Count(s => s.Kind == MdSpanKind.Mark)); // ** ** * * ` `
    }

    [Theory]
    [InlineData("snake_case_name")]
    [InlineData("2 * 3 * 4")]
    [InlineData("an unclosed **bold")]
    public void Inline_NotEmphasis(string text)
    {
        Assert.DoesNotContain(NoteMarkdown.Inline(text), s => s.Bold || s.Italic);
    }

    [Fact]
    public void Inline_AWebAddressDoesNotTakeTheMarksAfterIt()
    {
        var spans = NoteMarkdown.Inline("**https://example.com/a_b**");

        Assert.Contains(spans, s => s is { Kind: MdSpanKind.Url, Text: "https://example.com/a_b", Bold: true });
    }

    [Fact]
    public void Inline_NothingIsALinkInsideCode()
    {
        var spans = NoteMarkdown.Inline("`[[not-a-link]] https://x.com` then [[real]]");

        Assert.Single(spans, s => s.Kind == MdSpanKind.NoteLink);
        Assert.DoesNotContain(spans, s => s.Kind == MdSpanKind.Url);
    }

    [Fact]
    public void BoldWrappedOverTwoLines_IsBoldOnBoth()
    {
        const string body = "**Rough1 built 12/09, in\n`C:\\out\\`:** then plain\n\nnext **paragraph";
        var lines = NoteMarkdown.Read(body).Cast<MdLineBlock>().Select(b => b.Line).ToList();

        Assert.Contains(lines[0].Pieces, s => s is { Kind: MdSpanKind.Text, Text: "Rough1 built 12/09, in", Bold: true });
        Assert.Contains(lines[1].Pieces, s => s is { Kind: MdSpanKind.Code, Text: "C:\\out\\", Bold: true });
        Assert.Contains(lines[1].Pieces, s => s is { Kind: MdSpanKind.Text, Text: " then plain", Bold: false });
        Assert.DoesNotContain(lines[3].Pieces, s => s.Bold); // a blank line ends the paragraph
        foreach (var line in lines)
            Assert.Equal(line.Content, Joined(line.Pieces));
    }

    [Fact]
    public void ListItemAndTheLinesUnderIt_AreOneParagraph()
    {
        var lines = NoteMarkdown.Read("- point with *italic\n  carried on* here\n- next").Cast<MdLineBlock>().Select(b => b.Line).ToList();

        Assert.Contains(lines[1].Pieces, s => s is { Text: "  carried on", Italic: true });
        Assert.DoesNotContain(lines[2].Pieces, s => s.Italic);
    }

    [Fact]
    public void LinkTargets_AreTheLinksDrawnAsLinks()
    {
        const string body = "See [[a]].\n`[[in-code]]`\n```\n[[in-block]]\n```\n| x | y |\n|---|---|\n| [[in-table]] | |";

        Assert.Equal(["a", "in-table"], NoteMarkdown.LinkTargets(body));
    }

    [Fact]
    public void LinkLabel_IsTheTextOrElseTheTarget()
    {
        Assert.Equal("the C note", NoteMarkdown.LinkLabel("[[2026-01-03-c|the C note]]"));
        Assert.Equal("2026-01-02-b", NoteMarkdown.LinkLabel("[[2026-01-02-b]]"));
    }
}
