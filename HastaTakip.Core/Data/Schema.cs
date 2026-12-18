namespace HastaTakip.Core.Data;

internal static class Schema
{
    private const int Version = 3;

    public static void Prepare(SqliteDatabase db)
    {
        var current = db.Number("PRAGMA user_version");
        if (current > Version)
            throw new UserException("Veri dosyası programın daha yeni bir sürümüyle oluşturulmuş. Programı güncelleyin.");
        if (current < Version) Upgrade(db, current);

        // Sürüm numarası yükseltilmez: eski program bu tabloları görmezden gelir, sunucu gerekirse eski sürüme dönebilir.
        db.Execute(RequestTable);
        foreach (var sql in FormTables) db.Execute(sql);
        foreach (var sql in AppointmentTables) db.Execute(sql);
        // Kontrolün nedeni (yer değişikliği, işe dönüş…): sütun eklenir, sürüm yine yükseltilmez; eski program bu sütunu görmez.
        if (db.Number("SELECT COUNT(*) FROM pragma_table_info('exam') WHERE name = 'reason'") == 0)
            db.Execute("ALTER TABLE exam ADD COLUMN reason TEXT NOT NULL DEFAULT ''");
        // Formun nereden geldiği ("isg:<muayene no>"): aynı form ikinci kez aktarılmaz. Elle girilen formda boş.
        if (db.Number("SELECT COUNT(*) FROM pragma_table_info('medical_form') WHERE name = 'source'") == 0)
            db.Execute("ALTER TABLE medical_form ADD COLUMN source TEXT NOT NULL DEFAULT ''");
    }

    private static void Upgrade(SqliteDatabase db, long current) =>
        db.InTransaction(() =>
        {
            if (current < 1)
            {
                foreach (var sql in Tables) db.Execute(sql);
                foreach (var (name, collar, care) in Departments)
                    db.Execute("INSERT INTO department (name, collar, vision_care) VALUES (?, ?, ?)", name, collar, care);
            }
            if (current < 2) foreach (var sql in ReminderTables) db.Execute(sql);
            if (current < 3) foreach (var sql in ImportChanges) db.Execute(sql);
            db.Execute($"PRAGMA user_version = {Version}");
        });

    /// <summary>İstenmiş, sonucu beklenen kontroller. Sonuç girilince satır silinir; kim ne zaman istedi işlem kayıtlarında durur.</summary>
    private const string RequestTable =
        """
        CREATE TABLE IF NOT EXISTS exam_request (
            employee_id INTEGER NOT NULL REFERENCES employee (id), type INTEGER NOT NULL, requested_on TEXT, created_by TEXT NOT NULL,
            created_at TEXT NOT NULL, PRIMARY KEY (employee_id, type))
        """;

    /// <summary>
    /// 3.1'de gelenler: muayene formları (EK-2; alanlar JSON olarak, formun kaçıncı hâli olduğu başkasının değişikliğini ezmemek için) ve
    /// kişiye özel kontrol aralıkları, vesikalık ve zil kutusunun okundu bilgisi.
    /// </summary>
    private static readonly string[] FormTables =
    [
        """
        CREATE TABLE IF NOT EXISTS medical_form (
            id INTEGER PRIMARY KEY, employee_id INTEGER NOT NULL REFERENCES employee (id), form_date TEXT NOT NULL, data TEXT NOT NULL,
            version INTEGER NOT NULL, created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_by TEXT NOT NULL, updated_at TEXT NOT NULL,
            removed_by TEXT, removed_at TEXT)
        """,
        "CREATE INDEX IF NOT EXISTS ix_medical_form_employee ON medical_form (employee_id)",
        // Hekimin kişiye verdiği kontrol aralıkları (kuraldaki süreden ayrı olanlar).
        "CREATE TABLE IF NOT EXISTS employee_period (employee_id INTEGER NOT NULL REFERENCES employee (id), type INTEGER NOT NULL, days INTEGER NOT NULL, PRIMARY KEY (employee_id, type))",
        // Çalışanın vesikalığı (JPEG ya da PNG, base64); formun başındaki fotoğraf yerine basılır.
        "CREATE TABLE IF NOT EXISTS employee_photo (employee_id INTEGER PRIMARY KEY REFERENCES employee (id), image TEXT NOT NULL, updated_by TEXT NOT NULL, updated_at TEXT NOT NULL)",
        // Zil kutusu: kullanıcının okuduğu ve kaldırdığı bildirimler (bildirimin kendisi takipteki durumdan çıkar).
        "CREATE TABLE IF NOT EXISTS notice_state (user_id INTEGER NOT NULL, notice_key TEXT NOT NULL, is_read INTEGER NOT NULL DEFAULT 0, dismissed INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (user_id, notice_key))",
    ];

    /// <summary>Randevular; çalışan listesinde olmayanın adı ayrıca yazılır.</summary>
    private static readonly string[] AppointmentTables =
    [
        """
        CREATE TABLE IF NOT EXISTS appointment (
            id INTEGER PRIMARY KEY, employee_id INTEGER REFERENCES employee (id), name TEXT NOT NULL, day TEXT NOT NULL, time TEXT NOT NULL,
            reason TEXT NOT NULL, phone TEXT NOT NULL, note TEXT NOT NULL, state INTEGER NOT NULL, version INTEGER NOT NULL,
            created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_by TEXT NOT NULL, updated_at TEXT NOT NULL, removed_by TEXT, removed_at TEXT)
        """,
        "CREATE INDEX IF NOT EXISTS ix_appointment_day ON appointment (day)",
        // Çalışanın bugünkü hâli: izinli, raporlu ya da sevkli. İşaret kalkınca satır silinir; kimin koyduğu işlem kayıtlarında durur.
        "CREATE TABLE IF NOT EXISTS employee_absence (employee_id INTEGER PRIMARY KEY REFERENCES employee (id), state INTEGER NOT NULL, since TEXT NOT NULL, created_by TEXT NOT NULL)",
    ];

