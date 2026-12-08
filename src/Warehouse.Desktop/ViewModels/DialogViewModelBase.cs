using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels;

/// <summary>
/// ViewModel, показван в модален прозорец чрез <see cref="IWindowService"/>. Поддържа грешки при валидиране
/// по поле (<see cref="INotifyDataErrorInfo"/>), които WPF показва под съответната контрола.
/// </summary>
public abstract partial class DialogViewModelBase : WorkspaceViewModel, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> _errors = new(StringComparer.Ordinal);

    protected DialogViewModelBase(ViewModelServices services)
        : base(services)
    {
    }

    /// <summary>Затваряне на прозореца: true – потвърдено, false – отказ.</summary>
    public event EventHandler<bool>? CloseRequested;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public virtual double PreferredWidth => 720;

    public virtual double PreferredHeight => 600;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName)
    {
        if (propertyName is not null && _errors.TryGetValue(propertyName, out string? message))
        {
            return new[] { message };
        }

        return Array.Empty<string>();
    }

    /// <summary>Първата грешка – за съобщение, когато потребителят натисне „Запис“ с невалидни данни.</summary>
    protected string? FirstError => _errors.Values.FirstOrDefault();

    protected void SetError(string propertyName, string? message)
    {
        bool changed = message is null ? _errors.Remove(propertyName) : !_errors.TryGetValue(propertyName, out string? old) || old != message;
        if (message is not null)
        {
            _errors[propertyName] = message;
        }

        if (changed)
        {
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            OnPropertyChanged(nameof(HasErrors));
        }
    }

    /// <summary>Задава грешка, ако условието е вярно, и я изчиства в противен случай.</summary>
    protected void Require(bool isInvalid, string propertyName, string message) => SetError(propertyName, isInvalid ? message : null);

    protected void Close(bool accepted) => CloseRequested?.Invoke(this, accepted);

    [RelayCommand]
    private void Cancel() => Close(false);
}
