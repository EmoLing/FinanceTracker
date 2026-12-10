using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.ObjectModel;
using System.Windows.Data;

namespace FinanceTracker;

/// <summary>Основная ViewModel приложения: список операций, пересчёт остатков, фильтры, сохранение.</summary>
public class MainViewModel : ObservableObject
{
    private readonly ObservableCollection<Transaction> _transactions = new();
    private readonly ObservableCollection<string> _firms = new();
    private DateTime? _filterFrom;
    private DateTime? _filterTo;
    private string _searchText = string.Empty;
    private string _newFirmName = string.Empty;
    private string? _selectedFirm;
    private decimal _openingBalance;
    private bool _isDirty;

    public MainViewModel()
    {
        _transactions.CollectionChanged += TransactionsOnCollectionChanged;
        _firms.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFirms));
            SaveFirms();
        };

        FilteredTransactions = CollectionViewSource.GetDefaultView(_transactions);
        FilteredTransactions.Filter = obj => MatchesFilter((Transaction)obj);

        LoadFirms();

        AddCommand = new RelayCommand(AddTransaction);
        DuplicateCommand = new RelayCommand<object>(DuplicateSelected, () => SelectedTransaction != null);
        DeleteCommand = new RelayCommand<object>(DeleteSelected, () => SelectedTransaction != null);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        SaveCsvCommand = new RelayCommand(() => ExportCsv(true));
        RecalculateCommand = new RelayCommand(RecalculateBalances);
        AddFirmCommand = new RelayCommand(AddFirm);
        RemoveFirmCommand = new RelayCommand<object>(RemoveSelectedFirm, () => SelectedFirm != null);
    }

    private void TransactionsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
            foreach (INotifyPropertyChanged item in e.NewItems.OfType<INotifyPropertyChanged>())
                item.PropertyChanged += TransactionPropertyChanged;
        if (e.OldItems != null)
            foreach (INotifyPropertyChanged item in e.OldItems.OfType<INotifyPropertyChanged>())
                item.PropertyChanged -= TransactionPropertyChanged;

        RecalculateBalances();
    }

    private void TransactionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Transaction.Income) or nameof(Transaction.Expense)
            or nameof(Transaction.Date))
        {
            IsDirty = true;
            RecalculateBalances();
        }
    }

    // ---------- Данные ----------

    /// <summary>Все операции (исходный порядок — по дате добавления).</summary>
    public ObservableCollection<Transaction> Transactions => _transactions;

    /// <summary>Отфильтрованное представление для грида.</summary>
    public ICollectionView FilteredTransactions { get; }

    /// <summary>Справочник фирм-контрагентов (редактируется на вкладке «Фирмы», выбирается через ComboBox в гриде).</summary>
    public ObservableCollection<string> Firms => _firms;

    public bool HasFirms => _firms.Count > 0;

    private Transaction? _selectedTransaction;
    public Transaction? SelectedTransaction
    {
        get => _selectedTransaction;
        set => SetProperty(ref _selectedTransaction, value);
    }

    /// <summary>Остаток на начало (добавляется к первой строке при расчёте цепочки).</summary>
    public decimal OpeningBalance
    {
        get => _openingBalance;
        set
        {
            if (SetProperty(ref _openingBalance, value))
            {
                IsDirty = true;
                RecalculateBalances();
            }
        }
    }

    // ---------- Фильтры ----------

    public DateTime? FilterFrom
    {
        get => _filterFrom;
        set { if (SetProperty(ref _filterFrom, value)) RefreshFilter(); }
    }

    public DateTime? FilterTo
    {
        get => _filterTo;
        set { if (SetProperty(ref _filterTo, value)) RefreshFilter(); }
    }

    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value ?? string.Empty)) RefreshFilter(); }
    }

    private bool MatchesFilter(Transaction t)
    {
        if (_filterFrom.HasValue && t.Date.Date < _filterFrom.Value.Date) return false;
        if (_filterTo.HasValue && t.Date.Date > _filterTo.Value.Date) return false;
        if (!string.IsNullOrWhiteSpace(_searchText))
        {
            var s = _searchText.Trim();
            if (!t.Firm.Contains(s, StringComparison.OrdinalIgnoreCase) &&
                !t.Name.Contains(s, StringComparison.OrdinalIgnoreCase) &&
                !t.InvoiceNumber.Contains(s, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private void RefreshFilter() => FilteredTransactions.Refresh();

    private void ClearFilters()
    {
        FilterFrom = null;
        FilterTo = null;
        SearchText = string.Empty;
    }

    // ---------- Команды ----------

    public RelayCommand AddCommand { get; }
    public RelayCommand<object> DuplicateCommand { get; }
    public RelayCommand<object> DeleteCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand SaveCsvCommand { get; }
    public RelayCommand RecalculateCommand { get; }
    public RelayCommand AddFirmCommand { get; }
    public RelayCommand<object> RemoveFirmCommand { get; }

    // ---------- Справочник фирм ----------

    /// <summary>Имя новой фирмы (связано с TextBox на вкладке «Фирмы»).</summary>
    public string NewFirmName
    {
        get => _newFirmName;
        set => SetProperty(ref _newFirmName, value ?? string.Empty);
    }

    /// <summary>Выбранная фирма в списке справочника.</summary>
    public string? SelectedFirm
    {
        get => _selectedFirm;
        set => SetProperty(ref _selectedFirm, value);
    }

    private void AddFirm()
    {
        var name = _newFirmName.Trim();
        if (name.Length == 0) return;
        if (_firms.Any(f => f.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            NewFirmName = string.Empty;
            return;
        }
        // Вставляем с сохранением алфавитного порядка (у ObservableCollection нет Sort)
        var index = 0;
        while (index < _firms.Count && string.Compare(_firms[index], name, StringComparison.OrdinalIgnoreCase) < 0)
            index++;
        _firms.Insert(index, name);
        NewFirmName = string.Empty;
    }

    private void RemoveSelectedFirm()
    {
        if (_selectedFirm == null) return;
        _firms.Remove(_selectedFirm);
        SelectedFirm = null;
    }

    private static string FirmsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FinanceTracker", "firms.csv");

    private void LoadFirms()
    {
        try
        {
            if (!File.Exists(FirmsFilePath)) return;
            foreach (var line in File.ReadAllLines(FirmsFilePath))
            {
                var name = line.Trim().Trim('"');
                if (name.Length > 0 && !_firms.Contains(name))
                    _firms.Add(name);
            }
        }
        catch { /* справочник не критичен — начинаем пустой */ }
    }

    private void SaveFirms()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FirmsFilePath)!);
            File.WriteAllText(FirmsFilePath, string.Join(Environment.NewLine, _firms), new UTF8Encoding(true));
        }
        catch { /* игнорируем ошибки записи справочника */ }
    }

    private void AddTransaction()
    {
        var t = new Transaction { Date = DateTime.Today };
        _transactions.Add(t);
        SelectedTransaction = t;
        IsDirty = true;
    }

    private void DuplicateSelected()
    {
        if (SelectedTransaction == null) return;
        var copy = new Transaction(SelectedTransaction);
        _transactions.Insert(_transactions.IndexOf(SelectedTransaction) + 1, copy);
        SelectedTransaction = copy;
        IsDirty = true;
    }

    private void DeleteSelected()
    {
        if (SelectedTransaction == null) return;
        _transactions.Remove(SelectedTransaction);
        SelectedTransaction = null;
        IsDirty = true;
    }

    // ---------- Расчёт остатков ----------

    /// <summary>
    /// Остаток считается цепочкой по отсортированной по дате последовательности:
    /// Balance[i] = Balance[i-1] + Total[i], где Total = Налог - Расход.
    /// </summary>
    public void RecalculateBalances()
    {
        decimal running = _openingBalance;
        foreach (var t in _transactions.OrderBy(x => x.Date))
        {
            running += t.Total;
            t.Balance = running;
            t.RaiseComputed();
        }
        OnPropertyChanged(nameof(TotalIncome));
        OnPropertyChanged(nameof(TotalExpense));
        OnPropertyChanged(nameof(TotalTax));
        OnPropertyChanged(nameof(FinalBalance));
    }

    public decimal TotalIncome => _transactions.Sum(t => t.Income);
    public decimal TotalExpense => _transactions.Sum(t => t.Expense);
    public decimal TotalTax => _transactions.Sum(t => t.Income) * Transaction.TaxRate;
    public decimal FinalBalance => _openingBalance + _transactions.Sum(t => t.Total);

    // ---------- Сохранение / загрузка ----------

    private string _currentFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FinanceTracker", "data.csv");

    public string CurrentFile => _currentFile;

    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }

    public void SaveToFile(string? path = null)
    {
        var file = path ?? _currentFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';',
            "Дата", "Фирма", "Наименование", "Номер счета",
            "Расход", "Приход", "Налог (-5%)", "Итого", "Остаток"));
        foreach (var t in _transactions.OrderBy(x => x.Date))
            sb.AppendLine(t.ToCsvLine());

        File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
        _currentFile = file;
        IsDirty = false;
    }

    public void ExportCsv(bool showSaveDialog)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (Excel) |*.csv|Все файлы |*.*",
            FileName = "operations.csv",
        };
        if (!showSaveDialog || dlg.ShowDialog() == true)
            SaveToFile(dlg.FileName);
    }

    public void LoadFromFile(string file)
    {
        if (!File.Exists(file)) return;

        _transactions.Clear();
        foreach (var line in File.ReadAllLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cells = SplitCsv(line);
            if (cells.Count < 6) continue;
            if (cells[0].Equals("Дата", StringComparison.OrdinalIgnoreCase)) continue; // заголовок

            var t = new Transaction
            {
                Date = ParseDate(cells[0]),
                Firm = cells[1],
                Name = cells[2],
                InvoiceNumber = cells[3],
                Expense = ParseDecimal(cells[4]),
                Income = ParseDecimal(cells[5]),
            };
            _transactions.Add(t);
        }
        RecalculateBalances();
        IsDirty = false;
    }

    private static DateTime ParseDate(string s) =>
        DateTime.TryParse(s, out var d) ? d : DateTime.Today;

    private static decimal ParseDecimal(string s) =>
        decimal.TryParse(s.Replace(" ", "").Replace(',', '.'), out var v) ? v : 0m;

    private static List<string> SplitCsv(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in line)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (c == ';' && !inQuotes) { result.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }
}
