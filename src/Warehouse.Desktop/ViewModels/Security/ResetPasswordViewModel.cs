using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Security;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Security;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>Нулиране на паролата на друг потребител с нова временна парола; отключва го и изисква смяна при вход.</summary>
public sealed partial class ResetPasswordViewModel : DialogViewModelBase
{
    private readonly IUserAdministrationService _users;
    private string _temporaryPassword = PasswordPolicy.GenerateTemporary();
    private string? _errorMessage;

    public ResetPasswordViewModel(ViewModelServices services, IUserAdministrationService users)
        : base(services)
    {
        _users = users;
    }

    public override string Title => $"Нулиране на паролата на {UserName}";

    public override double PreferredWidth => 500;

    public override double PreferredHeight => 360;

    public long UserId { get; set; }

    public string UserName { get; set; } = string.Empty;

    public string PolicyText { get; } = PasswordPolicy.Description;

    public string TemporaryPassword
    {
        get => _temporaryPassword;
        set => SetProperty(ref _temporaryPassword, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    [RelayCommand]
    private void GeneratePassword() => TemporaryPassword = PasswordPolicy.GenerateTemporary();

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        string password = TemporaryPassword.Trim();
        if (password.Length == 0)
        {
            ErrorMessage = PasswordPolicy.Description;
            return;
        }

        if (!Services.Dialogs.Confirm($"Да нулирам ли паролата на „{UserName}“? Текущата парола спира да важи веднага."))
        {
            return;
        }

        if (await RunAsync(ct => _users.ResetPasswordAsync(UserId, password, ct), "Нулиране на парола").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation(
                $"Паролата на „{UserName}“ е нулирана.\n\nВременна парола: {password}\n\nПри следващия вход потребителят трябва да я смени.");
            Close(true);
        }
    }
}
