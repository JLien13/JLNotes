# Notes shown formatted, with one markdown reader

Recommendation and build, task JLMINIPC-109, 2026-12-09. JL picked both recommended
choices: marks kept on screen but faint, and tables drawn as tables.

## Why

JL reads far more than he writes, and what he reads is markdown written by Claude.

- 679 notes in the shared folder; only 1 was made with the + button.
- Markdown in them: headings in 539 notes (4,859 lines), bold in 600, inline code in 572,
  bullet lists in 593, numbered lists in 354, tables in 188 (4,412 lines), code blocks in 97.
- Before this, the note pane drew one plain line per paragraph: `## Context`, `**Seen:**` and
  `| 0 | The photo |` all showed exactly as typed. None of the table rows are padded, so a
  table was unreadable in any font.
- Word export had its own second reading of markdown (`#`, `##`, `###` and `- ` only), so a
  note meant one thing on screen and another in Word.

Two save bugs were proven on 41ab232 with a scratch program, and are fixed here:

1. Shift+Enter joined lines: "line one", Shift+Enter, "line two" saved as "line oneline two".
2. A list pasted from Word showed, then was dropped on save: only paragraphs were read back.

## Design rules

- **The file is the one truth.** The note format does not change; nothing to migrate.
  Claude, `jln`, sync, history and the two-versions handling are untouched.
- **Every character stays in the editor.** Marks like `##`, `**` and backticks stay in the
  text, drawn faint; the words they wrap get the formatting. Editing in place is as before
  (no Edit button, no mode switch), and opening a note never writes its file.
- **One reader of note markdown** (`NoteMarkdown`), used by the screen, Word export and the
  list of a note's links.

## What was built

### `Helpers/NoteMarkdown.cs`: the one body grammar (no WPF)

- `Read(body)` gives blocks in order, each keeping its lines exactly: a line (heading 1 to 6,
  bullet, numbered, task, quote, rule, code fence, code, text) or a table (rows of cells, the
  separator line, column alignment).
- `Inline(text)` gives the pieces of a line: text, marks, code, web addresses, `[[note]]`
  links and `{{picture}}` tokens, each with its exact text and its bold and italic.
- A paragraph wrapped over several lines (a list item and the lines under it, or text lines
  with no blank line between) is read whole, so bold that starts on one line and ends on the
  next is bold on both. Each line still keeps exactly its own text.
- Invariant, tested: joining the blocks gives the body back; joining a line's pieces gives
  the line back.
- The checkbox and web address patterns moved here from `FlowDocumentHelper`.
  `Note.GetLinkTargets` asks here, so a `[[link]]` inside code is not counted in
  "Linked from": what is drawn as a link is what counts.

### Screen: `FlowDocumentHelper`

- Heading: larger and semibold, `## ` faint. Bold, italic, code: formatted, marks faint;
  code in Consolas on a tint. List lines hang under their text, marker in the accent color.
  Quote: muted with a bar. Code block: Consolas on a tint, nothing formatted inside.
- A table is a real table (header row bold and tinted, columns aligned as the separator
  says). Its cells are edited in place, cell by cell. A row nobody changed is written back
  exactly as it was; an edited row is written from its cells, a typed `|` written as `\|`.
  This replaced the planned double-click-to-edit: editing in place needs no mode, and text
  in a table can be selected and copied.
- A line's own margin is gone, so a note's lines sit together and its blank lines space it
  (before, every line had a blank line's gap).
- A line typed in is drawn again when typing pauses (250 ms): `## ` at the start makes a
  heading, a line split off a heading turns plain, ``` typed on a line makes the lines after
  it code. What each line is comes from reading the whole body again with `NoteMarkdown.Read`,
  the same reading the note was drawn from, so there is one rule for code blocks and wrapped
  bold. A line is drawn in full as a new paragraph before it takes the old one's place, so the
  text is exactly as it was even if drawing fails; the caret stays where it was.
- Every look that follows the theme is a shared style, never a theme value set on the text.
  When Enter splits a line, WPF copies the old line's own values to the new one, and a copied
  theme reference throws once it is cleared (the review found this cost the rest of a code or
  quote line). A style is copied safely.
- No redraw on Undo or Redo, and none while Redo has something to bring back.
- Ctrl+B and Ctrl+I type `**` and `*` around the selection (or take them away). The editor's
  other formatting keys (underline, alignment, font size, lists, indents) only changed the
  look and were lost on save, so they now do nothing.
- In a table cell Enter does nothing and a pasted line break becomes a space: a cell is one
  line of its table.

### One save that drops nothing: `FlowDocumentHelper.SerializeDocument`

- Every block the editor can hold reads back as text: lines as written, a line break as a new
  line, a table by rows, and a list or section that got in some other way as markdown.
- A task box keeps its marks as written (`  - [X] `); ticking it changes only the mark.
- Paste is plain text (pictures still paste as pictures), so the editor only ever holds what
  the reader drew plus what was typed.
- Copy gives the note's own text (`SerializeRange`), so a copied task line or table row pastes
  back into a note as the same thing. Inside one table cell it is that cell's text; across
  cells of one table, only the selected cells of each row, as a cut takes only them.
- Shift+Enter starts a new line, as Enter does.

### Word: `ExportService`

The body is drawn from `NoteMarkdown`: every heading level, nested bullets and numbers, task
boxes, bold, italic and code, tables as Word tables, code blocks in Consolas, quotes and rules.
The marks are left out. The document now passes Word's schema check (`OpenXmlValidator`),
which the old export did not (the default text color and the details table's borders were
written out of order).

### Theme

One new color in both themes, `CodeBackground` (a tint over whatever is behind it). A test
checks both themes define the same keys.

## Proof

- 482 tests pass. New: `NoteMarkdownTests`, `FormattedNoteTests`, `NoteEditorBehaviorTests`,
  `EditingKeepsTextTests`, `ExportServiceTests`, plus theme and link tests. The 2
  `NotesFolderTests` "cannot be read" tests fail on JLMINIPC on main as well (they pass on
  GitHub's runner).
- An independent reviewer drove a real editor and found six problems before this was shared:
  Enter mid-way through a code, quote or rule line lost the rest of the line at the next pause;
  each redraw wiped Redo; Ctrl+B and the other formatting keys drew looks that were not saved;
  cutting table cells copied whole rows; a line break in a cell was lost; and code-block state
  was decided in three places. All six are fixed above, each with a test
  (`EditingKeepsTextTests`), except Undo and Redo, which need a shown editor and were checked
  once in an invisible window: after Undo and a pause, Redo still brings the change back.
- A scratch program over all 679 real notes (read only): opened and read back unchanged
  679 of 679; every line redrawn as if typed, unchanged 679 of 679; copied whole, unchanged
  679 of 679; all 679 exported to one Word file with 0 schema errors. One note's links
  changed: a `[[link]]` written inside backticks no longer counts.
- Real notes drawn off screen (no window) in both themes and looked at: headings, bold,
  code, lists, tables and code blocks as described.
- Drawing a note takes longer than before but stays inside a blink: median note 1.6 ms
  (was 1.0), the largest (70 KB) about 70 ms (was about 25).

## Limits

- Lines Claude wrapped by hand stay on separate lines (they are separate lines in the file).
- A row or column cannot be added to a table from the editor; edit the note's text elsewhere
  or ask Claude.
- A table typed in as text shows as a table once the note is opened again.
- Typing through an input method that composes characters (Chinese, Japanese) was not tested;
  a redraw during a pause in composing may interrupt it.
- Ctrl+Z right after a line was drawn again first takes back the new look, then the typing.
  The text is never at risk; only the look lags one step.
