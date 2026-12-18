using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

public partial class AppointmentsView : UserControl
{
    public AppointmentsView()
    {
        InitializeComponent();
        // Gün sütunu yalnız birden çok gün listelenirken görünür: aramada ve aranacaklarda.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not AppointmentsViewModel model) return;
            void ShowDay() => List.Columns[0].IsVisible = !model.ShowsDay;
            model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.ShowsDay)) ShowDay(); };
            ShowDay();
        };
    }

    private AppointmentsViewModel Model => (AppointmentsViewModel)DataContext!;
    private MainWindow Main => (MainWindow)TopLevel.GetTopLevel(this)!;

    private void Back_Click(object? sender, RoutedEventArgs e) => Model.Go(Model.Day.AddDays(-1));
    private void Forward_Click(object? sender, RoutedEventArgs e) => Model.Go(Model.Day.AddDays(1));
    private void Today_Click(object? sender, RoutedEventArgs e) => Model.Go(Model.Today);
    private void Came_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Came);
    private void Missed_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Missed);
    private void Leave_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.OnLeave);
    private void Sick_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.SickLeave);
    private void Referred_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Referred);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Cancelled);
    private void Undo_Click(object? sender, RoutedEventArgs e) => Model.Mark(AppointmentState.Waiting);

    private async void New_Click(object? sender, RoutedEventArgs e) =>
        await Show(new Appointment { Day = Model.ShowsDay && Model.Day > Model.Today ? Model.Day : Model.Today }, Model.Selected is { IsFree: true } free ? free.Time : null);

    private async void Change_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.Selected?.Appointment is { } a) await Change(a);
    }

    private async void List_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // Başlığa çift tıklama sıralamadır.
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext is not AppointmentRow row) return;
        if (row.Appointment is { } a) await Change(a);
        else await Show(new Appointment { Day = row.Day }, row.Time);
    }

    /// <summary>Bekleyen randevu değiştirilir; geldi, gelmedi ya da iptal denmişse kaydı kalır, aynı kişiye yenisi verilir.</summary>
    private Task Change(Appointment a) =>
        Show(a.State == AppointmentState.Waiting ? a : a with { Id = 0, Version = 0, Day = Model.Today, State = AppointmentState.Waiting, Note = "" }, null);

    private async Task Show(Appointment input, TimeOnly? time)
    {
        var window = new AppointmentWindow(Main.Service, input, time);
        await window.ShowDialog(Main);
        if (window.Saved) Model.ShowSaved(window.Id, window.Day, window.Message);
    }

    private async void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.Selected?.Appointment is not { } a) return;
        if (await MessageWindow.Ask(Main, "Randevu silinsin mi?", $"{a.Name}, {a.Day:dd.MM.yyyy} {a.Time:HH\\:mm}, {a.Reason}. Silinen randevu geri gelmez.", "Sil")) Model.Remove(a);
    }

    private async void Form_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.Selected?.Appointment?.EmployeeId is not { } id) return;
        var today = Main.Service.GetForms(id).FirstOrDefault(f => f.Date == Model.Today);
        var window = today is null ? new MedicalFormWindow(Main.Service, id, newForm: true) : new MedicalFormWindow(Main.Service, id, today.Id);
        await window.ShowDialog(Main);
        if (!window.Changed) return;
        Model.Reload();
        Model.Message = window.Message;
    }
}
