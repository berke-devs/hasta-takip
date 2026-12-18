using System.Globalization;
using System.Text.RegularExpressions;

namespace HastaTakip.Core.Import;

/// <param name="Next">Tabloda yazan sonraki tarih; programın süresiyle aynıysa saklanmaz.</param>
public sealed record ImportExam(ExamType Type, DateOnly Date, DateOnly? Next);

/// <param name="Row">Tablodaki satır numarası.</param>
/// <param name="Employee">Bölüm adıyla gelir (DepartmentName); kaydederken bulunur, yoksa açılır.</param>
/// <param name="Requested">Tarih yerine "İSTENDİ" yazan, dışarıda yapılacak kontroller.</param>
public sealed record ImportPerson(int Row, Employee Employee, IReadOnlyList<ImportExam> Exams, IReadOnlyList<ExamType>? Requested = null);

/// <summary>Aktarmadan önce gösterilen uyarı.</summary>
/// <param name="Left">Satır aktarılmıyor.</param>
public sealed record ImportRemark(int Row, string Person, string Text, bool Left);

public sealed record ImportPlan(IReadOnlyList<ImportPerson> People, IReadOnlyList<ImportRemark> Remarks);

public sealed record ImportResult(int People, int Exams, int Departments, IReadOnlyList<string> Skipped);

/// <summary>
/// İşyeri hekimliğinin periyodik muayene tablosunu okur. Sütunlar harfle değil başlığıyla bulunur. Hiçbir şey sessizce atlanmaz ya da
/// tahmin edilmez: anlaşılmayan her hücre uyarı olur ve mümkünse kişinin açıklamasına yazılır.
/// </summary>
public static partial class EmployeeSheet
{
    private static readonly (ExamType Type, string Header)[] ExamColumns =
        [(ExamType.General, "son muayene"), (ExamType.ChestXray, "akciger"), (ExamType.Vision, "gorme"), (ExamType.Hearing, "isitme")];

    /// <summary>Aynı bölümün tablodaki öbür yazılışları.</summary>
    private static readonly Dictionary<string, string> DepartmentNames = new()
    {
        ["i g uzmani"] = "İş Güvenliği Uzmanı", ["uretim md. yrd"] = "Üretim Müdür Yardımcısı", ["stajyer (montaj)"] = "Montaj (Stajyer)",
    };

    public static ImportPlan Read(string path, ExamRules rules, DateOnly today) => Parse(XlsxFile.Read(path), rules, today);

    public static ImportPlan Parse(IReadOnlyList<XlsxSheet> sheets, ExamRules rules, DateOnly today)
    {
        foreach (var sheet in sheets)
            for (var i = 0; i < Math.Min(sheet.Rows.Count, 30); i++)
                if (Columns.Find(sheet.Rows[i].Cells) is { } columns)
                    return new Reader(columns, rules, today).Read(sheet.Rows.Skip(i + 1));
        throw new UserException("Bu dosyada periyodik muayene tablosu bulunamadı. Başlık satırında ad soyad, yaka, erkek - kadın ve bölüm sütunları olmalı.");
    }

    private sealed record Columns(string Name, string Collar, string Gender, string Department, string? NationalId, string? HireDate,
        IReadOnlyList<(ExamType Type, string Last, string? Next)> Exams, string? Height, IReadOnlyList<(string Column, string Label)> Texts)
    {
        public static Columns? Find(IReadOnlyDictionary<string, string> header)
        {
            var titles = header.Select(h => (Column: h.Key, Title: TurkishText.Fold(h.Value), Label: h.Value)).OrderBy(h => h.Column.Length).ThenBy(h => h.Column, StringComparer.Ordinal).ToList();
            string? Of(string text) => titles.FirstOrDefault(t => t.Title.Contains(text, StringComparison.Ordinal)).Column;
            if (Of("soyad") is not { } name || Of("yaka") is not { } collar || Of("kadin") is not { } gender || Of("bolum") is not { } department) return null;

            var exams = new List<(ExamType, string, string?)>();
            foreach (var (type, text) in ExamColumns)
            {
                var at = titles.FindIndex(t => t.Title.Contains(text, StringComparison.Ordinal));
                if (at < 0) continue;
                // Planlanan tarih, kontrolün hemen sağındaki sütundadır.
                var next = at + 1 < titles.Count && titles[at + 1].Title.Contains("planlanan", StringComparison.Ordinal) ? titles[at + 1].Column : null;
                exams.Add((type, titles[at].Column, next));
            }
            var texts = titles.Where(t => t.Title.Contains("aciklama") || t.Title.Contains("durum bildirir") || t.Title.Contains("tetkik")).Select(t => (t.Column, t.Label)).ToList();
            return new(name, collar, gender, department, Of("kimlik"), Of("ise giris"), exams, Of("yuksekte"), texts);
        }
    }

    private sealed class Reader(Columns columns, ExamRules rules, DateOnly today)
    {
        private readonly List<ImportRemark> _remarks = [];

