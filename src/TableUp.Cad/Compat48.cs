#if NETFRAMEWORK
// AutoCAD 2021–2024 = .NET Framework 4.8: metody, które są w .NET 8, a których tu nie ma.
// Dzięki temu wspólny kod (okno, panel, Excel) jest ten sam dla exe (LT), wtyczki .NET 8 i wtyczki .NET 4.8.
using System.IO;

namespace TableUp;

static class Compat48
{
    public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;
    public static bool EndsWith(this string s, char c) => s.Length > 0 && s[s.Length - 1] == c;
    public static bool Contains(this string s, char c) => s.IndexOf(c) >= 0;
    public static bool Contains(this string s, string value, StringComparison cmp) => s.IndexOf(value, cmp) >= 0;
    public static string[] Split(this string s, char sep, StringSplitOptions opt) => s.Split(new[] { sep }, opt);
    public static string[] Split(this string s, char sep, int count, StringSplitOptions opt = StringSplitOptions.None) => s.Split(new[] { sep }, count, opt);
    public static string[] Split(this string s, string sep, StringSplitOptions opt = StringSplitOptions.None) => s.Split(new[] { sep }, opt);
    public static string Replace(this string s, string a, string b, StringComparison cmp)
    {
        if (cmp == StringComparison.Ordinal) return s.Replace(a, b);
        var sb = new System.Text.StringBuilder();
        int i = 0, j;
        while ((j = s.IndexOf(a, i, cmp)) >= 0) { sb.Append(s, i, j - i).Append(b); i = j + a.Length; }
        return sb.Append(s, i, s.Length - i).ToString();
    }

    public static bool TryAdd<K, V>(this Dictionary<K, V> d, K key, V value)
    {
        if (d.ContainsKey(key)) return false;
        d.Add(key, value);
        return true;
    }

    public static V GetValueOrDefault<K, V>(this Dictionary<K, V> d, K key, V def) => d.TryGetValue(key, out var v) ? v : def;
    public static V? GetValueOrDefault<K, V>(this Dictionary<K, V> d, K key) => d.TryGetValue(key, out var v) ? v : default;
    public static V GetValueOrDefault<K, V>(this IReadOnlyDictionary<K, V> d, K key, V def) => d.TryGetValue(key, out var v) ? v : def;

    public static bool Remove<K, V>(this Dictionary<K, V> d, K key, out V value)
    {
        if (!d.TryGetValue(key, out value!)) return false;
        d.Remove(key);
        return true;
    }

    public static void Deconstruct<K, V>(this KeyValuePair<K, V> p, out K key, out V value) { key = p.Key; value = p.Value; }

    /// <summary>Path.GetRelativePath: ścieżka pliku względem folderu; inny dysk -> pełna ścieżka.</summary>
    public static string RelativePath(string dir, string file)
    {
        try
        {
            dir = Path.GetFullPath(dir); file = Path.GetFullPath(file);
            if (!string.Equals(Path.GetPathRoot(dir), Path.GetPathRoot(file), StringComparison.OrdinalIgnoreCase)) return file;
            char bs = Path.DirectorySeparatorChar, fs = Path.AltDirectorySeparatorChar;
            var a = dir.TrimEnd(bs, fs).Split(bs, fs);
            var b = file.Split(bs, fs);
            int n = 0;
            while (n < a.Length && n < b.Length - 1 && string.Equals(a[n], b[n], StringComparison.OrdinalIgnoreCase)) n++;
            var parts = Enumerable.Repeat("..", a.Length - n).Concat(b.Skip(n));
            return string.Join("\\", parts);
        }
        catch { return file; }
    }
}
#endif
