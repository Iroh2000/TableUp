using System.IO;
using System.Text;

namespace TableUp;

/// <summary>Zrozumiały opis błędu odczytu pliku Excel zamiast surowego komunikatu .NET/ClosedXML
/// (np. "End of Central Directory record could not be found" dla pliku z hasłem).
/// Short — krótko, do znacznika w liście / panelu; Action — co zrobić (okno komunikatu, podpowiedź, linia poleceń).</summary>
public static class ExcelError
{
    public readonly struct Info
    {
        public readonly string Short, Action;
        public Info(string s, string a) { Short = s; Action = a; }
        /// <summary>Do linii poleceń CAD: jedna linia.</summary>
        public string Line => Short + " — " + Action;
        /// <summary>Do okna komunikatu.</summary>
        public string Long => char.ToUpper(Short[0]) + Short.Substring(1) + ".\n\n" + Action;
    }

    const string SaveAsXlsx = "Otwórz go w Excelu, zapisz jako „Skoroszyt programu Excel (*.xlsx)” i wskaż nowy plik („Zmień lokalizację pliku…”).";

    public static Info Describe(Exception ex, string path)
    {
        if (ex is UnauthorizedAccessException)
            return new Info("brak dostępu do pliku", "Nie masz uprawnień do odczytu tego pliku. Sprawdź uprawnienia folderu albo poproś jego właściciela.");
        if (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            return Missing(path);
        if (ex is IOException io && !(ex is FileFormatException))
        {
            int code = io.HResult & 0xFFFF;
            if (code == 32 || code == 33)   // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
                return new Info("plik zajęty przez inny program", "Plik jest w tej chwili używany na wyłączność (np. trwa zapis albo synchronizacja). Spróbuj ponownie za chwilę (↻).");
            if (code == 53 || code == 67 || code == 64 || code == 1231)   // ścieżka / nazwa sieciowa niedostępna
                return Missing(path);
        }
        // plik się otwiera, ale to nie jest (poprawny) .xlsx — rozpoznanie po zawartości
        var kind = Sniff(path);
        if (kind != null) return kind.Value;
        if (ex is InvalidDataException || ex is FileFormatException || ex is System.Xml.XmlException
            || ex.GetType().Name == "OpenXmlPackageException" || ex is InvalidOperationException || ex is NullReferenceException)
            return Corrupted();
        return new Info("błąd odczytu pliku", ex.Message);
    }

    static Info Corrupted() =>
        new Info("plik uszkodzony", "Pliku nie da się odczytać: jest uszkodzony albo to nie jest plik Excel (.xlsx). Otwórz go w Excelu: jeśli zaproponuje naprawę, napraw i zapisz.");

    /// <summary>Format po pierwszych bajtach; null = wygląda na zwykły .xlsx (zip z xl/workbook.xml).</summary>
    static Info? Sniff(string path)
    {
        byte[] head;
        long len;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            len = fs.Length;
            if (len == 0) return new Info("plik jest pusty (0 bajtów)", "Plik nie zawiera danych — zwykle to przerwane kopiowanie albo synchronizacja. Sprawdź, czy w folderze nie ma poprawnej kopii.");
            // kontener OLE (stary .xls / .xlsx zaszyfrowany hasłem) — katalog strumieni bywa daleko, czytamy całość (tylko przy błędzie)
            head = new byte[len > 64L << 20 ? 8 : len];
            int n = 0, r;
            while (n < head.Length && (r = fs.Read(head, n, head.Length - n)) > 0) n += r;
        }
        catch { return null; }
        if (head.Length >= 8 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
        {
            if (Contains(head, Encoding.Unicode.GetBytes("EncryptedPackage")))
                return new Info("plik chroniony hasłem",
                    "Plik jest zaszyfrowany hasłem do otwarcia i nie da się go odczytać. Otwórz go w Excelu i usuń hasło (Plik → Informacje → Chroń skoroszyt → Szyfruj przy użyciu hasła → puste pole), potem zapisz. Ochrona arkusza i hasło tylko do zapisu nie przeszkadzają.");
            return new Info("stary format .xls", "TableUp czyta tylko pliki .xlsx i .xlsm. " + SaveAsXlsx);
        }
        if (head.Length >= 2 && head[0] == (byte)'P' && head[1] == (byte)'K')
        {
            if (Contains(head, Encoding.ASCII.GetBytes("xl/workbook.bin")))
                return new Info("format .xlsb", "TableUp nie czyta skoroszytów binarnych (.xlsb). " + SaveAsXlsx);
            if (!Contains(head, Encoding.ASCII.GetBytes("xl/workbook.xml")))
                return new Info("to nie jest plik Excel", "Plik jest archiwum ZIP, ale nie skoroszytem Excela. Wskaż właściwy plik („Zmień lokalizację pliku…”).");
            return null;   // zip Excela — ewentualne uszkodzenie wewnątrz rozpozna Describe po typie wyjątku
        }
        return Corrupted();
    }

    static bool Contains(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    static readonly Dictionary<string, (bool ok, DateTime at)> _roots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Pliku nie ma — dlaczego: niepodłączony dysk / niedostępny folder sieciowy / brak samego pliku.
    /// Sprawdzenie korzenia sieciowego może trwać ~1 s — wynik pamiętany 30 s (wiele tabel z jednego serwera).</summary>
    /// <param name="alt">druga możliwa ścieżka (względna od rysunku, rozwinięta) — tylko do szukania pliku o innym rozszerzeniu</param>
    public static Info Missing(string path, string alt = "")
    {
        // ścieżka pełna na niedostępnym dysku / serwerze — nie szukamy tam (wolno), ale obok rysunku tak
        var root = MissingRoot(path);
        // ktoś zapisał plik w innym formacie obok (np. "Zapisz jako .xls") — stara nazwa .xlsx zniknęła
        foreach (var p in root == null ? new[] { alt, path } : new[] { alt })
        {
            var sib = Sibling(p);
            if (sib == null) continue;
            var ext = Path.GetExtension(sib).ToLowerInvariant();
            var want = Path.GetFileName(p);
            if (ext == ".xls" || ext == ".xlsb")
                return new Info($"jest tylko wersja {ext}",
                    $"Pliku „{want}” nie ma, ale obok leży „{Path.GetFileName(sib)}”. TableUp czyta tylko .xlsx i .xlsm — otwórz go w Excelu i zapisz jako „Skoroszyt programu Excel (*.xlsx)” pod starą nazwą „{want}”, tabela znowu się połączy.");
            return new Info($"plik ma teraz rozszerzenie {ext}",
                $"Pliku „{want}” nie ma, ale obok leży „{Path.GetFileName(sib)}”. Wskaż go przyciskiem „Zmień lokalizację pliku…” albo „Przeglądaj”.");
        }
        if (root != null) return root.Value;
        return new Info("nie znaleziono pliku", "Wskaż plik przyciskiem „Zmień lokalizację pliku…” albo „Przeglądaj”.");
    }

    /// <summary>Plik o tej samej nazwie i innym rozszerzeniu Excela w tym samym folderze; null = brak.</summary>
    static string? Sibling(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return null;
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(path));
            var own = Path.GetExtension(path);
            foreach (var ext in new[] { ".xlsx", ".xlsm", ".xls", ".xlsb" })
                if (!ext.Equals(own, StringComparison.OrdinalIgnoreCase) && File.Exists(stem + ext)) return stem + ext;
        }
        catch { }
        return null;
    }

