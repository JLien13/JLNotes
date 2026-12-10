using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JLNotes.ViewModels;

namespace JLNotes.Behaviors;

public static class RichTextBoxBehavior
{
    private static Popup? _activePopup;
    private static bool _isProcessingMove;
    private static bool _hoverSuppressed;
    private static DateTime _lastClickTime = DateTime.MinValue;
    private static string? _lastClickedFile;

    #region Document attached property

    public static readonly DependencyProperty DocumentProperty =
        DependencyProperty.RegisterAttached(
            "Document",
            typeof(FlowDocument),
            typeof(RichTextBoxBehavior),
            new PropertyMetadata(null, OnDocumentChanged));

    public static FlowDocument? GetDocument(DependencyObject obj) =>
        (FlowDocument?)obj.GetValue(DocumentProperty);

    public static void SetDocument(DependencyObject obj, FlowDocument? value) =>
        obj.SetValue(DocumentProperty, value);

    private static void OnDocumentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBox rtb) return;

        // Clean up
        KillPopup();

        rtb.IsVisibleChanged -= OnEditorVisibleChanged;
        rtb.IsVisibleChanged += OnEditorVisibleChanged;
        ShowDocument(rtb);

        if (e.NewValue is FlowDocument)
        {
            // Lets embedded controls work while editable: task checkboxes toggle
            // on click, hyperlinks open on Ctrl+Click.
            rtb.IsDocumentEnabled = true;

            rtb.RemoveHandler(UIElement.DropEvent, (DragEventHandler)OnDrop);
            rtb.RemoveHandler(UIElement.DragOverEvent, (DragEventHandler)OnDragOver);
            rtb.PreviewMouseLeftButtonDown -= OnPreviewMouseDown;
            rtb.MouseMove -= OnMouseMove;
            rtb.MouseLeave -= OnMouseLeave;
            rtb.PreviewKeyDown -= OnPreviewKeyDown;
            rtb.TextChanged -= OnTextChanged;
            DataObject.RemovePastingHandler(rtb, OnPaste);
            DataObject.RemoveCopyingHandler(rtb, OnCopying);

            rtb.AddHandler(UIElement.DropEvent, (DragEventHandler)OnDrop, true);
            rtb.AddHandler(UIElement.DragOverEvent, (DragEventHandler)OnDragOver, true);
            rtb.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
            rtb.MouseMove += OnMouseMove;
            rtb.MouseLeave += OnMouseLeave;
            rtb.PreviewKeyDown += OnPreviewKeyDown;
            rtb.TextChanged += OnTextChanged;
            DataObject.AddPastingHandler(rtb, OnPaste);
            DataObject.AddCopyingHandler(rtb, OnCopying);
            AddMarkdownCommands(rtb);
        }
    }

    private static void OnEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        ShowDocument((RichTextBox)sender);

    // A FlowDocument can belong to only one RichTextBox, and WPF keeps collapsed editors
    // alive and bound to their note (a closed card, the split pane in list view). So an
    // editor hidden inside the showing window holds a blank page, which leaves the note's
    // document free for the editor on screen. Hiding the whole window to the tray changes
    // nothing, so the caret is still there when it comes back.
    private static void ShowDocument(RichTextBox rtb)
    {
        var hiddenInWindow = !rtb.IsVisible && Window.GetWindow(rtb)?.IsVisible == true;
        var document = hiddenInWindow ? null : GetDocument(rtb);
        if (document == null || !ReferenceEquals(rtb.Document, document))
            rtb.Document = document ?? new FlowDocument();
    }

    #endregion

    #region Typing

    // A line typed in is drawn again once typing pauses this long (FlowDocumentHelper
    // .RedrawChangedLines), so "## " makes a heading and "**" around a word makes it bold.
    private static readonly TimeSpan RedrawAfter = TimeSpan.FromMilliseconds(250);

    private static readonly DependencyProperty RedrawTimerProperty =
        DependencyProperty.RegisterAttached("RedrawTimer", typeof(System.Windows.Threading.DispatcherTimer), typeof(RichTextBoxBehavior));

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not RichTextBox rtb) return;
        // Undo and Redo put back lines as they were; drawing them again would be a change
        // of its own, and would throw away what Redo can bring back.
        if (e.UndoAction is UndoAction.Undo or UndoAction.Redo) return;
        if (rtb.GetValue(RedrawTimerProperty) is not System.Windows.Threading.DispatcherTimer timer)
        {
            timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, rtb.Dispatcher)
            {
                Interval = RedrawAfter
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (rtb.CanRedo) return;
                // Only the look changes: a line is drawn in full before it takes the old
                // one's place, so if drawing fails the text is exactly as it was.
                try { JLNotes.Helpers.FlowDocumentHelper.RedrawChangedLines(rtb); }
                catch { }
            };
            rtb.SetValue(RedrawTimerProperty, timer);
        }
        timer.Stop();
        timer.Start();
    }

    // Shift+Enter starts a new line, as Enter does: a note's lines are its paragraphs, and a
    // line break inside one would read back as a new line anyway. In a table cell neither
    // does anything, since a cell is one line of its table.
    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not RichTextBox rtb) return;
        if (JLNotes.Helpers.FlowDocumentHelper.IsInTableCell(rtb.CaretPosition))
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Shift) return;
        EditingCommands.EnterParagraphBreak.Execute(null, rtb);
        e.Handled = true;
    }

    // Formatting is markdown typed into the note. Ctrl+B and Ctrl+I type the marks; the
    // editor's other formatting keys (underline, alignment, font size, lists, indents)
    // would change only the look and be lost on save, so they do nothing.
    private static readonly RoutedUICommand[] LookOnlyCommands =
    [
        EditingCommands.ToggleUnderline, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript,
        EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize,
        EditingCommands.AlignLeft, EditingCommands.AlignCenter, EditingCommands.AlignRight, EditingCommands.AlignJustify,
        EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering,
        EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation
    ];

    private static readonly DependencyProperty HasMarkdownCommandsProperty =
        DependencyProperty.RegisterAttached("HasMarkdownCommands", typeof(bool), typeof(RichTextBoxBehavior));

    private static void AddMarkdownCommands(RichTextBox rtb)
    {
        if ((bool)rtb.GetValue(HasMarkdownCommandsProperty)) return;
        rtb.SetValue(HasMarkdownCommandsProperty, true);

        rtb.CommandBindings.Add(new CommandBinding(EditingCommands.ToggleBold,
            (_, e) => { JLNotes.Helpers.FlowDocumentHelper.ToggleMarks(rtb, "**"); e.Handled = true; }));
        rtb.CommandBindings.Add(new CommandBinding(EditingCommands.ToggleItalic,
            (_, e) => { JLNotes.Helpers.FlowDocumentHelper.ToggleMarks(rtb, "*"); e.Handled = true; }));
        foreach (var command in LookOnlyCommands)
            rtb.CommandBindings.Add(new CommandBinding(command, (_, e) => e.Handled = true));
    }

    #endregion

    #region Drag-drop

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (sender is not RichTextBox rtb) return;
            if (rtb.DataContext is not NoteItemViewModel vm) return;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                vm.HandleImageDrop(files, rtb);
                e.Handled = true;
            }
        }
        catch { }
    }

    #endregion

    #region Clipboard paste

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            if (sender is not RichTextBox rtb) return;
            var vm = rtb.DataContext as NoteItemViewModel;

            // Image files copied in Explorer
            if (e.DataObject.GetDataPresent(DataFormats.FileDrop))
            {
                e.CancelCommand();
                if (vm != null && e.DataObject.GetData(DataFormats.FileDrop) is string[] files)
                    vm.HandleImageDrop(files, rtb);
                return;
            }

            // Raw bitmap (Win+Shift+S, PrintScreen, browser "Copy image").
            // Pastes that also carry text (e.g. Word selections) go in as their text,
            // below. Without this handler WPF would render the bitmap in the editor
            // but SerializeDocument would have no text to save for it.
            if (vm != null &&
                e.DataObject.GetDataPresent(DataFormats.Bitmap) &&
                !e.DataObject.GetDataPresent(DataFormats.UnicodeText) &&
                (e.DataObject.GetData(DataFormats.Bitmap) as BitmapSource
                 ?? (Clipboard.ContainsImage() ? Clipboard.GetImage() : null)) is { } image)
            {
                e.CancelCommand();
                vm.HandleImagePaste(image, rtb);
                return;
            }

            // Everything else goes in as plain text: the editor only ever holds what a
            // note's markdown draws, so whatever is pasted reads back exactly as it looks.
            // (Formatted text from Word or a web page would show, then lose its lists on save.)
            if (PlainText(e.DataObject) is not { } text)
            {
                e.CancelCommand();
                return;
            }
            // A table cell is one line of its table.
            if (JLNotes.Helpers.FlowDocumentHelper.IsInTableCell(rtb.Selection.Start))
                text = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            e.DataObject = new DataObject(DataFormats.UnicodeText, text);
            e.FormatToApply = DataFormats.UnicodeText;
        }
        catch { }
    }

    private static string? PlainText(IDataObject data)
    {
        if (data.GetData(DataFormats.UnicodeText) is string unicode) return unicode;
        if (data.GetData(DataFormats.Text) is string text) return text;
        if (data.GetData(DataFormats.Rtf) is string rtf)
        {
            var doc = new FlowDocument();
            var range = new TextRange(doc.ContentStart, doc.ContentEnd);
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(rtf));
            range.Load(stream, DataFormats.Rtf);
            return JLNotes.Helpers.FlowDocumentHelper.SerializeDocument(doc);
        }
        return null;
    }

    // Copying gives the note's own text (its markdown), so a copied task line or table
    // row pastes back into a note as the same thing. Other programs still get the
    // formatted copy as well.
    private static void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        try
        {
            if (sender is not RichTextBox rtb || rtb.Selection.IsEmpty) return;
            var text = JLNotes.Helpers.FlowDocumentHelper.SerializeRange(rtb.Document, rtb.Selection.Start, rtb.Selection.End);
            e.DataObject.SetData(DataFormats.UnicodeText, text);
            e.DataObject.SetData(DataFormats.Text, text);
        }
        catch { }
    }

    #endregion

    #region Click to open

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            // Always kill popup and suppress hover on any click
            KillPopup();
            _hoverSuppressed = true;

            if (sender is not RichTextBox rtb) return;

            var element = SafeHitTest(rtb, e.GetPosition(rtb));
            if (element == null) return;

            var filePath = GetAttachmentFilePath(rtb, element);
            if (filePath == null || !File.Exists(filePath)) return;

            // Debounce: same file within 2 seconds
            var now = DateTime.UtcNow;
            if (filePath == _lastClickedFile && (now - _lastClickTime).TotalSeconds < 2)
            {
                e.Handled = true;
                return;
            }
            _lastClickedFile = filePath;
            _lastClickTime = now;

            // Flash: dim briefly (foreground for link text, opacity for thumbnails)
            var linkBlock = element as TextBlock;
            var originalBrush = linkBlock?.Foreground;
            var originalOpacity = element.Opacity;
            if (linkBlock != null)
                linkBlock.Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x99, 0xAA));
            else
                element.Opacity = 0.5;
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            timer.Tick += (_, _) =>
            {
                try
                {
                    if (linkBlock != null && originalBrush != null)
                        linkBlock.Foreground = originalBrush;
                    else
                        element.Opacity = originalOpacity;
                }
                catch { }
                timer.Stop();
                // Re-enable hover after flash completes
                _hoverSuppressed = false;
            };
            timer.Start();

            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
            e.Handled = true;
        }
        catch { }
    }

    #endregion

    #region Hover to preview

    private static void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_isProcessingMove || _hoverSuppressed) return;
        _isProcessingMove = true;

        try
        {
            if (sender is not RichTextBox rtb) { return; }

            var element = SafeHitTest(rtb, e.GetPosition(rtb));

            // Hover preview only applies to link-style attachments — inline
            // thumbnails already show the image, so no popup for those.
            if (element is not TextBlock textBlock)
            {
                KillPopup();
                return;
            }

            // Already showing popup for this element
            if (_activePopup != null && ReferenceEquals(_activePopup.Tag, textBlock)) return;

            KillPopup();

            var filePath = GetAttachmentFilePath(rtb, textBlock);
            if (filePath == null || !File.Exists(filePath)) return;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            var image = new Image
            {
                Source = bitmap,
                MaxWidth = 300,
                MaxHeight = 300
            };

            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1a, 0x1a, 0x2e)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2a, 0x2a, 0x4a)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4),
                Child = image
            };

            _activePopup = new Popup
            {
                Child = border,
                PlacementTarget = rtb,
                Placement = PlacementMode.Mouse,
                AllowsTransparency = true,
                IsHitTestVisible = false,
                StaysOpen = true,
                Tag = textBlock,
                IsOpen = true
            };
        }
        catch
        {
            KillPopup();
        }
        finally
        {
            _isProcessingMove = false;
        }
    }

    private static void OnMouseLeave(object sender, MouseEventArgs e)
    {
        try { KillPopup(); } catch { }
    }

    #endregion

    #region Popup management

    private static void KillPopup()
    {
        try
        {
            if (_activePopup != null)
            {
                _activePopup.IsOpen = false;
                _activePopup.Child = null;
                _activePopup = null;
            }
        }
        catch
        {
            _activePopup = null;
        }
    }

    #endregion

    #region Hit testing

    private static FrameworkElement? SafeHitTest(RichTextBox rtb, Point position)
    {
        try
        {
            var result = VisualTreeHelper.HitTest(rtb, position);
            if (result?.VisualHit == null) return null;

            // Attachment inlines are a TextBlock (link style) or a Border
            // wrapping an Image (thumbnail style), marked by a string Tag.
            DependencyObject? current = result.VisualHit;
            while (current != null && current != rtb)
            {
                if (current is TextBlock or Border &&
                    current is FrameworkElement fe && fe.Tag is string)
                    return fe;
                current = VisualTreeHelper.GetParent(current);
            }
        }
        catch { }
        return null;
    }

    private static string? GetAttachmentFilePath(RichTextBox rtb, FrameworkElement element)
    {
        try
        {
            if (element.Tag is not string filename) return null;
            if (rtb.DataContext is not NoteItemViewModel vm) return null;
            return Path.Combine(vm.AttachmentsDir, filename);
        }
        catch { return null; }
    }

    #endregion

    #region Upload button

    public static readonly DependencyProperty IsUploadButtonProperty =
        DependencyProperty.RegisterAttached(
            "IsUploadButton",
            typeof(bool),
            typeof(RichTextBoxBehavior),
            new PropertyMetadata(false, OnIsUploadButtonChanged));

    public static bool GetIsUploadButton(DependencyObject obj) =>
        (bool)obj.GetValue(IsUploadButtonProperty);

    public static void SetIsUploadButton(DependencyObject obj, bool value) =>
        obj.SetValue(IsUploadButtonProperty, value);

    private static void OnIsUploadButtonChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button) return;
        if (e.NewValue is true)
            button.Click += OnUploadClick;
        else
            button.Click -= OnUploadClick;
    }

    private static void OnUploadClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button button) return;
            if (button.DataContext is not NoteItemViewModel vm) return;

            if (button.Parent is FrameworkElement grid &&
                grid.Parent is FrameworkElement container)
            {
                var rtb = FindChild<RichTextBox>(container);
                if (rtb != null)
                    vm.HandleImageUpload(rtb);
            }
        }
        catch { }
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        try
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) return match;
                var result = FindChild<T>(child);
                if (result != null) return result;
            }
        }
        catch { }
        return null;
    }

    #endregion
}
