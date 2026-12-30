using System.Text;
using TableUp;

// Krótki test Hex.Encode/Decode — nie zastępuje testowania na żywym AutoCAD, łapie tylko regresje
// w samym kodowaniu (patrz CLAUDE.md, błędy 1.4.4-1.4.8: wszystkie wynikały z tego samego mechanizmu).

int failures = 0;

void Check(string name, string expected, string actual)
{
    if (expected == actual) { Console.WriteLine($"OK   {name}"); return; }
    failures++;
    Console.WriteLine($"FAIL {name}");
    Console.WriteLine($"     oczekiwano: {Describe(expected)}");
    Console.WriteLine($"     otrzymano:  {Describe(actual)}");
}

string Describe(string s) => string.Concat(s.Select(c => c < 128 ? c.ToString() : $"[U+{(int)c:X4}]"));

void RoundTrip(int codepage, string sample)
{
    Hex.Legacy = true;
    Hex.Codepage = codepage;
    var encoded = Hex.Encode(sample);
    Check($"Looks(cp{codepage})", "True", Hex.Looks(encoded).ToString());
    var decoded = Hex.Decode(encoded);
    Check($"round-trip cp{codepage} \"{sample}\"", sample, decoded);
}

// --- bajtowa ścieżka (AutoCAD 2015-2020, --legacy 1): kodowe strony rysunku ---
RoundTrip(1250, "Płyta przejściowa, Łąka żółć, Murek żelbetowy");   // polski
RoundTrip(1251, "Балка Б1, перекрытие, арматура");                    // rosyjski
RoundTrip(1252, "café, naïve, Zürich");                               // zachodnioeuropejski

// --- bez Legacy: Encode nic nie robi (LT / AutoCAD 2021+, zawsze Unicode AutoLISP) ---
// "ø" i "²" spoza strony 1250: w komórce jako \U+XXXX (bajt "ø" = F8 to w 1250 "ř"), przy porównaniu jak czyta stary LISP
Hex.Codepage = 1250;
Check("EncodeCell ø", "\\U+00F812 ż m\\U+00B2", Hex.Decode(Hex.EncodeCell("ø12 ż m²")));
Check("Comparable: LISP czyta ø jako o", Hex.Comparable("o12"), Hex.Comparable("ø12"));
Check("Comparable: zapisane jako escape", Hex.Comparable("\\U+00F812"), Hex.Comparable("ø12"));
Check("Comparable: popsute ř to zmiana", "False", (Hex.Comparable("ř12") == Hex.Comparable("ø12")).ToString());
Hex.Legacy = false;
Check("Comparable bez Legacy", "ø12", Hex.Comparable("\\U+00F812"));
Check("Comparable bez Legacy: o to nie ø", "o12", Hex.Comparable("o12"));
Check("Encode no-op gdy !Legacy", "Murek żelbetowy", Hex.Encode("Murek żelbetowy"));

// --- gałąź "prawdziwy Unicode" (kody > 0xFF) — tak przychodzi z LT, gdzie AutoLISP sam koduje hex ---
string EncodeUnicodeManually(string s) => Hex.Mark + string.Concat(s.Select(c => ((int)c).ToString("X4")));
Hex.Codepage = 1252; // nieistotne dla tej gałęzi — kod > 0xFF bierze pierwszeństwo przed stroną kodową
Check("Unicode branch (LT) \"Łąka\"", "Łąka", Hex.Decode(EncodeUnicodeManually("Łąka")));
Check("Unicode branch (LT) rosyjski", "Привет", Hex.Decode(EncodeUnicodeManually("Привет")));
// 1.4.14: LT, wszystkie kody <= FF — to dalej Unicode, nie bajty (było: "ø25" -> "ř25" przez stronę 1250)
Hex.Codepage = 1250;
Check("LT bez kodów > FF: \"ø25\"", "ø25", Hex.Decode(EncodeUnicodeManually("ø25")));
Check("LT bez kodów > FF: \"Ø 12, café\"", "Ø 12, café", Hex.Decode(EncodeUnicodeManually("Ø 12, café")));
// ...a na starym AutoCAD (Legacy) te same kody to bajty strony kodowej rysunku: F8 w 1250 = "ř"
Hex.Legacy = true;
Check("Legacy: bajt F8 w 1250", "ř", Hex.Decode(Hex.Mark + "00F8"));
Hex.Legacy = false;

