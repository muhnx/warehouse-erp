using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Authentication;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Security;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>Смяна на паролата на текущия потребител – задължителна при първи вход или по желание от главния прозорец.</summary>
public sealed partial class ChangePasswordViewModel : DialogViewModelBase
{
    private readonly IAuthenticationService _authentication;
    private string _currentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _errorMessage;
    private bool _isMandatory;

    public ChangePasswordViewModel(ViewModelServices services, IAuthenticationService authentication)
        : base(services)
    {
        _authentication = authentication;
    }

    public override string Title => "Смяна на парола";

    public override double PreferredWidth => 460;

    public override double PreferredHeight => 400;

    public string PolicyText { get; } = PasswordPolicy.Description;

    /// <summary>Задължителна смяна при първоначална парола: показва се обяснение.</summary>
    public bool IsMandatory
    {
        get => _isMandatory;
        set => SetProperty(ref _isMandatory, value);
    }

    public string CurrentPassword
    {
        get => _currentPassword;
        set => SetAndRefresh(ref _currentPassword, value);
    }

    public string NewPassword
    {
        get => _newPassword;
        set => SetAndRefresh(ref _newPassword, value);
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set => SetAndRefresh(ref _confirmPassword, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    private bool CanSave() => CurrentPassword.Length > 0 && NewPassword.Length > 0 && ConfirmPassword.Length > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        if (NewPassword != ConfirmPassword)
        {
            ErrorMessage = "Новата парола и потвърждението не съвпадат.";
            return;
        }

        if (await RunAsync(ct => _authentication.ChangePasswordAsync(CurrentPassword, NewPassword, ct), Title).ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation("Паролата е сменена успешно.");
            Close(true);
        }
    }

    private void SetAndRefresh(ref string field, string value)
    {
        if (SetProperty(ref field, value))
        {
            SaveCommand.NotifyCanExecuteChanged();
        }
    }
}
