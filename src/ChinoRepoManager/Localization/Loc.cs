using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace ChinoRepoManager.Localization;

/// <summary>
/// Current UI language. XAML binds through <see cref="T"/>; code calls <see cref="Get"/> / <see cref="F"/>.
/// Switching the language raises "Item[]" so every bound text updates without a restart.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private bool _chinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after the language changed, for view models that build text in code.</summary>
    public event EventHandler? LanguageChanged;

    public bool IsChinese => _chinese;

    public string this[string key] => Get(key);

    /// <param name="setting">auto | zh-CN | en-US</param>
    public void SetLanguage(string? setting)
    {
        var chinese = setting switch
        {
            "zh-CN" => true,
            "en-US" => false,
            _ => CultureInfo.InstalledUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                 CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase),
        };
        if (chinese == _chinese) return;
        _chinese = chinese;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChinese)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public static string Get(string key) =>
        Strings.Table.TryGetValue(key, out var s) ? (Instance._chinese ? s.Zh : s.En) : key;

    public static string F(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}

/// <summary><c>{l:T Key}</c> — binds a property to a localized string that follows language changes.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T : MarkupExtension
{
    public T() { }

    public T(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