// --- pola bez znacznika @h: (np. arkusz "2024" albo "BEEF" z wtyczki) nie są dekodowane ---
Check("bez znacznika — zwraca jak jest", "2024", Hex.Decode("2024"));
Check("bez znacznika — zwraca jak jest (BEEF)", "BEEF", Hex.Decode("BEEF"));

// --- nazwy kluczy słownika w AutoCAD 2015 bywają prawdziwym UTF-8, nie bajtami strony kodowej ---
Hex.Legacy = true;
Hex.Codepage = 1250;
{
    var utf8Bytes = new UTF8Encoding(false).GetBytes("Bosaż D2.8");
    var hex = Hex.Mark + string.Concat(utf8Bytes.Select(b => ((int)b).ToString("X4")));
    Check("UTF-8 DXF-3 (nazwa łącza)", "Bosaż D2.8", Hex.Decode(hex));
}

// --- puste/brakujące pola nie wywalają wyjątku ---
Check("Encode pusty", "", Hex.Encode(""));
Check("Decode pusty", "", Hex.Decode(""));

// --- ExcelNumber.HalfUp: liczby mają wyglądać dokładnie jak w Excelu ---
// Błąd 1.5.0 (znaleziony przez użytkownika 03.12.2026): ClosedXML pod .NET 8 zaokrągla połówki
// "do parzystej", Excel zawsze w górę. Pierwszy argument = co dał ClosedXML, drugi = wartość komórki.
void Num(string name, string expected, string closedXml, double value)
    => Check("HalfUp: " + name, expected, ExcelNumber.HalfUp(closedXml, value));

Num("645*5/100 (G10 z rysunku)", "32.3", "32.2", 645 * 5 / 100.0);
Num("757*25/100 (G17 z rysunku)", "189.3", "189.2", 757 * 25 / 100.0);
Num("0.15 -> 0.2 (binarnie minimalnie mniej)", "0.2", "0.1", 0.15);
Num("2.675 -> 2.68", "2.68", "2.67", 2.675);
Num("1.005 -> 1.01", "1.01", "1.00", 1.005);
Num("przeniesienie 8.95 -> 9.0", "9.0", "8.9", 8.95);
Num("przeniesienie 9.95 -> 10.0", "10.0", "9.9", 9.95);
Num("minus: -32.25 -> -32.3", "-32.3", "-32.2", -32.25);
Num("spacje tysięcy", "12 345.3", "12 345.2", 12345.25);
Num("bez miejsc po przecinku", "2 501", "2 500", 2500.5);
Num("sufiks formatu zostaje", "32.3 m", "32.2 m", 32.25);

// nic do poprawiania — tekst musi zostać bez zmian
Num("zwykła liczba", "131.4", "131.4", 131.4);
Num("całkowita", "46.0", "46.0", 46.0);
Num("zero", "0.0", "0.0", 0.0);
Num("połówka na parzystej już w górę", "73.5", "73.5", 73.5);
Num("General pokazuje wszystko", "32.25", "32.25", 32.25);
Num("procent", "12.50%", "12.50%", 0.125);
Num("notacja naukowa pomijana", "1.23E+10", "1.23E+10", 12345678900.0);
Num("zera wiodące pomijane", "008", "008", 7.5);
Num("myślnik zamiast liczby", "-", "-", 0.0);
Num("pusty tekst", "", "", 0.0);
Num("net48 już policzył dobrze", "32.3", "32.3", 32.25);

