using Avalonia.Controls;
using Avalonia.Interactivity;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class UsersView : UserControl
{
    public UsersView() => InitializeComponent();

    private UsersViewModel Model => (UsersViewModel)DataContext!;

    private void New_Click(object? sender, RoutedEventArgs e)
    {
        Model.StartNew();
        FullNameBox.Focus();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        Model.Save();
        (TopLevel.GetTopLevel(this) as MainWindow)?.Model.RefreshUser(); // kendi adını değiştirmiş olabilir
    }

    private void Suggest_Click(object? sender, RoutedEventArgs e) => Model.SuggestPassword();
    private void Renew_Click(object? sender, RoutedEventArgs e) => Model.RenewPassword();
    private void Active_Click(object? sender, RoutedEventArgs e) => Model.ToggleActive();
}
