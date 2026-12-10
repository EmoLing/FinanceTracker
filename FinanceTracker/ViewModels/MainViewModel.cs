using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Data;

namespace FinanceTracker;

/// <summary>Элемент списка периодов (годоведение приходов/расходов).</summary>
public sealed class PeriodItem : ObservableObject
{
    public long Id { get; init; }

    private int _year;
    public int Year
    {
        get => _year;
        set
        {
            if (SetProperty(ref _year, value))
                OnPropertyChanged(nameof(Header));
        }
    }

    private string _title = string.Empty;
    public string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, value))
                OnPropertyChanged(nameof(Header));
        }
    }

    /// <summary>Ставка налога периода, например 0.05 = 5%.</summary>
    public decimal TaxRate { get; set; } = Transaction.DefaultTaxRate;

    public decimal OpeningBalance { get; set; }

    public string Header => string.IsNullOrWhiteSpace(Title) ? $"{Year}" : $"{Year} — {Title}";
}

/// <summary>Элемент справочника фирм.</summary>
public sealed class FirmItem : ObservableObject
{
    public long Id { get; init; }

    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value ?? string.Empty);
    }

    private string _description = string.Empty;
    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value ?? string.Empty);
    }
}

/// <summary>Основная ViewModel приложения: периоды, операции, справочник фирм, SQLite-хранилище.</summary>
public class MainViewModel : ObservableObject
{
    private readonly Database _db = new();
    private readonly ObservableCollection<Transaction> _transactions = new();
    private DateTime? _filterFrom;
    private DateTime? _filterTo;
    private string _searchText = string.Empty;
    private bool _isDirty;
    private bool _loading;

    // поля периодов
    private int _newPeriodYear = DateTime.Today.Year;
    private string _newPeriodTitle = string.Empty;
    private decimal _newPeriodTaxPercent = Transaction.DefaultTaxRate * 100m;
    private decimal _newPeriodOpeningBalance;

    // поля фирм
    private string _newFirmName = string.Empty;
    private FirmItem? _selectedFirm;

    public MainViewModel()
    {
        _transactions.CollectionChanged += TransactionsOnCollectionChanged;

        FilteredTransactions = CollectionViewSource.GetDefaultView(_transactions);
        FilteredTransactions.Filter = obj => MatchesFilter((Transaction)obj);

        AddCommand = new RelayCommand(AddTransaction);
        DuplicateCommand = new RelayCommand<object>(DuplicateSelected, () => SelectedTransaction != null);
        DeleteCommand = new RelayCommand<object>(DeleteSelected, () => SelectedTransaction != null);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        SaveCsvCommand = new RelayCommand(() => ExportCsv(true));
        RecalculateCommand = new RelayCommand(RecalculateBalances);

        CreatePeriodCommand = new RelayCommand(CreatePeriod);
        OpenPeriodCommand = new RelayCommand<object>(
            _ => { if (SelectedPeriodRow != null) OpenPeriod(SelectedPeriodRow); },
            () => SelectedPeriodRow != null);
        DeletePeriodCommand = new RelayCommand<object>(DeleteSelectedPeriod, () => SelectedPeriodRow != null);

        AddFirmCommand = new RelayCommand(AddFirm);
        UpdateFirmCommand = new RelayCommand(UpdateFirm);
        RemoveFirmCommand = new RelayCommand<object>(RemoveSelectedFirm, () => SelectedFirm != null);

        LoadFirms();
        LoadPeriods();
    }

    // ---------- Периоды ----------

    public ObservableCollection<PeriodItem> Periods { get; } = new();

    /// <summary>Выбранный период в списке на стартовой вкладке.</summary>
    public PeriodItem? SelectedPeriodRow
    {
        get => _selectedPeriodRow;
        set => SetProperty(ref _selectedPeriodRow, value);
    }
    private PeriodItem? _selectedPeriodRow;

    public int NewPeriodYear
    {
        get => _newPeriodYear;
        set => SetProperty(ref _newPeriodYear, value);
    }

    public string NewPeriodTitle
    {
        get => _newPeriodTitle;
        set => SetProperty(ref _newPeriodTitle, value ?? string.Empty);
    }

    /// <summary>Ставка налога в процентах для нового периода (по умолчанию 5).</summary>
    public decimal NewPeriodTaxPercent
    {
        get => _newPeriodTaxPercent;
        set => SetProperty(ref _newPeriodTaxPercent, value);
    }

    public decimal NewPeriodOpeningBalance
    {
        get => _newPeriodOpeningBalance;
        set => SetProperty(ref _newPeriodOpeningBalance, value);
    }

