using System.Text.Json;
using HastaTakip.Core;
using HastaTakip.Core.Import;
using HastaTakip.Core.Remote;

namespace HastaTakip.Server;

/// <summary>Sırayla gelen parametreler.</summary>
public sealed class Args(JsonElement array)
{
    public T Get<T>(int index) => array[index].Deserialize<T>(Wire.Json)!;

    /// <summary>Sonradan eklenen parametre: eski sürümün göndermediği yerde varsayılanı.</summary>
    public T Get<T>(int index, T missing) => index < array.GetArrayLength() ? Get<T>(index) : missing;
}

public static class Api
{
    /// <summary>Dışarıya açık işlerin tam listesi. Yetkiyi (izleyici, sağlık personeli, yönetici) <see cref="HealthService"/> denetler.</summary>
    private static readonly Dictionary<string, Func<HealthService, Args, object?>> Methods = new()
    {
        [nameof(IHealthService.Rules)] = (s, _) => s.Rules,
        [nameof(IHealthService.Today)] = (s, _) => s.Today,
        [nameof(IHealthService.GetStorage)] = (s, _) => s.GetStorage(),
        [nameof(IHealthService.GetEmployees)] = (s, a) => s.GetEmployees(a.Get<bool>(0)),
        [nameof(IHealthService.GetEmployee)] = (s, a) => s.GetEmployee(a.Get<long>(0)),
        [nameof(IHealthService.SaveEmployee)] = (s, a) => s.SaveEmployee(a.Get<Employee>(0), a.Get<Dictionary<ExamType, DateOnly>?>(1), a.Get<Employee?>(2)),
        [nameof(IHealthService.SetEmployeeActive)] = (s, a) => Do(() => s.SetEmployeeActive(a.Get<long>(0), a.Get<bool>(1))),
        [nameof(IHealthService.GetExams)] = (s, a) => s.GetExams(a.Get<long>(0)),
        [nameof(IHealthService.AddExams)] = (s, a) => s.AddExams(a.Get<List<long>>(0), a.Get<List<ExamType>>(1), a.Get<DateOnly>(2), a.Get<string>(3), a.Get<DateOnly?>(4), a.Get(5, "")),
        [nameof(IHealthService.ImportEmployees)] = (s, a) => s.ImportEmployees(a.Get<List<ImportPerson>>(0)),
        [nameof(IHealthService.PreviewIsg)] = (s, a) => s.PreviewIsg(a.Get<List<IsgKey>>(0)),
        [nameof(IHealthService.ImportIsg)] = (s, a) => s.ImportIsg(a.Get<List<IsgPerson>>(0), a.Get<bool>(1)),
        [nameof(IHealthService.RemoveExam)] = (s, a) => Do(() => s.RemoveExam(a.Get<long>(0))),
        [nameof(IHealthService.RequestExams)] = (s, a) => s.RequestExams(a.Get<List<long>>(0), a.Get<ExamType>(1), a.Get<DateOnly?>(2)),
        [nameof(IHealthService.CancelRequest)] = (s, a) => Do(() => s.CancelRequest(a.Get<long>(0), a.Get<ExamType>(1))),
        [nameof(IHealthService.GetForms)] = (s, a) => s.GetForms(a.Get<long>(0)),
        [nameof(IHealthService.GetAllForms)] = (s, _) => s.GetAllForms(),
        [nameof(IHealthService.GetPhoto)] = (s, a) => s.GetPhoto(a.Get<long>(0)),
        [nameof(IHealthService.SetPhoto)] = (s, a) => Do(() => s.SetPhoto(a.Get<long>(0), a.Get<byte[]?>(1))),
        [nameof(IHealthService.GetNotices)] = (s, _) => s.GetNotices(),
        [nameof(IHealthService.MarkNotices)] = (s, a) => Do(() => s.MarkNotices(a.Get<List<string>>(0), a.Get<bool>(1))),
        [nameof(IHealthService.DismissNotices)] = (s, a) => Do(() => s.DismissNotices(a.Get<List<string>>(0))),
        [nameof(IHealthService.NewForm)] = (s, a) => s.NewForm(a.Get<long>(0)),
        [nameof(IHealthService.SaveForm)] = (s, a) => s.SaveForm(a.Get<MedicalForm>(0)),
        [nameof(IHealthService.RemoveForm)] = (s, a) => Do(() => s.RemoveForm(a.Get<long>(0))),
        [nameof(IHealthService.GetAppointments)] = (s, a) => s.GetAppointments(a.Get<DateOnly>(0), a.Get<DateOnly>(1)),
        [nameof(IHealthService.SaveAppointment)] = (s, a) => s.SaveAppointment(a.Get<Appointment>(0), a.Get<bool>(1)),
        [nameof(IHealthService.SetAppointmentState)] = (s, a) => Do(() => s.SetAppointmentState(a.Get<long>(0), a.Get<AppointmentState>(1))),
        [nameof(IHealthService.RemoveAppointment)] = (s, a) => Do(() => s.RemoveAppointment(a.Get<long>(0))),
        [nameof(IHealthService.GetAbsences)] = (s, _) => s.GetAbsences(),
        [nameof(IHealthService.SetAbsence)] = (s, a) => Do(() => s.SetAbsence(a.Get<long>(0), a.Get<AppointmentState?>(1))),
        [nameof(IHealthService.GetDepartments)] = (s, _) => s.GetDepartments(),
        [nameof(IHealthService.SaveDepartment)] = (s, a) => Do(() => s.SaveDepartment(a.Get<Department>(0))),
        [nameof(IHealthService.SaveRules)] = (s, a) => Do(() => s.SaveRules(a.Get<ExamRules>(0))),
        [nameof(IHealthService.GetUsers)] = (s, _) => s.GetUsers(),
        [nameof(IHealthService.SaveUser)] = (s, a) => Do(() => s.SaveUser(a.Get<AppUser>(0), a.Get<string>(1))),
        [nameof(IHealthService.ChangeMyPassword)] = (s, a) => Do(() => s.ChangeMyPassword(a.Get<string>(0), a.Get<string>(1))),
        [nameof(IHealthService.GetAudit)] = (s, a) => s.GetAudit(a.Get<int>(0)),
        [nameof(IHealthService.GetReminders)] = (s, _) => s.GetReminders(),
        [nameof(IHealthService.LastReminderText)] = (s, _) => s.LastReminderText,
        [nameof(IHealthService.SaveReminders)] = (s, a) => Do(() => s.SaveReminders(a.Get<ReminderSettings>(0), a.Get<string>(1))),
        [nameof(IHealthService.SendTestMailAsync)] = (s, _) => s.SendTestMailAsync(),
        [nameof(IHealthService.GetNotice)] = (s, _) => s.GetNotice(),
        [nameof(IHealthService.GetChangeStamp)] = (s, _) => s.GetChangeStamp(),
        [Wire.GetNoticeKey] = (s, _) => s.GetNoticeKey(),
        [Wire.GetMe] = (s, _) => s.CurrentUser,
        [Wire.GetBackup] = (s, _) => s.GetBackup(),
    };

