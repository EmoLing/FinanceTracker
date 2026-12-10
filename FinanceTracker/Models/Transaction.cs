using System.Globalization;

namespace FinanceTracker;

/// <summary>
/// Одна запись прихода/расхода. Налог, Итого и Остаток — вычисляемые поля,
/// пересчитываются автоматически при изменении Прихода/Расхода.
/// </summary>
public class Transaction : ObservableObject
{
    public const decimal DefaultTaxRate = 0.05m; // 5% по умолчанию

    private DateTime _date = DateTime.Today;
    private string _firm = string.Empty;
    private string _name = string.Empty;
    private string _invoiceNumber = string.Empty;
    private decimal _expense;
    private decimal _income;
    private decimal _taxRate = DefaultTaxRate; // ставка налога периода
    private decimal _openingBalance; // остаток на начало (для первой строки)

    public Transaction() { }

    public Transaction(Transaction other)
    {
        _date = other._date;
        _firm = other._firm;
        _name = other._name;
        _invoiceNumber = other._invoiceNumber;
        _expense = other._expense;
        _income = other._income;
        _taxRate = other._taxRate;
        _openingBalance = other._openingBalance;
    }

    /// <summary>Дата операции.</summary>
    public DateTime Date
    {
        get => _date;
        set => SetProperty(ref _date, value);
    }

    /// <summary>Фирма / контрагент.</summary>
    public string Firm
    {
        get => _firm;
        set => SetProperty(ref _firm, value ?? string.Empty);
    }

    /// <summary>Наименование.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value ?? string.Empty);
    }

    /// <summary>Номер счета.</summary>
    public string InvoiceNumber
    {
        get => _invoiceNumber;
        set => SetProperty(ref _invoiceNumber, value ?? string.Empty);
    }

    /// <summary>Расход.</summary>
    public decimal Expense
    {
        get => _expense;
        set
        {
            if (SetProperty(ref _expense, value))
                RaiseComputed();
        }
    }

    /// <summary>Приход.</summary>
    public decimal Income
    {
        get => _income;
        set
        {
            if (SetProperty(ref _income, value))
                RaiseComputed();
        }
    }

    /// <summary>Ставка налога периода (0.05 = 5%). Устанавливается ViewModel из периода.</summary>
    public decimal TaxRate
    {
        get => _taxRate;
        set
        {
            if (SetProperty(ref _taxRate, value))
                RaiseComputed();
        }
    }

    /// <summary>Налог (-X%) = (1 - ставка) * Приход.</summary>
    public decimal Tax => (1m - _taxRate) * _income;

    /// <summary>Итого = Налог - Расход.</summary>
    public decimal Total => Tax - _expense;

    /// <summary>Остаток на начало периода (используется только для первой строки).</summary>
    public decimal OpeningBalance
    {
        get => _openingBalance;
        set
        {
            if (SetProperty(ref _openingBalance, value))
                RaiseComputed();
        }
    }

    /// <summary>Остаток на конец строки. Заполняется ViewModel при пересчёте цепочки.</summary>
    public decimal Balance { get; set; }

    internal void RaiseComputed()
    {
        OnPropertyChanged(nameof(Tax));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(Balance));
    }

    private static readonly NumberFormatInfo Nfi = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = new[] { 3 },
    };

    public string ToCsvLine()
    {
        string Fmt(decimal v) => v.ToString("0.00", Nfi);
        return string.Join(';',
            Csv(Date.ToString("dd.MM.yyyy")),
            Csv(Firm),
            Csv(Name),
            Csv(InvoiceNumber),
            Csv(Fmt(_expense)),
            Csv(Fmt(_income)),
            Csv(Fmt(Tax)),
            Csv(Fmt(Total)),
            Csv(Fmt(Balance)));
    }

    private static string Csv(string s)
    {
        if (s.Contains(';') || s.Contains('"') || s.Contains('\n'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }
}