    /// <summary>Текущий открытый период (null — период не выбран).</summary>
    public PeriodItem? CurrentPeriod
    {
        get => _currentPeriod;
        private set
        {
            if (SetProperty(ref _currentPeriod, value))
            {
                OnPropertyChanged(nameof(HasCurrentPeriod));
                OnPropertyChanged(nameof(IsOpen));
                OnPropertyChanged(nameof(CurrentPeriodCaption));
            }
        }
    }
    private PeriodItem? _currentPeriod;

    public bool HasCurrentPeriod => CurrentPeriod != null;
    public bool IsOpen => CurrentPeriod != null;

    public string CurrentPeriodCaption =>
        CurrentPeriod == null ? "Период не выбран"
        : $"Период: {CurrentPeriod.Year}" +
          (string.IsNullOrWhiteSpace(CurrentPeriod.Title) ? "" : $" ({CurrentPeriod.Title})") +
          $", налог {CurrentPeriod.TaxRate:P0}";

    private void LoadPeriods()
    {
        Periods.Clear();
        foreach (var p in _db.GetPeriods())
        {
            Periods.Add(new PeriodItem
            {
                Id = p.Id,
                Year = p.Year,
                Title = p.Title,
                TaxRate = (decimal)p.TaxRate,
                OpeningBalance = p.OpeningBalance,
            });
        }
    }

    private void CreatePeriod()
    {
        var year = NewPeriodYear;
        if (year < 2000 || year > 2100)
        {
            StatusMessage = "Укажите корректный год (2000–2100).";
            return;
        }
        if (_db.YearExists(year))
        {
            StatusMessage = $"Период {year} уже существует.";
            return;
        }

        var tax = Math.Max(0m, Math.Min(1m, NewPeriodTaxPercent / 100m));
        var id = _db.CreatePeriod(year, NewPeriodTitle.Trim(), (double)tax, NewPeriodOpeningBalance);
        LoadPeriods();
        var created = Periods.FirstOrDefault(p => p.Id == id);
        if (created != null) OpenPeriod(created);

        NewPeriodTitle = string.Empty;
        NewPeriodOpeningBalance = 0;
        StatusMessage = $"Создан период {year} (налог {tax:P0}).";
    }

    /// <summary>Открыть период (с подтверждением несохранённых изменений).</summary>
    public void OpenPeriod(PeriodItem period)
    {
        if (!ConfirmDiscardUnsaved()) return;

        _loading = true;
        try
        {
            CurrentPeriod = period;
            _transactions.Clear();
            foreach (var t in _db.GetTransactions(period.Id))
            {
                t.TaxRate = period.TaxRate;
                _transactions.Add(t);
            }
            OpeningBalance = period.OpeningBalance;
            SelectedTransaction = null;
            RecalculateBalances();
            IsDirty = false;
            ActiveTabIndex = 1;
            StatusMessage = $"Открыт период {period.Year}: операций {_transactions.Count}.";
        }
        finally
        {
            _loading = false;
        }
    }

    private void DeleteSelectedPeriod()
    {
        var p = SelectedPeriodRow;
        if (p == null) return;

        var result = System.Windows.MessageBox.Show(
            $"Удалить период {p.Year} и все его операции? Фирмы останутся в справочнике.",
            "FinanceTracker", System.Windows.MessageBoxButton.YesNoCancel,
            System.Windows.MessageBoxImage.Warning);
        if (result != System.Windows.MessageBoxResult.Yes) return;

        _db.DeletePeriod(p.Id);
        if (CurrentPeriod?.Id == p.Id)
        {
            CurrentPeriod = null;
            _transactions.Clear();
            IsDirty = false;
            ActiveTabIndex = 0;
        }
        LoadPeriods();
        StatusMessage = $"Период {p.Year} удалён.";
    }

    /// <summary>Сохраняет текущий период (операции + настройки) в SQLite.</summary>
    public void SaveCurrentPeriod()
    {
        if (CurrentPeriod == null) return;
        _db.UpdatePeriod(CurrentPeriod.Id, CurrentPeriod.Year, CurrentPeriod.Title,
                         (double)CurrentPeriod.TaxRate, OpeningBalance);
        CurrentPeriod.OpeningBalance = OpeningBalance;
        _db.ReplaceTransactions(CurrentPeriod.Id, OrderedTransactions());
        IsDirty = false;
        StatusMessage = $"Данные периода {CurrentPeriod.Year} сохранены.";
    }

    /// <summary>Проверить несохранённые изменения перед переключением вкладки/периода.</summary>
    public bool ConfirmSwitch() => ConfirmDiscardUnsaved();