    private static object? Do(Action action)
    {
        action();
        return null;
    }

    public static void Map(WebApplication app, ServerOptions options, Sessions sessions, ErrorLog log)
    {
        app.MapPost("/api/{method}", async (string method, JsonElement body, HttpContext context) =>
        {
            if (context.Request.Headers[Wire.VersionHeader] != Wire.Version) return Results.StatusCode(Wire.ClientTooOld);
            try
            {
                if (body.ValueKind != JsonValueKind.Array) return Results.BadRequest(new WireError("İstek anlaşılamadı."));
                var args = new Args(body);
                return method switch
                {
                    Wire.Hello => Json(With(options, s => new HelloReply(Wire.Version, s.NeedsFirstUser))),
                    Wire.Notice => Json(With(options, s => s.GetNotice(args.Get<string>(0)))),
                    Wire.Login => Json(Enter(options, sessions, s => s.Login(args.Get<string>(0), args.Get<string>(1)))),
                    Wire.CreateFirstUser => Json(Enter(options, sessions, s => s.CreateFirstUser(args.Get<string>(0), args.Get<string>(1), args.Get<string>(2)))),
                    _ => await InSession(method, args, context, sessions),
                };
            }
            catch (UserException e) { return Results.Json(new WireError(e.Message), Wire.Json, statusCode: 400); }
            catch (Exception e) when (e is JsonException or IndexOutOfRangeException) { return Results.BadRequest(new WireError("İstek anlaşılamadı.")); }
            catch (Exception e)
            {
                log.Write(method, e); // parametreler yazılmaz: içlerinde şifre ya da sağlık bilgisi olabilir
                return Results.StatusCode(500);
            }
        });
    }

    private static async Task<IResult> InSession(string method, Args args, HttpContext context, Sessions sessions)
    {
        var header = context.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : "";
        if (sessions.Find(token) is not { } session) return Results.StatusCode(Wire.SessionEnded);
        await session.Turn.WaitAsync(context.RequestAborted);
        try
        {
            if (sessions.Find(token) != session) return Results.StatusCode(Wire.SessionEnded); // sırada beklerken kapandı
            if (method == nameof(IHealthService.Logout))
            {
                session.Service.Logout();
                sessions.Remove(token);
                return Json(null);
            }
            if (!session.Service.RefreshCurrentUser())
            {
                sessions.Remove(token);
                return Results.StatusCode(Wire.SessionEnded);
            }
            // Açık kalan listenin kendiliğinden sorması oturumu canlı tutmasın.
            if (method != nameof(IHealthService.GetChangeStamp)) session.LastUsed = DateTime.UtcNow;
            if (!Methods.TryGetValue(method, out var run)) return Results.NotFound();
            var result = run(session.Service, args);
            if (result is Task task)
            {
                await task;
                result = null;
            }
            return Json(result);
        }
        finally { session.Turn.Release(); }
    }

    private static T With<T>(ServerOptions options, Func<HealthService, T> work)
    {
        using var service = HealthService.Open(options.DataFolder);
        return work(service);
    }

    /// <summary>Girişler sırayla: aynı anda gelen çok sayıda deneme yanlış deneme sayacını atlatamasın.</summary>
    private static readonly Lock EnterTurn = new();

    private static LoginReply Enter(ServerOptions options, Sessions sessions, Action<HealthService> login)
    {
        var service = HealthService.Open(options.DataFolder);
        try
        {
            lock (EnterTurn) login(service);
            return new(sessions.Add(service), service.CurrentUser!);
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }

    /// <summary>Results.Json null için boş gövde yollar; istemci "null" bekler.</summary>
    private static IResult Json(object? value) => value is null ? Results.Text("null", "application/json") : Results.Json(value, Wire.Json);
}
