using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TableUp;

/// <summary>
/// Pytanie z własnymi przyciskami. MessageBox podpisuje przyciski w języku Windows ("Tak" / "Nie"), więc przy wyborze między
/// dwiema różnymi czynnościami tekst nie mógłby się do nich odwołać — tu na przycisku jest sama czynność.
/// </summary>
public static class AskWindow
{
    /// <returns>numer przycisku od 0; -1 = okno zamknięte bez wyboru (✕, Esc)</returns>
    public static int Show(Window? owner, string title, string text, bool dark, params string[] buttons)
    {
        static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
        Brush fg = B(dark ? "#ECEEF2" : "#222222"), bg = B(dark ? "#1E2129" : "#FFFFFF"), btn = B(dark ? "#2B303C" : "#FFFFFF"), line = B(dark ? "#454D5E" : "#D6D6DE");
        int result = -1;
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, MaxWidth = 620, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner == null,
            Owner = owner, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = bg, FontFamily = new FontFamily("Segoe UI"), FontSize = 13
        };
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        for (int i = 0; i < buttons.Length; i++)
        {
            int n = i;
            var b = new Button
            {
                Content = buttons[i], Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(10, 0, 0, 0), Background = btn, Foreground = fg, BorderBrush = line,
                Cursor = System.Windows.Input.Cursors.Hand, IsDefault = i == buttons.Length - 1   // Enter = ostatni (Anuluj), żeby niczego nie usunąć przypadkiem
            };
            b.Click += (_, _) => { result = n; w.Close(); };
            row.Children.Add(b);
        }
        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        body.Children.Add(new TextBlock { Text = text, Foreground = fg, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        body.Children.Add(row);
        w.Content = body;
        w.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
        w.ShowDialog();
        return result;
    }
}
