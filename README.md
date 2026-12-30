<picture><source media="(prefers-color-scheme: dark)" srcset="icons/logo_ciemne_tlo.svg"><img src="icons/logo.svg" alt="TableUp" width="420"></picture>

# TableUp

Fast updating of Excel tables in AutoCAD and AutoCAD LT drawings: a replacement for the slow built-in DATALINK window.

![Updating 30 Excel tables: AutoCAD DATALINK 142.7 s, TableUp 1.7 s](docs/img/speed.gif)

> The program interface and the user manual are currently in Polish. An English interface is planned.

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

Tested on AutoCAD LT 2027, AutoCAD 2015 and AutoCAD 2021. Current versions have not been tested on AutoCAD 2025 or newer.

## Installation

1. Close AutoCAD.
2. Run `TableUp.exe` from the complete release folder and click **Zainstaluj** (Install). Administrator rights are not needed.
3. Start AutoCAD, open a drawing and type `TU`.

The program is not digitally signed, so Windows may show a SmartScreen warning.

To uninstall, run `TableUp.exe` again and click **Usuń** (Remove).

The full manual, in Polish, is in [INSTRUKCJA.txt](INSTRUKCJA.txt). Changes are listed in [ZMIANY.txt](ZMIANY.txt).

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
