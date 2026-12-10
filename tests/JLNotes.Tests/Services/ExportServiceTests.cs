using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using W = DocumentFormat.OpenXml.Wordprocessing;
using JLNotes.Models;
using JLNotes.Services;

namespace JLNotes.Tests.Services;

// Word export reads a note's markdown the way the app draws it (NoteMarkdown): headings,
// lists, bold, code and tables come out formatted, and the marks themselves are left out.
public class ExportServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("jlnotes-export").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private W.Body Export(string body)
    {
        var path = Path.Combine(_dir, "note.docx");
        var note = new Note { Title = "T", Body = body, FilePath = Path.Combine(_dir, "2026-01-01-t.md") };
        ExportService.ExportToWord([note], path, _ => _dir);

        using var doc = WordprocessingDocument.Open(path, false);
        var errors = new OpenXmlValidator().Validate(doc).Select(e => e.Description).ToList();
        Assert.True(errors.Count == 0, string.Join(" || ", errors));
        return (W.Body)doc.MainDocumentPart!.Document!.Body!.CloneNode(true);
    }

    private static List<string> ParagraphTexts(W.Body body) =>
        body.Elements<W.Paragraph>().Select(p => string.Concat(p.Descendants<W.Text>().Select(t => t.Text))).ToList();

    [Fact]
    public void Headings_AtEveryLevel_LoseTheirMarks()
    {
        var texts = ParagraphTexts(Export("# One\n## Two\n### Three\n#### Four"));

        Assert.Contains("One", texts);
        Assert.Contains("Four", texts);
        Assert.DoesNotContain(texts, t => t.Contains('#'));
    }

    [Fact]
    public void BoldAndCode_AreRuns_WithoutTheirMarks()
    {
        var body = Export("**Seen:** run `jln where` now");
        var runs = body.Descendants<W.Run>().ToList();

        Assert.Contains(runs, r => r.InnerText == "Seen:" && r.RunProperties?.Bold != null);
        Assert.Contains(runs, r => r.InnerText == "jln where" && r.RunProperties?.RunFonts?.Ascii?.Value == "Consolas");
        Assert.DoesNotContain(ParagraphTexts(body), t => t.Contains("**") || t.Contains('`'));
    }

    [Fact]
    public void Table_IsAWordTable()
    {
        var body = Export("| Part | Qty |\n|---|--:|\n| probe | 2 |");
        var table = body.Elements<W.Table>().Last(); // the first table is the note's details

        var rows = table.Elements<W.TableRow>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(["Part", "Qty"], rows[0].Elements<W.TableCell>().Select(c => c.InnerText));
        Assert.Equal(["probe", "2"], rows[1].Elements<W.TableCell>().Select(c => c.InnerText));
        Assert.DoesNotContain(ParagraphTexts(body), t => t.Contains('|'));
    }

    [Fact]
    public void Lists_NumbersAndTasks_KeepTheirMarkers()
    {
        var texts = ParagraphTexts(Export("- point\n  - nested\n3. third\n- [x] done\n- [ ] open"));

        Assert.Contains("•  point", texts);
        Assert.Contains("•  nested", texts);
        Assert.Contains("3. third", texts);
        Assert.Contains("☑  done", texts);
        Assert.Contains("☐  open", texts);
    }

    [Fact]
    public void CodeBlock_KeepsItsLines_NotItsFences()
    {
        var texts = ParagraphTexts(Export("```\nline **one**\n```"));

        Assert.Contains("line **one**", texts);
        Assert.DoesNotContain("```", texts);
    }
}