    private static readonly string[] Tables =
    [
        """
        CREATE TABLE app_user (
            id INTEGER PRIMARY KEY, username TEXT NOT NULL, full_name TEXT NOT NULL, role INTEGER NOT NULL CHECK (role IN (1, 2, 3)),
            password_hash TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1, failed_count INTEGER NOT NULL DEFAULT 0, locked_until TEXT)
        """,
        "CREATE UNIQUE INDEX ux_app_user_username ON app_user (username)",
        """
        CREATE TABLE department (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, collar INTEGER NOT NULL CHECK (collar IN (1, 2)),
            vision_care INTEGER NOT NULL DEFAULT 0, active INTEGER NOT NULL DEFAULT 1)
        """,
        "CREATE UNIQUE INDEX ux_department_name ON department (collar, name)",
        """
        CREATE TABLE employee (
            id INTEGER PRIMARY KEY, first_name TEXT NOT NULL, last_name TEXT NOT NULL, national_id TEXT NOT NULL,
            gender INTEGER NOT NULL CHECK (gender IN (1, 2)), collar INTEGER NOT NULL CHECK (collar IN (1, 2)),
            department_id INTEGER NOT NULL REFERENCES department (id), hire_date TEXT, note TEXT NOT NULL DEFAULT '',
            disabled INTEGER NOT NULL DEFAULT 0, new_hire INTEGER NOT NULL DEFAULT 0, works_at_height INTEGER NOT NULL DEFAULT 0,
            active INTEGER NOT NULL DEFAULT 1)
        """,
        "CREATE UNIQUE INDEX ux_employee_national_id ON employee (national_id)",
        """
        CREATE TABLE exam (
            id INTEGER PRIMARY KEY, employee_id INTEGER NOT NULL REFERENCES employee (id), type INTEGER NOT NULL CHECK (type BETWEEN 1 AND 5),
            exam_date TEXT NOT NULL, note TEXT NOT NULL DEFAULT '', created_by TEXT NOT NULL, created_at TEXT NOT NULL,
            removed_by TEXT, removed_at TEXT)
        """,
        "CREATE UNIQUE INDEX ux_exam_day ON exam (employee_id, type, exam_date) WHERE removed_at IS NULL",
        "CREATE TABLE rule (key TEXT PRIMARY KEY, days INTEGER NOT NULL)",
        """
        CREATE TABLE audit (
            id INTEGER PRIMARY KEY, at TEXT NOT NULL, username TEXT NOT NULL, action TEXT NOT NULL, subject TEXT NOT NULL, detail TEXT NOT NULL)
        """,
    ];

    private static readonly string[] ReminderTables =
    [
        "CREATE TABLE setting (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
        """
        CREATE TABLE notice (
            employee_id INTEGER NOT NULL REFERENCES employee (id), type INTEGER NOT NULL, due_date TEXT NOT NULL, stage INTEGER NOT NULL,
            sent_at TEXT NOT NULL, PRIMARY KEY (employee_id, type, due_date, stage))
        """,
    ];

    /// <summary>Hekimin verdiği sonraki tarih; TC no'su bilinmeyen çalışan (Excel'den aktarma).</summary>
    private static readonly string[] ImportChanges =
    [
        "ALTER TABLE exam ADD COLUMN next_date TEXT",
        "DROP INDEX ux_employee_national_id",
        "CREATE UNIQUE INDEX ux_employee_national_id ON employee (national_id) WHERE national_id <> ''",
    ];

    /// <summary>Örnek bölüm listesi (test verisi). Son sütun: açılışta "görme muayenesine dikkat" uyarısı verilen bölümler.</summary>
    private static readonly (string Name, Collar Collar, bool VisionCare)[] Departments =
    [
        ("Bakım Onarım", Collar.Blue, false), ("Paketleme", Collar.Blue, false), ("Depo", Collar.Blue, false), ("Elektrik", Collar.Blue, true),
        ("Üretim", Collar.Blue, true), ("Genel Hizmet", Collar.Blue, false), ("Kalıphane", Collar.Blue, false), ("Kesim", Collar.Blue, false),
        ("Hazırlık", Collar.Blue, false), ("Montaj", Collar.Blue, true), ("Santral", Collar.Blue, false), ("Sevkiyat", Collar.Blue, false),
        ("Şoför", Collar.Blue, true), ("Geri Dönüşüm", Collar.Blue, false), ("Boyahane", Collar.Blue, false),
        ("Bilgi İşlem", Collar.White, false), ("Bütçe Planlama", Collar.White, false), ("Dış Ticaret", Collar.White, false),
        ("Finansman", Collar.White, false), ("Genel Hizmet", Collar.White, false), ("Ar-Ge", Collar.White, false),
        ("Tasarım", Collar.White, true), ("Satış", Collar.White, false), ("İdari İşler", Collar.White, false),
        ("İnsan Kaynakları", Collar.White, false), ("İş Güvenliği Uzmanı", Collar.White, false), ("Kalite Güvence", Collar.White, false),
        ("Kalite Kontrol", Collar.White, true), ("Muhasebe", Collar.White, false), ("Sağlık Birimi", Collar.White, false),
        ("Satın Alma", Collar.White, false), ("Üretim Müdür Yardımcısı", Collar.White, false), ("Üretim Planlama", Collar.White, false),
    ];
}
