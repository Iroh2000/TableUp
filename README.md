<picture><source media="(prefers-color-scheme: dark)" srcset="icons/logo_ciemne_tlo.svg"><img src="icons/logo.svg" alt="TableUp" width="420"></picture>

# TableUp

Fast updating of Excel tables in AutoCAD and AutoCAD LT drawings: a replacement for the slow built-in DATALINK window.

## [⬇ Download TableUp for Windows](../../releases/latest)

On that page, under **Assets**, choose the file named `TableUp-….zip`. The “Source code” files and the green **Code** button do not contain the program.

[How to install](#installation)

![Updating 30 Excel tables: AutoCAD DATALINK 142.7 s, TableUp 1.7 s](docs/img/speed.gif)

The interface is available in English and Polish.

## Screenshots

The table panel and the ribbon tab in AutoCAD 2021. Two of the four tables have changed in Excel:

![Table panel and ribbon tab in AutoCAD](docs/img/autocad-panel.png)

The main window. Cells that changed in Excel are highlighted:

![Main window with changed cells highlighted](docs/img/window.png)

## What it does

- Lists every Excel-linked table in the drawing and shows which ones have changed in Excel.
- Previews the sheet and highlights the changed cells, with the old and new value.
- Updates one table, the selected tables, or all of them.
- Lets you change the file, sheet or cell range of a table with the mouse.
- Detects that a table has moved or grown in the Excel file and offers to correct the range.
- Reconnects tables when the Excel file was moved or renamed.

TableUp works on ordinary AutoCAD data links. Drawings stay fully usable on computers that do not have it installed.

## Speed

| Updating 30 linked tables | Time |
|---|---|
| AutoCAD `DATALINKUPDATE` | 142.7 s |
| TableUp, update all | 1.7 s |

That is about 85 times faster in this test. Measured in AutoCAD 2021 on one computer: 30 tables of 30 rows and 6 columns, data changed in every table, median of 3 runs on fresh copies of the same drawing. `DATALINKUPDATE` took 144 s with all add-ins disabled, so TableUp does not slow it down. Your times will depend on the drawing and the computer.

## Requirements

| AutoCAD | How it runs |
|---|---|
| AutoCAD LT 2024 or newer | separate window, ribbon tab and toolbar |
| AutoCAD 2015–2020 | separate window, toolbar |
| AutoCAD 2021 or newer | built into AutoCAD with a ribbon tab, or separate window |

- Windows 10 or 11, 64-bit
- Excel files in `.xlsx` or `.xlsm` format (`.xls` and `.xlsb` are not supported)

Version 1.6 was tested on AutoCAD 2015 and AutoCAD 2021. On AutoCAD LT only an earlier version was tested (LT 2027), and AutoCAD 2025 or newer has not been tested yet. If you use one of these, [your feedback](../../issues/new/choose) is especially welcome.

## Installation

1. Download the zip file from [Releases](../../releases/latest) and extract the whole folder.
2. Close AutoCAD.
3. Run `TableUp.exe` from the extracted folder and click **Install**. Administrator rights are not needed.
4. Start AutoCAD, open a drawing and type `TU`.

The program is not digitally signed, so Windows may show a blue “Windows protected your PC” window. If you downloaded the file from this page, click **More info**, then **Run anyway**.

To uninstall, run `TableUp.exe` again and click **Uninstall**.

The full manual is in [MANUAL.txt](MANUAL.txt) and the list of changes in [CHANGES.txt](CHANGES.txt). Polish versions: [INSTRUKCJA.txt](INSTRUKCJA.txt), [ZMIANY.txt](ZMIANY.txt).

## Feedback

Tried it? Please [tell us how it went](../../issues/new/choose), even in one sentence and in any language. Do not post confidential drawings: everything there is public.

## Building

You need Windows and the .NET 8 SDK. AutoCAD is not required to build.

```
make_release.bat
```

The result is in `release\TABLEUP`. To run the tests:

```
dotnet run --project src/TableUp.Tests
```

| Path | Contents |
|---|---|
| `tableup.lsp` | AutoCAD commands (AutoLISP) |
| `src/TableUp` | main window, panel and installer (WPF, .NET 8) |
| `src/TableUp.Cad`, `src/TableUp.Cad.Loader` | plug-in for AutoCAD 2021 and newer |
| `src/TableUp.Tests` | tests |
| `src/tools` | menu file generators and test helpers |

## License

[GNU General Public License v3.0](LICENSE), with an [additional permission](LICENSE-EXCEPTION.md) to link with the AutoCAD libraries. Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

AutoCAD and AutoCAD LT are trademarks of Autodesk, Inc. Excel is a trademark of Microsoft Corporation. This project is not affiliated with or endorsed by either company.
