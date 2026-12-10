using System.Text.RegularExpressions;
using JLNotes.Models;

namespace JLNotes.Helpers;

/// <summary>What one line of a note body is.</summary>
public enum MdLineKind { Text, Heading, Bullet, Numbered, Task, Quote, Rule, Fence, Code }

/// <summary>A piece of a line: words, the marks around them, or a link, picture or code.</summary>
public enum MdSpanKind { Text, Mark, Code, Url, NoteLink, Attachment }

/// <summary>Where a table column's text sits, from its separator cell (:--, :-:, --:).</summary>
public enum MdAlign { Default, Left, Center, Right }

/// <summary>
/// One line of a note body, exactly as written. <see cref="Prefix"/> is the marks that
/// make it what it is ("## ", "  - ", "- [x] ", "> "), <see cref="Content"/> the rest.
/// </summary>
public sealed record MdLine(string Source, MdLineKind Kind, string Prefix, int Level = 0, bool Checked = false)
{
    public string Content => Source[Prefix.Length..];

    /// <summary>Set by NoteMarkdown.Read for a line whose bold, italic or code runs on
    /// from the line before or into the next (a note wrapped mid-sentence).</summary>
    internal IReadOnlyList<MdSpan>? ParagraphPieces { get; init; }

    /// <summary>The pieces of <see cref="Content"/>: joined in order they give it back. A
    /// code line is all text.</summary>
    public IReadOnlyList<MdSpan> Pieces =>
        Kind is MdLineKind.Code or MdLineKind.Fence ? [new MdSpan(MdSpanKind.Text, Content)]
        : ParagraphPieces ?? NoteMarkdown.Inline(Content);
}

/// <summary>A piece of a line, exactly as written; joined in order they give the line back.</summary>
public readonly record struct MdSpan(MdSpanKind Kind, string Text, bool Bold = false, bool Italic = false);

public abstract record MdBlock
{
    /// <summary>The block's lines, exactly as written.</summary>
    public abstract IEnumerable<string> SourceLines { get; }
}

public sealed record MdLineBlock(MdLine Line) : MdBlock
{
    public override IEnumerable<string> SourceLines => [Line.Source];
}

/// <summary>One table row: its line as written, and its cells' text as written (trimmed).</summary>
public sealed record MdTableRow(string Source, IReadOnlyList<string> Cells);

/// <summary>A table: the header row, then the body rows; the separator line is kept as written.</summary>
public sealed record MdTable(IReadOnlyList<MdTableRow> Rows, string SeparatorSource, IReadOnlyList<MdAlign> Aligns) : MdBlock
{
    public int ColumnCount => Math.Max(Aligns.Count, Rows.Max(r => r.Cells.Count));

    public override IEnumerable<string> SourceLines =>
        Rows.Take(1).Select(r => r.Source).Append(SeparatorSource).Concat(Rows.Skip(1).Select(r => r.Source));
}

/// <summary>
/// The one reading of a note body's markdown. The screen (FlowDocumentHelper), Word export
/// (ExportService) and the list of a note's links (Note.GetLinkTargets) all ask here, so a
/// note means the same thing everywhere. Nothing is ever dropped or invented: every block
/// keeps its lines exactly as written, and every piece of a line keeps its exact text.
/// </summary>
public static class NoteMarkdown
{
    private const RegexOptions Compiled = RegexOptions.Compiled;

    private static readonly Regex FenceLine = new(@"^ {0,3}(`{3,}|~{3,})", Compiled);
    private static readonly Regex HeadingLine = new(@"^(#{1,6})(?:[ \t]+|(?=\r?$))", Compiled);
    private static readonly Regex RuleLine = new(@"^ {0,3}([-*_])(?:[ \t]*\1){2,}[ \t]*\r?$", Compiled);
    private static readonly Regex ListLine = new(@"^([ \t]*)([-*+]|\d{1,9}[.)])[ \t]+", Compiled);
    private static readonly Regex QuoteLine = new(@"^ {0,3}>[ \t]?", Compiled);
    private static readonly Regex TableRowLine = new(@"^[ \t]*\|", Compiled);
    private static readonly Regex SeparatorCell = new(@"^[ \t]*(:?)-+(:?)[ \t]*$", Compiled);

