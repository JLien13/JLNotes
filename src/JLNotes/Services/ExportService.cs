using System.IO;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using JLNotes.Helpers;
using JLNotes.Models;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace JLNotes.Services;

public static class ExportService
{
    private const string FontName = "Segoe UI";
    private const string GrayHex = "6B7280";
    private const string LightGrayHex = "D1D5DB";
    private const string AccentBlueHex = "4A9EFF";
    private const string DarkHex = "1F2937";

    // getAttachmentsDir: NoteService.GetAttachmentsDir -- the app's single
    // authority for where a note's attachments live.
    public static void ExportToWord(IReadOnlyList<Note> notes, string outputPath,
        Func<Note, string> getAttachmentsDir)
    {
        using var doc = WordprocessingDocument.Create(outputPath, WordprocessingDocumentType.Document);
        var mainPart = doc.AddMainDocumentPart();
        mainPart.Document = new Document();
        var body = mainPart.Document.AppendChild(new Body());

        // Set default font for the document
        var stylesPart = mainPart.AddNewPart<StyleDefinitionsPart>();
        stylesPart.Styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(
                    new RunPropertiesBaseStyle(
                        new RunFonts { Ascii = FontName, HighAnsi = FontName },
                        new Color { Val = DarkHex },
                        new FontSize { Val = "22" })),
                new ParagraphPropertiesDefault(
                    new ParagraphPropertiesBaseStyle(
                        new SpacingBetweenLines { After = "80", Line = "276", LineRule = LineSpacingRuleValues.Auto }))));

        for (var i = 0; i < notes.Count; i++)
        {
            if (i > 0)
                AppendPageBreak(body);

            RenderNote(body, mainPart, notes[i], getAttachmentsDir);
        }
    }

    private static void RenderNote(Body body, MainDocumentPart mainPart, Note note,
        Func<Note, string> getAttachmentsDir)
    {
        // Title — large, bold, accent color, with bottom border
        var titlePara = CreateStyledParagraph(note.Title, 32, bold: true, color: DarkHex);
        titlePara.ParagraphProperties ??= new ParagraphProperties();
        titlePara.ParagraphProperties.AppendChild(new ParagraphBorders(
            new BottomBorder { Val = BorderValues.Single, Color = AccentBlueHex, Size = 8, Space = 4 }));
        titlePara.ParagraphProperties.AppendChild(new SpacingBetweenLines { After = "200" });
        body.AppendChild(titlePara);

        // Metadata table — clean 2-column layout
        AppendMetadataTable(body, note);

        // Tags as inline pills-style text
        if (note.Tags is { Count: > 0 })
        {
            body.AppendChild(new Paragraph()); // spacer
            var tagPara = new Paragraph();
            tagPara.ParagraphProperties = new ParagraphProperties(
                new SpacingBetweenLines { Before = "40", After = "40" });

            var labelRun = CreateRun("Tags:  ", 18, color: GrayHex);
            tagPara.AppendChild(labelRun);

            for (var i = 0; i < note.Tags.Count; i++)
            {
                var tagRun = CreateRun(note.Tags[i], 18, color: AccentBlueHex);
                tagPara.AppendChild(tagRun);
                if (i < note.Tags.Count - 1)
                    tagPara.AppendChild(CreateRun("  \u2022  ", 18, color: LightGrayHex));
            }
            body.AppendChild(tagPara);
        }

        // Horizontal rule before body
        var rulePara = new Paragraph();
        rulePara.ParagraphProperties = new ParagraphProperties(
            new ParagraphBorders(
                new BottomBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4, Space = 6 }),
            new SpacingBetweenLines { Before = "200", After = "200" });
        body.AppendChild(rulePara);

        // Body content: the same reading of the note's markdown the app draws
        // (NoteMarkdown), formatted for print, so the marks themselves are left out.
        if (!string.IsNullOrEmpty(note.Body))
        {
            var attachmentsDir = getAttachmentsDir(note);
            foreach (var block in NoteMarkdown.Read(note.Body))
            {
                if (block is MdTable table)
                    body.AppendChild(CreateTable(table));
                else
                    AppendLine(body, mainPart, ((MdLineBlock)block).Line, attachmentsDir);
            }
        }
    }

    private const int BodySize = 22;
    private static readonly int[] HeadingSizes = [32, 28, 24, 22, 22, 22];

    private static void AppendLine(Body body, MainDocumentPart mainPart, MdLine line, string attachmentsDir)
    {
        switch (line.Kind)
        {
            case MdLineKind.Fence:
                return; // a code block's ``` lines are marks, not text
            case MdLineKind.Code:
                body.AppendChild(CreateCodeParagraph(line.Source));
                return;
            case MdLineKind.Rule:
                body.AppendChild(new Paragraph(new ParagraphProperties(
                    new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4, Space = 1 }))));
                return;
        }

        var size = line.Kind == MdLineKind.Heading ? HeadingSizes[line.Level - 1] : BodySize;
        Paragraph NewParagraph() => line.Kind switch
        {
            MdLineKind.Heading => HeadingParagraph(),
            MdLineKind.Bullet or MdLineKind.Numbered or MdLineKind.Task => ListParagraph(line),
            MdLineKind.Quote => QuoteParagraph(),
            _ => new Paragraph()
        };
        AppendPieces(body, mainPart, attachmentsDir, line.Pieces, size,
            bold: line.Kind == MdLineKind.Heading, italic: line.Kind == MdLineKind.Quote,
            color: line.Kind == MdLineKind.Quote ? GrayHex : DarkHex, newParagraph: NewParagraph);
    }

    /// <summary>
    /// One line's pieces as Word runs, into paragraphs made by <paramref name="newParagraph"/>.
    /// A picture (same rule as the app: a {{file}} whose file is in the note's folder) is a
    /// paragraph of its own, so the line's text around it goes before and after it. A line
    /// with nothing in it is still a paragraph, as a blank line.
    /// </summary>
    private static void AppendPieces(OpenXmlElement into, MainDocumentPart? mainPart, string? attachmentsDir,
        IEnumerable<MdSpan> pieces, int size, bool bold, bool italic, string color, Func<Paragraph> newParagraph)
    {
        Paragraph? current = null;
        var any = false;
        foreach (var piece in pieces)
        {
            if (piece.Kind == MdSpanKind.Mark) continue;
            if (piece.Kind == MdSpanKind.Attachment && mainPart != null && attachmentsDir != null
                && FlowDocumentHelper.IsAttachment(NoteMarkdown.AttachmentName(piece.Text), attachmentsDir))
            {
                if (current != null) into.AppendChild(current);
                current = null;
                AppendAttachment(into, mainPart, attachmentsDir, NoteMarkdown.AttachmentName(piece.Text));
                any = true;
                continue;
            }
            var text = piece.Kind == MdSpanKind.NoteLink ? NoteMarkdown.LinkLabel(piece.Text) : piece.Text;
            current ??= newParagraph();
            current.AppendChild(piece.Kind == MdSpanKind.Code
                ? CreateCodeRun(text, size)
                : CreateRun(text, size, bold || piece.Bold, color, italic || piece.Italic));
        }
        if (current != null)
            into.AppendChild(current);
        else if (!any)
            into.AppendChild(newParagraph());
    }

    private static Paragraph HeadingParagraph() =>
        new(new ParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = "200", After = "80" }));

    /// <summary>A list line: indented by its depth, with its bullet, number or task box.</summary>
    private static Paragraph ListParagraph(MdLine line)
    {
        var depth = line.Level / 2;
        var marker = line.Kind switch
        {
            MdLineKind.Numbered => line.Prefix.Trim() + " ",
            MdLineKind.Task => (line.Checked ? "☑" : "☐") + "  ",
            _ => "•  "
        };
        var para = new Paragraph(new ParagraphProperties(
            new SpacingBetweenLines { After = "40" },
            new Indentation { Left = (540 + depth * 360).ToString(), Hanging = "270" }));
        para.AppendChild(CreateRun(marker, BodySize, color: AccentBlueHex));
        return para;
    }

    private static Paragraph QuoteParagraph() =>
        new(new ParagraphProperties(
            new ParagraphBorders(new LeftBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 12, Space = 8 }),
            new Indentation { Left = "360" }));

    private static Paragraph CreateCodeParagraph(string text)
    {
        var para = new Paragraph(new ParagraphProperties(
            new Shading { Val = ShadingPatternValues.Clear, Fill = CodeFillHex },
            new SpacingBetweenLines { After = "0" }));
        para.AppendChild(CreateCodeRun(text, 20));
        return para;
    }

    private const string CodeFillHex = "F3F4F6";
    private const string CodeFontName = "Consolas";

    private static Run CreateCodeRun(string text, int fontSizeHalfPt)
    {
        var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        run.PrependChild(new RunProperties(
            new RunFonts { Ascii = CodeFontName, HighAnsi = CodeFontName },
            new FontSize { Val = Math.Min(fontSizeHalfPt, 20).ToString() },
            new Shading { Val = ShadingPatternValues.Clear, Fill = CodeFillHex }));
        return run;
    }

    /// <summary>A note's table as a Word table: header row bold and shaded, columns
    /// aligned as the separator line says.</summary>
    private static Table CreateTable(MdTable md)
    {
        var table = new Table(new TableProperties(
            new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 },
                new LeftBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 },
                new BottomBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 },
                new RightBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 },
                new InsideHorizontalBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 },
                new InsideVerticalBorder { Val = BorderValues.Single, Color = LightGrayHex, Size = 4 }),
            new TableCellMarginDefault(
                new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa })));

        var columns = md.ColumnCount;
        var grid = new TableGrid();
        for (var c = 0; c < columns; c++)
            grid.AppendChild(new GridColumn { Width = (9000 / columns).ToString() });
        table.AppendChild(grid);
        for (var r = 0; r < md.Rows.Count; r++)
        {
            var header = r == 0;
            var row = new TableRow();
            if (header)
                row.AppendChild(new TableRowProperties(new TableHeader()));
            for (var c = 0; c < columns; c++)
            {
                var cellText = c < md.Rows[r].Cells.Count ? md.Rows[r].Cells[c] : "";
                var justify = (c < md.Aligns.Count ? md.Aligns[c] : MdAlign.Default) switch
                {
                    MdAlign.Center => JustificationValues.Center,
                    MdAlign.Right => JustificationValues.Right,
                    _ => JustificationValues.Left
                };
                var cell = new TableCell();
                if (header)
                    cell.AppendChild(new TableCellProperties(new Shading { Val = ShadingPatternValues.Clear, Fill = CodeFillHex }));
                AppendPieces(cell, null, null, NoteMarkdown.Inline(cellText), 20, bold: header, italic: false, color: DarkHex,
                    newParagraph: () => new Paragraph(new ParagraphProperties(
                        new SpacingBetweenLines { After = "0" }, new Justification { Val = justify })));
                row.AppendChild(cell);
            }
            table.AppendChild(row);
        }
        return table;
    }

    private static void AppendAttachment(OpenXmlElement body, MainDocumentPart mainPart, string attachmentsDir, string filename)
    {
        var path = Path.Combine(attachmentsDir, filename);

        if (FlowDocumentHelper.IsImageFile(filename) && TryGetImagePartType(filename, out var partType))
        {
            try
            {
                body.AppendChild(CreateImageParagraph(mainPart, path, partType));
                return;
            }
            catch
            {
                // Unreadable/corrupt image -- fall through to the filename style,
                // mirroring the in-app renderer's fallback.
            }
        }

        body.AppendChild(CreateStyledParagraph(filename, 18, color: AccentBlueHex));
    }

    private static bool TryGetImagePartType(string filename, out PartTypeInfo partType)
    {
        switch (Path.GetExtension(filename).ToLowerInvariant())
        {
            case ".png": partType = ImagePartType.Png; return true;
            case ".jpg" or ".jpeg": partType = ImagePartType.Jpeg; return true;
            case ".gif": partType = ImagePartType.Gif; return true;
            case ".bmp": partType = ImagePartType.Bmp; return true;
            default: partType = ImagePartType.Png; return false; // e.g. .webp -- Word can't host it
        }
    }

    // Page width inside the default margins is ~6.5"; cap images a bit under it.
    private const double MaxImageInches = 6.0;
    private const int EmusPerInch = 914400;

    private static Paragraph CreateImageParagraph(MainDocumentPart mainPart, string path, PartTypeInfo partType)
    {
        // Header-only decode for natural size in inches (same pattern as the
        // in-app thumbnail renderer).
        double widthIn, heightIn;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var dpiX = frame.DpiX > 1 ? frame.DpiX : 96.0;
            var dpiY = frame.DpiY > 1 ? frame.DpiY : 96.0;
            widthIn = frame.PixelWidth / dpiX;
            heightIn = frame.PixelHeight / dpiY;
        }

        // Shrink-to-fit only, never upscale.
        if (widthIn > MaxImageInches)
        {
            heightIn *= MaxImageInches / widthIn;
            widthIn = MaxImageInches;
        }
        var widthEmu = (long)(widthIn * EmusPerInch);
        var heightEmu = (long)(heightIn * EmusPerInch);

        var imagePart = mainPart.AddImagePart(partType);
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            imagePart.FeedData(fs);
        var relId = mainPart.GetIdOfPart(imagePart);

        var name = Path.GetFileName(path);
        var drawing = new Drawing(
            new DW.Inline(
                new DW.Extent { Cx = widthEmu, Cy = heightEmu },
                new DW.DocProperties { Id = 1U, Name = name },
                new A.Graphic(
                    new A.GraphicData(
                        new PIC.Picture(
                            new PIC.NonVisualPictureProperties(
                                new PIC.NonVisualDrawingProperties { Id = 0U, Name = name },
                                new PIC.NonVisualPictureDrawingProperties()),
                            new PIC.BlipFill(
                                new A.Blip { Embed = relId },
                                new A.Stretch(new A.FillRectangle())),
                            new PIC.ShapeProperties(
                                new A.Transform2D(
                                    new A.Offset { X = 0L, Y = 0L },
                                    new A.Extents { Cx = widthEmu, Cy = heightEmu }),
                                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
            {
                DistanceFromTop = 0U, DistanceFromBottom = 0U,
                DistanceFromLeft = 0U, DistanceFromRight = 0U
            });

        var para = new Paragraph(new Run(drawing));
        para.ParagraphProperties = new ParagraphProperties(
            new SpacingBetweenLines { Before = "80", After = "80" });
        return para;
    }

    private static void AppendMetadataTable(Body body, Note note)
    {
        var rows = new List<(string label, string value)>();
        if (!string.IsNullOrWhiteSpace(note.Project))
            rows.Add(("Project", note.Project));
        rows.Add(("Priority", note.Priority.ToString()));
        rows.Add(("Status", note.Status.ToString()));
        rows.Add(("Created", note.Created.ToString("MMMM d, yyyy")));
        if (!string.IsNullOrWhiteSpace(note.Branch))
            rows.Add(("Branch", note.Branch));

        var table = new Table();

        // Table properties — no visible borders, fixed width
        var tblProps = new TableProperties(
            new TableWidth { Width = "9000", Type = TableWidthUnitValues.Dxa },
            new TableBorders(
                new TopBorder { Val = BorderValues.None },
                new LeftBorder { Val = BorderValues.None },
                new BottomBorder { Val = BorderValues.None },
                new RightBorder { Val = BorderValues.None },
                new InsideHorizontalBorder { Val = BorderValues.None },
                new InsideVerticalBorder { Val = BorderValues.None }),
            new TableCellMarginDefault(
                new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa }));
        table.AppendChild(tblProps);
        table.AppendChild(new TableGrid(new GridColumn { Width = "2000" }, new GridColumn { Width = "7000" }));

        foreach (var (label, value) in rows)
        {
            var row = new TableRow();

            // Label cell
            var labelCell = new TableCell();
            labelCell.AppendChild(new TableCellProperties(
                new TableCellWidth { Width = "2000", Type = TableWidthUnitValues.Dxa }));
            var labelPara = CreateStyledParagraph(label, 18, bold: true, color: GrayHex);
            labelPara.ParagraphProperties ??= new ParagraphProperties();
            labelPara.ParagraphProperties.AppendChild(new SpacingBetweenLines { After = "0" });
            labelCell.AppendChild(labelPara);
            row.AppendChild(labelCell);

            // Value cell
            var valueCell = new TableCell();
            valueCell.AppendChild(new TableCellProperties(
                new TableCellWidth { Width = "7000", Type = TableWidthUnitValues.Dxa }));
            var valuePara = CreateStyledParagraph(value, 18, color: DarkHex);
            valuePara.ParagraphProperties ??= new ParagraphProperties();
            valuePara.ParagraphProperties.AppendChild(new SpacingBetweenLines { After = "0" });
            valueCell.AppendChild(valuePara);
            row.AppendChild(valueCell);

            table.AppendChild(row);
        }

        body.AppendChild(table);
    }

    private static Paragraph CreateStyledParagraph(string text, int fontSizeHalfPt,
        bool bold = false, string? color = null)
    {
        var run = CreateRun(text, fontSizeHalfPt, bold, color);
        return new Paragraph(run);
    }

    // Run properties in the order Word's schema gives them.
    private static Run CreateRun(string text, int fontSizeHalfPt,
        bool bold = false, string? color = null, bool italic = false)
    {
        var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        var rp = new RunProperties();
        rp.AppendChild(new RunFonts { Ascii = FontName, HighAnsi = FontName });
        if (bold)
            rp.AppendChild(new Bold());
        if (italic)
            rp.AppendChild(new Italic());
        if (color != null)
            rp.AppendChild(new Color { Val = color });
        rp.AppendChild(new FontSize { Val = fontSizeHalfPt.ToString() });
        run.PrependChild(rp);
        return run;
    }

    private static void AppendPageBreak(Body body)
    {
        body.AppendChild(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
    }
}
