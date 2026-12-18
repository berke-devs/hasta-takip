using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;

using HastaTakip.Core.Import;

namespace HastaTakip.Core.Remote;

/// <summary>
/// Veriyi sunucudan alan taraf. Bu bilgisayarda hiçbir kayıt tutmaz. Çağrılar ekranı bekletir; şirket ağında birkaç milisaniye sürer,
/// sunucu kapalıysa 4 saniyede vazgeçilir.
/// </summary>
public sealed class RemoteHealthService : IHealthService
{
    private readonly HttpClient _http;
    private readonly ServerAddress _server;
    private readonly Lock _resuming = new();
    private string _token = "";
    private (string Username, string Password)? _login;

    public RemoteHealthService(ServerAddress server)
    {
        _server = server;
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4), UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) => server.Accepts(certificate);
        _http = new HttpClient(handler) { BaseAddress = new Uri(server.Url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Add(Wire.VersionHeader, Wire.Version);
    }

    public AppUser? CurrentUser { get; private set; }
    public void Dispose() => _http.Dispose();

    public ExamRules Rules => Call<ExamRules>(nameof(Rules));
    public DateOnly Today => Call<DateOnly>(nameof(Today));
    public StorageInfo GetStorage() => Call<StorageInfo>(nameof(GetStorage));

    public bool NeedsFirstUser => Call<HelloReply>(Wire.Hello).NeedsFirstUser;

    public void CreateFirstUser(string username, string fullName, string password) =>
        Enter(Call<LoginReply>(Wire.CreateFirstUser, username, fullName, password), username, password);

    public void Login(string username, string password) => Enter(Call<LoginReply>(Wire.Login, username, password), username, password);

    private void Enter(LoginReply reply, string username, string password) => (_token, CurrentUser, _login) = (reply.Token, reply.User, (username, password));

    /// <summary>
    /// Oturum sunucuda düştüyse (sunucu yeniden başladı, program saatlerce açık kaldı) kullanıcıya sezdirmeden yeniden girer. Çıkış'a
    /// basana kadar oturum kapanmış olmaz.
    /// </summary>
    private bool Resume(string endedToken)
    {
        lock (_resuming)
        {
            if (_token != endedToken) return true; // öbür iş parçacığı az önce girdi
            if (_login is not var (username, password)) return false;
            var response = Send(Wire.Login, [username, password]);
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                // Şifre değişmiş ya da giriş kapatılmış: yeniden yeniden deneyip hesabı kilitleme.
                _login = null;
                response.Dispose();
                return false;
            }
            Enter(Read<LoginReply>(response).GetAwaiter().GetResult(), username, password);
            return true;
        }
    }

    public void Logout()
    {
        _login = null;
        // Sunucu kapalıysa ya da oturum zaten düştüyse de bu bilgisayarda çıkılır.
        try { if (_token.Length > 0) Call<object?>(nameof(Logout)); }
        catch (UserException) { }
        (_token, CurrentUser) = ("", null);
    }

    public IReadOnlyList<EmployeeStatus> GetEmployees(bool includeLeft = false) => Call<List<EmployeeStatus>>(nameof(GetEmployees), includeLeft);
    public EmployeeStatus GetEmployee(long id) => Call<EmployeeStatus>(nameof(GetEmployee), id);
    public long SaveEmployee(Employee input, IReadOnlyDictionary<ExamType, DateOnly>? firstExams = null, Employee? opened = null) =>
        Call<long>(nameof(SaveEmployee), input, firstExams, opened);
    public void SetEmployeeActive(long id, bool active) => Call<object?>(nameof(SetEmployeeActive), id, active);

    public IReadOnlyList<ExamRecord> GetExams(long employeeId) => Call<List<ExamRecord>>(nameof(GetExams), employeeId);
    public int AddExams(IEnumerable<long> employeeIds, IEnumerable<ExamType> types, DateOnly date, string note, DateOnly? next = null, string reason = "") =>
        Call<int>(nameof(AddExams), employeeIds.ToList(), types.ToList(), date, note, next, reason);
    public ImportResult ImportEmployees(IReadOnlyList<ImportPerson> people) => Call<ImportResult>(nameof(ImportEmployees), people);
    public IsgPreview PreviewIsg(IReadOnlyList<IsgKey> people) => Call<IsgPreview>(nameof(PreviewIsg), people);
    public IsgResult ImportIsg(IReadOnlyList<IsgPerson> people, bool backup) => Call<IsgResult>(nameof(ImportIsg), people, backup);
    public void RemoveExam(long examId) => Call<object?>(nameof(RemoveExam), examId);
    public int RequestExams(IEnumerable<long> employeeIds, ExamType type, DateOnly? date) => Call<int>(nameof(RequestExams), employeeIds.ToList(), type, date);
    public void CancelRequest(long employeeId, ExamType type) => Call<object?>(nameof(CancelRequest), employeeId, type);

    public IReadOnlyList<MedicalForm> GetForms(long employeeId) => Call<List<MedicalForm>>(nameof(GetForms), employeeId);
    public IReadOnlyList<MedicalForm> GetAllForms() => Call<List<MedicalForm>>(nameof(GetAllForms));
    public byte[]? GetPhoto(long employeeId) => Call<byte[]?>(nameof(GetPhoto), employeeId);
    public void SetPhoto(long employeeId, byte[]? image) => Call<object?>(nameof(SetPhoto), employeeId, image);
    public IReadOnlyList<Notice> GetNotices() => Call<List<Notice>>(nameof(GetNotices));
    public void MarkNotices(IReadOnlyList<string> keys, bool read) => Call<object?>(nameof(MarkNotices), keys, read);
    public void DismissNotices(IReadOnlyList<string> keys) => Call<object?>(nameof(DismissNotices), keys);
    public MedicalForm NewForm(long employeeId) => Call<MedicalForm>(nameof(NewForm), employeeId);
    public long SaveForm(MedicalForm input) => Call<long>(nameof(SaveForm), input);
    public void RemoveForm(long formId) => Call<object?>(nameof(RemoveForm), formId);

    public IReadOnlyList<Appointment> GetAppointments(DateOnly from, DateOnly to) => Call<List<Appointment>>(nameof(GetAppointments), from, to);
    public long SaveAppointment(Appointment input, bool allowClash) => Call<long>(nameof(SaveAppointment), input, allowClash);
    public void SetAppointmentState(long id, AppointmentState state) => Call<object?>(nameof(SetAppointmentState), id, state);
    public void RemoveAppointment(long id) => Call<object?>(nameof(RemoveAppointment), id);
    public IReadOnlyList<Absence> GetAbsences() => Call<List<Absence>>(nameof(GetAbsences));
    public void SetAbsence(long employeeId, AppointmentState? state) => Call<object?>(nameof(SetAbsence), employeeId, state);

    public IReadOnlyList<Department> GetDepartments() => Call<List<Department>>(nameof(GetDepartments));
    public void SaveDepartment(Department input) => Call<object?>(nameof(SaveDepartment), input);
    public void SaveRules(ExamRules rules) => Call<object?>(nameof(SaveRules), rules);
    public IReadOnlyList<AppUser> GetUsers() => Call<List<AppUser>>(nameof(GetUsers));

    public void SaveUser(AppUser input, string password)
    {
        Call<object?>(nameof(SaveUser), input, password);
        CurrentUser = Call<AppUser>(Wire.GetMe); // yönetici kendi adını ya da yetkisini değiştirmiş olabilir
    }

    public void ChangeMyPassword(string current, string next)
    {
        Call<object?>(nameof(ChangeMyPassword), current, next);
        if (_login is var (username, _)) _login = (username, next);
    }

    public IReadOnlyList<AuditEntry> GetAudit(int limit = 2000) => Call<List<AuditEntry>>(nameof(GetAudit), limit);

    public string Backup(string targetFolder)
    {
        var path = Path.Combine(targetFolder, $"hastatakip-{DateTime.Now:yyyy-MM-dd-HHmmss}.db");
        File.WriteAllBytes(path, Call<byte[]>(Wire.GetBackup));
        return path;
    }

    public ReminderSettings GetReminders() => Call<ReminderSettings>(nameof(GetReminders));
    public string LastReminderText => Call<string>(nameof(LastReminderText));
    public void SaveReminders(ReminderSettings input, string newPassword) => Call<object?>(nameof(SaveReminders), input, newPassword);
    public async Task SendTestMailAsync()
    {
        GetChangeStamp(); // oturum düştüyse önce yeniden girilsin
        await Read<object?>(await SendAsync(Request(nameof(SendTestMailAsync), [])));
    }

    public ReminderNotice GetNotice() => Call<ReminderNotice>(nameof(GetNotice));
    public long GetChangeStamp() => Call<long>(nameof(GetChangeStamp));

    /// <summary>Bu bilgisayarın, kimse oturum açmadan yalnız sayıları sorabilmesi için anahtar.</summary>
    public string GetNoticeKey() => Call<string>(Wire.GetNoticeKey);
    public ReminderNotice GetNotice(string key) => Call<ReminderNotice>(Wire.Notice, key);

    private T Call<T>(string method, params object?[] args)
    {
        var token = _token;
        var response = Send(method, args);
        if ((int)response.StatusCode == Wire.SessionEnded && Resume(token))
        {
            response.Dispose();
            response = Send(method, args); // ilki oturum yok diye hiç çalışmadı, iki kez kaydetmez
        }
        return Read<T>(response).GetAwaiter().GetResult(); // gövde Send ile bütünüyle geldi, beklemez
    }

    private HttpResponseMessage Send(string method, object?[] args)
    {
        try { return _http.Send(Request(method, args)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw Unreachable(e); }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        try { return await _http.SendAsync(request); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw Unreachable(e); }
    }

    private HttpRequestMessage Request(string method, object?[] args)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/" + method) { Content = JsonContent.Create(args, options: Wire.Json) };
        if (_token.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return request;
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        using (response)
        {
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Wire.Json).ConfigureAwait(false))!;
            throw (int)response.StatusCode switch
            {
                (int)HttpStatusCode.BadRequest => new UserException((await response.Content.ReadFromJsonAsync<WireError>(Wire.Json).ConfigureAwait(false))!.Error),
                Wire.SessionEnded => new UserException("Oturumunuz kapandı. Soldaki Çıkış'a basıp yeniden giriş yapın."),
                Wire.ClientTooOld => new UserException("Programın yeni sürümü çıktı. Programı kapatıp yeniden açın, kendiliğinden güncellenir."),
                _ => new UserException($"Sunucuda bir hata oldu ({(int)response.StatusCode}). Yaptığınız son işi denetleyin."),
            };
        }
    }

    private UserException Unreachable(Exception e) => e.InnerException is AuthenticationException
        ? new UserException("Bağlanılan sunucu HastaTakip sunucusu olarak doğrulanamadı. Bilgi işleme haber verin.")
        : new ServerUnreachableException($"HastaTakip sunucusuna ulaşılamadı ({new Uri(_server.Url).Host}). Ağ bağlantınızı denetleyin.");
}
