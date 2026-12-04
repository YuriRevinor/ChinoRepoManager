using System.Windows;
using System.Windows.Controls;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>Asks for the parent, name and colour of a new tag.</summary>
public partial class NewTagWindow
{
    private readonly MainViewModel _main;
    private readonly string _defaultColor;
    private bool _colorPicked;
    private bool _settingColor;

    /// <param name="parent">Top-level tag chosen at first; null for a new top-level tag.</param>
    public NewTagWindow(MainViewModel main, string? parent = null)
    {
        _main = main;
        InitializeComponent();
        ThemeService.Attach(this);
        _defaultColor = main.NextTagColor();
        TagColor = _defaultColor;
        Swatches.ItemsSource = Palette.TagColors;

        var options = new List<Option<string?>> { new(null, Loc.Get("TagNoParent")) };
        options.AddRange(main.TopTagNames.Select(n => new Option<string?>(n, n)));
        ParentBox.ItemsSource = options;
        ParentBox.SelectedItem = options.FirstOrDefault(o => o.Value is not null && string.Equals(o.Value, parent, StringComparison.OrdinalIgnoreCase))
                                 ?? options[0];
        Loaded += (_, _) =>
        {
            ShowColor();
            NameBox.Focus();
        };
    }

    public string TagName => NameBox.Text.Trim();
    public string? TagParent => (ParentBox.SelectedItem as Option<string?>)?.Value;
    public string TagColor { get; private set; }

    /// <summary>Marks the swatch of <see cref="TagColor"/>.</summary>
    private void ShowColor()
    {
        _settingColor = true;
        foreach (var item in Swatches.Items)
        {
            if (Swatches.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject container &&
                FindRadio(container) is { Tag: string color } rb)
                rb.IsChecked = string.Equals(color, TagColor, StringComparison.OrdinalIgnoreCase);
        }
        _settingColor = false;
    }

    /// <summary>Until a colour is picked by hand, a second-level tag takes its parent's colour.</summary>
    private void OnParentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_colorPicked)
        {
            TagColor = TagParent is { } parent && _main.Config.FindTag(parent) is { } top ? top.Color : _defaultColor;
            if (IsLoaded) ShowColor();
        }
        if (IsLoaded) ShowValidation();
    }

    private static RadioButton? FindRadio(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is RadioButton rb) return rb;
            if (FindRadio(child) is { } found) return found;
        }
        return null;
    }

    private string? Validate()
    {
        if (TagName.Length == 0) return "";
        if (!TagPath.IsValidName(TagName)) return Loc.Get("ErrTagSlash");
        var path = TagPath.Combine(TagParent, TagName);
        return _main.AllTagPaths.Any(t => TagPath.Comparer.Equals(t, path)) ? Loc.Get("ErrTagDuplicate") : null;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e) => ShowValidation();

    private void ShowValidation()
    {
        var error = Validate();
        CreateButton.IsEnabled = error is null;
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnColorChecked(object sender, RoutedEventArgs e)
    {
        if (_settingColor || sender is not RadioButton { Tag: string color }) return;
        TagColor = color;
        _colorPicked = true;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (Validate() is not null) return;
        DialogResult = true;
    }
}
