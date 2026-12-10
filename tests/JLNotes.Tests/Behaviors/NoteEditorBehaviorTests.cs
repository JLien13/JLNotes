using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using JLNotes.Behaviors;
using JLNotes.Helpers;

namespace JLNotes.Tests.Behaviors;

// The note editor's wiring (RichTextBoxBehavior): a line typed in is drawn again after a
// pause, a paste goes in as plain text, and a copy carries the note's own text. The editor
// is never shown: no window is made.
public class NoteEditorBehaviorTests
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

    // Lets the editor's own timers run for a while, as the app's message loop would.
    private static void Wait(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void TypedHeadingMarks_MakeTheLineAHeading_AfterAPause()
    {
        Sta(() =>
        {
            var editor = Editor("a line\nnext");
            var line = (Paragraph)editor.Document.Blocks.FirstBlock;
            ((Run)line.Inlines.FirstInline).ContentStart.InsertTextInRun("## ");

            Wait(TimeSpan.FromMilliseconds(600));

            line = (Paragraph)editor.Document.Blocks.FirstBlock;
            Assert.Equal(FontWeights.SemiBold, line.FontWeight);
            Assert.Equal("## a line\nnext", FlowDocumentHelper.SerializeDocument(editor.Document));
        });
    }

    [Fact]
    public void Paste_OfFormattedText_GoesInAsPlainText()
    {
        Sta(() =>
        {
            var editor = Editor("x");
            var data = new DataObject();
            data.SetData(DataFormats.Rtf, @"{\rtf1\ansi Hello \b world\b0\par}");
            data.SetData(DataFormats.UnicodeText, "Hello world");
            var paste = new DataObjectPastingEventArgs(data, false, DataFormats.Rtf);

            editor.RaiseEvent(paste);

            Assert.False(paste.CommandCancelled);
            Assert.Equal(DataFormats.UnicodeText, paste.FormatToApply);
            Assert.Equal("Hello world", paste.DataObject.GetData(DataFormats.UnicodeText));
            Assert.False(paste.DataObject.GetDataPresent(DataFormats.Rtf));
        });
    }

    [Fact]
    public void Paste_OfRichTextOnly_GoesInAsItsText()
    {
        Sta(() =>
        {
            var editor = Editor("x");
            var paste = new DataObjectPastingEventArgs(
                new DataObject(DataFormats.Rtf, @"{\rtf1\ansi Only \b rich\b0\par}"), false, DataFormats.Rtf);

            editor.RaiseEvent(paste);

            Assert.Equal(DataFormats.UnicodeText, paste.FormatToApply);
            Assert.Contains("Only rich", (string)paste.DataObject.GetData(DataFormats.UnicodeText));
        });
    }

    [Fact]
    public void Copy_CarriesTheNotesOwnText()
    {
        Sta(() =>
        {
            var editor = Editor("- [x] done task\n**bold** line");
            editor.Selection.Select(editor.Document.ContentStart, editor.Document.ContentEnd);
            var data = new DataObject(DataFormats.UnicodeText, "what WPF would copy");

            editor.RaiseEvent(new DataObjectCopyingEventArgs(data, false));

            Assert.Equal("- [x] done task\n**bold** line", data.GetData(DataFormats.UnicodeText));
        });
    }
}
