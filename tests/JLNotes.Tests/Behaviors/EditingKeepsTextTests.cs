using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using JLNotes.Behaviors;
using JLNotes.Helpers;

namespace JLNotes.Tests.Behaviors;

// Editing a formatted note the ways a person does (Enter mid-line, undo, Ctrl+B, cutting
// table cells) never loses or changes text, and the look follows what the body says.
// Found by an independent review of the formatted-notes change; each case once failed.
// The editor is never shown: no window is made.
public class EditingKeepsTextTests
{
    private const string AttachDir = @"C:\nonexistent-attachments";

    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    private static RichTextBox Editor(string body)
    {
        var editor = new RichTextBox();
        RichTextBoxBehavior.SetDocument(editor, FlowDocumentHelper.BuildDocument(body, AttachDir));
        return editor;
    }

    private static string Text(RichTextBox editor) => FlowDocumentHelper.SerializeDocument(editor.Document);

    private static Paragraph Line(RichTextBox editor, int index) => (Paragraph)editor.Document.Blocks.ElementAt(index);

    // Lets the editor's own timers run for a while, as the app's message loop would.
    private static void Wait(int milliseconds = 600)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Everything the editor holds, look included, as WPF writes it.</summary>
    private static string Snapshot(RichTextBox editor)
    {
        using var stream = new System.IO.MemoryStream();
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Xaml);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The place <paramref name="offset"/> characters into a line's text.</summary>
    private static TextPointer At(Paragraph line, int offset)
    {
        var position = line.ContentStart;
        for (var moved = 0; moved < offset;)
        {
            var next = position.GetNextInsertionPosition(LogicalDirection.Forward)!;
            if (new TextRange(position, next).Text.Length > 0) moved++;
            position = next;
        }
        return position;
    }

    [Theory]
    [InlineData("```\nvar total = 1;\n```", 1, 3, "```\nvar\n total = 1;\n```")]
    [InlineData("> a quoted line", 0, 5, "> a q\nuoted line")]
    [InlineData("-----\nnext", 0, 2, "--\n---\nnext")]
    [InlineData("```js\ncode\n```", 0, 3, "```\njs\ncode\n```")]
    [InlineData("## Heading here", 0, 6, "## Hea\nding here")]
    public void EnterMidLine_ThenAPause_KeepsAllTheText(string body, int line, int offset, string expected)
    {
        Sta(() =>
        {
            var editor = Editor(body);
            editor.CaretPosition = At(Line(editor, line), offset);
            // What Enter does: split the line where the caret is.
            editor.CaretPosition = editor.CaretPosition.InsertParagraphBreak();

            Wait();

            Assert.Equal(expected, Text(editor));
        });
    }

    [Fact]
    public void LineTypedAfterACodeBlock_IsNotCode()
    {
        Sta(() =>
        {
            var editor = Editor("```\ncode\n```\nafter");
            editor.CaretPosition = Line(editor, 2).ContentEnd;
            // What Enter does: split the line where the caret is.
            editor.CaretPosition = editor.CaretPosition.InsertParagraphBreak();
            editor.CaretPosition.InsertTextInRun("## typed");

            Wait();

            Assert.Equal("```\ncode\n```\n## typed\nafter", Text(editor));
            Assert.Equal(FontWeights.SemiBold, Line(editor, 3).FontWeight);
            Assert.NotEqual("Consolas", Line(editor, 3).FontFamily.Source);
        });
    }

    [Fact]
    public void FenceTypedOnALine_MakesTheLinesAfterItCode()
    {
        Sta(() =>
        {
            var editor = Editor("start\n## not code yet");
            ((Run)Line(editor, 0).Inlines.FirstInline).Text = "```";

            Wait();

            Assert.Equal("```\n## not code yet", Text(editor));
            Assert.Equal("Consolas", Line(editor, 1).FontFamily.Source);
        });
    }

    [Theory]
    [InlineData("hello world", 6, 11, "**", "hello **world**")]
    [InlineData("hello **world**", 8, 13, "**", "hello world")]
    [InlineData("hello **world**", 8, 13, "*", "hello ***world***")]
    [InlineData("hello ***world***", 9, 14, "**", "hello *world*")]
    [InlineData("hello world", 6, 6, "*", "hello **world")]
    public void BoldAndItalicKeys_TypeTheMarks(string body, int from, int to, string marks, string expected)
    {
        Sta(() =>
        {
            var editor = Editor(body);
            editor.Selection.Select(At(Line(editor, 0), from), At(Line(editor, 0), to));

            (marks == "**" ? EditingCommands.ToggleBold : EditingCommands.ToggleItalic).Execute(null, editor);

            Assert.Equal(expected, Text(editor));
        });
    }

    [Fact]
    public void FormattingKeysThatCouldNotBeSaved_DoNothing()
    {
        Sta(() =>
        {
            var editor = Editor("hello world");
            editor.Selection.Select(Line(editor, 0).ContentStart, Line(editor, 0).ContentEnd);
            var before = Snapshot(editor);

            foreach (var command in new[]
                     {
                         EditingCommands.ToggleUnderline, EditingCommands.AlignCenter, EditingCommands.AlignRight,
                         EditingCommands.AlignJustify, EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize,
                         EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering, EditingCommands.IncreaseIndentation,
                         EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript
                     })
                command.Execute(null, editor);

            Assert.Equal(before, Snapshot(editor));
            Assert.Equal("hello world", Text(editor));
        });
    }

    [Fact]
    public void CopyOfCellsInARow_IsOnlyThoseCells()
    {
        Sta(() =>
        {
            var doc = FlowDocumentHelper.BuildDocument("| 1 | 2 | 3 |\n|---|---|---|\n| a | b | c |", AttachDir);
            var rows = ((Table)doc.Blocks.Single()).RowGroups[0].Rows;

            var text = FlowDocumentHelper.SerializeRange(doc, rows[1].Cells[1].ContentStart, rows[1].Cells[2].ContentEnd);

            Assert.Equal("| b | c |", text);
        });
    }

    [Fact]
    public void PasteIntoATableCell_StaysOnItsLine()
    {
        Sta(() =>
        {
            var editor = Editor("| A | B |\n|---|---|\n| 1 | 2 |");
            var cell = (Paragraph)((Table)editor.Document.Blocks.Single()).RowGroups[0].Rows[1].Cells[0].Blocks.FirstBlock;
            editor.CaretPosition = cell.ContentEnd;
            var paste = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "x\ny"), false, DataFormats.UnicodeText);

            editor.RaiseEvent(paste);

            Assert.Equal("x y", paste.DataObject.GetData(DataFormats.UnicodeText));
            Assert.True(FlowDocumentHelper.IsInTableCell(cell.ContentStart));
        });
    }

    [Fact]
    public void EditingTheSecondLineOfAWrappedBold_KeepsItBold()
    {
        Sta(() =>
        {
            var editor = Editor("**bold starts\nand ends** here");
            var second = Line(editor, 1);
            ((Run)second.Inlines.FirstInline).ContentStart.InsertTextInRun("still ");

            Wait();

            Assert.Equal("**bold starts\nstill and ends** here", Text(editor));
            var runs = Line(editor, 1).Inlines.OfType<Run>().ToList();
            Assert.Equal(FontWeights.Bold, runs.First(r => r.Text.StartsWith("still")).FontWeight);
        });
    }
}
