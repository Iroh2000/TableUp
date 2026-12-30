using System.Windows.Markup;

namespace TableUp;

/// <summary>Tekst ze słownika w XAML: Content="{local:Tr main.save}". Bez parametrów — tekst z parametrami ustawiamy w kodzie (Lang.S).</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class Tr(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Lang.S(key);
}
