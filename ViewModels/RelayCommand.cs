using System.Collections.Generic;
using System.Windows.Input;

namespace Xydra.ViewModels;

/// <summary>
/// Simple ICommand implementation
/// </summary>
public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute != null ? _ => canExecute() : null)
    {
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _execute(parameter);

    public void RaiseCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
}

/// <summary>
/// Async ICommand implementation that allows concurrent execution with different parameters
/// </summary>
public class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly HashSet<object> _executingParameters = new();
    private readonly object _lock = new();

    public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute != null ? _ => canExecute() : null)
    {
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter)
    {
        if (_canExecute != null && !_canExecute(parameter))
            return false;
            
        // Allow execution if this specific parameter isn't already executing
        lock (_lock)
        {
            if (parameter != null && _executingParameters.Contains(parameter))
                return false;
        }
        return true;
    }

    public async void Execute(object? parameter)
    {
        // Track this parameter as executing
        lock (_lock)
        {
            if (parameter != null)
            {
                if (_executingParameters.Contains(parameter))
                    return;
                _executingParameters.Add(parameter);
            }
        }
        
        CommandManager.InvalidateRequerySuggested();

        try
        {
            await _execute(parameter);
        }
        finally
        {
            lock (_lock)
            {
                if (parameter != null)
                    _executingParameters.Remove(parameter);
            }
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
