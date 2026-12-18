using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class FormsView : UserControl
{
    public FormsView() => InitializeComponent();

    private FormsViewModel Model => (FormsViewModel)DataContext!;
    private MainWindow Main => (MainWindow)TopLevel.GetTopLevel(this)!;

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is FormRow row) await Open(row);
    }

    private void ClearFilters_Click(object? sender, RoutedEventArgs e) => Model.ClearFilters();
    private void Leave_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.OnLeave);
    private void Sick_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.SickLeave);
    private void Referred_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Referred);
    private void Clear_Click(object? sender, RoutedEventArgs e) => Model.Mark(null);

    private async void Card_Click(object? sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not FormRow row) return;
        var window = new EmployeeWindow(Main.Service, row.Form.EmployeeId);
        await window.ShowDialog(Main);
        if (!window.Changed) return;
        Model.Reload();
        Model.Message = window.Message;
    }

    private async void List_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // Başlığa çift tıklama sıralamadır.
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext is FormRow row) await Open(row);
    }

    private async void New_Click(object? sender, RoutedEventArgs e)
    {
        var pick = new PersonPickerWindow(Main.Service);
        await pick.ShowDialog(Main);
        if (pick.Saved) await Show(new MedicalFormWindow(Main.Service, pick.EmployeeId, newForm: true));
    }

    private Task Open(FormRow row) => Show(new MedicalFormWindow(Main.Service, row.Form.EmployeeId, row.Form.Id));

    private async Task Show(MedicalFormWindow window)
    {
        await window.ShowDialog(Main);
        if (!window.Changed) return;
        Model.Reload();
        Model.Message = window.Message;
    }
}
