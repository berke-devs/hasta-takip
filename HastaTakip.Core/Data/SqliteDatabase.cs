using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HastaTakip.Core.Data;

/// <summary>
/// Windows'un kendi SQLite'ı (System32\winsqlite3.dll) üzerine ince sarmalayıcı: ayrıca veritabanı kurulmaz, ek paket gerekmez.
/// Tek iş parçacığından (arayüz) kullanılır. Parametreler soru işaretiyle ve sırayla verilir.
/// </summary>
public sealed partial class SqliteDatabase : IDisposable
{
    private const int Ok = 0, Row = 100, Done = 101, TypeNull = 5;
    private const int OpenReadWrite = 0x2, OpenCreate = 0x4;
    private static readonly IntPtr Transient = new(-1);

    private IntPtr _db;
    private bool _inTransaction;

    public SqliteDatabase(string path)
    {
        var code = sqlite3_open_v2(path, out _db, OpenReadWrite | OpenCreate, IntPtr.Zero);
        if (code != Ok)
        {
            var message = _db == IntPtr.Zero ? $"kod {code}" : LastError();
            Dispose();
            throw new IOException($"Veri dosyası açılamadı ({path}): {message}");
        }

        sqlite3_busy_timeout(_db, 5000);
        Execute("PRAGMA foreign_keys = ON");
    }

    public int Execute(string sql, params object?[] args)
    {
        var statement = Prepare(sql, args);
        try
        {
            int code;
            while ((code = sqlite3_step(statement)) == Row) { }
            if (code != Done) throw Fail(sql);
            return sqlite3_changes(_db);
        }
        finally { _ = sqlite3_finalize(statement); }
    }

    public long Insert(string sql, params object?[] args)
    {
        Execute(sql, args);
        return sqlite3_last_insert_rowid(_db);
    }

    public List<T> Query<T>(string sql, Func<SqliteRow, T> map, params object?[] args)
    {
        var statement = Prepare(sql, args);
        try
        {
            var rows = new List<T>();
            int code;
            while ((code = sqlite3_step(statement)) == Row) rows.Add(map(new SqliteRow(statement)));
            if (code != Done) throw Fail(sql);
            return rows;
        }
        finally { _ = sqlite3_finalize(statement); }
    }

    public long Number(string sql, params object?[] args) => Query(sql, r => r.Long(0), args).FirstOrDefault();

    /// <summary>İşin tamamı yazılır ya da hiçbiri yazılmaz.</summary>
    public void InTransaction(Action work)
    {
        if (_inTransaction) { work(); return; }
        Execute("BEGIN IMMEDIATE");
        _inTransaction = true;
        try
        {
            work();
            Execute("COMMIT");
        }
        catch
        {
            if (sqlite3_get_autocommit(_db) == 0) Execute("ROLLBACK");
            throw;
        }
        finally { _inTransaction = false; }
    }

    public void Dispose()
    {
        if (_db == IntPtr.Zero) return;
        _ = sqlite3_close_v2(_db);
        _db = IntPtr.Zero;
    }

    private IntPtr Prepare(string sql, object?[] args)
    {
        ObjectDisposedException.ThrowIf(_db == IntPtr.Zero, this);
        if (sqlite3_prepare_v2(_db, sql, -1, out var statement, IntPtr.Zero) != Ok) throw Fail(sql);
        for (var i = 0; i < args.Length; i++)
        {
            if (Bind(statement, i + 1, args[i]) == Ok) continue;
            var error = Fail(sql);
            _ = sqlite3_finalize(statement);
            throw error;
        }
        return statement;
    }

    private static int Bind(IntPtr statement, int index, object? value) => value switch
    {
        null => sqlite3_bind_null(statement, index),
        bool b => sqlite3_bind_int64(statement, index, b ? 1 : 0),
        int n => sqlite3_bind_int64(statement, index, n),
        long n => sqlite3_bind_int64(statement, index, n),
        Enum e => sqlite3_bind_int64(statement, index, Convert.ToInt64(e, CultureInfo.InvariantCulture)),
        DateOnly d => BindText(statement, index, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        DateTime d => BindText(statement, index, d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
        string s => BindText(statement, index, s),
        _ => throw new ArgumentException($"Bu tür yazılamıyor: {value.GetType().Name}"),
    };

    private static int BindText(IntPtr statement, int index, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        // Boş dizinin adresi null geçer ve SQLite onu NULL sayar; boş metin için en az bir bayt verilir.
        return sqlite3_bind_text(statement, index, bytes.Length == 0 ? [0] : bytes, bytes.Length, Transient);
    }

    private InvalidOperationException Fail(string sql) => new($"Veritabanı hatası: {LastError()} [{sql.Split('\n')[0].Trim()}]");

    private string LastError() => Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)) ?? "bilinmeyen hata";

    public readonly struct SqliteRow(IntPtr statement)
    {
        public bool IsNull(int i) => sqlite3_column_type(statement, i) == TypeNull;
        public long Long(int i) => sqlite3_column_int64(statement, i);
        public int Int(int i) => (int)Long(i);
        public bool Bool(int i) => Long(i) != 0;
        public string Text(int i) => Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i)) ?? "";
        public DateOnly Date(int i) => DateOnly.ParseExact(Text(i), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        public DateOnly? DateOrNull(int i) => IsNull(i) ? null : Date(i);
        public DateTime Time(int i) => DateTime.ParseExact(Text(i), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        public DateTime? TimeOrNull(int i) => IsNull(i) ? null : Time(i);
    }

    private const string Library = "winsqlite3";

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sqlite3_open_v2(string path, out IntPtr db, int flags, IntPtr vfs);
    [LibraryImport(Library)] private static partial int sqlite3_close_v2(IntPtr db);
    [LibraryImport(Library)] private static partial int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [LibraryImport(Library)] private static partial int sqlite3_get_autocommit(IntPtr db);
    [LibraryImport(Library)] private static partial int sqlite3_changes(IntPtr db);
    [LibraryImport(Library)] private static partial long sqlite3_last_insert_rowid(IntPtr db);
    [LibraryImport(Library)] private static partial IntPtr sqlite3_errmsg(IntPtr db);
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sqlite3_prepare_v2(IntPtr db, string sql, int length, out IntPtr statement, IntPtr tail);
    [LibraryImport(Library)] private static partial int sqlite3_step(IntPtr statement);
    [LibraryImport(Library)] private static partial int sqlite3_finalize(IntPtr statement);
    [LibraryImport(Library)] private static partial int sqlite3_bind_null(IntPtr statement, int index);
    [LibraryImport(Library)] private static partial int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [LibraryImport(Library)] private static partial int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
    [LibraryImport(Library)] private static partial int sqlite3_column_type(IntPtr statement, int index);
    [LibraryImport(Library)] private static partial long sqlite3_column_int64(IntPtr statement, int index);
    [LibraryImport(Library)] private static partial IntPtr sqlite3_column_text(IntPtr statement, int index);
}
