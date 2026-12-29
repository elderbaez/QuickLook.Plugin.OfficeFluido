# QuickLook.Plugin.OfficeFluido

[Español](README.es.md)

A fast preview of Word, PowerPoint and Excel files for [QuickLook](https://github.com/QL-Win/QuickLook), without
installing Office and without using the network. 64-bit Windows only. Tested with QuickLook 4.6.0.

- **Word** (`.docx`, `.docm`, `.dotx`, `.dotm`, `.doc`): laid out by [F-Office](https://github.com/f-hq/f-office).
- **PowerPoint** (`.pptx`, `.pptm`, `.ppsx`, `.ppsm`, `.potx`, `.potm`): converted by
  [office2pdf](https://crates.io/crates/office2pdf).
- Both are drawn by the [Cota PDF](https://github.com/robexe7/cotapdf) engine. Text can be selected and copied.
- **Excel** (`.xlsx`, `.xlsm`, `.xltx`, `.xltm`): its own grid, shown as cells rather than printed pages, with
  charts, conditional formatting, sparklines and grouping. It shows the saved results and does not recalculate.
- Files the engines cannot open go to the Office viewer QuickLook already had. `.ppt`, `.xls` and `.xlsb` are not touched.

## Install

Download `QuickLook.Plugin.OfficeFluido.qlplugin` from
[Releases](https://github.com/elderbaez/QuickLook.Plugin.OfficeFluido/releases), select it in Explorer, press Space, click
**Install** and restart QuickLook.

To remove it, quit QuickLook and delete the `QuickLook.Plugin.OfficeFluido` folder from the `QuickLook.Plugin` folder in its
[data location](https://github.com/QL-Win/QuickLook/wiki/Differences-Between-Distributions#user-data-location).

## Known limits

F-Office is a young project. PowerPoint is the least tested part: no animations, transitions, video or notes, and some
uncommon shapes are drawn as rectangles. Comments and tracked changes are not shown. Some chart types (waterfall,
treemap, histogram, surface) appear as an empty box in Excel. The full list is in the [Spanish readme](README.es.md).

## Build

Run `.\compilar.ps1`, with Rust and QuickLook installed. The C# part is built with the `csc.exe` that ships with Windows.
The Rust build uses the GNU toolchain and needs a MinGW-w64 GCC; `nativo/.cargo/config.toml` points to the author's at
`D:\Rust\mingw`, so change those paths to yours.

## Licenses

GPL-3.0 (`LICENSE`). The Cota PDF engine is MIT (`LICENSE-CotaPDF.txt`); the other libraries in the native DLL are
listed in `THIRD-PARTY.txt`.

This is not an official QuickLook project. The code was generated with AI.
