using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Audit;
using Warehouse.Application.Backups;
using Warehouse.Application.Common;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Tests.TestSupport;
using Xunit;

namespace Warehouse.Tests.Infrastructure;

/// <summary>Етап 7: ръчно и автоматично архивиране, лимит на архивите, проверка и възстановяване.</summary>
public sealed class BackupServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateBackup_WritesVerifiedCopyHistoryAndAudit()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();

        // Act
        BackupItemDto created = await backups.CreateBackupAsync(Ct);
        BackupVerificationDto verification = await backups.VerifyAsync(created.FilePath, Ct);

        // Assert
        Assert.True(File.Exists(created.FilePath));
        Assert.StartsWith(scenario.Host.BackupsFolder, created.FilePath, StringComparison.Ordinal);
        Assert.Matches(@"warehouse_\d{8}_\d{6}_manual\.db$", created.FilePath);
        Assert.True(verification.IsValid, verification.Message);
        Assert.Contains("SHA-256", verification.Message, StringComparison.Ordinal);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        BackupHistory history = await context.BackupHistory.SingleAsync(b => b.Kind == BackupKind.Manual, Ct);
        Assert.Equal(created.FilePath, history.FilePath);
        Assert.Equal(64, history.Sha256.Length);
        Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Backup, Ct));
        BackupItemDto listed = Assert.Single(await backups.GetBackupsAsync(Ct), b => b.Kind == BackupKind.Manual);
        Assert.True(listed.FileExists);
        Assert.Equal(User.InitialAdministratorUserName, listed.UserName);
    }

    [Fact]
    public async Task Verify_FileChangedAfterBackup_IsReported()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        BackupItemDto created = await backups.CreateBackupAsync(Ct);
        await File.AppendAllTextAsync(created.FilePath, new string('x', 4096), Ct);

        // Act
        BackupVerificationDto verification = await backups.VerifyAsync(created.FilePath, Ct);

        // Assert
        Assert.False(verification.IsValid);
    }

    [Fact]
    public async Task CreateBackup_OverKeepCount_DeletesOldestRegularBackups()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.BackupKeepCount, "2", Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        BackupItemDto first = await backups.CreateBackupAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromMinutes(1));
        BackupItemDto second = await backups.CreateBackupAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        BackupItemDto third = await backups.CreateBackupAsync(Ct);

        // Assert
        Assert.False(File.Exists(first.FilePath));
        Assert.True(File.Exists(second.FilePath));
        Assert.True(File.Exists(third.FilePath));
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        AuditLog deleted = await context.AuditLogs.SingleAsync(a => a.Action == AuditActions.BackupDelete, Ct);
        Assert.Contains(Path.GetFileName(first.FilePath), deleted.OldValuesJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_ReturnsDataToBackupState_AfterProtectiveBackup()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        await scenario.CreateProductAsync(Ct, code: "BEFORE");
        BackupItemDto backup = await backups.CreateBackupAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await scenario.CreateProductAsync(Ct, code: "AFTER");

        // Act
        RestoreResultDto result = await backups.RestoreAsync(backup.FilePath, Ct);

        // Assert
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            Assert.True(await context.Products.AnyAsync(p => p.Code == "BEFORE", Ct));
            Assert.False(await context.Products.AnyAsync(p => p.Code == "AFTER", Ct));
            Assert.True(await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Restore, Ct));
            BackupHistory protective = await context.BackupHistory.SingleAsync(b => b.Kind == BackupKind.Protective, Ct);
            Assert.Equal(result.ProtectiveBackupPath, protective.FilePath);
        }

        // Записът за самия архив е направен след моментната снимка, затова файлът се показва като открит в папката.
        BackupItemDto source = Assert.Single(await backups.GetBackupsAsync(Ct), b => b.FilePath == backup.FilePath);
        Assert.Equal(BackupKind.Manual, source.Kind);
        Assert.True(source.FileExists);

        Assert.Empty(await SqliteMaintenance.CheckIntegrityAsync(scenario.Host.DatabasePath, Ct));
        Assert.True((await scenario.Host.Get<IAuditLogService>().VerifyAsync(Ct)).IsValid);

        // Защитният архив съдържа състоянието отпреди възстановяването.
        var protectiveOptions = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlite($"Data Source={result.ProtectiveBackupPath};Mode=ReadOnly;Pooling=False").Options;
        await using var protectiveContext = new WarehouseDbContext(protectiveOptions);
        Assert.True(await protectiveContext.Products.AnyAsync(p => p.Code == "AFTER", Ct));
    }

    [Fact]
    public async Task Restore_FileThatIsNotWarehouseDatabase_IsRejectedWithoutChanges()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        string fake = Path.Combine(scenario.Host.RootFolder, "fake.db");
        await File.WriteAllTextAsync(fake, "това не е база данни", Ct);
        string empty = Path.Combine(scenario.Host.RootFolder, "empty.db");
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={empty};Pooling=False"))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Something (Id INTEGER);";
            await command.ExecuteNonQueryAsync(Ct);
        }

        // Act
        Task RestoreFake() => backups.RestoreAsync(fake, Ct);
        Task RestoreForeign() => backups.RestoreAsync(empty, Ct);
        Task RestoreLive() => backups.RestoreAsync(scenario.Host.DatabasePath, Ct);

        // Assert
        await Assert.ThrowsAnyAsync<Exception>(RestoreFake);
        await Assert.ThrowsAsync<DomainException>(RestoreForeign);
        await Assert.ThrowsAsync<DomainException>(RestoreLive);
        await using WarehouseDbContext context = await scenario.OpenContextAsync(Ct);
        Assert.False(await context.BackupHistory.AnyAsync(b => b.Kind == BackupKind.Protective, Ct));
    }

    [Fact]
    public async Task ScheduledAndOnExitBackups_FollowSettings()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        await scenario.SetSettingAsync(SettingKeys.BackupOnExit, "false", Ct);

        // Act
        BackupItemDto? disabledSchedule = await backups.RunScheduledBackupAsync(Ct);
        BackupItemDto? disabledExit = await backups.CreateOnExitBackupAsync(Ct);
        await scenario.SetSettingAsync(SettingKeys.BackupIntervalHours, "24", Ct);
        await scenario.SetSettingAsync(SettingKeys.BackupOnExit, "true", Ct);
        BackupItemDto? firstScheduled = await backups.RunScheduledBackupAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromHours(2));
        BackupItemDto? tooEarly = await backups.RunScheduledBackupAsync(Ct);
        scenario.Host.Clock.Advance(TimeSpan.FromHours(23));
        BackupItemDto? due = await backups.RunScheduledBackupAsync(Ct);
        BackupItemDto? onExit = await backups.CreateOnExitBackupAsync(Ct);

        // Assert
        Assert.Null(disabledSchedule);
        Assert.Null(disabledExit);
        Assert.Equal(BackupKind.Automatic, firstScheduled?.Kind);
        Assert.Null(tooEarly);
        Assert.NotNull(due);
        Assert.NotNull(onExit);
        Assert.Contains("_auto", onExit.FilePath, StringComparison.Ordinal);
        Assert.NotEqual(due.FilePath, onExit.FilePath);
    }

    [Fact]
    public async Task SaveSettings_CustomFolder_IsUsedAndExternalFilesAreListed()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        IBackupService backups = scenario.Host.Get<IBackupService>();
        string folder = Path.Combine(scenario.Host.RootFolder, "Custom backups");
        BackupSettingsDto current = await backups.GetSettingsAsync(Ct);

        // Act
        await backups.SaveSettingsAsync(current with { Folder = folder, KeepCount = 5, IntervalHours = 12 }, Ct);
        BackupItemDto created = await backups.CreateBackupAsync(Ct);
        string copied = Path.Combine(folder, "copied-by-hand.db");
        File.Copy(created.FilePath, copied);
        BackupSettingsDto saved = await backups.GetSettingsAsync(Ct);

        // Assert
        Assert.Equal(folder, saved.Folder);
        Assert.Equal(5, saved.KeepCount);
        Assert.Equal(12, saved.IntervalHours);
        Assert.StartsWith(folder, created.FilePath, StringComparison.Ordinal);
        BackupItemDto external = Assert.Single(await backups.GetBackupsAsync(Ct), b => b.FilePath == copied);
        Assert.Null(external.Id);
        Assert.Null(external.Kind);
    }

    [Fact]
    public async Task ManualBackupAndRestore_WithoutPermission_AreDenied()
    {
        // Arrange
        await using StockScenario scenario = await StockScenario.CreateAsync(Ct);
        long viewerId;
        await using (WarehouseDbContext context = await scenario.OpenContextAsync(Ct))
        {
            long viewerRole = await context.Roles.Where(r => r.Name == SystemRoles.Viewer).Select(r => r.Id).SingleAsync(Ct);
            var user = new User("viewer", "Наблюдател", scenario.Host.Get<Warehouse.Application.Abstractions.IPasswordHasher>().Hash("Viewer-Pass-2026"), mustChangePassword: false);
            user.AssignRole(viewerRole);
            context.Users.Add(user);
            await context.SaveChangesAsync(Ct);
            viewerId = user.Id;
        }

        scenario.Host.SignInAs(viewerId, "viewer");
        IBackupService backups = scenario.Host.Get<IBackupService>();

        // Act
        Task Create() => backups.CreateBackupAsync(Ct);
        Task Restore() => backups.RestoreAsync(scenario.Host.DatabasePath, Ct);
        BackupItemDto? onExit = await backups.CreateOnExitBackupAsync(Ct);

        // Assert
        await Assert.ThrowsAsync<AccessDeniedException>(Create);
        await Assert.ThrowsAsync<AccessDeniedException>(Restore);
        Assert.NotNull(onExit);
    }
}
