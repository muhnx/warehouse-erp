using System;
using System.Net.Mail;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Authentication;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Security;

namespace Warehouse.Desktop.ViewModels.Security;

/// <summary>
/// Регистрация на нов потребител от екрана за вход. Полетата се проверяват още при писане;
/// окончателната проверка (заето име, политика за паролата) прави услугата.
/// </summary>
public sealed partial class RegisterViewModel : DialogViewModelBase
{
    private readonly IRegistrationService _registration;
    private string _userName = string.Empty;
    private string _fullName = string.Empty;
    private string _email = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _errorMessage;

    public RegisterViewModel(ViewModelServices services, IRegistrationService registration)
        : base(services)
    {
        _registration = registration;
    }

    public override string Title => "Регистрация на нов потребител";

    public override double PreferredWidth => 480;

    public override double PreferredHeight => 620;

    public string PolicyText { get; } = PasswordPolicy.Description;

    /// <summary>Потребителското име след успешна регистрация – попълва се във формата за вход.</summary>
    public string? RegisteredUserName { get; private set; }

    public string UserName
    {
        get => _userName;
        set
        {
            if (SetProperty(ref _userName, value))
            {
                Validate();
            }
        }
    }

    public string FullName
    {
        get => _fullName;
        set
        {
            if (SetProperty(ref _fullName, value))
            {
                Validate();
            }
        }
    }

    public string Email
    {
        get => _email;
        set
        {
            if (SetProperty(ref _email, value))
            {
                Validate();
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
                Validate();
            }
        }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set
        {
            if (SetProperty(ref _confirmPassword, value))
            {
                Validate();
            }
        }
    }

    /// <summary>Грешка в паролата за показване под полето (PasswordBox не поддържа валидиране чрез привързване).</summary>
    public string? PasswordError => FirstErrorOf(nameof(Password));

    public string? ConfirmPasswordError => FirstErrorOf(nameof(ConfirmPassword));

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    private bool CanRegister() => !HasErrors && UserName.Trim().Length > 0 && FullName.Trim().Length > 0 && Password.Length > 0 && ConfirmPassword.Length > 0;

    [RelayCommand(CanExecute = nameof(CanRegister))]
    private async Task RegisterAsync()
    {
        ErrorMessage = null;
        Validate();
        if (HasErrors)
        {
            ErrorMessage = FirstError;
            return;
        }

        var model = new RegistrationModel(UserName.Trim(), FullName.Trim(), Email.Trim().Length == 0 ? null : Email.Trim(), Password);
        if (await RunAsync(ct => _registration.RegisterAsync(model, ct), Title).ConfigureAwait(true))
        {
            RegisteredUserName = model.UserName;
            Services.Dialogs.ShowInformation(
                $"Профилът „{model.UserName}“ е създаден с роля „{SystemRoles.Viewer}“.\n\n" +
                "Влезте с новата си парола. За достъп до складове и операции се обърнете към администратора.",
                "Успешна регистрация");
            Close(true);
        }
    }

    /// <summary>Проверка на полетата при всяка промяна: съобщенията се показват под съответната контрола.</summary>
    private void Validate()
    {
        string userName = UserName.Trim();
        Require(userName.Length > 0 && (userName.Length < 3 || userName.Length > User.MaxUserNameLength), nameof(UserName),
            $"Потребителското име трябва да е от 3 до {User.MaxUserNameLength} знака.");
        if (userName.Contains(' ', StringComparison.Ordinal))
        {
            SetError(nameof(UserName), "Потребителското име не може да съдържа интервали.");
        }

        Require(FullName.Trim().Length > User.MaxFullNameLength, nameof(FullName), $"Името не може да е по-дълго от {User.MaxFullNameLength} знака.");
        string email = Email.Trim();
        Require(email.Length > 0 && !IsValidEmail(email), nameof(Email), "Въведете валиден имейл, например ivan@firma.bg.");
        Require(Password.Length > 0 && !IsValidPassword(Password, userName), nameof(Password), PasswordPolicy.Description);
        Require(ConfirmPassword.Length > 0 && ConfirmPassword != Password, nameof(ConfirmPassword), "Паролите не съвпадат.");
        OnPropertyChanged(nameof(PasswordError));
        OnPropertyChanged(nameof(ConfirmPasswordError));
        RegisterCommand.NotifyCanExecuteChanged();
    }

    private string? FirstErrorOf(string propertyName)
    {
        foreach (object error in GetErrors(propertyName))
        {
            return error as string;
        }

        return null;
    }

    private static bool IsValidEmail(string email) =>
        MailAddress.TryCreate(email, out MailAddress? parsed) && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase);

    private static bool IsValidPassword(string password, string userName)
    {
        try
        {
            PasswordPolicy.Validate(password, userName);
            return true;
        }
        catch (Warehouse.Domain.Common.DomainException)
        {
            return false;
        }
    }
}
