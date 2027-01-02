# MarkText Revive user guide

MarkText Revive is a native Markdown editor for Windows, written in C# and WPF.

[Features](#features) · [How to use it](#how-to-use-it) · [Changelog](#changelog)

This guide opens for reading only. Hold `Ctrl` and click a link to follow it, and press `Ctrl+K` to show or hide the table of contents.

## Features

### Writing

- **WYSIWYG**: write in the formatted document. Markdown marks appear only where the caret is. There is a source code mode as well.
- **Markdown**: CommonMark and GitHub Flavored Markdown with tables, task lists and front matter. Footnotes, superscript, subscript, highlights and GitHub alerts are off at first and can be turned on under Preferences → Markdown.
- **Formulas**: inline and as blocks, with automatic numbers that you can refer to.
- **Code**: syntax highlighting, line numbers, and a scroll bar for long lines.
- **Diagrams**: Mermaid, flowcharts, sequence diagrams and Vega-Lite are drawn on your computer. PlantUML needs a server, which gets the source only after you click the diagram.
- **Images**: insert, drop or paste them, change their size and alignment, and have them copied to a folder.
- **Concentration**: focus mode, typewriter mode, read-only mode and spell checking.
- **Smart punctuation**: typographic quotes, dashes and ellipses while typing, off at first.

### Files

- **Tabs and several windows**, and a sidebar for one or more folders.
- **Find in Folder**, quick open and a command palette.
- **Version history**: each save keeps the old version, to compare and restore.
- **Recovery**: after a crash, the next start brings back the tabs and the unsaved text.
- **What you did not edit stays as it is**, byte for byte.

### Look

- 33 themes, and you can import themes made for Typora.
- Mica background (Windows 11 22H2 or later).
- 14 languages.

### Export

- HTML, PDF, long images and printing. Settings that you use often can become presets.
- Word, OpenDocument, RTF, EPUB, LaTeX, reStructuredText, Org, MediaWiki and Textile, without other software and without the internet.
- With [Pandoc](https://pandoc.org) installed, Word, EPUB and other files can be imported as Markdown.

### Privacy

- Your documents stay on this computer.
- Offline at first: images from the internet and PlantUML diagrams load only after a click. To load images automatically, turn that on under Preferences → Images & export.

## How to use it

### First steps

1. Press `Ctrl+T` for a new tab or `Ctrl+O` to open a file. You can also drop files and folders on the window.
2. Type `/` in an empty line for the insert menu with headings, tables, code blocks, formulas and diagrams.
3. Select text to see the format toolbar.
4. Press `Ctrl+S` to save. For automatic saving, turn on File → Auto Save.

Help → Markdown Reference explains the Markdown marks.

The command palette (`Ctrl+Shift+P`) finds every command. The button at the top left opens the menu.

### Shortcuts

| Files and windows | Keys |
| --- | --- |
| New tab / new window | `Ctrl+T` / `Ctrl+N` |
| Open file / open folder | `Ctrl+O` / `Ctrl+Shift+O` |
| Quick open | `Ctrl+P` |
| Save / save as | `Ctrl+S` / `Ctrl+Shift+S` |
| Close tab | `Ctrl+W` |
| Next / previous tab | `Ctrl+Tab` / `Ctrl+Shift+Tab` |
| Preferences | `Ctrl+,` |

| Editing | Keys |
| --- | --- |
| Bold / italic / underline / strikethrough | `Ctrl+B` / `Ctrl+I` / `Ctrl+U` / `Ctrl+D` |
| Link / image | `Ctrl+L` / `Ctrl+Shift+I` |
| Table / code block / formula | `Ctrl+Shift+T` / `Ctrl+Shift+K` / `Ctrl+Alt+N` |
| Ordered / bullet / task list | `Ctrl+G` / `Ctrl+H` / `Ctrl+Alt+X` |
| Promote / demote heading | `Ctrl++` / `Ctrl+-` |
| Paste as plain text | `Ctrl+Shift+V` |
| Find / replace | `Ctrl+F` / `Ctrl+R` |
| Find in Folder | `Ctrl+Shift+F` |
| Fold the current heading | `Ctrl+Shift+[` |

| View | Keys |
| --- | --- |
| Source code mode | `Ctrl+E` |
| Focus / typewriter mode | `Ctrl+Shift+J` / `Ctrl+Shift+G` |
| Read-only mode | `Ctrl+Alt+R` |
| Sidebar / table of contents / tab bar | `Ctrl+J` / `Ctrl+K` / `Ctrl+Shift+B` |
| Full screen | `F11` |

All shortcuts can be changed under Preferences → Keyboard shortcuts.

### Move and convert paragraphs

Point at the left of a paragraph to see its handle. Drag it to move the paragraph, or click it to change its type, duplicate or delete it.

### Contents and references

- `[TOC]` on a line of its own shows a table of contents that can be clicked and follows the headings.
- Write `\label{name}` in a formula block to refer to its number with `$\eqref{name}$` in the text.

### Version history

File → Version History… compares, shows and restores old versions. A restored version is not saved yet, and `Ctrl+Z` undoes it.

Versions are kept for 90 days and up to 500 MB, fewer of them the older they get. Under Preferences → Files & saving you can change this, turn it off or delete all versions.

### Themes made for Typora

1. Choose Theme → Typora Themes → Import Typora Theme… and pick the `.css` file of the theme.
2. Select it in the Theme menu.

Fonts, sizes and widths that you have changed in the preferences go before those of the theme.

### Export

Choose a format under File → Export. HTML, PDF and long images open a window with settings first, all others only ask where to save.

Save as Preset… in the export window puts your settings into the Export menu for one click.

A preset replaces only files that it has written itself, and asks before it replaces any other.

How the formats differ:

- **Word, OpenDocument**: headings, lists, tables and footnotes are real ones, and formulas can be edited in the word processor. Images and diagrams are inside the file.
- **RTF**: the same, but formulas become images.
- **EPUB**: every heading of level 1 starts a chapter, and there is a table of contents.
- **LaTeX**: compile it with XeLaTeX or LuaLaTeX.
- **LaTeX, reStructuredText, Org, MediaWiki, Textile**: these cannot hold images and only say where they are. Diagrams and images that had to be converted are saved in a folder next to the file, "name_media"; move it along with the file. Images for MediaWiki have to be uploaded separately.

Images from the internet that are not loaded yet, and missing ones, appear in these formats as their description in brackets or as a link.

### The window

- The pin at the right of the title bar keeps the window on top.
- The title bar can show the full path, only the file name, or choose by itself. The setting is under Preferences → Appearance.

### Update and uninstall

- **Update**: Help → Check for Updates opens the download page in your browser. Download the new installer and run it. Your settings stay.
- **Your version**: see Help → About.
- **Portable version**: its settings are in the folder `marktext-user-data` next to the program. To update, replace the other files and keep this folder.
- **Uninstall**: under Settings → Apps in Windows. Your documents and settings are not removed.

The first start takes over the settings and shortcuts of the original MarkText without changing its files. Both can be installed side by side.

### Command line

```
MarkTextRevive.exe [options] [files or folders…]

  -n, --new-window              Open a new window
      --read-only               Open the files for reading only
      --user-data-dir <folder>  Use another folder for settings
      --safe                    Start with default settings and no files
      --disable-gpu             Draw without the graphics card
      --disable-spellcheck      Do not check spelling
```

## Changelog

### 1.0.4 (January 2, 2027)

- Fixed: the installer showed garbled texts in languages other than English. The program itself has not changed.

### 1.0.3 (January 1, 2027)

- Exporting to Word, OpenDocument, RTF, EPUB, LaTeX, reStructuredText, Org, MediaWiki and Textile no longer needs Pandoc. It works right after installing, without the internet.
- These nine formats are in the menu File → Export and in the command palette, and can have shortcuts.
- Importing Word, EPUB and other files as Markdown still needs Pandoc.

### 1.0.2 (December 31, 2026)

- Fixed: large pictures that are written into the document (base64) showed as pages of meaningless text. They show as pictures now.
- Next to the caret, the data of such a picture is shortened to "…" and no longer fills the screen.

### 1.0.1 (December 25, 2026)

- The user guide opens in the program, without the internet, and says more about the features and how to use them.
- The changelog and the Markdown reference open in the program, too. The link to the reference was dead.
- Fixed: the editor could stop drawing in documents that explain Markdown in code blocks.
- Check for Updates, Report Bug, View Source and the link in About lead to the new home of the project.

### 1.0.0

The first version: MarkText written anew in C# and WPF, without Electron. Compared to the original:

- Large pastes and long documents are much faster.
- New: Typora themes, version history, long images, export presets, a table of contents in the text, references to formulas, smart punctuation and the Mica background.
- The title bar has a pin and a choice of how the path is shown.
- Offline at first, and saving leaves alone what was not edited.

The [home of the project](https://github.com/anicomplex/MarkText-Revive-Windows/blob/main/CHANGELOG.md) has a more detailed record in Chinese.
