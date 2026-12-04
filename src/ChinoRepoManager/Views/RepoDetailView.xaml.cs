using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

public partial class RepoDetailView
{
    public RepoDetailView() => InitializeComponent();

    /// <summary>Drops down the remotes whose GitHub page the "other remotes" button opens.</summary>
    private void OnMorePagesClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button || DataContext is not RepoDetailViewModel vm) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var page in vm.MorePages)
            menu.Items.Add(new MenuItem
            {
                Header = page.Name, ToolTip = page.Url,
                Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.Globe24 },
                Command = vm.Owner.OpenUrlCommand, CommandParameter = page.Url,
            });
        menu.IsOpen = true;
    }
}
