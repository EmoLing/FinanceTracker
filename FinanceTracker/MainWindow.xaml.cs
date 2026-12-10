using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace FinanceTracker;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Автозагрузка последнего файла, если он существует
        if (File.Exists(ViewModel.CurrentFile))
            ViewModel.LoadFromFile(ViewModel.CurrentFile);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!ViewModel.IsDirty) return;

        var result = MessageBox.Show(
            "Есть несохранённые изменения. Сохранить перед выходом?",
            "FinanceTracker", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        switch (result)
        {
            case MessageBoxResult.Yes:
                try { ViewModel.SaveToFile(); }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось сохранить: " + ex.Message,
                        "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Cancel = true;
                }
                break;
            case MessageBoxResult.Cancel:
                e.Cancel = true;
                break;
        }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "CSV (Excel) |*.csv|Все файлы |*.*",
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ViewModel.LoadFromFile(dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось открыть файл: " + ex.Message,
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
