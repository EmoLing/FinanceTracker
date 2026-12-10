using Microsoft.Data.Sqlite;

namespace FinanceTracker;

/// <summary>
/// Хранилище приложения (SQLite). Файл БД лежит в %APPDATA%\FinanceTracker\finance.db.
/// Схемы: firms (глобальный справочник), periods (периоды: год + ставка налога),
/// transactions (операции, привязаны к периоду).
/// </summary>
public sealed class Database : IDisposable
{
    public static string DbPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FinanceTracker", "finance.db");

    private readonly SqliteConnection _conn;

    public Database()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        _conn = new SqliteConnection($"Data Source={DbPath}");
        _conn.Open();
        Execute(@"
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS firms (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                description TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS periods (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                year           INTEGER NOT NULL UNIQUE,
                title          TEXT NOT NULL DEFAULT '',
                tax_rate       REAL NOT NULL DEFAULT 0.05,
                opening_balance REAL NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS transactions (
                id        INTEGER PRIMARY KEY AUTOINCREMENT,
                period_id INTEGER NOT NULL REFERENCES periods(id) ON DELETE CASCADE,
                op_date   TEXT NOT NULL,               -- ISO 'yyyy-MM-dd'
                firm      TEXT NOT NULL DEFAULT '',
                name      TEXT NOT NULL DEFAULT '',
                invoice   TEXT NOT NULL DEFAULT '',
                expense   REAL NOT NULL DEFAULT 0,
                income    REAL NOT NULL DEFAULT 0,
                sort      INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_tx_period ON transactions(period_id);
        ");
    }

    private void Execute(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Dispose() => _conn.Dispose();

    // ---------------- Фирмы ----------------

    public List<(long Id, string Name, string Description)> GetFirms()
    {
        var list = new List<(long, string, string)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description FROM firms ORDER BY name COLLATE NOCASE";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    /// <summary>Возвращает id новой фирмы либо id существующей (без учёта регистра).</summary>
    public long InsertFirm(string name, string description)
    {
        using var check = _conn.CreateCommand();
        check.CommandText = "SELECT id FROM firms WHERE name = @n COLLATE NOCASE";
        check.Parameters.AddWithValue("@n", name);
        var existing = check.ExecuteScalar();
        if (existing is not null) return (long)existing;

        using var ins = _conn.CreateCommand();
        ins.CommandText = "INSERT INTO firms(name, description) VALUES(@n, @d) RETURNING id";
        ins.Parameters.AddWithValue("@n", name);
        ins.Parameters.AddWithValue("@d", description);
        return (long)ins.ExecuteScalar()!;
    }

    public void UpdateFirm(long id, string name, string description)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE firms SET name = @n, description = @d WHERE id = @id";
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@d", description);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteFirm(long id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM firms WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Сколько операций за все периоды ссылаются на фирму с таким названием.</summary>
    public int CountTransactionsByFirm(string name)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM transactions WHERE firm = @n COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@n", name);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>Обновляет название фирмы во всех операциях (при переименовании).</summary>
    public void RenameFirmInTransactions(string oldName, string newName)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE transactions SET firm = @new WHERE firm = @old COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@new", newName);
        cmd.Parameters.AddWithValue("@old", oldName);
        cmd.ExecuteNonQuery();
    }

    // ---------------- Периоды ----------------

    public List<(long Id, int Year, string Title, double TaxRate, decimal OpeningBalance)> GetPeriods()
    {
        var list = new List<(long, int, string, double, decimal)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, year, title, tax_rate, opening_balance FROM periods ORDER BY year DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add((r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetDouble(3),
                      (decimal)r.GetDouble(4)));
        return list;
    }

    public bool YearExists(int year)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM periods WHERE year = @y";
        cmd.Parameters.AddWithValue("@y", year);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    public long CreatePeriod(int year, string title, double taxRate, decimal openingBalance)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO periods(year, title, tax_rate, opening_balance)
                            VALUES(@y, @t, @r, @b) RETURNING id";
        cmd.Parameters.AddWithValue("@y", year);
        cmd.Parameters.AddWithValue("@t", title);
        cmd.Parameters.AddWithValue("@r", taxRate);
        cmd.Parameters.AddWithValue("@b", (double)openingBalance);
        return (long)cmd.ExecuteScalar()!;
    }

    public void UpdatePeriod(long id, int year, string title, double taxRate, decimal openingBalance)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"UPDATE periods SET year=@y, title=@t, tax_rate=@r, opening_balance=@b
                            WHERE id=@id";
        cmd.Parameters.AddWithValue("@y", year);
        cmd.Parameters.AddWithValue("@t", title);
        cmd.Parameters.AddWithValue("@r", taxRate);
        cmd.Parameters.AddWithValue("@b", (double)openingBalance);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeletePeriod(long id)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM periods WHERE id = @id"; // транзакции удалятся каскадно
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    // ---------------- Транзакции ----------------

    public List<Transaction> GetTransactions(long periodId)
    {
        var list = new List<Transaction>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"SELECT op_date, firm, name, invoice, expense, income
                            FROM transactions WHERE period_id = @p ORDER BY sort, id";
        cmd.Parameters.AddWithValue("@p", periodId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Transaction
            {
                Date = DateTime.TryParse(r.GetString(0), out var d) ? d : DateTime.Today,
                Firm = r.GetString(1),
                Name = r.GetString(2),
                InvoiceNumber = r.GetString(3),
                Expense = ToDecimal(r.GetValue(4)),
                Income = ToDecimal(r.GetValue(5)),
            });
        }
        return list;
    }

    /// <summary>Полная синхронизация операций периода с коллекцией (простой и надёжный вариант).</summary>
    public void ReplaceTransactions(long periodId, IEnumerable<Transaction> items)
    {
        using var tx = _conn.BeginTransaction();
        using (var del = _conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM transactions WHERE period_id = @p";
            del.Parameters.AddWithValue("@p", periodId);
            del.ExecuteNonQuery();
        }

        int sort = 0;
        foreach (var t in items)
        {
            using var ins = _conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = @"INSERT INTO transactions(period_id, op_date, firm, name, invoice, expense, income, sort)
                                VALUES(@p, @d, @f, @n, @i, @e, @inc, @s)";
            ins.Parameters.AddWithValue("@p", periodId);
            ins.Parameters.AddWithValue("@d", t.Date.ToString("yyyy-MM-dd"));
            ins.Parameters.AddWithValue("@f", t.Firm);
            ins.Parameters.AddWithValue("@n", t.Name);
            ins.Parameters.AddWithValue("@i", t.InvoiceNumber);
            ins.Parameters.AddWithValue("@e", (double)t.Expense);
            ins.Parameters.AddWithValue("@inc", (double)t.Income);
            ins.Parameters.AddWithValue("@s", sort++);
            ins.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static decimal ToDecimal(object v) => v is DBNull ? 0m : Convert.ToDecimal(v);
}
