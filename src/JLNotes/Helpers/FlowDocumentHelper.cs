using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JLNotes.Helpers;

public static class FlowDocumentHelper
{
    // Scheme'd URLs plus bare www. domains ("www.corvascular.com").
    private static readonly Regex UrlRegex = new(@"(?:https?://|www\.)\S+", RegexOptions.Compiled);
    // Task-list line: optional indent, "- [ ]" / "- [x]", optional trailing space.
    private static readonly Regex CheckboxLineRegex = new(@"^(\s*)- \[( |x|X)\] ?", RegexOptions.Compiled);
    // Theme resource keys (defined in Resources/Colors.xaml and LightColors.xaml).
    // Referenced dynamically so note bodies follow the active theme; hardcoded
    // dark-theme hex values were unreadable on the light theme.
    private const string TextPrimaryBrushKey = "TextPrimaryBrush";
    private const string AccentBlueBrushKey = "AccentBlueBrush";
    private const string BorderSubtleBrushKey = "BorderSubtleBrush";
    private const string TextMutedBrushKey = "TextMutedBrush";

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

    /// <param name="links">Turns [[note]] links into links that open their note.
    /// Without it they stay plain text (Word export, tests).</param>
    public static FlowDocument BuildDocument(string bodyText, string attachmentsDir, Services.NoteIndex? links = null)
    {
        var doc = new FlowDocument
        {
            Background = Brushes.Transparent,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            PagePadding = new Thickness(0)
        };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, TextPrimaryBrushKey);

        if (string.IsNullOrEmpty(bodyText))
        {
            doc.Blocks.Add(new Paragraph());
            return doc;
        }

        // Split the body text by attachment tokens, keeping the captures
        var parts = Models.Note.AttachmentToken.Split(bodyText);

        // parts[0] is text before first match, parts[1] is first capture group,
        // parts[2] is text between first and second match, etc.
        // Even indices are plain text, odd indices are captured filenames.

        // We need to build paragraphs. Plain text may contain \n which means new paragraphs.
        // Attachment tokens are inline elements within the current paragraph.