    /// <summary>Niedostępny dysk / folder sieciowy z tej ścieżki; null = korzeń jest (albo nie da się sprawdzić).</summary>
    static Info? MissingRoot(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string root;
        try { if (!Path.IsPathRooted(path)) return null; root = Path.GetPathRoot(path) ?? ""; }
        catch { return null; }
        if (root == "" || root == "\\" || root == "/") return null;
        bool ok;
        lock (_roots)
            if (_roots.TryGetValue(root, out var c) && (DateTime.UtcNow - c.at).TotalSeconds < 30) ok = c.ok;
            else
            {
                try { ok = Directory.Exists(root); } catch { ok = false; }
                _roots[root] = (ok, DateTime.UtcNow);
            }
        if (ok) return null;
        bool unc = root.StartsWith("\\\\") || root.StartsWith("//");
        return unc
            ? new Info("folder sieciowy niedostępny", $"Brak połączenia z {root.TrimEnd('\\', '/')}. Sprawdź sieć / VPN i spróbuj ponownie (↻).")
            : new Info($"dysk {root.TrimEnd('\\', '/')} niedostępny", $"Dysk {root.TrimEnd('\\', '/')} nie jest podłączony na tym komputerze. Podłącz go (sieć / VPN) i spróbuj ponownie (↻) albo wskaż plik w innym miejscu.");
    }
}
