using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Authentication;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.Tests.Fakes;
using Warehouse.Desktop.ViewModels;
using Warehouse.Desktop.ViewModels.Partners;
using Warehouse.Desktop.ViewModels.Security;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.Tests;

/// <summary>Изход от профила, регистрация от екрана за вход и търсене в реално време.</summary>
public sealed class DiplomaFeaturesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Debouncer_RapidCalls_RunsOnlyTheLastAction()
    {
        // Arrange
        var debouncer = new Debouncer(TimeSpan.FromMilliseconds(50));
        var executed = new List<string>();

        // Act
        Task first = debouncer.RunAsync(_ => Record(executed, "a"));
        Task second = debouncer.RunAsync(_ => Record(executed, "ab"));
        Task third = debouncer.RunAsync(_ => Record(executed, "abc"));
        await Task.WhenAll(first, second, third);

        // Assert
        Assert.Equal("abc", Assert.Single(executed));
    }

    [Fact]
    public async Task PartnerList_TypingSearchText_QueriesOnceAfterPause()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Partners, Operations.View));
        var partners = new FakePartners();
        var list = new PartnerListViewModel(services.Services, partners, () => throw new NotSupportedException(), () => throw new NotSupportedException());
        await list.LoadAsync(Ct);
        int queriesAfterLoad = partners.Searches.Count;

        // Act
        list.SearchText = "Д";
        list.SearchText = "До";
        list.SearchText = "Дос";
        await list.PendingSearch;
        list.IncludeInactive = true;
        await list.PendingSearch;

        // Assert
        Assert.Equal(1, queriesAfterLoad);
        Assert.Equal(3, partners.Searches.Count);
        Assert.Equal("Дос", partners.Searches[1].Text);
        Assert.True(partners.Searches[2].IncludeInactive);
        Assert.Single(list.Items);
        Assert.False(list.IsSearching);
        Assert.Empty(services.Errors.Handled);
    }

    [Fact]
    public async Task Login_RegistrationEnabled_OpensFormAndFillsNewUserName()
    {
        // Arrange
        var services = new TestServices();
        var registration = new FakeRegistration();
        services.Windows.DialogResult = true;
        services.Windows.OnShow = dialog =>
        {
            if (dialog is RegisterViewModel register)
            {
                register.UserName = "maria";
                register.FullName = "Мария Иванова";
                register.Email = "maria@firma.bg";
                register.Password = "Parola-2026";
                register.ConfirmPassword = "Parola-2026";
                register.RegisterCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }
        };
        var login = new LoginViewModel(services.Services, new FakeAuthentication(), registration, new CurrentUserContext(),
            () => throw new NotSupportedException(), () => new RegisterViewModel(services.Services, registration));

        // Act
        await login.LoadAsync(Ct);
        login.OpenRegistrationCommand.Execute(null);

        // Assert
        Assert.True(login.IsRegistrationEnabled);
        RegistrationModel model = Assert.Single(registration.Registered);
        Assert.Equal("maria", model.UserName);
        Assert.Equal("maria@firma.bg", model.Email);
        Assert.Equal("maria", login.UserName);
        Assert.Contains("Наблюдател", Assert.Single(services.Dialogs.Informations), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_RegistrationDisabled_HidesRegistration()
    {
        // Arrange
        var services = new TestServices();
        var registration = new FakeRegistration { Enabled = false };
        var login = new LoginViewModel(services.Services, new FakeAuthentication(), registration, new CurrentUserContext(),
            () => throw new NotSupportedException(), () => new RegisterViewModel(services.Services, registration));

        // Act
        await login.LoadAsync(Ct);

        // Assert
        Assert.False(login.IsRegistrationEnabled);
        Assert.False(login.OpenRegistrationCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("ivan", "Иван", "без-маймунка", "Parola-2026", "Parola-2026", nameof(RegisterViewModel.Email))]
    [InlineData("ivan", "Иван", "", "kratka", "kratka", nameof(RegisterViewModel.Password))]
    [InlineData("ivan", "Иван", "", "Parola-2026", "Parola-2027", nameof(RegisterViewModel.ConfirmPassword))]
    [InlineData("iv", "Иван", "", "Parola-2026", "Parola-2026", nameof(RegisterViewModel.UserName))]
    public void Register_InvalidField_ShowsErrorAndDisablesButton(string userName, string fullName, string email, string password, string confirm, string invalidField)
    {
        // Arrange
        var services = new TestServices();
        var register = new RegisterViewModel(services.Services, new FakeRegistration());

        // Act
        register.UserName = userName;
        register.FullName = fullName;
        register.Email = email;
        register.Password = password;
        register.ConfirmPassword = confirm;

        // Assert
        Assert.True(register.HasErrors);
        Assert.NotEmpty(register.GetErrors(invalidField).Cast<string>());
        Assert.False(register.RegisterCommand.CanExecute(null));
    }

    [Fact]
    public async Task SignOut_Confirmed_LogsOutAndShowsLoginAgain_CancelledLoginClosesApplication()
    {
        // Arrange
        var services = new TestServices();
        var session = new CurrentUserContext();
        session.SignIn(1, "admin", "Администратор");
        var authentication = new FakeAuthentication();
        services.Dialogs.ConfirmAnswers.Enqueue(true);
        services.Windows.DialogResult = false;
        var main = new MainViewModel(new FakeNavigation(), new FakeTheme(), services.Errors, services.Permissions, services.Windows, session,
            services.Dialogs, authentication, () => throw new NotSupportedException(),
            () => new LoginViewModel(services.Services, authentication, new FakeRegistration(), session, () => throw new NotSupportedException(),
                () => throw new NotSupportedException()));

        // Act
        await main.SignOutCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(1, authentication.SignOutCount);
        Assert.Null(session.UserId);
        Assert.Equal(string.Empty, main.SignedInUser);
        Assert.False(services.Windows.IsMainWindowVisible);
        Assert.IsType<LoginViewModel>(Assert.Single(services.Windows.Shown));
        Assert.Equal(1, services.Windows.ShutdownCount);
    }

    [Fact]
    public async Task SignOut_NotConfirmed_KeepsSession()
    {
        // Arrange
        var services = new TestServices();
        var session = new CurrentUserContext();
        session.SignIn(1, "admin");
        var authentication = new FakeAuthentication();
        services.Dialogs.ConfirmAnswers.Enqueue(false);
        var main = new MainViewModel(new FakeNavigation(), new FakeTheme(), services.Errors, services.Permissions, services.Windows, session,
            services.Dialogs, authentication, () => throw new NotSupportedException(), () => throw new NotSupportedException());

        // Act
        await main.SignOutCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(0, authentication.SignOutCount);
        Assert.Equal(1, session.UserId);
        Assert.True(services.Windows.IsMainWindowVisible);
    }

    private static Task Record(List<string> executed, string value)
    {
        executed.Add(value);
        return Task.CompletedTask;
    }

    private sealed class FakePartners : IPartnerService
    {
        public List<PartnerSearch> Searches { get; } = new();

        public Task<PagedResult<PartnerListItemDto>> SearchAsync(PartnerSearch search, PageRequest page, CancellationToken cancellationToken = default)
        {
            Searches.Add(search);
            var item = new PartnerListItemDto(1, "D001", "Доставчик ООД", null, null, null, true, false, true, 1);
            return Task.FromResult(new PagedResult<PartnerListItemDto>(new[] { item }, 1, page.PageIndex, page.PageSize));
        }

        public Task<PartnerDetailsDto> GetAsync(long partnerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default) => Task.FromResult("K-0001");

        public Task<long> CreateAsync(PartnerEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateAsync(long partnerId, long expectedVersion, PartnerEditModel model, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetActiveAsync(long partnerId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(long partnerId, long expectedVersion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeRegistration : IRegistrationService
    {
        public bool Enabled { get; init; } = true;

        public List<RegistrationModel> Registered { get; } = new();

        public Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) => Task.FromResult(Enabled);

        public Task<long> RegisterAsync(RegistrationModel model, CancellationToken cancellationToken = default)
        {
            Registered.Add(model);
            return Task.FromResult(42L);
        }
    }

    private sealed class FakeAuthentication : IAuthenticationService
    {
        public int SignOutCount { get; private set; }

        public Task<SignInResult> SignInAsync(string userName, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SignInResult(SignInStatus.InvalidCredentials, null, null, null, false, "Грешно потребителско име или парола."));

        public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            SignOutCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNavigation : INavigationService
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public ViewModelBase? CurrentViewModel => null;

        public Task NavigateToAsync<TViewModel>()
            where TViewModel : ViewModelBase => NavigateToAsync(typeof(TViewModel));

        public Task NavigateToAsync(Type viewModelType)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentViewModel)));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTheme : IThemeService
    {
        public AppTheme CurrentTheme => AppTheme.Light;

        public Task LoadSavedThemeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ApplyAndSaveAsync(AppTheme theme, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
