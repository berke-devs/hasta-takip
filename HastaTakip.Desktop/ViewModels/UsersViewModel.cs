using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using HastaTakip.Core;

namespace HastaTakip.Desktop.ViewModels;

public sealed record UserRow(AppUser User, bool IsMe)
{
    public string FullName => User.FullName;
    public string Username => User.Username;
    public string Role => Labels.Of(User.Role);
    public bool IsClosed => !User.Active;
    public string State => IsMe ? "Siz" : IsClosed ? "Girişi kapalı" : User.LastLogin is { } at ? at.ToString("dd.MM.yyyy HH:mm", TurkishText.Culture) : "Henüz girmedi";
    public DateTime LastLogin => IsMe ? DateTime.MaxValue : User.LastLogin ?? DateTime.MinValue;
}

public sealed record RoleChoice(Role Role, string Hint)
{
    public string Title => Labels.Of(Role);
}

/// <summary>Solda kullanıcılar, sağda seçilenin bilgileri ya da yeni kullanıcı formu.</summary>
public sealed partial class UsersViewModel : ObservableObject
{
    private readonly IHealthService _service;
    private string _suggested = "";

    public UsersViewModel(IHealthService service)
    {
        _service = service;
        _chosenRole = Roles[1];
        Reload(service.CurrentUser!.Id);
    }

    public RoleChoice[] Roles { get; } =
    [
        new(Role.Admin, "Her şeyi yapar; kullanıcıları ve ayarları yönetir."),
        new(Role.Health, "Çalışanları ve kontrolleri kaydeder."),
        new(Role.Viewer, "Yalnız bakar; kimlik no ve sağlık notlarını görmez."),
    ];

    [ObservableProperty] private IReadOnlyList<UserRow> _users = [];

    /// <summary>Boşsa sağda yeni kullanıcı formu açıktır.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew), nameof(Heading), nameof(Summary), nameof(SaveText), nameof(IsOther), nameof(IsMe), nameof(ActiveText), nameof(ActiveHint))]
    private UserRow? _selected;

    [ObservableProperty] private string _fullName = "";
    [ObservableProperty] private string _username = "";
    [ObservableProperty] private RoleChoice _chosenRole;
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private bool _showPassword;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _error = "";

    public bool IsNew => Selected is null;
    public bool IsMe => Selected is { IsMe: true };
    public bool IsOther => Selected is { IsMe: false };
    public string Heading => Selected?.FullName ?? "Yeni kullanıcı";
    public string Summary => Selected is { } s ? $"{s.Username}, {s.Role}" : "";
    public string SaveText => IsNew ? "Kullanıcıyı ekle" : "Kaydet";
    public string ActiveText => Selected is { IsClosed: true } ? "Girişini aç" : "Girişini kapat";
    public string ActiveHint => Selected is { IsClosed: true } ? "Şu an programa giremiyor. Eski kayıtları duruyor." : "İşten ayrılanın girişini kapatın; yaptığı kayıtlar silinmez.";

    public void StartNew() => Selected = null;

    partial void OnSelectedChanged(UserRow? value)
    {
        Message = Error = Password = _suggested = "";
        ShowPassword = false;
        FullName = value?.FullName ?? "";
        Username = value?.Username ?? "";
        ChosenRole = Roles.First(r => r.Role == (value?.User.Role ?? Role.Health));
    }

    /// <summary>Yeni kullanıcıda ad.soyad önerilir; kullanıcı adı elle değiştirildiyse ona dokunulmaz.</summary>
    partial void OnFullNameChanged(string value)
    {
        if (!IsNew || Username != _suggested) return;
        var words = TurkishText.Fold(value).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Username = _suggested = words.Length switch { 0 => "", 1 => words[0], _ => $"{words[0]}.{words[^1]}" };
    }

    /// <summary>Karışan harfler (l, 1, o, 0) yok: şifre telefonda da söylenebilsin.</summary>
    public void SuggestPassword()
    {
        Password = RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);
        ShowPassword = true;
    }

    public void Save()
    {
        var added = IsNew;
        Try(() =>
        {
            _service.SaveUser(new AppUser(Selected?.User.Id ?? 0, Username, FullName, ChosenRole.Role, Selected?.User.Active ?? true), added ? Password : "");
            var username = TurkishText.Fold(Username.Trim());
            Reload(_service.GetUsers().First(u => u.Username == username).Id);
            return added ? $"Eklendi. {FullName} programa {username} adıyla ve verdiğiniz şifreyle girer." : "Kaydedildi.";
        });
    }

    public void RenewPassword() => Try(() =>
    {
        if (Password.Length == 0) throw new UserException("Yeni şifreyi yazın.");
        var user = Selected!.User;
        _service.SaveUser(user, Password);
        Password = "";
        ShowPassword = false;
        return $"Şifre yenilendi. {user.FullName} artık yeni şifreyle girer.";
    });

    public void ToggleActive() => Try(() =>
    {
        var user = Selected!.User;
        _service.SaveUser(user with { Active = !user.Active }, "");
        Reload(user.Id);
        return user.Active ? $"{user.FullName} artık programa giremez." : $"{user.FullName} yeniden girebilir.";
    });

    private void Reload(long selectedId)
    {
        Users = [.. _service.GetUsers().Select(u => new UserRow(u, u.Id == _service.CurrentUser!.Id))];
        Selected = Users.FirstOrDefault(u => u.User.Id == selectedId);
    }

    private void Try(Func<string> work)
    {
        Message = Error = "";
        try { Message = work(); }
        catch (UserException e) { Error = e.Message; }
    }
}
