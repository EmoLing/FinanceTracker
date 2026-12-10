using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace FinanceTracker;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Стартовая вкладка — список периодов; при закрытии предлагаем сохранить открытый период
        if (!ViewModel.OnWindowClosing())
            e.Cancel = true;
    }

    /// <summary>Кнопки верхней панели.</summary>
    private void OnToolbarClick(object sender, RoutedEventArgs e)
    {
        switch ((sender as Button)?.CommandParameter as string)
        {
            case "save":
                ViewModel.SaveCurrentPeriod();
                break;
            case "csv":
                ViewModel.ExportCsv(true);
                break;
            case "periods":
                if (ViewModel.ConfirmSwitch())
                    ViewModel.ActiveTabIndex = 0;
                break;
        }
    }

    /// <summary>Двойной клик по строке списка периодов — открыть период.</summary>
    private void OnPeriodDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is PeriodItem period)
            ViewModel.OpenPeriod(period);
    }
}
