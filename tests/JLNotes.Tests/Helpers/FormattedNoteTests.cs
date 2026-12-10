using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using JLNotes.Helpers;

namespace JLNotes.Tests.Helpers;

// A note is drawn formatted, every character kept, and reads back exactly as written.
// What gets into the editor some other way (a line break, a pasted list, typing in a
// table cell) reads back as markdown, never dropped.
public class FormattedNoteTests
{
    private const string AttachDir = @"C:\nonexistent-attachments";

    // Controls in a document need STA; xUnit runs MTA.
    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    private static FlowDocument Build(string body) => FlowDocumentHelper.BuildDocument(body, AttachDir);

    private static string RoundTrip(string body) => FlowDocumentHelper.SerializeDocument(Build(body));

    private static Paragraph ParagraphAt(FlowDocument doc, int index) => (Paragraph)doc.Blocks.ElementAt(index);

    private static IEnumerable<Run> RunsOf(Paragraph p) => RunsIn(p.Inlines);

    private static IEnumerable<Run> RunsIn(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Run run) yield return run;
            else if (inline is Span span)
                foreach (var inner in RunsIn(span.Inlines))
                    yield return inner;
        }
    }

    // A document shown in an editor that carries a theme: test colors for the theme keys a
    // note uses, so a test can see a look follows the theme rather than a fixed color.
    private static readonly Color Muted = Colors.Red, CodeTint = Colors.Green;

    private static FlowDocument Themed(FlowDocument doc)
    {
        var host = new RichTextBox();
        host.Resources["TextMutedBrush"] = new SolidColorBrush(Muted);
        host.Resources["CodeBackgroundBrush"] = new SolidColorBrush(CodeTint);
        host.Document = doc;
        return doc;
    }

    private static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;

    private const string ClaudeNote = """
        ## Where it stands
        **Seen:** 2026-12-09 on the *Dev* PC, `VasoGuard 1.2.9`. See https://example.com/x.

        - Not the agent.
          - nested **bold** point
        1. First
        - [ ] open task
        - [X] done task
        > quoted line
        ---
        | Bars | On screen | Words |
        |---|:---:|--:|
        | 0 | The photo, `untouched` | "V10" |
        | 1 | a \| pipe |
        ```
        var x = "**not bold**";
        ```
        Last line
        """;

    [Fact]
    public void ANoteOfEveryKind_ReadsBackExactly()
    {
        Sta(() => Assert.Equal(ClaudeNote, RoundTrip(ClaudeNote)));
    }

    [Fact]
    public void Heading_IsLargerAndBold_WithItsMarksFaint()
    {
        Sta(() =>
        {
            var heading = ParagraphAt(Themed(Build("## Where it stands\nbody")), 0);

            Assert.True(heading.FontSize > ParagraphAt(Build("## x\nbody"), 1).FontSize);
            Assert.Equal(FontWeights.SemiBold, heading.FontWeight);
            var marks = RunsOf(heading).First();
            Assert.Equal("## ", marks.Text);
            Assert.Equal(Muted, ColorOf(marks.Foreground));
        });
    }

    [Fact]
    public void BoldItalicAndCode_AreDrawn()
    {
        Sta(() =>
        {
            var runs = RunsOf(ParagraphAt(Themed(Build("**Seen:** the *Dev* PC `1.2.9`")), 0)).ToList();

            Assert.Equal(FontWeights.Bold, runs.Single(r => r.Text == "Seen:").FontWeight);
            Assert.Equal(FontStyles.Italic, runs.Single(r => r.Text == "Dev").FontStyle);
            var code = runs.Single(r => r.Text == "1.2.9");
            Assert.Equal("Consolas", code.FontFamily.Source);
            Assert.Equal(CodeTint, ColorOf(code.Background));
        });
    }

    [Fact]
    public void ListLine_HangsUnderItsText()
    {
        Sta(() =>
        {
            var item = ParagraphAt(Build("- a long point that wraps"), 0);

            Assert.True(item.Margin.Left > 0);
            Assert.Equal(-item.Margin.Left, item.TextIndent);
        });
    }

    [Fact]
    public void CodeBlock_IsNotFormattedInside()
    {
        Sta(() =>
        {
            var doc = Build("```\n**not bold** [[nope]]\n```");
            var code = ParagraphAt(doc, 1);

            Assert.Equal("**not bold** [[nope]]", Assert.Single(RunsOf(code)).Text);
            Assert.Equal("Consolas", code.FontFamily.Source);
        });
    }

    [Fact]
    public void Table_IsARealTable()
    {
        Sta(() =>
        {
            var table = Assert.IsType<Table>(Build("| A | B |\n|---|---|\n| 1 | **2** |").Blocks.Single());
            var rows = table.RowGroups.Single().Rows;

            Assert.Equal(2, rows.Count);
            Assert.Equal(2, table.Columns.Count);
            Assert.Equal(FontWeights.SemiBold, rows[0].Cells[0].FontWeight);
            Assert.Contains(RunsOf((Paragraph)rows[1].Cells[1].Blocks.Single()), r => r.Text == "2" && r.FontWeight == FontWeights.Bold);
        });
    }

    [Fact]
    public void Table_AnEditedCellRewritesOnlyItsRow()
    {
        Sta(() =>
        {
            const string body = "|A|B|\n|---|---|\n|1|2|\n|3|4|";
            var doc = Build(body);
            var row = ((Table)doc.Blocks.Single()).RowGroups.Single().Rows[2];
            var cell = (Paragraph)row.Cells[1].Blocks.Single();
            cell.Inlines.Clear();
            cell.Inlines.Add(new Run("4 | 5"));

            Assert.Equal("|A|B|\n|---|---|\n|1|2|\n| 3 | 4 \\| 5 |", FlowDocumentHelper.SerializeDocument(doc));
        });
    }

    [Fact]
    public void Table_AShortRowGetsNoExtraCellsUnlessTyped()
    {
        Sta(() =>
        {
            const string body = "| A | B | C |\n|---|---|---|\n| 1 |";
            var doc = Build(body);
            Assert.Equal(body, FlowDocumentHelper.SerializeDocument(doc));

            var row = ((Table)doc.Blocks.Single()).RowGroups.Single().Rows[1];
            ((Paragraph)row.Cells[0].Blocks.Single()).Inlines.Add(new Run("0"));
            Assert.EndsWith("\n| 10 |", FlowDocumentHelper.SerializeDocument(doc));
        });
    }

    [Fact]
    public void TaskBox_KeepsItsMarksAsWritten()
    {
        Sta(() =>
        {
            Assert.Equal("  - [X] done", RoundTrip("  - [X] done"));
            Assert.Equal("- [ ]no space", RoundTrip("- [ ]no space"));

            var doc = Build("- [X] done");
            var box = (CheckBox)((InlineUIContainer)ParagraphAt(doc, 0).Inlines.First()).Child;
            box.IsChecked = false;
            Assert.Equal("- [ ] done", FlowDocumentHelper.SerializeDocument(doc));
        });
    }

    [Fact]
    public void LineBreak_ReadsBackAsANewLine()
    {
        Sta(() =>
        {
            // Shift+Enter puts a line break inside a line; it once joined the two lines.
            var doc = Build("line one");
            var line = ParagraphAt(doc, 0);
            line.Inlines.Add(new LineBreak());
            line.Inlines.Add(new Run("line two"));

            Assert.Equal("line one\nline two", FlowDocumentHelper.SerializeDocument(doc));
        });
    }

    [Fact]
    public void AListThatGotIn_ReadsBackAsMarkdown()
    {
        Sta(() =>
        {
            // A list pasted from Word showed, then was dropped on save.
            var doc = Build("Before");
            var list = new List { MarkerStyle = TextMarkerStyle.Disc };
            list.ListItems.Add(new ListItem(new Paragraph(new Run("First"))));
            var second = new ListItem(new Paragraph(new Run("Second")));
            var nested = new List { MarkerStyle = TextMarkerStyle.Decimal };
            nested.ListItems.Add(new ListItem(new Paragraph(new Run("Inner"))));
            second.Blocks.Add(nested);
            list.ListItems.Add(second);
            doc.Blocks.Add(list);
            doc.Blocks.Add(new Section(new Paragraph(new Run("After"))));

            Assert.Equal("Before\n- First\n- Second\n  1. Inner\nAfter", FlowDocumentHelper.SerializeDocument(doc));
        });
    }

    [Fact]
    public void RichTextFromWord_ReadsBackWithItsList()
    {
        Sta(() =>
        {
            // The same converter a paste uses, fed Word's bulleted list.
            const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Calibri;}{\f1 Symbol;}}{\*\listtable{\list\listtemplateid1{\listlevel\levelnfc23{\leveltext\'01\u8226 ?;}{\levelnumbers;}\f1\fi-360\li720}\listid1}}{\*\listoverridetable{\listoverride\listid1\ls1}}\pard\f0 Before\par\pard{\listtext\f1\u8226\tab}\ls1\ilvl0\fi-360\li720 First bullet\par{\listtext\f1\u8226\tab}\ls1\ilvl0\fi-360\li720 Second bullet\par\pard After\par}";
            var doc = new FlowDocument();
            new TextRange(doc.ContentStart, doc.ContentEnd).Load(new MemoryStream(Encoding.ASCII.GetBytes(rtf)), DataFormats.Rtf);

            var text = FlowDocumentHelper.SerializeDocument(doc);
            Assert.Contains("First bullet", text);
            Assert.Contains("Second bullet", text);
        });
    }

    [Fact]
    public void TypedLine_IsDrawnAgain_TextAndCaretKept()
    {
        Sta(() =>
        {
            var editor = new RichTextBox { Document = Build("plain\nnext") };
            var line = ParagraphAt(editor.Document, 0);
            line.Inlines.Clear();
            line.Inlines.Add(new Run("## now a heading"));
            editor.CaretPosition = ((Run)line.Inlines.First()).ContentStart.GetPositionAtOffset(5)!;

            FlowDocumentHelper.RedrawChangedLines(editor);

            var redrawn = ParagraphAt(editor.Document, 0);
            Assert.Equal(FontWeights.SemiBold, redrawn.FontWeight);
            Assert.Equal("## now a heading\nnext", FlowDocumentHelper.SerializeDocument(editor.Document));
            var before = new TextRange(redrawn.ContentStart, editor.CaretPosition).Text;
            Assert.Equal("## no", before);
        });
    }

    [Fact]
    public void LineSplitOffAHeading_BecomesPlainText()
    {
        Sta(() =>
        {
            var editor = new RichTextBox { Document = Build("## Heading") };
            // What Enter at the end of the heading does: a new paragraph with the heading's look.
            var split = new Paragraph(new Run("typed after")) { FontSize = 16, FontWeight = FontWeights.SemiBold };
            editor.Document.Blocks.Add(split);

            FlowDocumentHelper.RedrawChangedLines(editor);

            Assert.Equal(FontWeights.Normal, ParagraphAt(editor.Document, 1).FontWeight);
            Assert.Equal("## Heading\ntyped after", FlowDocumentHelper.SerializeDocument(editor.Document));
        });
    }

    [Fact]
    public void NewLineInsideACodeBlock_StaysCode()
    {
        Sta(() =>
        {
            var editor = new RichTextBox { Document = Build("```\ncode\n```") };
            editor.Document.Blocks.InsertAfter(ParagraphAt(editor.Document, 1), new Paragraph(new Run("# more code")));

            FlowDocumentHelper.RedrawChangedLines(editor);

            var added = ParagraphAt(editor.Document, 2);
            Assert.Equal("Consolas", added.FontFamily.Source);
            Assert.NotEqual(FontWeights.SemiBold, added.FontWeight);
        });
    }

    [Fact]
    public void Copy_GivesTheNotesOwnText()
    {
        Sta(() =>
        {
            var doc = Build("- [ ] task one\nsecond **line**\n| A | B |\n|---|---|\n| part-123 | x |");
            Assert.Equal("- [ ] task one\nsecond **line**\n| A | B |\n|---|---|\n| part-123 | x |",
                FlowDocumentHelper.SerializeRange(doc, doc.ContentStart, doc.ContentEnd));

            // Inside one table cell: that cell's text, not the row.
            var cell = (Paragraph)((Table)doc.Blocks.ElementAt(2)).RowGroups.Single().Rows[1].Cells[0].Blocks.Single();
            Assert.Equal("part-123", FlowDocumentHelper.SerializeRange(doc, cell.ContentStart, cell.ContentEnd));

            // Part of a line.
            var second = ParagraphAt(doc, 1);
            var start = ((Run)second.Inlines.First()).ContentStart.GetPositionAtOffset(2)!;
            Assert.Equal("cond **line**", FlowDocumentHelper.SerializeRange(doc, start, second.ContentEnd));
        });
    }

    [Fact]
    public void WholeNote_SavesAsRichText_WithoutError()
    {
        Sta(() =>
        {
            // Copying hands the selection to WPF's own writers; nothing drawn may stop them.
            var doc = Build(ClaudeNote);
            var range = new TextRange(doc.ContentStart, doc.ContentEnd);
            foreach (var format in new[] { DataFormats.Xaml, DataFormats.XamlPackage, DataFormats.Rtf })
            {
                using var stream = new MemoryStream();
                range.Save(stream, format);
                Assert.True(stream.Length > 0);
            }
        });
    }

    [Fact]
    public void EveryRealNoteShape_RoundTrips()
    {
        Sta(() =>
        {
            foreach (var body in new[]
            {
                "", "\n", "x\n", "   indented\n\ttabbed", "* star bullet\n+ plus bullet\n10) ten",
                "#\n# \n####### seven", "> > nested quote", "| a |\n|---|", "|a|b|\n|-|-|\n|1|2|\n\nafter",
                "{{companyName}} and {{{path}} and [[ ]]", "**unclosed and `unclosed", "```js\nno close",
                "a line with trailing spaces   ", "\\*escaped\\* \\[[x]]", "**bold wrapped\nover two** lines\n- item *with\n  more* text",
            })
                Assert.Equal(body, RoundTrip(body));
        });
    }
}