        var currentParagraph = new Paragraph();
        doc.Blocks.Add(currentParagraph);

        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0)
            {
                // Plain text segment — split on newlines for paragraph breaks
                var textLines = parts[i].Split('\n');
                for (int j = 0; j < textLines.Length; j++)
                {
                    if (j > 0)
                    {
                        // New paragraph for each \n
                        currentParagraph = new Paragraph();
                        doc.Blocks.Add(currentParagraph);
                    }

                    if (textLines[j].Length > 0)
                    {
                        AddTextLine(currentParagraph, textLines[j], links);
                    }
                }
            }
            else
            {
                var token = parts[i];
                if (IsAttachment(token, attachmentsDir))
                    currentParagraph.Inlines.Add(CreateAttachmentInline(token, attachmentsDir));
                else
                    currentParagraph.Inlines.Add(new Run("{{" + token + "}}"));
            }
        }

        return doc;
    }

    public static string SerializeDocument(FlowDocument doc)
    {
        var sb = new StringBuilder();
        var isFirstParagraph = true;

        foreach (var block in doc.Blocks)
        {
            if (block is Paragraph paragraph)
            {
                if (!isFirstParagraph)
                    sb.Append('\n');
                isFirstParagraph = false;

                foreach (var inline in paragraph.Inlines)
                    AppendInlineText(sb, inline);
            }
        }

        return sb.ToString();
    }

    private static void AppendInlineText(StringBuilder sb, Inline inline)
    {
        if (inline is Run run)
        {
            sb.Append(run.Text);
        }
        else if (inline is InlineUIContainer container)
        {
            if (container.Child is CheckBox checkBox)
            {
                // Task checkbox: live IsChecked state writes back as markdown.
                sb.Append(checkBox.Tag as string ?? "");
                sb.Append(checkBox.IsChecked == true ? "- [x] " : "- [ ] ");
            }
            else if (container.Child is FrameworkElement element && element.Tag is string tagValue)
            {
                sb.Append("{{");
                sb.Append(tagValue);
                sb.Append("}}");
            }
        }
        else if (inline is Span span)
        {
            // Hyperlinks (and any other Span) serialize as their plain text.
            foreach (var child in span.Inlines)
                AppendInlineText(sb, child);
        }
    }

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

    /// <summary>One text line into a paragraph: a leading "- [ ]"/"- [x]" becomes a
    /// live checkbox (only at true line start), and URLs and [[note]] links become
    /// Ctrl+Click hyperlinks.</summary>
    private static void AddTextLine(Paragraph paragraph, string text, Services.NoteIndex? links)
    {
        if (paragraph.Inlines.Count == 0)
        {
            var m = CheckboxLineRegex.Match(text);
            if (m.Success)
            {
                var isChecked = m.Groups[2].Value is "x" or "X";
                paragraph.Inlines.Add(CreateCheckboxInline(m.Groups[1].Value, isChecked));
                text = text[m.Length..];
            }
        }
        AddTextWithNoteLinks(paragraph, text, links);
    }

    /// <summary>[[note]] links, then URLs in the text between them. A note link keeps
    /// its exact text, so saving writes it back unchanged.</summary>
    private static void AddTextWithNoteLinks(Paragraph paragraph, string text, Services.NoteIndex? links)
    {
        if (links == null)
        {
            AddTextWithLinks(paragraph, text);
            return;
        }

        var pos = 0;
        foreach (Match m in Models.Note.LinkToken.Matches(text))
        {
            AddTextWithLinks(paragraph, text[pos..m.Index]);
            paragraph.Inlines.Add(CreateNoteLink(m.Value, m.Groups[1].Value.Trim(), links));
            pos = m.Index + m.Length;
        }
        AddTextWithLinks(paragraph, text[pos..]);
    }

    private static Hyperlink CreateNoteLink(string text, string target, Services.NoteIndex links)
    {
        var note = links.Resolve(target);
        var link = new Hyperlink(new Run(text))
        {
            ToolTip = note != null ? note.Title + Environment.NewLine + "Ctrl+Click to open" : $"No note named \"{target}\"",
            Cursor = Cursors.Hand
        };
        link.SetResourceReference(TextElement.ForegroundProperty, note != null ? AccentBlueBrushKey : TextMutedBrushKey);
        link.Click += (_, _) => links.RequestOpen(target);
        return link;
    }

    private static InlineUIContainer CreateCheckboxInline(string indent, bool isChecked)
    {
        var checkBox = new CheckBox
        {
            IsChecked = isChecked,
            Tag = indent, // original leading whitespace, restored on serialize
            Margin = new Thickness(indent.Length * 7, 0, 5, 0),
            Cursor = Cursors.Hand
        };
        return new InlineUIContainer(checkBox) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static void AddTextWithLinks(Paragraph paragraph, string text)
    {
        if (text.Length == 0) return;

        var pos = 0;
        foreach (Match m in UrlRegex.Matches(text))
        {
            var url = TrimUrlEnd(m.Value);
            if (url.Length == 0) continue;
            if (m.Index > pos)
                paragraph.Inlines.Add(new Run(text[pos..m.Index]));
            paragraph.Inlines.Add(CreateHyperlink(url));
            pos = m.Index + url.Length;
        }
        if (pos < text.Length)
            paragraph.Inlines.Add(new Run(text[pos..]));
    }

    // \S+ grabs trailing punctuation ("see https://x.com." / "(https://x.com)") --
    // peel it off so the link target is the bare URL. A ')' stays only while it
    // balances a '(' inside the URL (e.g. wikipedia's "Foo_(bar)").
    private static string TrimUrlEnd(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?' or '\'' or '"' or '>' ||
                (last == ')' && url.Count(c => c == ')') > url.Count(c => c == '(')))
                url = url[..^1];
            else
                break;
        }
        return url;
    }

    private static Hyperlink CreateHyperlink(string url)
    {
        var link = new Hyperlink(new Run(url))
        {
            ToolTip = url + Environment.NewLine + "Ctrl+Click to open",
            Cursor = Cursors.Hand
        };
        link.SetResourceReference(TextElement.ForegroundProperty, AccentBlueBrushKey);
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
