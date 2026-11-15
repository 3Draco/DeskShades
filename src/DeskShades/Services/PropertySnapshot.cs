using System.Reflection;

namespace DeskShades.Services
{
    /// <summary>
    /// Sichert alle einfachen, les- und schreibbaren Eigenschaften (Werttypen und Strings) eines
    /// Objekts und kann sie später zurückschreiben. Grundlage für "Abbrechen" in Dialogen, deren
    /// Controls live (TwoWay) ins Modell schreiben.
    /// </summary>
    public sealed class PropertySnapshot
    {
        private readonly object _target;
        private readonly Dictionary<PropertyInfo, object?> _values = new();

        public PropertySnapshot(object target, IEnumerable<string>? excludedProperties = null)
        {
            _target = target;
            var excluded = new HashSet<string>(excludedProperties ?? Enumerable.Empty<string>());

            foreach (var prop in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0) continue;
                if (excluded.Contains(prop.Name)) continue;
                if (!prop.PropertyType.IsValueType && prop.PropertyType != typeof(string)) continue;

                _values[prop] = prop.GetValue(target);
            }
        }

        public object? GetOriginal(string propertyName) =>
            _values.FirstOrDefault(kv => kv.Key.Name == propertyName).Value;

        public void Restore()
        {
            foreach (var (prop, value) in _values)
            {
                prop.SetValue(_target, value);
            }
        }
    }
}
