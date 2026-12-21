using System.Windows.Input;
using LendroExplorer.Localization;

namespace LendroExplorer.ViewModels;

public sealed class AppCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public AppCommand(string id, string titleKey, string? gesture, string? iconKey, Action<object?> execute, Func<object?, bool>? canExecute = null, bool inPalette = true)
    {
        Id = id;
        TitleKey = titleKey;
        Gesture = gesture ?? string.Empty;
        IconKey = iconKey;
        _execute = execute;
        _canExecute = canExecute;
        InPalette = inPalette;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public string Id { get; }

    public string TitleKey { get; }

    public string Title => Loc.Get(TitleKey);

    public string Gesture { get; }

    public string GestureDisplay => GestureText.Format(Gesture);

    public string? IconKey { get; }

    public bool InPalette { get; }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute(parameter);
        }
    }

    public bool TryExecute(object? parameter = null)
    {
        if (!CanExecute(parameter))
        {
            return false;
        }

        _execute(parameter);
        return true;
    }
}
