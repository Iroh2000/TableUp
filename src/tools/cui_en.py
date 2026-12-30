"""Angielskie wersje menu AutoCAD: TABLEUP*.cuix -> TABLEUP*_en.cuix (te same identyfikatory i ikony, inne tylko teksty).
Uruchamiać w folderze głównym projektu po każdej zmianie plików cuix: python src/tools/cui_en.py"""
import re, sys, zipfile

TEXTS = {
    'Menedżer tabel': 'Table manager',
    'Edytor tabel': 'Table editor',
    'Nowa tabela': 'New table',
    'Edytuj wybraną': 'Edit selected',
    'Aktualizuj wszystko': 'Update all',
    'Aktualizuj wybrane': 'Update selected',
    'Otwórz w Excelu': 'Open in Excel',
    'Zmień plik': 'Change file',
    'Tabele': 'Tables',
    'Aktualizacja': 'Update',
    'Lista tabel rysunku połączonych z Excelem: co zmieniło się w Excelu, aktualizacja, pokazanie tabeli w rysunku.':
        'Tables in the drawing linked to Excel: see what has changed, update them, show a table in the drawing.',
    'Duże okno z listą wszystkich tabel rysunku: podgląd arkusza Excel, zmiana pliku, arkusza i zakresu, nowe połączenia.':
        'Main window with all tables in the drawing: preview the sheet, change the file, sheet or range, add new links.',
    'Wybierz plik Excel, arkusz i zakres — powstaje łącze danych (DATALINK) i tabela w rysunku.':
        'Choose an Excel file, sheet and range. TableUp creates a data link and inserts the table.',
    'Duże okno na zaznaczonej tabeli: podgląd arkusza, zmiana pliku, arkusza i zakresu. Bez zaznaczenia — lista wszystkich tabel.':
        'Main window for the selected table: preview the sheet, change the file, sheet or range. With nothing selected, it lists all tables.',
    'Wszystkie tabele rysunku dostają dane z Excela. Format tabel zostaje.':
        'Updates all tables in the drawing with data from Excel. Table formatting is kept.',
    'Zaznaczone tabele dostają dane z Excela, od razu i bez okna. Bez zaznaczenia — wskaż tabele.':
        'Updates the selected tables with data from Excel right away. With nothing selected, it asks you to pick tables.',
    'Plik Excel zaznaczonej tabeli — na jej arkuszu, z zaznaczonym zakresem. Po poprawkach zapisz plik (Ctrl+S).':
        'Opens the Excel file of the selected table at its sheet and range. Save the file after editing (Ctrl+S).',
    'Plik Excel przeniesiono albo zmieniono jego nazwę: wskaż nowe miejsce — dla wszystkich tabel z tego pliku naraz.':
        'Use this when the Excel file was moved or renamed: choose its new location once for all tables that use it.',
}

for src in ('src/TableUp/Cui/TABLEUP_LT.cuix', 'src/TableUp.Cad.Loader/Cui/TABLEUP.cuix'):
    dst = src.replace('.cuix', '_en.cuix')
    with zipfile.ZipFile(src) as zi, zipfile.ZipFile(dst, 'w', zipfile.ZIP_DEFLATED) as zo:
        for i in zi.infolist():
            data = zi.read(i)
            if not i.filename.endswith('.png'):
                t = data.decode('utf-8')
                for pl, en in TEXTS.items():   # tylko cały tekst elementu albo atrybutu — nigdy część identyfikatora
                    t = re.sub(r'(>\s*)' + re.escape(pl) + r'(\s*<)', lambda m: m[1] + en + m[2], t)
                    t = t.replace('"' + pl + '"', '"' + en + '"')
                left = re.findall(r'[^<>"]*[ąćęłńóśźżĄĆĘŁŃÓŚŹŻ][^<>"]*', t)
                if left:
                    sys.exit(f'{src} {i.filename}: nieprzetłumaczone: {left[:3]}')
                data = t.encode('utf-8')
            zo.writestr(i.filename, data)
    print('ok', dst)
