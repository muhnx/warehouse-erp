using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Warehouse.Application.Security;
using Warehouse.Desktop.Converters;
using Warehouse.Desktop.Tests.Fakes;
using Warehouse.Desktop.ViewModels;
using Warehouse.Desktop.ViewModels.Backups;
using Warehouse.Desktop.ViewModels.Security;
using Warehouse.Domain.Common;
using Warehouse.Domain.Security;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.Tests;

/// <summary>Етап 8: модулни тестове на логиката в ViewModel класовете и конверторите (без отваряне на прозорци).</summary>
public sealed class ViewModelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UserEditor_NewUser_GeneratesValidPasswordAndRequiresRole()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Users, Operations.Manage));
        var users = new FakeUserAdministration();
        var editor = new UserEditorViewModel(services.Services, users);

        // Act
        await editor.LoadAsync(Ct);
        editor.UserName = "ivan";
        editor.FullName = "Иван Петров";
        bool errorsWithoutRole = editor.HasErrors;
        editor.RoleItems.Single(r => r.Id == 3).IsChecked = true;
        editor.WarehouseItems.Single(w => w.Id == 11).IsChecked = true;
        await editor.SaveCommand.ExecuteAsync(null);

        // Assert
        Assert.True(editor.IsNew);
        Assert.True(errorsWithoutRole);
        Assert.False(editor.AllWarehousesByRole);
        (Warehouse.Application.Security.UserEditModel model, string password) = Assert.Single(users.Created);
        PasswordPolicy.Validate(password, "ivan");
        Assert.Equal(new long[] { 3 }, model.RoleIds);
        Assert.Equal(new long[] { 11 }, model.WarehouseIds);
        Assert.Contains(password, Assert.Single(services.Dialogs.Informations), System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserEditor_AdministratorRole_ShowsAllWarehousesHint()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Users, Operations.Manage));
        var editor = new UserEditorViewModel(services.Services, new FakeUserAdministration());
        await editor.LoadAsync(Ct);

        // Act
        editor.RoleItems.Single(r => r.Id == 1).IsChecked = true;

        // Assert
        Assert.True(editor.AllWarehousesByRole);
    }

    [Fact]
    public async Task UserEditor_ExistingUser_UpdatesWithLoadedVersionAndKeepsUserName()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Users, Operations.Manage));
        var users = new FakeUserAdministration
        {
            Existing = new UserDetailsDto
            {
                Id = 7, Version = 4, UserName = "maria", FullName = "Мария", IsActive = true, IsLockedOut = true, MustChangePassword = false,
                AllowNegativeStock = false, RoleIds = new long[] { 3 }, WarehouseIds = new long[] { 10 }, CreatedAtUtc = new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc),
            },
        };
        var editor = new UserEditorViewModel(services.Services, users) { UserId = 7 };

        // Act
        await editor.LoadAsync(Ct);
        editor.FullName = "Мария Иванова";
        await editor.SaveCommand.ExecuteAsync(null);

        // Assert
        Assert.Contains("ЗАКЛЮЧЕН", editor.StatusText, System.StringComparison.Ordinal);
        (long id, long version, Warehouse.Application.Security.UserEditModel model) = Assert.Single(users.Updated);
        Assert.Equal((7L, 4L, "maria", "Мария Иванова"), (id, version, model.UserName, model.FullName));
        Assert.Empty(users.Created);
    }

    [Fact]
    public async Task RoleEditor_LockedAdministrator_CannotChangePermissions()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Roles, Operations.Manage));
        var roles = new FakeRoles { Details = new RoleDetailsDto(1, 2, SystemRoles.Administrator, null, true, true, IsLocked: true, new long[] { 1, 2, 3 }) };
        var editor = new RoleEditorViewModel(services.Services, roles) { RoleId = 1 };

        // Act
        await editor.LoadAsync(Ct);
        editor.ClearGroupCommand.Execute("Артикули");

        // Assert
        Assert.False(editor.IsEditable);
        Assert.False(editor.CanRename);
        Assert.Equal(3, editor.SelectedCount);
    }

    [Fact]
    public async Task RoleEditor_SelectGroup_ChecksOnlyThatResource()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Roles, Operations.Manage));
        var roles = new FakeRoles();
        var editor = new RoleEditorViewModel(services.Services, roles);
        await editor.LoadAsync(Ct);

        // Act
        editor.Name = "Склад";
        editor.SelectGroupCommand.Execute("Артикули");
        await editor.SaveCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(2, editor.SelectedCount);
        Assert.Equal(new long[] { 1, 2 }, Assert.Single(roles.Saved).PermissionIds.OrderBy(i => i));
    }

    [Fact]
    public async Task Backup_Restore_RequiresTwoConfirmationsAndThenClosesApplication()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Backups, Operations.Manage));
        var backups = new FakeBackups();
        var viewModel = new BackupViewModel(services.Services, backups);
        await viewModel.LoadAsync(Ct);
        viewModel.SelectedBackup = viewModel.Backups.Single();

        // Act
        services.Dialogs.ConfirmAnswers.Enqueue(true);
        services.Dialogs.ConfirmAnswers.Enqueue(false);
        await viewModel.RestoreCommand.ExecuteAsync(null);
        int restoresAfterRefusal = backups.Restored.Count;
        services.Dialogs.ConfirmAnswers.Enqueue(true);
        services.Dialogs.ConfirmAnswers.Enqueue(true);
        await viewModel.RestoreCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(0, restoresAfterRefusal);
        Assert.Single(backups.Restored);
        Assert.Equal(1, services.Windows.ShutdownCount);
        Assert.Contains("ВНИМАНИЕ", services.Dialogs.Confirmations[0], System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task Backup_SaveSettings_InvalidNumberShowsWarningAndSavesNothing()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Backups, Operations.Manage));
        var backups = new FakeBackups();
        var viewModel = new BackupViewModel(services.Services, backups);
        await viewModel.LoadAsync(Ct);
        services.Dialogs.FolderToSelect = @"D:\Архиви";

        // Act
        viewModel.BrowseFolderCommand.Execute(null);
        viewModel.KeepCount = "много";
        await viewModel.SaveSettingsCommand.ExecuteAsync(null);
        viewModel.KeepCount = "5";
        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        // Assert
        Assert.Single(services.Dialogs.Warnings);
        Assert.Equal(@"D:\Архиви", backups.SavedSettings?.Folder);
        Assert.Equal(5, backups.SavedSettings?.KeepCount);
    }

    [Fact]
    public void MenuItem_AvailableOnlyWithAnyOfItsPermissions()
    {
        // Arrange
        var item = new MenuItemViewModel(10, "Потребители", typeof(UsersViewModel), null, Code(Resources.Users, Operations.Manage), Code(Resources.Roles, Operations.Manage));
        UserAccess Access(params string[] codes) => new(1, "u", codes.ToHashSet(), true, new System.Collections.Generic.HashSet<long>(), false);

        // Act
        item.ApplyAccess(Access(Code(Resources.Reports, Operations.View)));
        bool withoutPermission = item.IsAvailable;
        item.ApplyAccess(Access(Code(Resources.Roles, Operations.Manage)));

        // Assert
        Assert.False(withoutPermission);
        Assert.True(item.IsAvailable);
    }

    [Fact]
    public void Converters_ProduceExpectedValues()
    {
        // Arrange
        CultureInfo culture = CultureInfo.GetCultureInfo("bg-BG");
        var nullToVisibility = new NullToVisibilityConverter();
        var inverse = new InverseBooleanConverter();
        var displayName = new DisplayNameConverter();
        var utcToLocal = new UtcToLocalConverter();
        var utc = new System.DateTime(2026, 12, 7, 10, 15, 30, System.DateTimeKind.Utc);

        // Act
        object empty = nullToVisibility.Convert(string.Empty, typeof(Visibility), null, culture);
        object inverted = nullToVisibility.Convert(null, typeof(Visibility), "Invert", culture);
        object negated = inverse.Convert(true, typeof(bool), null, culture);
        object yes = displayName.Convert(true, typeof(string), null, culture);
        object time = utcToLocal.Convert(utc, typeof(string), "dd.MM.yyyy HH:mm:ss", culture);

        // Assert
        Assert.Equal(Visibility.Collapsed, empty);
        Assert.Equal(Visibility.Visible, inverted);
        Assert.Equal(false, negated);
        Assert.Equal("Да", yes);
        Assert.Equal(utc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", culture), time);
    }

    [Fact]
    public async Task ChangePassword_MismatchedConfirmation_ShowsErrorWithoutCallingService()
    {
        // Arrange
        var services = new TestServices();
        var authentication = new FakeAuthentication();
        var viewModel = new ChangePasswordViewModel(services.Services, authentication)
        {
            CurrentPassword = "Old-Pass-1",
            NewPassword = "New-Pass-22",
            ConfirmPassword = "New-Pass-23",
        };

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        Assert.NotNull(viewModel.ErrorMessage);
        Assert.Equal(0, authentication.Changes);
    }

    [Fact]
    public async Task ResetPassword_Confirmed_CallsServiceWithTrimmedPassword()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Users, Operations.Manage));
        var users = new FakeUserAdministration();
        var viewModel = new ResetPasswordViewModel(services.Services, users) { UserId = 5, UserName = "stoyan", TemporaryPassword = "  Nova-Parola-9  " };
        services.Dialogs.ConfirmAnswers.Enqueue(true);

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal((5L, "Nova-Parola-9"), Assert.Single(users.Resets));
    }

    private sealed class FakeAuthentication : Warehouse.Application.Authentication.IAuthenticationService
    {
        public int Changes { get; private set; }

        public Task<Warehouse.Application.Authentication.SignInResult> SignInAsync(string userName, string password, CancellationToken cancellationToken = default) =>
            throw new DomainException("Не се използва.");

        public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default)
        {
            Changes++;
            return Task.CompletedTask;
        }

        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
