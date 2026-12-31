<p align="center"><img src="docs/images/icon.svg" alt="" width="96" height="96"></p>

<h1 align="center">MarkText Revive</h1>

<p align="center"><b>A native Markdown editor for Windows, written in C# and WPF</b><br><a href="README.md">简体中文</a> · <a href="docs/guide.en.md">User guide</a> · <a href="CHANGELOG.md">Changes</a> (Chinese)</p>

MarkText Revive is a rewrite of [MarkText](https://github.com/marktext/marktext). It keeps the WYSIWYG editing, the look, the themes and the shortcuts of the original, but contains no Electron, WebView2 or other browser engine, and handles large pastes and long documents much faster.

![Light theme](docs/images/light.png)

## How much faster

Time from pasting a text until it is visible, for the first paste after a start in both programs:

| Pasted text | Original MarkText | MarkText Revive | Faster by |
| --- | ---: | ---: | ---: |
| Mixed Markdown, 10,000 characters | 292 ms | 19.9 ms | about 15× |
| Chinese text, 100,000 | 629 ms | 18.4 ms | about 34× |
| Mixed Markdown, 100,000 | 4.8 s | 35.2 ms | about 137× |
| Many formulas, 100,000 | 8.1 s | 16.9 ms | about 480× |
| English text, 1,000,000 | 5.3 s | 28.9 ms | about 180× |
| One large table, 1,000,000 | 14.2 s | 159 ms | about 89× |
| Chinese text, 1,000,000 | not finished after 60 s | 35.8 ms | — |
| Code block, 100,000 | 43 ms | 36.6 ms | about the same |
| Code block, 10,000 | **27 ms** | 37.5 ms | the original is faster |

Time for one key in a long document (median):

| Document | Original MarkText | MarkText Revive |
| --- | ---: | ---: |
| Chinese and English, 100,000 characters | 46 ms | 2.3 ms |
| One large table, 100,000 | 65 ms | 2.8 ms |
| One long line, 1,000,000 | 5.3 s | 7.0 ms |

The times for a key in the original include the wait for the next screen refresh, up to about 16 ms, so differences of a few dozen milliseconds are smaller than they look.

Also measured, without a counterpart for the original: start in 427 ms, 137 MB of memory when idle, a 1 MB file ready for editing after 376 ms and a 10 MB file after 955 ms.

> These numbers come from virtual machines of GitHub Actions (Windows Server 2025, 4 cores, no graphics card), not from a Windows 11 computer, and depend on the processor. All data, the method and the goals that were missed are in [PERFORMANCE.md](PERFORMANCE.md) (Chinese).

## What is new

- **Typora themes**: import `.css` themes made for Typora.
- **Version history**: every save keeps the old version, to compare and restore, on this computer only.
- **More export formats**: Word, OpenDocument, RTF, EPUB, LaTeX, reStructuredText, Org, MediaWiki and Textile are built in and need no Pandoc.
- **Long images**: export a whole document as PNG.
- **Export presets**: keep export settings and use them with one click.
- **Contents in the text**: `[TOC]` shows a table of contents that can be clicked and follows the headings.
- **References to formulas**: `\label`, `\ref` and `\eqref`, with numbers that run through the whole document.
- **Smart punctuation**: typographic quotes, dashes and ellipses while typing, off by default.
- **Mica**: the title bar and sidebar take on the colors of the wallpaper (Windows 11 22H2 or later).
- **Title bar**: a pin keeps the window on top; it shows the full path, only the file name, or chooses by itself.

Two things work differently:

- **What you did not edit stays as it is**, byte for byte. The original rewrites the whole document when saving.
- **Offline by default**: remote images and PlantUML diagrams load only after a click.

## What is missing compared to the original

- It runs on Windows only, not on macOS or Linux.
- Custom CSS is limited to color variables, and the HTML preview to common elements and styles.
- Vega-Lite charts do not support maps or `data.url`, and Mermaid diagrams do not look exactly the same.
- There are no browser developer tools.

[FEATURE_PARITY.md](FEATURE_PARITY.md) (Chinese) compares every feature.

## Install

**[Download the latest version](https://github.com/anicomplex/MarkText-Revive-Windows/releases/latest)**: the installer `MarkText-Revive-Setup-x64.exe`, or `MarkText-Revive-Portable-x64.zip`, which runs without installing.

For Windows 11 x64, and for ARM64 as well. It needs neither administrator rights nor a separate .NET, and can be installed next to the original. The first start takes over the settings and key bindings of the original without changing its files.

The program is not signed yet, so Windows may warn about an unknown publisher.

## Build from source

Needs the .NET 10 SDK, and [NSIS](https://nsis.sourceforge.io) for the installer.

```powershell
dotnet run --project src/MarkText.Revive
dotnet test tests/MarkText.Revive.Tests
pwsh packaging/windows/build.ps1 -Arch x64     # writes to artifacts/
```

## Credits and license

- Original project: [marktext/marktext](https://github.com/marktext/marktext) by Luo Ran and the MarkText contributors. The themes, translations, default settings and fonts in `marktext/` come from it unchanged.
- MarkText Revive is by [anicomplex](https://github.com/anicomplex).

[MIT License](LICENSE). Other works it uses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
