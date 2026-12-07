using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Authentication;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>
/// Вход в системата. При първоначална (временна) парола веднага отваря задължителната смяна;
/// без нова парола входът не се допуска.
/// </summary>
public sealed partial class LoginViewModel : DialogViewModelBase
{
    private readonly IAuthenticationService _authentication;
    private readonly CurrentUserContext _session;
    private readonly Func<ChangePasswordViewModel> _changePasswordFactory;
    private string _userName = string.Empty;
    private string _password = string.Empty;
    private string? _errorMessage;

    public LoginViewModel(
        ViewModelServices services,
        IAuthenticationService authentication,
        CurrentUserContext session,
        Func<ChangePasswordViewModel> changePasswordFactory)
        : base(services)
    {
        _authentication = authentication;
        _session = session;
        _changePasswordFactory = changePasswordFactory;
    }

    public override string Title => "Вход в системата";

    public override double PreferredWidth => 440;

    public override double PreferredHeight => 360;

    public string ApplicationName { get; } = $"Складова информационна система {AppInfo.Version}";

    public string UserName
    {
        get => _userName;
        set
        {
            if (SetProperty(ref _userName, value))
            {
                SignInCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                SignInCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Съобщение под формата: грешна парола, заключен акаунт и др.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    private bool CanSignIn() => !string.IsNullOrWhiteSpace(UserName) && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        ErrorMessage = null;
        SignInResult? result = null;
        bool completed = await RunAsync(async ct => result = await _authentication.SignInAsync(UserName, Password, ct).ConfigureAwait(true), Title)
            .ConfigureAwait(true);
        Password = string.Empty;
        if (!completed || result is null)
        {
            return;
        }

        if (result.Status != SignInStatus.Success)
        {
            ErrorMessage = result.Message;
            return;
        }

        _session.SignIn(result.UserId!.Value, result.UserName!, result.FullName);
        if (result.MustChangePassword)
        {
            ChangePasswordViewModel change = _changePasswordFactory();
            change.IsMandatory = true;
            if (!Services.Windows.ShowDialog(change))
            {
                _session.SignOut();
                Services.Permissions.Invalidate();
                ErrorMessage = "Първоначалната парола трябва да бъде сменена, преди да продължите.";
                return;
            }
        }

        Close(true);
    }
}
