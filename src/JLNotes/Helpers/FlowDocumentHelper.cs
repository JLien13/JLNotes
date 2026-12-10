using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JLNotes.Helpers;

/// <summary>
/// Draws a note body in the editor and reads it back. The body's markdown is read by
/// NoteMarkdown and drawn as formatted text with every character kept: the marks
/// (##, **, `) stay in the text, drawn faint, so the note is edited in place and reads
/// back exactly as written. A table is drawn as a real table whose cells are edited in
/// place; a row nobody changed is written back exactly as it was.
/// </summary>
public static class FlowDocumentHelper
{
    // Theme resource keys (defined in Resources/Colors.xaml and LightColors.xaml).
    // Referenced dynamically so note bodies follow the active theme; hardcoded
    // dark-theme hex values were unreadable on the light theme.
    private const string TextPrimaryBrushKey = "TextPrimaryBrush";
    private const string TextSecondaryBrushKey = "TextSecondaryBrush";
    private const string AccentBlueBrushKey = "AccentBlueBrush";
    private const string BorderSubtleBrushKey = "BorderSubtleBrush";
    private const string TextMutedBrushKey = "TextMutedBrush";
    private const string CodeBackgroundBrushKey = "CodeBackgroundBrush";

    private static readonly FontFamily BodyFont = new("Segoe UI");
    private static readonly FontFamily CodeFont = new("Consolas");
    private const double BodyFontSize = 12;
    private static readonly double[] HeadingFontSizes = [18, 16, 14, 13, 12, 12];

