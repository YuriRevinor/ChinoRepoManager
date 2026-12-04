using System.Windows;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>Asks for the name a repository is shown with in Chino Repo Manager.</summary>
public partial class RenameWindow
{
    public RenameWindow(RepoItem item)
    {
        InitializeComponent();
        ThemeService.Attach(this);
        OriginalText.Text = Loc.F("OriginalName", item.DefaultName);
        NameBox.Text = item.Name;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    public string NewName => NameBox.Text.Trim();

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
}
