using System.Windows;
using System.Windows.Controls;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>Asks for the name and colour of a new tag.</summary>
public partial class NewTagWindow
{
    private readonly MainViewModel _main;

    public NewTagWindow(MainViewModel main)
    {
        _main = main;
        InitializeComponent();
        ThemeService.Attach(this);
        TagColor = main.NextTagColor();
        Swatches.ItemsSource = Palette.TagColors;
        Loaded += (_, _) =>
        {
            // Pre-select the colour the next tag would get anyway.
            foreach (var item in Swatches.Items)
            {
                if (Swatches.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject container &&
                    FindRadio(container) is { Tag: string color } rb && color == TagColor)
                    rb.IsChecked = true;
            }
            NameBox.Focus();
        };
    }

    public string TagName => NameBox.Text.Trim();
    public string TagColor { get; private set; }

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
        return _main.AllTagNames.Any(t => string.Equals(t, TagName, StringComparison.OrdinalIgnoreCase))
            ? Loc.Get("ErrTagDuplicate")
            : null;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        var error = Validate();
        CreateButton.IsEnabled = error is null;
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnColorChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string color }) TagColor = color;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (Validate() is not null) return;
        DialogResult = true;
    }
}
