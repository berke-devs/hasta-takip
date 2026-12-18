using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using HastaTakip.Core;
using HastaTakip.Desktop.ViewModels;

namespace HastaTakip.Desktop.Views;

/// <summary>Birkaç alanlı küçük kayıt penceresi: alanlar alt alta, altta hata yazısı ve düğmeler.</summary>
public abstract class FormWindow : Window
{
    private readonly StackPanel _fields = new() { Spacing = 14 };
    private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false };

    private readonly Button _save;

    protected FormWindow(string title, string action)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var cancel = new Button { Content = "Vazgeç", Classes = { "secondary" }, IsCancel = true };
        cancel.Click += (_, _) => Close();
        var save = _save = new Button { Content = action, Classes = { "primary" }, IsDefault = true };
        save.Click += (_, _) =>
        {
            try
            {
                Save();
                Saved = true;
                Close();
            }
            catch (UserException e)
            {
                _error.Text = e.Message;
                _error.IsVisible = true;
            }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(28, 22), Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, Classes = { "section" } }, _fields, _error,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } },
            },
        };
    }

    /// <summary>Kaydet düğmesinin yazısı (örneğin "Yine de kaydet").</summary>
    protected void SetAction(string text) => _save.Content = text;

    public bool Saved { get; private set; }
    protected override Type StyleKeyOverride => typeof(Window);
    protected abstract void Save();

    protected T Add<T>(string label, T control) where T : Control
    {
        _fields.Children.Add(label.Length == 0 ? control
            : new StackPanel { Children = { new TextBlock { Text = label, Classes = { "label" } }, control } });
        return control;
    }

    protected static TextBox PasswordBox() => new() { PasswordChar = '●', Classes = { "revealPasswordButton" } };
}

public sealed class PasswordWindow : FormWindow
{
    private readonly IHealthService _service;
    private readonly TextBox _current, _next, _repeat;

    public PasswordWindow(IHealthService service) : base("Şifremi değiştir", "Şifreyi değiştir")
    {
        _service = service;
        _current = Add("Şu anki şifre", PasswordBox());
        _next = Add("Yeni şifre (en az 8 karakter)", PasswordBox());
        _repeat = Add("Yeni şifre (yeniden)", PasswordBox());
    }

    public string NewPassword => _next.Text ?? "";

    protected override void Save()
    {
        if ((_next.Text ?? "") != (_repeat.Text ?? "")) throw new UserException("İki yeni şifre aynı değil.");
        _service.ChangeMyPassword(_current.Text ?? "", _next.Text ?? "");
    }
}

public sealed class DepartmentWindow : FormWindow
{
    private readonly IHealthService _service;
    private readonly Department? _department;
    private readonly TextBox _name;
    private readonly ComboBox _collar;
    private readonly CheckBox _vision, _active;

    public DepartmentWindow(IHealthService service, Department? department) : base(department is null ? "Yeni bölüm" : department.Name, "Kaydet")
    {
        _service = service;
        _department = department;
        _name = Add("Bölüm adı", new TextBox { Text = department?.Name, MaxLength = 60 });
        _collar = Add("Yaka tipi", new ComboBox { ItemsSource = new[] { Labels.Of(Collar.Blue), Labels.Of(Collar.White) }, SelectedIndex = department is null ? 0 : (int)department.Collar - 1 });
        _vision = Add("", new CheckBox { Content = "Görme muayenesine özellikle dikkat edilir", IsChecked = department?.VisionCare ?? false });
        _active = Add("", new CheckBox { Content = "Yeni çalışana seçilebilir", IsChecked = department?.Active ?? true });
    }

    protected override void Save() => _service.SaveDepartment(
        new Department(_department?.Id ?? 0, _name.Text ?? "", (Collar)(_collar.SelectedIndex + 1), _vision.IsChecked == true, _active.IsChecked == true));
}

/// <summary>Var olan çalışanın yeni muayene formu için kişi seçimi: adının bir kısmı yazılır, listeden seçilir.</summary>
public sealed class PersonPickerWindow : FormWindow
{
    private readonly PersonBox _person;

    public PersonPickerWindow(IHealthService service) : base("Yeni muayene formu", "Formu aç")
    {
        _person = new PersonBox(service);
        Add("Kimin formu?", _person.Box);
        Add("", new TextBlock { Text = "Adının ya da bölümünün bir kısmını yazıp listeden seçin. Yeni çalışanın formu Takip'teki \"Yeni çalışan\"dan doldurulur.", Classes = { "soft" } });
        Opened += (_, _) => _person.Box.Focus();
    }

    public long EmployeeId { get; private set; }

    protected override void Save()
    {
        EmployeeId = _person.Id;
        if (EmployeeId == 0) throw new UserException("Listeden bir kişi seçin.");
    }
}