    private bool ConfirmDiscardUnsaved()
    {
        if (!IsDirty) return true;
        var result = System.Windows.MessageBox.Show(
            "В текущем периоде есть несохранённые изменения.\nСохранить перед переключением?",
            "FinanceTracker", System.Windows.MessageBoxButton.YesNoCancel,
            System.Windows.MessageBoxImage.Question);
        switch (result)
        {
            case System.Windows.MessageBoxResult.Yes:
                SaveCurrentPeriod();
                return true;
            case System.Windows.MessageBoxResult.Cancel:
                return false;
            default:
                return true;
        }
    }

    // ---------- Операции ----------

    public ObservableCollection<Transaction> Transactions => _transactions;
    public ICollectionView FilteredTransactions { get; }

    private Transaction? _selectedTransaction;
    public Transaction? SelectedTransaction
    {
        get => _selectedTransaction;
        set => SetProperty(ref _selectedTransaction, value);
    }

    private decimal _openingBalance;
    /// <summary>Остаток на начало периода (сохраняется вместе с периодом).</summary>
    public decimal OpeningBalance
    {
        get => _openingBalance;
        set
        {
            if (SetProperty(ref _openingBalance, value))
            {
                MarkDirty();
                RecalculateBalances();
            }
        }
    }

    private int _activeTabIndex;
    /// <summary>Активная вкладка: 0 = Периоды, 1 = Операции, 2 = Фирмы.</summary>
    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set => SetProperty(ref _activeTabIndex, value);
    }

    /// <summary>Переключение на вкладку с проверкой несохранённых изменений (для view).</summary>
    public bool TrySwitchTab(int index)
    {
        if (!ConfirmDiscardUnsaved()) return false;
        ActiveTabIndex = index;
        return true;
    }

    private string _statusMessage = string.Empty;
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }

    private void MarkDirty()
    {
        if (!_loading && CurrentPeriod != null)
            IsDirty = true;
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
            or nameof(Transaction.Date) or nameof(Transaction.Firm))
        {
            MarkDirty();
            RecalculateBalances();
        }
    }

    private void AddTransaction()
    {
        if (CurrentPeriod == null) return;
        var t = new Transaction { Date = DateTime.Today, TaxRate = CurrentPeriod.TaxRate };
        _transactions.Add(t);
        SelectedTransaction = t;
        MarkDirty();
    }

    private void DuplicateSelected()
    {
        if (SelectedTransaction == null) return;
        var copy = new Transaction(SelectedTransaction);
        _transactions.Insert(_transactions.IndexOf(SelectedTransaction) + 1, copy);
        SelectedTransaction = copy;
        MarkDirty();
    }

    private void DeleteSelected()
    {
        if (SelectedTransaction == null) return;
        _transactions.Remove(SelectedTransaction);
        SelectedTransaction = null;
        MarkDirty();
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
    public RelayCommand CreatePeriodCommand { get; }
    public RelayCommand<object> OpenPeriodCommand { get; }
    public RelayCommand<object> DeletePeriodCommand { get; }
    public RelayCommand AddFirmCommand { get; }
    public RelayCommand UpdateFirmCommand { get; }
    public RelayCommand<object> RemoveFirmCommand { get; }

    // ---------- Справочник фирм (глобальный, не привязан к периоду) ----------

    public ObservableCollection<FirmItem> Firms { get; } = new();

    public string NewFirmName
    {
        get => _newFirmName;
        set => SetProperty(ref _newFirmName, value ?? string.Empty);
    }

    public FirmItem? SelectedFirm
    {
        get => _selectedFirm;
        set
        {
            if (SetProperty(ref _selectedFirm, value))
            {
                // автозаполнение полей редактирования при выборе фирмы в списке
                if (value != null)
                {
                    EditFirmName = value.Name;
                    EditFirmDescription = value.Description;
                }
                else
                {
                    EditFirmName = string.Empty;
                    EditFirmDescription = string.Empty;
                }
            }
        }
    }

    private string _editFirmName = string.Empty;
    /// <summary>Поле редактирования названия выбранной фирмы.</summary>
    public string EditFirmName
    {
        get => _editFirmName;
        set => SetProperty(ref _editFirmName, value ?? string.Empty);
    }

    private string _editFirmDescription = string.Empty;
    public string EditFirmDescription
    {
        get => _editFirmDescription;
        set => SetProperty(ref _editFirmDescription, value ?? string.Empty);
    }

    private void LoadFirms()
    {
        Firms.Clear();
        foreach (var f in _db.GetFirms())
            Firms.Add(new FirmItem { Id = f.Id, Name = f.Name, Description = f.Description });
    }

    private void AddFirm()
    {
        var name = _newFirmName.Trim();
        if (name.Length == 0) return;
        if (Firms.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"Фирма «{name}» уже есть в справочнике.";
            NewFirmName = string.Empty;
            return;
        }
        _db.InsertFirm(name, string.Empty);
        LoadFirms();
        NewFirmName = string.Empty;
        StatusMessage = $"Фирма «{name}» добавлена.";
    }

    private void UpdateFirm()
    {
        var firm = SelectedFirm;
        if (firm == null) return;
        var newName = EditFirmName.Trim();
        if (newName.Length == 0)
        {
            StatusMessage = "Название фирмы не может быть пустым.";
            return;
        }
        if (Firms.Any(f => f.Id != firm.Id && f.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"Фирма «{newName}» уже существует.";
            return;
        }

        var oldName = firm.Name;
        _db.UpdateFirm(firm.Id, newName, EditFirmDescription.Trim());
        if (!oldName.Equals(newName, StringComparison.OrdinalIgnoreCase))
            _db.RenameFirmInTransactions(oldName, newName); // обновляем фирму во всех операциях

        LoadFirms();
        SelectedFirm = Firms.FirstOrDefault(f => f.Id == firm.Id);
        MarkDirty(); // в операциях могли поменяться названия фирм
        StatusMessage = $"Фирма «{oldName}» переименована в «{newName}» (обновлено в операциях).";
    }

    private void RemoveSelectedFirm()
    {
        var firm = SelectedFirm;
        if (firm == null) return;

        var usage = _db.CountTransactionsByFirm(firm.Name);
        if (usage > 0)
        {
            System.Windows.MessageBox.Show(
                $"Фирма «{firm.Name}» используется в операциях ({usage} шт.) и не может быть удалена.\n" +
                "Замените её в операциях на другую или переименуйте.",
                "FinanceTracker", System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        var result = System.Windows.MessageBox.Show(
            $"Удалить фирму «{firm.Name}» из справочника?",
            "FinanceTracker", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (result != System.Windows.MessageBoxResult.Yes) return;

        _db.DeleteFirm(firm.Id);
        LoadFirms();
        SelectedFirm = null;
        StatusMessage = $"Фирма «{firm.Name}» удалена.";
    }

    // ---------- Расчёт остатков ----------

    /// <summary>
    /// Остаток считается цепочкой по отсортированной по дате последовательности:
    /// Balance[i] = Balance[i-1] + Total[i], где Total = Налог - Расход.
    /// </summary>
    public void RecalculateBalances()
    {
        decimal running = _openingBalance;
        foreach (var t in OrderedTransactions())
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

    private IEnumerable<Transaction> OrderedTransactions() => _transactions.OrderBy(x => x.Date);

    public decimal TotalIncome => _transactions.Sum(t => t.Income);
    public decimal TotalExpense => _transactions.Sum(t => t.Expense);
    public decimal TotalTax => _transactions.Sum(t => t.Income * (t.TaxRate));
    public decimal FinalBalance => _openingBalance + _transactions.Sum(t => t.Total);

    // ---------- Экспорт CSV (по желанию, для Excel) ----------

    public void ExportCsv(bool showSaveDialog)
    {
        if (CurrentPeriod == null)
        {
            StatusMessage = "Сначала выберите период.";
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (Excel) |*.csv|Все файлы |*.*",
            FileName = $"operations_{CurrentPeriod.Year}.csv",
        };
        if (!showSaveDialog || dlg.ShowDialog() != true) return;

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';',
            "Дата", "Фирма", "Наименование", "Номер счета",
            "Расход", "Приход", $"Налог (-{CurrentPeriod.TaxRate:P0})", "Итого", "Остаток"));
        foreach (var t in OrderedTransactions())
            sb.AppendLine(t.ToCsvLine());

        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        StatusMessage = $"Экспортировано в {dlg.FileName}";
    }

    /// <summary>Вызывается при закрытии окна: предлагает сохранить несохранённые изменения.</summary>
    public bool OnWindowClosing()
    {
        if (!IsDirty) return true;
        var result = System.Windows.MessageBox.Show(
            "В открытом периоде есть несохранённые изменения.\nСохранить перед выходом?",
            "FinanceTracker", System.Windows.MessageBoxButton.YesNoCancel,
            System.Windows.MessageBoxImage.Question);
        switch (result)
        {
            case System.Windows.MessageBoxResult.Yes:
                SaveCurrentPeriod();
                return true;
            case System.Windows.MessageBoxResult.Cancel:
                return false;
            default:
                return true;
        }
    }
}