    // The one list of picture types, in the order the Add Images picker shows them.
    // Nothing else names them: a note takes in only these (drop, paste, the picker),
    // shows them as thumbnails, and Word export embeds them as pictures.
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];

    /// <summary>Single source of truth for which files count as images: what a note
    /// takes in, what shows as an inline thumbnail, and what Word export embeds.</summary>
    public static bool IsImageFile(string filename) =>
        ImageExtensions.Contains(Path.GetExtension(filename), StringComparer.OrdinalIgnoreCase);

    /// <summary>The Add Images picker's file filter, built from the same list, so the
    /// picker never offers a file the note would then refuse.</summary>
    public static string ImagePickerFilter =>
        "Images|" + string.Join(";", ImageExtensions.Select(ext => "*" + ext));

    /// <summary>The one rule for what {{x}} means: an attachment only if file x is in
    /// the note's folder. Anything else, like the template text {{companyName}}, is
    /// ordinary text.</summary>
    internal static bool IsAttachment(string token, string attachmentsDir) =>
        token == Path.GetFileName(token) && File.Exists(Path.Combine(attachmentsDir, token));

    // Display cap for inline thumbnails (DIP); decode at up to 3x for hi-DPI crispness.
    private const double ThumbMaxWidth = 300;
    private const double ThumbMaxHeight = 220;
    private const int ThumbDecodeWidth = 900;

    /// <summary>What a document was drawn with, kept on it so a line typed in later is
    /// drawn with the same pictures and links.</summary>
    private sealed record DrawContext(string AttachmentsDir, Services.NoteIndex? Links);

    /// <summary>What a paragraph was drawn from, kept on it: its text and its look
    /// (<see cref="LookOf"/>). A paragraph whose text or look no longer matches what the
    /// body says is drawn again.</summary>
    private sealed record DrawnLine(string Text, string Look);

    private const string CellLook = "cell";

    // ----- Looks -----
    // Every look that follows the theme is a shared style, never a theme value set on the
    // text itself. When Enter splits a line, WPF gives the new line a copy of the old one's
    // own values, and a copied theme reference throws once anything clears it. A style is
    // copied safely, and the line is drawn fresh anyway.

    private static Style StyleOf<T>(params (DependencyProperty Property, object Value)[] setters)
    {
        var style = new Style(typeof(T));
        foreach (var (property, value) in setters)
            style.Setters.Add(new Setter(property, value));
        style.Seal();
        return style;
    }

    private static DynamicResourceExtension Theme(string key) => new(key);

    /// <summary>Markdown marks (##, **, `, the &gt; of a quote): faint.</summary>
    private static readonly Style MarkStyle = StyleOf<Run>(
        (TextElement.ForegroundProperty, Theme(TextMutedBrushKey)),
        (TextElement.FontWeightProperty, FontWeights.Normal),
        (TextElement.FontStyleProperty, FontStyles.Normal));

    /// <summary>A list line's bullet or number.</summary>
    private static readonly Style ListMarkerStyle = StyleOf<Run>(
        (TextElement.ForegroundProperty, Theme(AccentBlueBrushKey)));

    private static readonly Style CodeStyle = StyleOf<Run>(
        (TextElement.FontFamilyProperty, CodeFont),
        (TextElement.BackgroundProperty, Theme(CodeBackgroundBrushKey)));

    private static readonly Style CodeLineStyle = StyleOf<Paragraph>(
        (TextElement.FontFamilyProperty, CodeFont),
        (TextElement.BackgroundProperty, Theme(CodeBackgroundBrushKey)),
        (Block.PaddingProperty, new Thickness(6, 0, 6, 0)));

    private static readonly Style QuoteStyle = StyleOf<Paragraph>(
        (TextElement.ForegroundProperty, Theme(TextSecondaryBrushKey)),
        (Block.BorderBrushProperty, Theme(BorderSubtleBrushKey)),
        (Block.BorderThicknessProperty, new Thickness(2, 0, 0, 0)),
        (Block.PaddingProperty, new Thickness(8, 0, 0, 0)));

    private static readonly Style RuleStyle = StyleOf<Paragraph>(
        (Block.BorderBrushProperty, Theme(BorderSubtleBrushKey)),
        (Block.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));

    private static readonly Style LinkStyle = StyleOf<Hyperlink>(
        (TextElement.ForegroundProperty, Theme(AccentBlueBrushKey)));

    /// <summary>A [[link]] to a note that does not exist.</summary>
    private static readonly Style MissingLinkStyle = StyleOf<Hyperlink>(
        (TextElement.ForegroundProperty, Theme(TextMutedBrushKey)));

    private static readonly Style TableStyle = StyleOf<Table>(
        (Block.BorderBrushProperty, Theme(BorderSubtleBrushKey)),
        (Block.BorderThicknessProperty, new Thickness(1, 1, 0, 0)),
        (Table.CellSpacingProperty, 0.0),
        (Block.MarginProperty, new Thickness(0, 4, 0, 6)));

    private static readonly Style CellStyle = StyleOf<TableCell>(
        (TableCell.BorderBrushProperty, Theme(BorderSubtleBrushKey)),
        (TableCell.BorderThicknessProperty, new Thickness(0, 0, 1, 1)),
        (TableCell.PaddingProperty, new Thickness(6, 3, 6, 3)));

    private static readonly Style HeaderCellStyle = StyleOf<TableCell>(
        (TableCell.BorderBrushProperty, Theme(BorderSubtleBrushKey)),
        (TableCell.BorderThicknessProperty, new Thickness(0, 0, 1, 1)),
        (TableCell.PaddingProperty, new Thickness(6, 3, 6, 3)),
        (TextElement.BackgroundProperty, Theme(CodeBackgroundBrushKey)),
        (TextElement.FontWeightProperty, FontWeights.SemiBold));

    // A paragraph's own margin is one line, which spaces every line of a note apart; a
    // note's lines sit together, and its blank lines space it.
    private static readonly Thickness NoSpace = new(0);

    // ----- Drawing -----

    /// <param name="links">Turns [[note]] links into links that open their note.
    /// Without it they stay plain text (tests).</param>
    public static FlowDocument BuildDocument(string bodyText, string attachmentsDir, Services.NoteIndex? links = null)
    {
        var context = new DrawContext(attachmentsDir, links);
        var doc = new FlowDocument
        {
            Background = Brushes.Transparent,
            FontFamily = BodyFont,
            FontSize = BodyFontSize,
            PagePadding = new Thickness(0),
            Tag = context
        };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, TextPrimaryBrushKey);

        foreach (var block in NoteMarkdown.Read(bodyText ?? ""))
            doc.Blocks.Add(block is MdTable table ? DrawTable(table, context) : DrawLine(((MdLineBlock)block).Line, context));
        return doc;
    }

    /// <summary>The one way a line of the body is drawn, at first and after it was typed in:
    /// a new paragraph with the line's look and its pieces.</summary>
    private static Paragraph DrawLine(MdLine line, DrawContext context)
    {
        var p = new Paragraph { Margin = NoSpace };
        var pieces = line.Pieces;
        switch (line.Kind)
        {
            case MdLineKind.Heading:
                p.FontSize = HeadingFontSizes[line.Level - 1];
                p.FontWeight = FontWeights.SemiBold;
                p.Margin = new Thickness(0, line.Level <= 2 ? 8 : 4, 0, 2);
                p.Inlines.Add(Styled(line.Prefix, MarkStyle));
                AddPieces(p.Inlines, pieces, context);
                break;
            case MdLineKind.Rule:
                p.Style = RuleStyle;
                p.Margin = new Thickness(0, 0, 0, 4);
                p.Inlines.Add(Styled(line.Source, MarkStyle));
                break;
            case MdLineKind.Task:
                Hang(p, line.Level * 7 + 22);
                p.Inlines.Add(CreateCheckboxInline(line.Prefix, line.Level, line.Checked));
                AddPieces(p.Inlines, pieces, context);
                break;
            case MdLineKind.Bullet or MdLineKind.Numbered:
                Hang(p, WidthOf(line.Prefix));
                p.Inlines.Add(Styled(line.Prefix, ListMarkerStyle));
                AddPieces(p.Inlines, pieces, context);
                break;
            case MdLineKind.Quote:
                p.Style = QuoteStyle;
                p.Inlines.Add(Styled(line.Prefix, MarkStyle));
                AddPieces(p.Inlines, pieces, context);
                break;
            case MdLineKind.Fence or MdLineKind.Code:
                p.Style = CodeLineStyle;
                p.Inlines.Add(line.Kind == MdLineKind.Fence ? Styled(line.Source, MarkStyle) : new Run(line.Source));
                break;
            default:
                AddPieces(p.Inlines, pieces, context);
                break;
        }
        p.Tag = new DrawnLine(line.Source, LookOf(line, pieces));
        return p;
    }

    /// <summary>What decides a line's look: its kind and marks, and where its bold, italic,
    /// code and links fall. Two lines with the same text and the same look draw the same.</summary>
    private static string LookOf(MdLine line, IReadOnlyList<MdSpan> pieces)
    {
        var look = new StringBuilder();
        look.Append((int)line.Kind).Append(':').Append(line.Level).Append(':').Append(line.Prefix.Length);
        foreach (var piece in pieces)
            look.Append('|').Append((int)piece.Kind).Append(piece.Bold ? 'b' : '-').Append(piece.Italic ? 'i' : '-').Append(piece.Text.Length);
        return look.ToString();
    }

    /// <summary>A list line wraps under its text, not under its marker.</summary>
    private static void Hang(Paragraph p, double width)
    {
        p.Margin = new Thickness(width, 0, 0, 0);
        p.TextIndent = -width;
    }

    // A list marker's width, measured once per marker ("- ", "  1. ").
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> MarkerWidths = new();

    private static double WidthOf(string text) =>
        MarkerWidths.GetOrAdd(text, marker =>
            new FormattedText(marker.Replace("\t", "    "), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(BodyFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                BodyFontSize, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace);

    private static Run Styled(string text, Style style) => new(text) { Style = style };

    /// <summary>A line's pieces (MdLine.Pieces, NoteMarkdown.Inline), drawn: words with
    /// their bold and italic, faint marks, code, links and pictures.</summary>
    private static void AddPieces(InlineCollection inlines, IEnumerable<MdSpan> pieces, DrawContext context)
    {
        foreach (var piece in pieces)
        {
            Inline inline = piece.Kind switch
            {
                MdSpanKind.Mark => Styled(piece.Text, MarkStyle),
                MdSpanKind.Code => Styled(piece.Text, CodeStyle),
                MdSpanKind.Url => CreateHyperlink(piece.Text),
                MdSpanKind.NoteLink when context.Links != null =>
                    CreateNoteLink(piece.Text, NoteMarkdown.LinkTarget(piece.Text), context.Links),
                MdSpanKind.Attachment when IsAttachment(NoteMarkdown.AttachmentName(piece.Text), context.AttachmentsDir) =>
                    CreateAttachmentInline(NoteMarkdown.AttachmentName(piece.Text), context.AttachmentsDir),
                _ => new Run(piece.Text)
            };
            if (piece.Kind != MdSpanKind.Mark)
            {
                if (piece.Bold) inline.FontWeight = FontWeights.Bold;
                if (piece.Italic) inline.FontStyle = FontStyles.Italic;
            }
            inlines.Add(inline);
        }
    }

    /// <summary>A table: a real table, its cells edited in place. Each row keeps the line it
    /// was drawn from, and the table keeps its separator line, so what nobody changed is
    /// written back exactly.</summary>
    private static Table DrawTable(MdTable md, DrawContext context)
    {
        var table = new Table { Style = TableStyle, Tag = md.SeparatorSource };
        var columns = md.ColumnCount;
        for (var c = 0; c < columns; c++)
            table.Columns.Add(new TableColumn());

        var rows = new TableRowGroup();
        table.RowGroups.Add(rows);
        for (var r = 0; r < md.Rows.Count; r++)
        {
            var source = md.Rows[r];
            var row = new TableRow { Tag = source.Source };
            for (var c = 0; c < columns; c++)
            {
                var align = (c < md.Aligns.Count ? md.Aligns[c] : MdAlign.Default) switch
                {
                    MdAlign.Center => TextAlignment.Center,
                    MdAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
                var paragraph = DrawCell(c < source.Cells.Count ? source.Cells[c] : "", align, context);
                row.Cells.Add(new TableCell(paragraph) { Style = r == 0 ? HeaderCellStyle : CellStyle });
            }
            rows.Rows.Add(row);
        }
        return table;
    }

    private static Paragraph DrawCell(string text, TextAlignment align, DrawContext context)
    {
        var p = new Paragraph { Margin = NoSpace, TextAlignment = align };
        AddPieces(p.Inlines, NoteMarkdown.Inline(text), context);
        p.Tag = new DrawnLine(text, CellLook);
        return p;
    }

    // ----- Drawing again what was typed in -----

    /// <summary>
    /// Draws again each line whose text was changed by typing, or whose look the body now
    /// gives differently: "## " typed at the start of a line makes a heading, a line split
    /// off a heading turns plain, and ``` typed on a line makes the lines after it code. What
    /// each line is comes from reading the whole body again (NoteMarkdown.Read), the same
    /// reading the note was drawn from. Only the look changes: a line is drawn in full as a
    /// new paragraph before it takes the old one's place, so the text stays exactly as it is
    /// even if drawing fails, and the caret stays where it was. A line a selection runs
    /// through waits until the selection is gone.
    /// </summary>
    public static void RedrawChangedLines(RichTextBox editor)
    {
        if (editor.Document is not { Tag: DrawContext context } doc) return;

        // What every line of the body is now. Table lines typed in as text stay text until
        // the note is opened again.
        var lines = new List<MdLine>();
        foreach (var block in NoteMarkdown.Read(SerializeDocument(doc)))
        {
            if (block is MdLineBlock line)
                lines.Add(line.Line);
            else
                lines.AddRange(block.SourceLines.Select(NoteMarkdown.ReadLine));
        }

        var at = 0;
        foreach (var block in doc.Blocks.ToList())
        {
            var written = new List<string>();
            AppendBlock(written, block);
            var count = written.Count == 0 ? 0 : string.Join("\n", written).Split('\n').Length;

            if (block is Paragraph paragraph && count == 1 && at < lines.Count)
                RedrawLine(editor, paragraph, lines[at], context);
            else if (block is Table table)
                foreach (var cell in table.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells))
                    foreach (var inCell in cell.Blocks.OfType<Paragraph>().ToList())
                        RedrawCell(editor, inCell, context);
            at += count;
        }
    }

    private static void RedrawLine(RichTextBox editor, Paragraph p, MdLine line, DrawContext context)
    {
        if (p.Tag is DrawnLine drawn && drawn.Text == line.Source && drawn.Look == LookOf(line, line.Pieces)) return;
        if (TouchesSelection(editor, p)) return;
        Replace(editor, p, DrawLine(line, context));
    }

    private static void RedrawCell(RichTextBox editor, Paragraph p, DrawContext context)
    {
        var text = ParagraphText(p);
        if (p.Tag is DrawnLine drawn && drawn.Text == text || text.Contains('\n') || TouchesSelection(editor, p)) return;
        Replace(editor, p, DrawCell(text, p.TextAlignment, context));
    }

    /// <summary>Puts a freshly drawn paragraph in the old one's place, as one change, and
    /// keeps the caret where it was in the text.</summary>
    private static void Replace(RichTextBox editor, Paragraph old, Paragraph fresh)
    {
        var caretAt = editor.CaretPosition.Paragraph == old ? OffsetOf(old, editor.CaretPosition) : -1;
        var siblings = old.SiblingBlocks!;
        editor.BeginChange();
        try
        {
            siblings.InsertAfter(old, fresh);
            siblings.Remove(old);
        }
        finally
        {
            editor.EndChange();
        }
        if (caretAt >= 0)
            editor.CaretPosition = PositionAt(fresh, caretAt);
    }

    private static bool TouchesSelection(RichTextBox editor, Paragraph p) =>
        !editor.Selection.IsEmpty
        && editor.Selection.Start.CompareTo(p.ContentEnd) <= 0
        && editor.Selection.End.CompareTo(p.ContentStart) >= 0;

    /// <summary>Where a position is in a paragraph's text as written (ParagraphText), so it
    /// can be found again after the paragraph is drawn again.</summary>
    private static int OffsetOf(Paragraph p, TextPointer position)
    {
        var offset = 0;
        Walk(p.Inlines);
        return offset;

        bool Walk(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (position.CompareTo(inline.ElementStart) <= 0) return true;
                switch (inline)
                {
                    case Run run when position.CompareTo(run.ContentEnd) <= 0:
                        offset += Math.Clamp(run.ContentStart.GetOffsetToPosition(position), 0, run.Text.Length);
                        return true;
                    case Span span when position.CompareTo(span.ElementEnd) < 0:
                        Walk(span.Inlines);
                        return true;
                    default:
                        offset += InlineText(inline).Length;
                        break;
                }
            }
            return false;
        }
    }

    /// <summary>The reverse of <see cref="OffsetOf"/>.</summary>
    private static TextPointer PositionAt(Paragraph p, int offset)
    {
        return Find(p.Inlines) ?? p.ContentEnd;

        TextPointer? Find(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case Run run:
                        if (offset <= run.Text.Length) return run.ContentStart.GetPositionAtOffset(offset);
                        offset -= run.Text.Length;
                        break;
                    case Span span:
                        if (Find(span.Inlines) is { } inside) return inside;
                        break;
                    default:
                        var length = InlineText(inline).Length;
                        if (offset == 0) return inline.ElementStart;
                        if (offset < length) { offset = 0; return inline.ElementEnd; }
                        offset -= length;
                        break;
                }
            }
            return null;
        }
    }

    // ----- Reading back -----

    /// <summary>
    /// The body the editor holds, as markdown. The one reader of the editor: whatever it
    /// can hold comes back as text, never dropped. Lines drawn from the body come back as
    /// they were written, a line break typed in a line (Shift+Enter) is a new line, and a
    /// list or table that got in some other way comes back as markdown.
    /// </summary>
    public static string SerializeDocument(FlowDocument doc)
    {
        var lines = new List<string>();
        foreach (var block in doc.Blocks)
            AppendBlock(lines, block);
        return string.Join("\n", lines);
    }

    private static void AppendBlock(List<string> lines, Block block)
    {
        switch (block)
        {
            case Paragraph paragraph:
                lines.Add(ParagraphText(paragraph));
                break;
            case Table table:
                AppendTable(lines, table, rowsWanted: null);
                break;
            case List list:
                AppendList(lines, list, "");
                break;
            case Section section:
                foreach (var inner in section.Blocks)
                    AppendBlock(lines, inner);
                break;
            case BlockUIContainer:
                break; // a picture or control with no text
            default:
                lines.Add(new TextRange(block.ContentStart, block.ContentEnd).Text.TrimEnd('\r', '\n'));
                break;
        }
    }

    /// <summary>A table's rows: a row nobody changed is its line as it was written; a
    /// changed one is written from its cells. The separator follows the first row.</summary>
    private static void AppendTable(List<string> lines, Table table, Func<TableRow, bool>? rowsWanted)
    {
        var first = true;
        foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
        {
            if (rowsWanted?.Invoke(row) != false)
            {
                lines.Add(RowText(row));
                if (first)
                    lines.Add(table.Tag as string ?? NoteMarkdown.WriteRow(row.Cells.Select(_ => "---")));
            }
            first = false;
        }
    }

    private static string RowText(TableRow row)
    {
        var cells = row.Cells.Select(CellText).ToList();
        if (row.Tag is string source)
        {
            var written = NoteMarkdown.SplitCells(source);
            if (cells.Select((text, i) => text == (i < written.Count ? written[i] : "")).All(same => same))
                return source;
            // Changed: written from its cells, without empty cells the row never had.
            var keep = Math.Max(written.Count, cells.FindLastIndex(c => c.Length > 0) + 1);
            return NoteMarkdown.WriteRow(cells.Take(Math.Max(keep, 1)));
        }
        return NoteMarkdown.WriteRow(cells);
    }

    /// <summary>A cell is one line of a table, so its paragraphs are joined with spaces.</summary>
    private static string CellText(TableCell cell)
    {
        var lines = new List<string>();
        foreach (var block in cell.Blocks)
            AppendBlock(lines, block);
        return string.Join(" ", lines).Replace('\n', ' ');
    }

    private static void AppendList(List<string> lines, List list, string indent)
    {
        var number = list.StartIndex;
        var numbered = list.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin
            or TextMarkerStyle.UpperLatin or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman;
        foreach (var item in list.ListItems)
        {
            var marker = numbered ? $"{number++}. " : "- ";
            var under = indent + new string(' ', marker.Length);
            var first = true;
            foreach (var block in item.Blocks)
            {
                if (block is List nested)
                {
                    AppendList(lines, nested, under);
                    continue;
                }
                var inner = new List<string>();
                AppendBlock(inner, block);
                foreach (var text in inner)
                {
                    lines.Add((first ? indent + marker : under) + text);
                    first = false;
                }
            }
            if (first)
                lines.Add(indent + marker.TrimEnd());
        }
    }

    private static string ParagraphText(Paragraph paragraph)
    {
        var sb = new StringBuilder();
        foreach (var inline in paragraph.Inlines)
            AppendInlineText(sb, inline);
        return sb.ToString();
    }

    private static string InlineText(Inline inline)
    {
        var sb = new StringBuilder();
        AppendInlineText(sb, inline);
        return sb.ToString();
    }

    private static void AppendInlineText(StringBuilder sb, Inline inline)
    {
        switch (inline)
        {
            case Run run:
                sb.Append(run.Text);
                break;
            case LineBreak:
                sb.Append('\n');
                break;
            case InlineUIContainer { Child: CheckBox checkBox }:
                sb.Append(TaskPrefix(checkBox.Tag as string, checkBox.IsChecked == true));
                break;
            case InlineUIContainer { Child: FrameworkElement { Tag: string attachment } }:
                sb.Append("{{").Append(attachment).Append("}}");
                break;
            case InlineUIContainer:
                break; // a control with no text
            case Span span:
                // Hyperlinks, bold and any other span: their text.
                foreach (var child in span.Inlines)
                    AppendInlineText(sb, child);
                break;
            case AnchoredBlock anchored:
                var lines = new List<string>();
                foreach (var block in anchored.Blocks)
                    AppendBlock(lines, block);
                sb.Append(string.Join("\n", lines));
                break;
            default:
                sb.Append(new TextRange(inline.ContentStart, inline.ContentEnd).Text);
                break;
        }
    }

    /// <summary>A task line's marks, written back as they were unless the box was ticked or
    /// cleared: then only the mark in the brackets changes.</summary>
    private static string TaskPrefix(string? written, bool isChecked)
    {
        if (written != null && NoteMarkdown.TaskLine.Match(written) is { Success: true } m && m.Length == written.Length)
        {
            var tick = m.Groups[2];
            var wasChecked = tick.Value is "x" or "X";
            return wasChecked == isChecked
                ? written
                : written[..tick.Index] + (isChecked ? "x" : " ") + written[(tick.Index + 1)..];
        }
        return (written ?? "") + (isChecked ? "- [x] " : "- [ ] ");
    }

    /// <summary>
    /// The note text between two places in the editor, as markdown, for copying: what is
    /// copied reads back the same when pasted into a note. Inside one table cell it is that
    /// cell's text; across a table, its whole rows.
    /// </summary>
    public static string SerializeRange(FlowDocument doc, TextPointer start, TextPointer end)
    {
        if (CellOf(start) is { } cell && CellOf(end) == cell)
            return CellPart(cell, start, end);

        // Cells of one table: only the selected cells of each row, as a cut takes only them.
        if (TableOf(CellOf(start)) is { } inTable && TableOf(CellOf(end)) == inTable)
            return string.Join("\n", inTable.RowGroups.SelectMany(g => g.Rows)
                .Select(row => row.Cells.Where(c => Overlaps(c.ContentStart, c.ContentEnd, start, end)).ToList())
                .Where(cells => cells.Count > 0)
                .Select(cells => NoteMarkdown.WriteRow(cells.Select(c => CellPart(c, start, end)))));

        var lines = new List<string>();
        foreach (var block in doc.Blocks.ToList())
        {
            if (block.ContentEnd.CompareTo(start) < 0 || block.ContentStart.CompareTo(end) > 0) continue;
            switch (block)
            {
                case Paragraph paragraph:
                    lines.Add(PartOf(paragraph, start, end));
                    break;
                case Table table:
                    AppendTable(lines, table, row => row.ContentEnd.CompareTo(start) >= 0 && row.ContentStart.CompareTo(end) <= 0);
                    break;
                default:
                    AppendBlock(lines, block);
                    break;
            }
        }
        return string.Join("\n", lines);
    }

    private static string PartOf(Paragraph p, TextPointer start, TextPointer end)
    {
        var text = ParagraphText(p);
        var from = start.CompareTo(p.ContentStart) > 0 && start.CompareTo(p.ContentEnd) <= 0 ? OffsetOf(p, start) : 0;
        var to = end.CompareTo(p.ContentStart) >= 0 && end.CompareTo(p.ContentEnd) < 0 ? OffsetOf(p, end) : text.Length;
        return to > from ? text[from..to] : "";
    }

    private static string CellPart(TableCell cell, TextPointer start, TextPointer end) =>
        string.Join(" ", cell.Blocks.OfType<Paragraph>().Select(p => PartOf(p, start, end)).Where(t => t.Length > 0));

    private static bool Overlaps(TextPointer from, TextPointer to, TextPointer start, TextPointer end) =>
        to.CompareTo(start) >= 0 && from.CompareTo(end) <= 0;

    private static TableCell? CellOf(TextPointer position)
    {
        for (var at = position.Parent; at is TextElement element; at = element.Parent)
            if (at is TableCell cell) return cell;
        return null;
    }

    private static Table? TableOf(TableCell? cell) => (cell?.Parent as TableRow)?.Parent is TableRowGroup group ? group.Parent as Table : null;

    /// <summary>True when the caret is in a table cell. A cell is one line of a table, so
    /// it takes no Enter and no line breaks.</summary>
    public static bool IsInTableCell(TextPointer position) => CellOf(position) != null;

    /// <summary>
    /// Ctrl+B and Ctrl+I: put the selected text (on one line) between ** or *, or take them
    /// away if it already sits between them. The text is the note: formatting is markdown
    /// typed in, drawn bold or italic like any other.
    /// </summary>
    public static void ToggleMarks(RichTextBox editor, string marks)
    {
        var selection = editor.Selection;
        if (selection.Start.Paragraph is not { } p || selection.End.Paragraph != p) return;
        var text = ParagraphText(p);
        var from = OffsetOf(p, selection.Start);
        var to = OffsetOf(p, selection.End);

        // The run of * right around the selection: ** is bold, * italic, *** both.
        var before = 0;
        while (from - before > 0 && text[from - before - 1] == '*') before++;
        var after = 0;
        while (to + after < text.Length && text[to + after] == '*') after++;
        var around = Math.Min(before, after);
        var isOn = marks.Length == 2 ? around is 2 or 3 : around is 1 or 3;

        editor.BeginChange();
        try
        {
            if (isOn)
            {
                new TextRange(PositionAt(p, to), PositionAt(p, to + marks.Length)).Text = "";
                new TextRange(PositionAt(p, from - marks.Length), PositionAt(p, from)).Text = "";
                from -= marks.Length;
                to -= marks.Length;
            }
            else
            {
                new TextRange(PositionAt(p, to), PositionAt(p, to)).Text = marks;
                new TextRange(PositionAt(p, from), PositionAt(p, from)).Text = marks;
                from += marks.Length;
                to += marks.Length;
            }
        }
        finally
        {
            editor.EndChange();
        }
        editor.Selection.Select(PositionAt(p, from), PositionAt(p, to));
    }

    // ----- Pictures, links and task boxes -----

    public static void InsertAttachment(RichTextBox richTextBox, string filename, string attachmentsDir)
    {
        var container = CreateAttachmentInline(filename, attachmentsDir);
        var caretPosition = richTextBox.CaretPosition;

        // Insert the InlineUIContainer at the caret position
        if (caretPosition.Parent is Run run)
        {
            // Split the run at the caret position
            var inlineCollection = ((Paragraph)run.Parent!).Inlines;
            var textBefore = new TextRange(run.ContentStart, caretPosition).Text;
            var textAfter = new TextRange(caretPosition, run.ContentEnd).Text;

            inlineCollection.InsertBefore(run, new Run(textBefore));
            inlineCollection.InsertBefore(run, container);
            inlineCollection.InsertBefore(run, new Run(textAfter));
            inlineCollection.Remove(run);
        }
        else if (caretPosition.Parent is Paragraph paragraph)
        {
            paragraph.Inlines.Add(container);
        }
        else
        {
            // Fallback: insert at the end of the document
            var lastBlock = richTextBox.Document.Blocks.LastBlock;
            if (lastBlock is Paragraph lastParagraph)
            {
                lastParagraph.Inlines.Add(container);
            }
            else
            {
                var newParagraph = new Paragraph();
                newParagraph.Inlines.Add(container);
                richTextBox.Document.Blocks.Add(newParagraph);
            }
        }

        // Move caret after the inserted element
        richTextBox.CaretPosition = container.ElementEnd;
    }

    private static Hyperlink CreateNoteLink(string text, string target, Services.NoteIndex links)
    {
        var note = links.Resolve(target);
        var link = new Hyperlink(new Run(text))
        {
            ToolTip = note != null ? note.Title + Environment.NewLine + "Ctrl+Click to open" : $"No note named \"{target}\"",
            Cursor = Cursors.Hand,
            Style = note != null ? LinkStyle : MissingLinkStyle
        };
        link.Click += (_, _) => links.RequestOpen(target);
        return link;
    }

    /// <summary>A task line's box. It keeps the line's marks as written ("  - [ ] "), which
    /// is what it reads back as.</summary>
    private static InlineUIContainer CreateCheckboxInline(string written, int indent, bool isChecked)
    {
        var checkBox = new CheckBox
        {
            IsChecked = isChecked,
            Tag = written,
            Margin = new Thickness(indent * 7, 0, 5, 0),
            Cursor = Cursors.Hand
        };
        return new InlineUIContainer(checkBox) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static Hyperlink CreateHyperlink(string url)
    {
        var link = new Hyperlink(new Run(url))
        {
            ToolTip = url + Environment.NewLine + "Ctrl+Click to open",
            Cursor = Cursors.Hand,
            Style = LinkStyle
        };
        // Fires on Ctrl+Click inside an editable RichTextBox (IsDocumentEnabled);
        // a plain click keeps placing the caret for editing.
        link.Click += (_, _) => OpenUrl(url);

        var menu = new ContextMenu();
        var open = new MenuItem { Header = "Open link" };
        open.Click += (_, _) => OpenUrl(url);
        var copy = new MenuItem { Header = "Copy link" };
        copy.Click += (_, _) => { try { Clipboard.SetText(url); } catch { } };
        menu.Items.Add(open);
        menu.Items.Add(copy);
        link.ContextMenu = menu;
        return link;
    }

    private static void OpenUrl(string url)
    {
        if (url.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private static InlineUIContainer CreateAttachmentInline(string filename, string attachmentsDir)
    {
        if (IsImageFile(filename))
        {
            try
            {
                return new InlineUIContainer(CreateThumbnail(filename, Path.Combine(attachmentsDir, filename)));
            }
            catch
            {
                // Unreadable/corrupt image — fall through to the link style
            }
        }

        return new InlineUIContainer(CreateLink(filename));
    }

    private static Border CreateThumbnail(string filename, string filePath)
    {
        // Header-only read of the natural width so small images aren't upscaled by DecodePixelWidth.
        int decodeWidth;
        using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            decodeWidth = Math.Min(frame.PixelWidth, ThumbDecodeWidth);
        }

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad; // release the file handle so save/cleanup can delete it
        bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
        bitmap.DecodePixelWidth = decodeWidth;
        bitmap.EndInit();
        bitmap.Freeze();

        var image = new Image
        {
            Source = bitmap,
            MaxWidth = ThumbMaxWidth,
            MaxHeight = ThumbMaxHeight,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

        // Tooltip and click are handled at the RichTextBox level (RichTextBoxBehavior)
        // because RichTextBox in edit mode intercepts mouse events before they reach inline UIElements.
        // The Tag property is what marks this as an attachment element.
        var border = new Border
        {
            Child = image,
            Tag = filename,
            ToolTip = filename,
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 4, 0, 2),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent
        };
        border.SetResourceReference(Border.BorderBrushProperty, BorderSubtleBrushKey);
        return border;
    }

    private static TextBlock CreateLink(string filename)
    {
        var link = new TextBlock
        {
            Text = filename,
            TextDecorations = TextDecorations.Underline,
            Cursor = Cursors.Hand,
            FontSize = 12,
            FontFamily = new FontFamily("Segoe UI"),
            Tag = filename
        };
        link.SetResourceReference(TextBlock.ForegroundProperty, AccentBlueBrushKey);
        return link;
    }
}
