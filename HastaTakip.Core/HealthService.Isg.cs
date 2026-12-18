using System.Text.Json;
using HastaTakip.Core.Import;

namespace HastaTakip.Core;

/// <summary>
/// İSG programından çıkarılan formların, vesikalıkların ve kimlik numaralarının programdaki çalışanlara eklenmesi.
/// Kişi kimlik no'dan, programda kimlik nosu yoksa adından (tek kişiyse) bulunur. Dolu hiçbir şey değiştirilmez: aynı muayene ya da
/// aynı günün formu, aynı günün muayene kaydı, var olan vesikalık ve kimlik no olduğu gibi kalır; dosya ikinci kez aktarılırsa bir şey eklenmez.
/// </summary>
public sealed partial class HealthService
{
    private const string IsgSource = "isg:";
    private const int MaxNationalIdLength = 20;

    public IsgPreview PreviewIsg(IReadOnlyList<IsgKey> people)
    {
        RequireAdmin();
        var state = ReadIsgState();
        var remarks = new List<ImportRemark>();
        int matched = 0, forms = 0, exams = 0, photos = 0, ids = 0, later = 0;
        foreach (var person in people)
        {
            var step = IsgStep(state, person);
            if (step.Remark.Length > 0) remarks.Add(new ImportRemark(person.Row, person.Name, step.Remark, step.Employee is null));
            if (step.Employee is null) continue;
            matched++;
            forms += step.NewForm.Count(x => x);
            exams += step.NewExams.Count;
            if (step.Photo) photos++;
            if (step.FillId) ids++;
            if (step.Later) later++;
        }
        return new IsgPreview(people.Count, matched, forms, exams, photos, ids, later, remarks);
    }

