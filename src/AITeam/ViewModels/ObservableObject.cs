using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace AITeam.ViewModels;

/// <summary>Lớp gốc của ViewModel: báo cho giao diện biết khi một thuộc tính thay đổi.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Báo mọi thuộc tính đều có thể đã đổi.</summary>
    protected void RaiseAll() => Raise(string.Empty);
}

/// <summary>Nối nút bấm với một hàm.</summary>
public sealed class RelayCommand(Action<object?> execute, Func<bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null) : this(_ => execute(), canExecute) { }

    /// <summary>Lệnh chạy bất đồng bộ. Lỗi không lường trước sẽ được App bắt và hiện ra.</summary>
    public RelayCommand(Func<Task> execute, Func<bool>? canExecute = null) : this(async _ => await execute(), canExecute) { }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => execute(parameter);
}