// --- ShiftFinder: tabela przesunęła się w arkuszu (wstawiono / usunięto wiersze, kolumny) ---
// układ jak u użytkownika 08.12.2026: "Tabela stopniowania pręta nr 10", łącze V105:Y114, tabela już w V106:Y115
string[][] Pret(int nr, params int[] x)
{
    var t = new List<string[]> { new[] { $"Tabela stopniowania pręta nr {nr}", "", "", "" }, new[] { "", "X", "Ilość", "dł. całkowita" }, new[] { "", "[cm]", "[szt]", "[m]" } };
    for (int i = 0; i < x.Length; i++) t.Add(new[] { ((char)('a' + i)).ToString(), x[i].ToString(), "1", (x[i] + 102).ToString() });
    t.Add(new[] { "Długość ogółem", "", "", (x.Sum() + 102 * x.Length).ToString() });
    t.Add(new[] { "Długość średnia", "", "", (x.Sum() / x.Length + 102).ToString() });
    return t.ToArray();
}
Dictionary<(int, int), string> Dwg(string[][] t) =>
    t.SelectMany((row, r) => row.Select((s, c) => (r, c, s))).Where(q => q.s != "").ToDictionary(q => (q.r, q.c), q => q.s);
Dictionary<(int, int), string> Sheet(params (string[][] t, int r, int c)[] blocks)
{
    var m = new Dictionary<(int, int), string>();
    foreach (var (t, top, left) in blocks)
        foreach (var kv in Dwg(t)) m[(top + kv.Key.Item1, left + kv.Key.Item2)] = kv.Value;
    return m;
}
void Shift(string name, string expected, string[][] dwg, Dictionary<(int, int), string> sheet, int r1, int c1)
{
    var p = ShiftFinder.Find(Dwg(dwg), dwg.Length, dwg[0].Length, r1, c1, 200, 40, (r, c) => sheet.TryGetValue((r, c), out var s) ? s : "");
    Check("Shift: " + name, expected, p == null ? "brak" : $"{p.Value.r},{p.Value.c}");
}

var p10 = Pret(10, 74, 69, 59, 54, 47);
var p11 = Pret(11, 74, 69, 59, 54, 47);   // te same liczby, inny tytuł
Shift("wstawiony wiersz nad tabelą", "50,5", p10, Sheet((p10, 50, 5)), 49, 5);
Shift("usunięte 3 wiersze", "46,5", p10, Sheet((p10, 46, 5)), 49, 5);
Shift("wstawiona kolumna z lewej", "49,6", p10, Sheet((p10, 49, 6)), 49, 5);
Shift("daleko w dół", "120,5", p10, Sheet((p10, 120, 5)), 49, 5);
Shift("na miejscu, bez zmian", "brak", p10, Sheet((p10, 49, 5)), 49, 5);
Shift("na miejscu, nowe liczby + stara kopia obok", "brak", p10, Sheet((Pret(10, 80, 75, 65, 60, 53), 49, 5), (p10, 70, 5)), 49, 5);
Shift("przesunięta i zmieniona jedna liczba", "50,5", p10, Sheet((Pret(10, 74, 69, 59, 54, 47).Select((row, i) => i == 3 ? new[] { "a", "75", "1", "176" } : row).ToArray(), 50, 5)), 49, 5);
Shift("przesunięta i zmienione prawie wszystko", "brak", p10, Sheet((Pret(10, 80, 75, 65, 60, 53), 50, 5)), 49, 5);
Shift("jest tylko podobna tabela (inny pręt)", "brak", p10, Sheet((p11, 50, 5)), 49, 5);
Shift("dwie kopie: bliższa", "52,5", p10, Sheet((p10, 52, 5), (p10, 90, 5)), 49, 5);
Shift("prawie pusta tabela", "brak", new[] { new[] { "x", "1" }, new[] { "", "" } }, Sheet((new[] { new[] { "x", "1" } }, 5, 5)), 4, 5);

// --- Localize: znak dziesiętny i tysiące; wzór = teksty z DATALINK (AutoCAD 2021, Windows ru-RU, 2026-12-30) ---
void Loc(string name, string expected, string s, double v, string dec = ",", string grp = " ") =>
    Check("Localize: " + name, expected, ExcelNumber.Localize(s, v, dec, grp));