    /// <summary>A task line: optional indent, "- [ ]" or "- [x]", optional space. Only at
    /// the very start of a line; "- [ ]" anywhere else is ordinary text.</summary>
    internal static readonly Regex TaskLine = new(@"^(\s*)- \[( |x|X)\] ?", Compiled);

    /// <summary>Web addresses: scheme'd ones plus bare www. domains ("www.corvascular.com").</summary>
    private static readonly Regex UrlToken = new(@"(?:https?://|www\.)\S+", Compiled);

    /// <summary>Reads a whole body into blocks, in order. Joining every block's lines with
    /// "\n" gives the body back exactly.</summary>
    public static IReadOnlyList<MdBlock> Read(string body)
    {
        var lines = body.Split('\n');
        var blocks = new List<MdBlock>(lines.Length);
        string? fence = null; // the open code block's fence run, e.g. "```"

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (fence != null)
            {
                var closes = IsClosingFence(line, fence);
                blocks.Add(new MdLineBlock(new MdLine(line, closes ? MdLineKind.Fence : MdLineKind.Code, closes ? line : "")));
                if (closes) fence = null;
                continue;
            }
            if (FenceLine.Match(line) is { Success: true } open)
            {
                fence = open.Groups[1].Value;
                blocks.Add(new MdLineBlock(new MdLine(line, MdLineKind.Fence, line)));
                continue;
            }
            if (TableRowLine.IsMatch(line) && i + 1 < lines.Length && ReadSeparator(lines[i + 1]) is { } aligns)
            {
                var rows = new List<MdTableRow> { Row(line) };
                var separator = lines[i + 1];
                var next = i + 2;
                while (next < lines.Length && TableRowLine.IsMatch(lines[next]))
                    rows.Add(Row(lines[next++]));
                blocks.Add(new MdTable(rows, separator, aligns));
                i = next - 1;
                continue;
            }
            blocks.Add(new MdLineBlock(ReadLine(line)));
        }
        ReadParagraphsWhole(blocks);
        return blocks;
    }

    /// <summary>
    /// A paragraph wrapped over several lines (a list item and the lines under it, or
    /// lines of text with no blank line between) is read as one, so bold that starts on
    /// one line and ends on the next is bold on both. Its pieces are then split back at
    /// the line ends, each line keeping exactly its own text.
    /// </summary>
    private static void ReadParagraphsWhole(List<MdBlock> blocks)
    {
        for (var start = 0; start < blocks.Count; start++)
        {
            if (blocks[start] is not MdLineBlock { Line: var first } || !StartsParagraph(first)) continue;
            var end = start + 1;
            while (end < blocks.Count && blocks[end] is MdLineBlock { Line: { Kind: MdLineKind.Text } next }
                   && next.Content.Trim().Length > 0)
                end++;
            if (end - start < 2) continue;

            var lines = blocks.Skip(start).Take(end - start).Select(b => ((MdLineBlock)b).Line).ToList();
            if (lines.All(l => l.Content.AsSpan().IndexOfAny("*_`") < 0)) continue;

            var pieces = SplitAtLineEnds(Inline(string.Join("\n", lines.Select(l => l.Content))), lines.Count);
            for (var i = 0; i < lines.Count; i++)
                blocks[start + i] = new MdLineBlock(lines[i] with { ParagraphPieces = pieces[i] });
            start = end - 1;
        }
    }

    private static bool StartsParagraph(MdLine line) =>
        line.Kind is MdLineKind.Text or MdLineKind.Bullet or MdLineKind.Numbered or MdLineKind.Task or MdLineKind.Quote
        && line.Content.Trim().Length > 0;

    private static List<List<MdSpan>> SplitAtLineEnds(IReadOnlyList<MdSpan> spans, int lineCount)
    {
        var lines = Enumerable.Range(0, lineCount).Select(_ => new List<MdSpan>()).ToList();
        var line = 0;
        foreach (var span in spans)
        {
            var parts = span.Text.Split('\n');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0) line++;
                if (parts[i].Length > 0)
                    lines[line].Add(span with { Text = parts[i] });
            }
        }
        return lines;
    }

    /// <summary>One line outside a code block or table, read on its own.</summary>
    public static MdLine ReadLine(string line)
    {
        if (HeadingLine.Match(line) is { Success: true } heading)
            return new MdLine(line, MdLineKind.Heading, heading.Value, heading.Groups[1].Length);
        if (RuleLine.IsMatch(line))
            return new MdLine(line, MdLineKind.Rule, line);
        if (TaskLine.Match(line) is { Success: true } task)
            return new MdLine(line, MdLineKind.Task, task.Value, task.Groups[1].Length, task.Groups[2].Value is "x" or "X");
        if (ListLine.Match(line) is { Success: true } item)
            return new MdLine(line, char.IsDigit(item.Groups[2].Value[0]) ? MdLineKind.Numbered : MdLineKind.Bullet,
                item.Value, item.Groups[1].Length);
        if (QuoteLine.Match(line) is { Success: true } quote)
            return new MdLine(line, MdLineKind.Quote, quote.Value);
        return new MdLine(line, MdLineKind.Text, "");
    }

    private static bool IsClosingFence(string line, string fence) =>
        FenceLine.Match(line) is { Success: true } m
        && m.Groups[1].Value[0] == fence[0]
        && m.Groups[1].Value.Length >= fence.Length
        && line[m.Length..].Trim().Length == 0;

    private static MdTableRow Row(string line) => new(line, SplitCells(line));

    /// <summary>A table row's cells, as written and trimmed. "\|" is a pipe inside a cell.</summary>
    public static IReadOnlyList<string> SplitCells(string line)
    {
        var text = line.Trim();
        if (text.StartsWith('|')) text = text[1..];
        if (text.EndsWith('|') && !text.EndsWith("\\|")) text = text[..^1];

        var cells = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] != '|') continue;
            cells.Add(text[start..i].Trim());
            start = i + 1;
        }
        cells.Add(text[start..].Trim());
        return cells;
    }

    /// <summary>A table's separator line ("|---|:--:|"): its columns' alignment, or null if
    /// the line is not one.</summary>
    private static IReadOnlyList<MdAlign>? ReadSeparator(string line)
    {
        if (!TableRowLine.IsMatch(line) || !line.Contains('-')) return null;
        var aligns = new List<MdAlign>();
        foreach (var cell in SplitCells(line))
        {
            if (SeparatorCell.Match(cell) is not { Success: true } m) return null;
            var left = m.Groups[1].Length > 0;
            var right = m.Groups[2].Length > 0;
            aligns.Add(left && right ? MdAlign.Center : right ? MdAlign.Right : left ? MdAlign.Left : MdAlign.Default);
        }
        return aligns;
    }

    /// <summary>Writes a table row back from its cells' text, for a row whose cells were
    /// edited. A pipe typed into a cell is written as "\|" so it stays in its cell.</summary>
    public static string WriteRow(IEnumerable<string> cells) =>
        "| " + string.Join(" | ", cells.Select(EscapePipes)) + " |";

    private static string EscapePipes(string cell)
    {
        var sb = new System.Text.StringBuilder(cell.Length);
        for (var i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '\\' && i + 1 < cell.Length) { sb.Append(cell, i, 2); i++; continue; }
            if (cell[i] == '|') sb.Append('\\');
            sb.Append(cell[i]);
        }
        return sb.ToString();
    }

    /// <summary>The other notes a body links to, in order: every [[link]] that is drawn as a
    /// link, so one inside code is not counted.</summary>
    public static IEnumerable<string> LinkTargets(string body)
    {
        if (!body.Contains("[[")) yield break;
        foreach (var block in Read(body))
        {
            var pieces = block switch
            {
                MdTable table => table.Rows.SelectMany(r => r.Cells).SelectMany(Inline),
                MdLineBlock line => line.Line.Pieces,
                _ => []
            };
            foreach (var span in pieces)
                if (span.Kind == MdSpanKind.NoteLink && LinkTarget(span.Text) is { Length: > 0 } target)
                    yield return target;
        }
    }

    /// <summary>The note a [[target|text]] link names (its file name), trimmed.</summary>
    public static string LinkTarget(string link) =>
        Note.LinkToken.Match(link) is { Success: true } m ? m.Groups[1].Value.Trim() : "";

    /// <summary>What a [[target|text]] link shows: its text if it has one, else its target.</summary>
    public static string LinkLabel(string link) =>
        Note.LinkToken.Match(link) is { Success: true } m && m.Groups[2].Success && m.Groups[2].Value.Trim().Length > 0
            ? m.Groups[2].Value.Trim()
            : LinkTarget(link);

    /// <summary>The file a {{name}} token names.</summary>
    public static string AttachmentName(string token) => token[2..^2];

    // ----- Inside a line -----

    /// <summary>
    /// Reads the text of one line into pieces: code (`x`), bold (**x** or __x__), italic
    /// (*x* or _x_), web addresses, [[note]] links and {{picture}} tokens, with the marks
    /// around them as pieces of their own. Joined in order the pieces give the text back.
    /// Anything that does not close (a lone ** or `) is ordinary text.
    /// </summary>
    public static IReadOnlyList<MdSpan> Inline(string text)
    {
        var spans = new List<MdSpan>();
        if (text.Length == 0) return spans;
        if (IsPlain(text))
        {
            spans.Add(new MdSpan(MdSpanKind.Text, text));
            return spans;
        }
        var code = CodeSpans(text);
        var tokens = Tokens(text, code);
        new InlineReader(text, code, tokens, spans).Read(0, text.Length, bold: false, italic: false);
        return spans;
    }

    private static readonly System.Buffers.SearchValues<char> InlineMarks = System.Buffers.SearchValues.Create("*_`[{\\");

    /// <summary>A line with nothing in it that could start a piece: most lines, read at once.</summary>
    private static bool IsPlain(string text) =>
        !text.AsSpan().ContainsAny(InlineMarks)
        && !text.Contains("http", StringComparison.Ordinal)
        && !text.Contains("www.", StringComparison.Ordinal);

    private readonly record struct Range(int Start, int End, MdSpanKind Kind, int Fence = 0);

    /// <summary>`code` spans, in order: a run of backticks closed by the next run of the same length.</summary>
    private static Dictionary<int, Range> CodeSpans(string text)
    {
        var spans = new Dictionary<int, Range>();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length && IsPunctuation(text[i + 1])) { i += 2; continue; }
            if (text[i] != '`') { i++; continue; }
            var run = RunLength(text, i, '`');
            var close = FindBacktickRun(text, i + run, run);
            if (close < 0) { i += run; continue; }
            spans[i] = new Range(i, close + run, MdSpanKind.Code, run);
            i = close + run;
        }
        return spans;
    }

    private static int FindBacktickRun(string text, int from, int length)
    {
        for (var j = from; j < text.Length; j++)
        {
            if (text[j] != '`') continue;
            var run = RunLength(text, j, '`');
            if (run == length) return j;
            j += run - 1;
        }
        return -1;
    }

    /// <summary>Pictures, note links and web addresses, outside code, by where they start.
    /// Where two would overlap, the one that starts first wins; at the same place a picture
    /// beats a note link, which beats a web address.</summary>
    private static Dictionary<int, Range> Tokens(string text, Dictionary<int, Range> code)
    {
        var found = new List<Range>();
        foreach (Match m in Note.AttachmentToken.Matches(text))
            found.Add(new Range(m.Index, m.Index + m.Length, MdSpanKind.Attachment));
        foreach (Match m in Note.LinkToken.Matches(text))
            found.Add(new Range(m.Index, m.Index + m.Length, MdSpanKind.NoteLink));
        foreach (Match m in UrlToken.Matches(text))
        {
            var url = TrimUrlEnd(m.Value);
            if (url.Length > 0)
                found.Add(new Range(m.Index, m.Index + url.Length, MdSpanKind.Url));
        }

        var tokens = new Dictionary<int, Range>();
        var taken = code.Values.ToList();
        foreach (var token in found.OrderBy(t => t.Start).ThenBy(t => t.Kind switch
                 {
                     MdSpanKind.Attachment => 0,
                     MdSpanKind.NoteLink => 1,
                     _ => 2
                 }))
        {
            if (taken.Any(t => token.Start < t.End && t.Start < token.End)) continue;
            taken.Add(token);
            tokens[token.Start] = token;
        }
        return tokens;
    }

    /// <summary>
    /// "\S+" takes trailing punctuation ("see https://x.com." / "(https://x.com)"), so it is
    /// taken off and the link is the bare address. A ')' stays only while it balances a '('
    /// inside the address (wikipedia's "Foo_(bar)"). Markdown marks after an address
    /// ("**https://x.com**") are not part of it either.
    /// </summary>
    private static string TrimUrlEnd(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?' or '\'' or '"' or '>' or '*' or '`' ||
                (last == ')' && url.Count(c => c == ')') > url.Count(c => c == '(')))
                url = url[..^1];
            else
                break;
        }
        return url;
    }

    private static int RunLength(string text, int at, char c)
    {
        var end = at;
        while (end < text.Length && text[end] == c) end++;
        return end - at;
    }

    private static bool IsPunctuation(char c) => c < 128 && char.IsPunctuation(c) || c < 128 && char.IsSymbol(c);

    /// <summary>Reads one line's text, left to right, into pieces.</summary>
    private sealed class InlineReader(string text, Dictionary<int, Range> code, Dictionary<int, Range> tokens, List<MdSpan> spans)
    {
        public void Read(int start, int end, bool bold, bool italic)
        {
            var textStart = start;
            var i = start;
            void Flush(int upTo)
            {
                if (upTo > textStart)
                    spans.Add(new MdSpan(MdSpanKind.Text, text[textStart..upTo], bold, italic));
            }

            while (i < end)
            {
                var c = text[i];
                if (c == '\\' && i + 1 < end && IsPunctuation(text[i + 1]))
                {
                    Flush(i);
                    spans.Add(new MdSpan(MdSpanKind.Mark, "\\", bold, italic));
                    textStart = i + 1;
                    i += 2;
                    continue;
                }
                if (code.TryGetValue(i, out var span) && span.End <= end)
                {
                    Flush(i);
                    var marks = text.Substring(i, span.Fence);
                    spans.Add(new MdSpan(MdSpanKind.Mark, marks, bold, italic));
                    spans.Add(new MdSpan(MdSpanKind.Code, text[(i + span.Fence)..(span.End - span.Fence)], bold, italic));
                    spans.Add(new MdSpan(MdSpanKind.Mark, marks, bold, italic));
                    i = textStart = span.End;
                    continue;
                }
                if (tokens.TryGetValue(i, out var token) && token.End <= end)
                {
                    Flush(i);
                    spans.Add(new MdSpan(token.Kind, text[token.Start..token.End], bold, italic));
                    i = textStart = token.End;
                    continue;
                }
                if (c is '*' or '_' && Emphasis(i, end) is ({ } width, { } close))
                {
                    Flush(i);
                    var marks = new string(c, width);
                    spans.Add(new MdSpan(MdSpanKind.Mark, marks, bold, italic));
                    Read(i + width, close, bold || width == 2, italic || width == 1);
                    spans.Add(new MdSpan(MdSpanKind.Mark, marks, bold, italic));
                    i = textStart = close + width;
                    continue;
                }
                i++;
            }
            Flush(end);
        }

        /// <summary>Bold (two marks) or italic (one) opening at <paramref name="at"/>: how many
        /// marks open it and where its closing marks start, or nulls if it does not close.</summary>
        private (int? Width, int? Close) Emphasis(int at, int end)
        {
            var c = text[at];
            if (c == '_' && at > 0 && char.IsLetterOrDigit(text[at - 1])) return (null, null); // snake_case
            var run = RunLength(text, at, c);
            foreach (var width in run >= 2 ? new[] { 2, 1 } : [1])
            {
                var open = at + width;
                if (open >= end || char.IsWhiteSpace(text[open])) continue;
                if (FindCloser(c, width, open, end) is { } close)
                    return (width, close);
            }
            return (null, null);
        }

        private int? FindCloser(char c, int width, int from, int end)
        {
            // Code, links and escaped marks are passed over whole: a mark inside them
            // never closes. The closing marks need at least one character before them.
            for (var j = from; j + width <= end; j++)
            {
                if (text[j] == '\\') { j++; continue; }
                if (code.TryGetValue(j, out var span)) { j = span.End - 1; continue; }
                if (tokens.TryGetValue(j, out var token)) { j = token.End - 1; continue; }
                if (j == from || text[j] != c) continue;
                var run = RunLength(text, j, c);
                if (width == 1 && run != 1) { j += run - 1; continue; } // part of ** or more
                if (width == 2 && run < 2) continue;
                if (char.IsWhiteSpace(text[j - 1])) { j += run - 1; continue; }
                var after = j + width;
                if (c == '_' && after < text.Length && char.IsLetterOrDigit(text[after])) { j += run - 1; continue; }
                return j;
            }
            return null;
        }
    }
}
