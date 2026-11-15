using System.Windows.Data;
using System.Windows.Markup;
using Binding = System.Windows.Data.Binding;

namespace DeskShades.Services
{
    /// <summary>
    /// XAML-Markup für übersetzte Texte: <c>Text="{loc:Loc Settings_Title}"</c>.
    /// Erzeugt ein Binding auf den Indexer des <see cref="LocalizationService"/> – bei einem
    /// Sprachwechsel aktualisieren sich alle so gebundenen Texte automatisch.
    /// </summary>
    [MarkupExtensionReturnType(typeof(object))]
    public class LocExtension : MarkupExtension
    {
        public LocExtension() { }

        public LocExtension(string key)
        {
            Key = key;
        }

        [ConstructorArgument("key")]
        public string Key { get; set; } = string.Empty;

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new Binding($"[{Key}]")
            {
                Source = LocalizationService.Instance,
                Mode = BindingMode.OneWay
            };
            return binding.ProvideValue(serviceProvider);
        }
    }
}