        public ImportPlan Read(IEnumerable<(int Row, IReadOnlyDictionary<string, string> Cells)> rows)
        {
            var people = rows.Where(r => r.Cells.ContainsKey(columns.Name)).Select(r => Person(r.Row, r.Cells)).OfType<ImportPerson>().ToList();
            people = SameNumber(people);
            return new(people, [.. _remarks.OrderByDescending(r => r.Left).ThenBy(r => r.Row)]);
        }

        private ImportPerson? Person(int row, IReadOnlyDictionary<string, string> cells)
        {
            string Cell(string? column) => column is not null && cells.TryGetValue(column, out var value) ? value : "";
            var written = Cell(columns.Name);
            var disabled = DisabledMark().IsMatch(TurkishText.Fold(written));
            var words = Title(disabled ? written[..written.IndexOf('(')] : written).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var fullName = string.Join(' ', words);
            void Warn(string text) => _remarks.Add(new(row, fullName, text, false));
            ImportPerson? Leave(string why)
            {
                _remarks.Add(new(row, fullName, why, true));
                return null;
            }

            if (words.Length < 2) return Leave("Adı ve soyadı ayrılamıyor.");
            var (collarText, genderText, department) = (TurkishText.Fold(Cell(columns.Collar)), TurkishText.Fold(Cell(columns.Gender)), Cell(columns.Department));
            var missing = new[] { (collarText, "yaka"), (genderText, "cinsiyet"), (department, "bölüm") }.Where(x => x.Item1.Length == 0).Select(x => x.Item2).ToList();
            if (missing.Count > 0) return Leave($"Tabloda {string.Join(", ", missing)} boş. Doldurup yeniden aktarın ya da programdan ekleyin.");
            if (collarText[0] is not ('m' or 'b')) return Leave($"Yaka anlaşılamadı: \"{Cell(columns.Collar)}\"");
            if (genderText[0] is not ('e' or 'k' or 'm')) return Leave($"Cinsiyet anlaşılamadı: \"{Cell(columns.Gender)}\"");
            if (genderText[0] == 'm') Warn("Cinsiyet sütununda \"M\" yazıyor, erkek sayıldı.");

            var notes = new List<string>();
            var number = Number(Cell(columns.NationalId));
            if (number.Length == 0) Warn("TC no boş.");
            else if (!NationalId.IsValid(number))
            {
                Warn("TC no hatalı. Boş bırakıldı, tablodaki hâli açıklamaya yazıldı.");
                notes.Add($"Tablodaki hatalı TC no: {number}");
                number = "";
            }

            var hire = Cell(columns.HireDate);
            var hireDate = Date(hire);
            if (hire.Length > 0 && (hireDate is null || hireDate.Value.Year < 1960 || hireDate > today.AddYears(1)))
            {
                Warn($"İşe giriş tarihi anlaşılamadı: {Show(hire)}");
                hireDate = null;
            }

            var exams = new List<ImportExam>();
            var requested = new List<ExamType>();
            var newHire = false;
            foreach (var (type, lastColumn, nextColumn) in columns.Exams)
            {
                var last = Cell(lastColumn);
                if (last.Length == 0)
                {
                    Warn($"{Labels.Of(type)} tarihi boş, \"yapılmadı\" görünecek.");
                    continue;
                }
                if (type == Labels.Outside && TurkishText.Fold(last).Trim() == "istendi")
                {
                    Warn($"{Labels.Of(type)} istenmiş, sonucu bekleniyor. \"İstendi\" görünecek.");
                    requested.Add(type);
                    continue;
                }
                if (Date(last) is not { } date || date.Year < 1990 || date > today)
                {
                    Warn($"{Labels.Of(type)} tarihi alınamadı ({Show(last)}), \"yapılmadı\" görünecek. Açıklamaya yazıldı.");
                    notes.Add($"{Labels.Of(type)} (tabloda): {Show(last)}");
                    continue;
                }
                var next = Date(Cell(nextColumn));
                if (next <= date || next > date.AddYears(10)) next = null;
                if (type == ExamType.General && next?.DayNumber - date.DayNumber == rules.GeneralNewHire && !disabled) newHire = true;
                exams.Add(new(type, date, next));
            }

            var height = Cell(columns.Height);
            var worksAtHeight = Mark().IsMatch(height);
            if (worksAtHeight) Warn("Yüksekte çalışma işaretli ama tarihi yok, \"yapılmadı\" görünecek.");
            else if (height.Length > 0 && Date(height) is { Year: >= 1990 })
            {
                // Tarih yazılıysa yüksekte çalışıyordur; tarih açıklamada kalır.
                worksAtHeight = true;
                Warn($"Yüksekte çalışma sütununda tarih var ({Show(height)}). Yüksekte çalışır işaretlendi, tarih açıklamaya yazıldı.");
                notes.Insert(0, $"Yüksekte çalışma muayenesi (tabloda): {Show(height)}");
            }
            else if (height.Length > 0) notes.Insert(0, height);
            foreach (var (column, label) in columns.Texts)
                if (Cell(column) is { Length: > 0 } text) notes.Add(Mark().IsMatch(text) ? $"{Sentence(label)}: var" : $"{Sentence(label)}: {(Date(text) is { Year: >= 1990 } ? Show(text) : text)}");

            return new(row, new Employee
            {
                FirstName = string.Join(' ', words[..^1]), LastName = words[^1], NationalId = number, Gender = genderText[0] == 'k' ? Gender.Female : Gender.Male,
                Collar = collarText[0] == 'm' ? Collar.Blue : Collar.White, DepartmentName = DepartmentNames.GetValueOrDefault(TurkishText.Fold(department)) ?? Title(department),
                HireDate = hireDate, Note = string.Join("\n", notes), Disabled = disabled, NewHire = newHire, WorksAtHeight = worksAtHeight,
            }, exams, requested);
        }