Loc("tysiące", "12 345,6", "12 345.6", 12345.6);
Loc("procent", "12,5%", "12.5%", 0.125);
Loc("zwykła", "3,75", "3.75", 3.75);
Loc("dwa miejsca", "1234,50", "1234.50", 1234.5);
Loc("naukowa", "1,50E+04", "1.50E+04", 15000);
Loc("jednostka", "12,5 m", "12.5 m", 12.5);
Loc("ujemna", "-1 234,5", "-1 234.5", -1234.5);
Loc("ułamek", " 1/2", " 1/2", 0.5);
Loc("dopisek z kropką zostaje", "12,5 v1.2", "12.5 v1.2", 12.5);
Loc("dopisek przed liczbą", "B500.1 12,5", "B500.1 12.5", 12.5);
Loc("całkowita", "1000", "1000", 1000);
Loc("USA", "12,345.6", "12 345.6", 12345.6, ".", ",");
Loc("Niemcy", "1.234.567,89", "1 234 567.89", 1234567.891, ",", ".");
Loc("kropka bez zmian", "12 345.6", "12 345.6", 12345.6, ".", " ");
Check("Group: twarda spacja", " ", ExcelNumber.Group("\u00A0"));
Check("Group: przecinek", ",", ExcelNumber.Group(","));

// --- Migration: przejście z UPDTABLE na TableUp ---
const string OB = ";; >>> UPDTABLE", OE = ";; <<< UPDTABLE";
string oldBlock = ";; >>> UPDTABLE (dopisane przez instalator UPDTABLE — nie zmieniać)\r\n(if (findfile \"x\") (load \"x\"))\r\n;; <<< UPDTABLE\r\n";
string newBlock = oldBlock.Replace("UPDTABLE", "TABLEUP");
Check("Migration: tylko nasz blok", "", TableUp.Migration.RemoveBlock(oldBlock, OB, OE));
Check("Migration: cudzy LISP i blok TableUp zostają", "(cudzy)\r\n" + newBlock + "(koniec)", TableUp.Migration.RemoveBlock("(cudzy)\r\n" + oldBlock + newBlock + "(koniec)", OB, OE));
Check("Migration: bez bloku bez zmian", newBlock, TableUp.Migration.RemoveBlock(newBlock, OB, OE));
Check("Migration: brak znacznika końca — nic nie usuwa", OB + "\r\n(cudzy)", TableUp.Migration.RemoveBlock(OB + "\r\n(cudzy)", OB, OE));
string Set(string line) => TableUp.Migration.Settings(new[] { line }, @"C:\L\UPDTABLE", @"C:\L\TABLEUP")[0];
Check("Migration: obraz z folderu programu", @"headerimage=C:\L\TABLEUP\header.jpg", Set(@"headerimage=C:\L\UPDTABLE\header.jpg"));
Check("Migration: obraz spoza folderu", @"headerimage=D:\UPDTABLE\most.jpg", Set(@"headerimage=D:\UPDTABLE\most.jpg"));
Check("Migration: obraz wbudowany", "headerimage=wbudowany:1915", Set("headerimage=wbudowany:1915"));
Check("Migration: zaufane foldery", @"P1|C:\sup;P2|C:\sup", string.Join(";", TableUp.Migration.Trusted(
    new[] { @"P1|C:\sup", @"P2|C:\sup", @"P1|C:\L\UPDTABLE", @"P1|C:\A\UPDTABLE.bundle\Contents" }, new[] { @"P1|C:\sup" }, @"C:\L\UPDTABLE", @"C:\A\UPDTABLE.bundle")));

// --- słowniki interfejsu (Lang.cs, lang\pl, lang\en) ---
LangTests.Run(Check);

Console.WriteLine();
Console.WriteLine(failures == 0 ? "Wszystkie testy OK." : $"BŁĘDY: {failures}");
return failures == 0 ? 0 : 1;