    /// <param name="backup">İlk parçada true: yazmadan önce yedek alınır.</param>
    public IsgResult ImportIsg(IReadOnlyList<IsgPerson> people, bool backup)
    {
        RequireAdmin();
        if (people.Count == 0) throw new UserException("Aktarılacak kişi yok.");
        if (backup)
        {
            Directory.CreateDirectory(DailyBackupFolder);
            var file = Path.Combine(DailyBackupFolder, $"isg-oncesi-{_now():yyyy-MM-dd-HHmmss}.db");
            if (!File.Exists(file)) _db.Execute("VACUUM INTO ?", file);
        }
        int done = 0, forms = 0, exams = 0, photos = 0, ids = 0, missing = 0;
        _db.InTransaction(() =>
        {
            var state = ReadIsgState();
            var user = CurrentUser!.Username;
            foreach (var person in people)
            {
                var step = IsgStep(state, person.Key);
                if (step.Employee is not { } employee)
                {
                    missing++;
                    continue;
                }
                var parts = new List<string>();
                if (step.FillId)
                {
                    _db.Execute("UPDATE employee SET national_id = ? WHERE id = ?", person.NationalId, employee.Id);
                    employee = employee with { NationalId = person.NationalId };
                    ids++;
                    parts.Add("kimlik no");
                }
                var added = 0;
                for (var i = 0; i < person.Forms.Count; i++)
                {
                    if (!step.NewForm[i]) continue;
                    var form = person.Forms[i];
                    var values = new Dictionary<string, string>();
                    foreach (var (key, raw) in form.Values)
                    {
                        var value = (raw ?? "").Trim();
                        if (!Ek2.Keys.Contains(key) || value.Length == 0) continue;
                        values[key] = value.Length > MaxFieldLength ? value[..(MaxFieldLength - 1)] + "…" : value;
                    }
                    AddCard(values, employee);
                    _db.Insert(
                        "INSERT INTO medical_form (employee_id, form_date, data, version, created_by, created_at, updated_by, updated_at, source) VALUES (?, ?, ?, 1, ?, ?, ?, ?, ?)",
                        employee.Id, form.Date, JsonSerializer.Serialize(values), user, _now(), user, _now(), IsgSource + form.SourceNo);
                    added++;
                }
                if (added > 0) parts.Add($"{added} form");
                foreach (var date in step.NewExams)
                {
                    var kind = person.Forms.FirstOrDefault(f => f.Date == date)?.Kind ?? "";
                    var folded = TurkishText.Fold(kind);
                    var reason = folded.Contains("degisikl", StringComparison.Ordinal) ? "Yer değişikliği" : folded.Contains("donus", StringComparison.Ordinal) ? "İşe dönüş" : "";
                    var note = "İSG programından" + (kind.Length > 0 ? $" ({kind.ToLower(TurkishText.Culture)})" : "");
                    _db.Execute("INSERT INTO exam (employee_id, type, exam_date, next_date, note, reason, created_by, created_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                        employee.Id, ExamType.General, date, (DateOnly?)null, note, reason, user, _now());
                }
                if (step.NewExams.Count > 0) parts.Add($"{step.NewExams.Count} muayene kaydı");
                if (step.Photo && person.Photo is { } image && image.Length <= MaxPhotoBytes && IsPhoto(image))
                {
                    _db.Execute("INSERT INTO employee_photo (employee_id, image, updated_by, updated_at) VALUES (?, ?, ?, ?)",
                        employee.Id, Convert.ToBase64String(image), user, _now());
                    photos++;
                    parts.Add("vesikalık");
                }
                forms += added;
                exams += step.NewExams.Count;
                done++;
                if (parts.Count > 0) Log("İSG programından aktarıldı", employee.FullName, string.Join(", ", parts));
            }
        });
        return new IsgResult(done, forms, exams, photos, ids, missing);
    }

    /// <param name="Sources">Kaldırılanlar da: kaldırılan form ikinci aktarmada geri gelmesin.</param>
    /// <param name="ExamDates">Kaldırılanlar da; <paramref name="LastExam"/> yalnız duranlardan.</param>
    /// <param name="Imported">Daha önce İSG programından form aktarılmış kişiler: vesikalıkları silindiyse yeniden eklenmez.</param>
    private sealed record IsgState(
        List<Employee> Known, Dictionary<long, HashSet<string>> Sources, Dictionary<long, HashSet<DateOnly>> FormDates,
        Dictionary<long, HashSet<DateOnly>> ExamDates, Dictionary<long, DateOnly> LastExam, HashSet<long> Photos, HashSet<string> Ids, HashSet<long> Imported);

    private sealed record IsgPlan(Employee? Employee, string Remark, bool[] NewForm, List<DateOnly> NewExams, bool Photo, bool FillId, bool Later);

    private IsgState ReadIsgState()
    {
        var known = ReadEmployees(includeLeft: true).Select(x => x.Employee).ToList();
        var sources = new Dictionary<long, HashSet<string>>();
        var formDates = new Dictionary<long, HashSet<DateOnly>>();
        var imported = new HashSet<long>();
        foreach (var (id, date, source, removed) in _db.Query("SELECT employee_id, form_date, source, removed_at IS NOT NULL FROM medical_form",
            r => (r.Long(0), r.Date(1), r.Text(2), r.Bool(3))))
        {
            if (!removed) Of(formDates, id).Add(date);
            if (source.Length > 0) Of(sources, id).Add(source);
            if (source.StartsWith(IsgSource, StringComparison.Ordinal)) imported.Add(id);
        }
        var examDates = new Dictionary<long, HashSet<DateOnly>>();
        var lastExam = new Dictionary<long, DateOnly>();
        foreach (var (id, date, removed) in _db.Query("SELECT employee_id, exam_date, removed_at IS NOT NULL FROM exam WHERE type = ?",
            r => (r.Long(0), r.Date(1), r.Bool(2)), ExamType.General))
        {
            Of(examDates, id).Add(date);
            if (!removed && (!lastExam.TryGetValue(id, out var last) || date > last)) lastExam[id] = date;
        }
        var photos = _db.Query("SELECT employee_id FROM employee_photo", r => r.Long(0)).ToHashSet();
        var ids = known.Where(e => e.NationalId.Length > 0).Select(e => e.NationalId.ToUpperInvariant()).ToHashSet();
        return new IsgState(known, sources, formDates, examDates, lastExam, photos, ids, imported);
    }

    private static HashSet<T> Of<T>(Dictionary<long, HashSet<T>> sets, long id) => sets.TryGetValue(id, out var set) ? set : sets[id] = [];

    /// <summary>Kişi için ne yapılacağı; durumu yapılmış gibi günceller (dosyadaki aynı kişi ya da aynı gün iki kez eklenmesin).</summary>
    private IsgPlan IsgStep(IsgState state, IsgKey person)
    {
        var none = new IsgPlan(null, "", [], [], false, false, false);
        var id = person.NationalId.Trim().ToUpperInvariant();
        var at = id.Length == 0 ? -1 : state.Known.FindIndex(k => string.Equals(k.NationalId, id, StringComparison.OrdinalIgnoreCase));
        var remark = "";
        var fill = false;
        if (at < 0)
        {
            var name = TurkishText.Fold(string.Join(' ', person.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
            var same = state.Known.Select((k, i) => (k, i)).Where(x => x.k.NationalId.Length == 0 && name.Length > 0 && TurkishText.Fold(x.k.FullName) == name).ToList();
            if (same.Count != 1)
                return none with { Remark = same.Count > 1 ? "Programda bu adla kimlik nosuz birden çok kişi var; aktarılmayacak." : "Programda bulunamadı; aktarılmayacak." };
            at = same[0].i;
            fill = id.Length is > 0 and <= MaxNationalIdLength && !state.Ids.Contains(id);
            remark = fill ? "Programda kimlik no'su yoktu; adıyla bulundu, kimlik no'su Isg'takiyle doldurulacak."
                : id.Length > 0 ? "Adıyla bulundu; İSG programındaki kimlik no başka bir çalışanda kayıtlı olduğu için yazılmayacak."
                : "Kimlik no'su yok; adıyla bulundu.";
            if (fill)
            {
                state.Ids.Add(id);
                state.Known[at] = state.Known[at] with { NationalId = id };
            }
        }
        var employee = state.Known[at];
        var sources = Of(state.Sources, employee.Id);
        var dates = Of(state.FormDates, employee.Id);
        var examDates = Of(state.ExamDates, employee.Id);
        DateOnly? lastBefore = state.LastExam.TryGetValue(employee.Id, out var last) ? last : null;
        var newForm = new bool[person.FormDates.Count];
        var newExams = new List<DateOnly>();
        for (var i = 0; i < person.FormDates.Count; i++)
        {
            var date = person.FormDates[i];
            if (date > Today || date.Year < 1970) continue;
            // Numarasız form yalnız tarihinden tanınır: numarasızların hepsi aynı sayılmasın.
            var number = i < person.SourceNos.Count ? person.SourceNos[i] : 0;
            var source = IsgSource + number;
            if ((number <= 0 || !sources.Contains(source)) && !dates.Contains(date))
            {
                newForm[i] = true;
                sources.Add(source);
                dates.Add(date);
            }
            if (examDates.Add(date)) newExams.Add(date);
        }
        var photo = person.HasPhoto && !state.Imported.Contains(employee.Id) && state.Photos.Add(employee.Id);
        var later = newExams.Count > 0 && (lastBefore is null || newExams.Max() > lastBefore);
        return new IsgPlan(employee, remark, newForm, newExams, photo, fill, later);
    }
}