        /// <summary>Aynı TC no iki satırda: adları tutuyorsa aynı kişidir, birleştirilir; tutmuyorsa hangisinin olduğu bilinmez, ikisinde de boş kalır.</summary>
        private List<ImportPerson> SameNumber(List<ImportPerson> people)
        {
            foreach (var group in people.Where(p => p.Employee.NationalId.Length > 0).GroupBy(p => p.Employee.NationalId).Where(g => g.Count() > 1).ToList())
            {
                var rows = group.ToList();
                var rowText = string.Join(" ve ", rows.Select(r => r.Row));
                static string[] Key(Employee e) => [TurkishText.Fold(e.FirstName.Split(' ')[0]), TurkishText.Fold(e.LastName)];
                if (rows.All(r => Key(r.Employee).SequenceEqual(Key(rows[0].Employee))))
                {
                    var main = rows.OrderByDescending(r => r.Employee.HireDate is not null).ThenBy(r => r.Row).First();
                    var employee = main.Employee with
                    {
                        FirstName = rows.Select(r => r.Employee.FirstName).MaxBy(n => n.Length)!,
                        Note = string.Join("\n", rows.Select(r => r.Employee.Note).Where(n => n.Length > 0).Distinct()),
                        Disabled = rows.Any(r => r.Employee.Disabled), WorksAtHeight = rows.Any(r => r.Employee.WorksAtHeight),
                        // Yeni giren, en son muayenesinin süresinden anlaşılır.
                        NewHire = rows.MaxBy(r => r.Exams.FirstOrDefault(x => x.Type == ExamType.General)?.Date ?? DateOnly.MinValue)!.Employee.NewHire,
                    };
                    people[people.IndexOf(main)] = main with { Employee = employee, Exams = [.. rows.SelectMany(r => r.Exams).DistinctBy(x => (x.Type, x.Date))],
                        Requested = [.. rows.SelectMany(r => r.Requested ?? []).Distinct()] };
                    foreach (var other in rows.Where(r => r != main)) people.Remove(other);
                    _remarks.Add(new(main.Row, employee.FullName, $"{rowText}. satırlar aynı kişi (TC no aynı). Tek kartta toplandı, iki satırın tarihleri de geçmişinde.", false));
                }
                else
                    foreach (var r in rows)
                    {
                        _remarks.Add(new(r.Row, r.Employee.FullName, $"{rowText}. satırlarda aynı TC no yazıyor ama adlar farklı. İkisinde de boş bırakıldı, numara açıklamaya yazıldı.", false));
                        people[people.IndexOf(r)] = r with { Employee = r.Employee with
                        {
                            NationalId = "", Note = string.Join("\n", new[] { r.Employee.Note, $"Tablodaki TC no (iki kişide aynı): {r.Employee.NationalId}" }.Where(n => n.Length > 0)),
                        } };
                    }
            }
            return people;
        }

        private static DateOnly? Date(string text)
        {
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var days) && !text.Contains('/') && text.Count(c => c == '.') < 2)
                return days is >= 1 and < 100_000 ? DateOnly.FromDateTime(DateTime.FromOADate(days)) : null;
            return DateOnly.TryParseExact(text, ["d.M.yyyy", "d/M/yyyy", "d-M-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        }

        private static string Show(string text) => Date(text)?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? text;

        private static string Number(string text) =>
            decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value.ToString("0", CultureInfo.InvariantCulture) : text;
    }

    private static string Title(string text) => TurkishText.Culture.TextInfo.ToTitleCase(text.Trim().ToLower(TurkishText.Culture));

    private static string Sentence(string text)
    {
        var lower = text.ToLower(TurkishText.Culture);
        return lower[..1].ToUpper(TurkishText.Culture) + lower[1..];
    }

    [GeneratedRegex(@"\(\s*engelli\s*\)")] private static partial Regex DisabledMark();
    [GeneratedRegex("^x[xc]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Mark();
}
