using System.Windows.Input;

namespace FinanceTracker;

/// <summary>Универсальная команда для MVVM (без сторонних библиотек).</summary>
public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    // Единственный конструктор: принимает делегаты с параметром object?,
    // поэтому группы методов (void M() и void M(object?)) приводят к нему неявно,
    // а лямбды вида () => ... и _ => ... выводятся автоматически.
    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _execute(parameter);
}
