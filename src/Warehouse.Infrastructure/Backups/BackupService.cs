using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Abstractions;
using Warehouse.Application.Audit;
using Warehouse.Application.Backups;
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Domain.Administration;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Settings;
using Warehouse.Infrastructure.Persistence;
using Warehouse.Infrastructure.Storage;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Infrastructure.Backups;

internal sealed class BackupService : IBackupService
{
    private const string EntityType = "Архив";

    // Архивирането и възстановяването не трябва да вървят едновременно.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly AppPaths _paths;
    private readonly IDbContextFactory<WarehouseDbContext> _contextFactory;
    private readonly IPermissionService _permissions;
    private readonly ISettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUserContext _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BackupService> _logger;

    public BackupService(
        AppPaths paths,
        IDbContextFactory<WarehouseDbContext> contextFactory,
        IPermissionService permissions,
        ISettingsService settings,
        IAuditWriter audit,
        ICurrentUserContext currentUser,
        TimeProvider timeProvider,
        ILogger<BackupService> logger)
    {
        _paths = paths;
        _contextFactory = contextFactory;
        _permissions = permissions;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<BackupSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        return await ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveSettingsAsync(BackupSettingsDto settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(settings.Folder))
        {
            EnsureWritable(settings.Folder);
        }

        await _settings.SetAsync(SettingKeys.BackupFolder, settings.Folder ?? string.Empty, cancellationToken).ConfigureAwait(false);
        await _settings.SetAsync(SettingKeys.BackupKeepCount, settings.KeepCount.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
        await _settings.SetAsync(SettingKeys.BackupOnExit, settings.OnExit ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await _settings.SetAsync(SettingKeys.BackupIntervalHours, settings.IntervalHours.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BackupItemDto>> GetBackupsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        BackupSettingsDto settings = await ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        await using WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        List<BackupHistory> history = await context.BackupHistory.AsNoTracking().OrderByDescending(b => b.CreatedAtUtc)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<long, string> users = await context.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken).ConfigureAwait(false);

        var items = history
            .Select(h => new BackupItemDto(h.Id, h.FilePath, h.CreatedAtUtc, h.FileSizeBytes, h.Kind, h.IntegrityOk, File.Exists(h.FilePath),
                h.UserId is long id ? users.GetValueOrDefault(id) : null))
            .ToList();

        // Архиви в папките, които не са в историята (напр. след възстановяване от по-стар архив или копирани ръчно).
        var known = new HashSet<string>(history.Select(h => Path.GetFullPath(h.FilePath)), StringComparer.OrdinalIgnoreCase);
        foreach (string folder in new[] { settings.EffectiveFolder, _paths.BackupsFolder }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(folder, "*.db"))
            {
                string full = Path.GetFullPath(file);
                if (known.Add(full))
                {
                    var info = new FileInfo(full);
                    items.Add(new BackupItemDto(null, full, info.LastWriteTimeUtc, info.Length, GuessKind(info.Name), null, true, null));
                }
            }
        }

        return items.OrderByDescending(i => i.CreatedAtUtc).ToList();
    }

    public async Task<BackupItemDto> CreateBackupAsync(CancellationToken cancellationToken = default)
    {
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        return await CreateCoreAsync(BackupKind.Manual, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BackupItemDto?> CreateOnExitBackupAsync(CancellationToken cancellationToken = default)
    {
        BackupSettingsDto settings = await ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        return settings.OnExit ? await CreateCoreAsync(BackupKind.Automatic, cancellationToken).ConfigureAwait(false) : null;
    }

    public async Task<BackupItemDto?> RunScheduledBackupAsync(CancellationToken cancellationToken = default)
    {
        BackupSettingsDto settings = await ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (settings.IntervalHours <= 0)
        {
            return null;
        }

        DateTime? last;
        await using (WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            last = await context.BackupHistory.AsNoTracking()
                .Where(b => b.Kind == BackupKind.Automatic || b.Kind == BackupKind.Manual)
                .OrderByDescending(b => b.CreatedAtUtc)
                .Select(b => (DateTime?)b.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        if (last is DateTime previous && nowUtc - previous < TimeSpan.FromHours(settings.IntervalHours))
        {
            return null;
        }

        return await CreateCoreAsync(BackupKind.Automatic, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BackupVerificationDto> VerifyAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        if (!File.Exists(filePath))
        {
            return new BackupVerificationDto(false, "Файлът на архива не съществува.");
        }

        IReadOnlyList<string> problems = await SqliteMaintenance.CheckIntegrityAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            return new BackupVerificationDto(false, "Архивът е повреден: " + string.Join("; ", problems.Take(5)));
        }

        string? structureError = await CheckStructureAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (structureError is not null)
        {
            return new BackupVerificationDto(false, structureError);
        }

        string full = Path.GetFullPath(filePath);
        await using WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        string? expected = (await context.BackupHistory.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(b => string.Equals(Path.GetFullPath(b.FilePath), full, StringComparison.OrdinalIgnoreCase))
            .Select(b => b.Sha256)
            .FirstOrDefault();
        if (expected is null)
        {
            return new BackupVerificationDto(true, "Архивът е цял (PRAGMA integrity_check). Няма записана контролна сума, с която да се сравни.");
        }

        string actual = await ComputeSha256Async(full, cancellationToken).ConfigureAwait(false);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            ? new BackupVerificationDto(true, "Архивът е цял, а контролната сума SHA-256 съвпада със записаната при създаването му.")
            : new BackupVerificationDto(false, "Файлът е променен след създаването на архива: контролната сума SHA-256 не съвпада.");
    }

    public async Task<RestoreResultDto> RestoreAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        UserAccess access = await EnsureManageAsync(cancellationToken).ConfigureAwait(false);
        string source = Path.GetFullPath(filePath);
        if (string.Equals(source, Path.GetFullPath(_paths.DatabasePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Изберете архив, а не работната база данни.");
        }

        BackupVerificationDto verification = await VerifyAsync(source, cancellationToken).ConfigureAwait(false);
        if (!verification.IsValid)
        {
            throw new DomainException("Архивът не може да бъде възстановен. " + verification.Message);
        }

        // 1. Защитен архив на текущата база.
        BackupItemDto protective = await CreateCoreAsync(BackupKind.Protective, cancellationToken).ConfigureAwait(false);

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // 2. Затварят се всички връзки от пула и съдържанието на архива се копира в работната база чрез Online Backup API.
            SqliteConnection.ClearAllPools();
            var archive = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            var live = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _paths.DatabasePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            await using (archive.ConfigureAwait(false))
            await using (live.ConfigureAwait(false))
            {
                await archive.OpenAsync(cancellationToken).ConfigureAwait(false);
                await live.OpenAsync(cancellationToken).ConfigureAwait(false);
                archive.BackupDatabase(live);
            }

            SqliteConnection.ClearAllPools();
        }
        finally
        {
            Gate.Release();
        }

        // 3. По-стар архив се довежда до текущата схема; после в журнала на възстановената база се записва възстановяването.
        await using (WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var history = new BackupHistory(protective.CreatedAtUtc, protective.FilePath, protective.SizeBytes,
                await ComputeSha256Async(protective.FilePath, cancellationToken).ConfigureAwait(false), BackupKind.Protective, integrityOk: true, access.UserId);
            context.BackupHistory.Add(history);
            foreach (BackupHistory restored in (await context.BackupHistory.ToListAsync(cancellationToken).ConfigureAwait(false))
                .Where(b => string.Equals(Path.GetFullPath(b.FilePath), source, StringComparison.OrdinalIgnoreCase)))
            {
                restored.MarkRestored(nowUtc);
            }

            await _audit.AddAsync(context, AuditActions.Restore, EntityType, Path.GetFileName(source),
                new { ProtectiveBackup = protective.FilePath }, new { RestoredFrom = source, RestoredAtUtc = nowUtc }, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<string> problems = await SqliteMaintenance.CheckIntegrityAsync(_paths.DatabasePath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"След възстановяването базата не премина проверката за цялост. Възстановете защитния архив {protective.FilePath}.");
        }

        _permissions.Invalidate();
        _logger.LogWarning("Базата е възстановена от {Source} от {UserName}; защитен архив: {Protective}", source, _currentUser.UserName, protective.FilePath);
        return new RestoreResultDto(source, protective.FilePath);
    }

    private async Task<BackupItemDto> CreateCoreAsync(BackupKind kind, CancellationToken cancellationToken)
    {
        BackupSettingsDto settings = await ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        string folder = settings.EffectiveFolder;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(folder);
            DateTimeOffset now = _timeProvider.GetLocalNow();
            string suffix = kind switch
            {
                BackupKind.Automatic => "auto",
                BackupKind.Protective => "before-restore",
                BackupKind.PreMigration => "pre-migration",
                _ => "manual",
            };
            string baseName = $"warehouse_{now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}_{suffix}";
            string path = Path.Combine(folder, baseName + ".db");
            for (int i = 2; File.Exists(path); i++)
            {
                path = Path.Combine(folder, $"{baseName}_{i}.db");
            }

            await SqliteMaintenance.CreateBackupAsync(_paths.DatabasePath, path, cancellationToken).ConfigureAwait(false);
            long size = new FileInfo(path).Length;
            string sha = await ComputeSha256Async(path, cancellationToken).ConfigureAwait(false);
            DateTime nowUtc = now.UtcDateTime;

            await using WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            context.BackupHistory.Add(new BackupHistory(nowUtc, path, size, sha, kind, integrityOk: true, _currentUser.UserId));
            await _audit.AddAsync(context, AuditActions.Backup, EntityType, Path.GetFileName(path),
                newValues: new { File = path, SizeBytes = size, Sha256 = sha, Kind = kind.ToString() }, cancellationToken: cancellationToken).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await PruneAsync(context, settings.KeepCount, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Създаден архив {Kind}: {Path} ({Size} байта)", kind, path, size);
            return new BackupItemDto(null, path, nowUtc, size, kind, true, true, _currentUser.UserName);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Изтрива най-старите ръчни и автоматични архиви над лимита. Защитните архиви не се изтриват автоматично.</summary>
    private async Task PruneAsync(WarehouseDbContext context, int keepCount, CancellationToken cancellationToken)
    {
        List<BackupHistory> regular = await context.BackupHistory.AsNoTracking()
            .Where(b => b.Kind == BackupKind.Manual || b.Kind == BackupKind.Automatic)
            .OrderByDescending(b => b.CreatedAtUtc).ThenByDescending(b => b.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var deleted = new List<string>();
        foreach (BackupHistory old in regular.Where(b => File.Exists(b.FilePath)).Skip(keepCount))
        {
            try
            {
                File.Delete(old.FilePath);
                deleted.Add(old.FilePath);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Старият архив {Path} не може да бъде изтрит", old.FilePath);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Няма права за изтриване на стария архив {Path}", old.FilePath);
            }
        }

        if (deleted.Count > 0)
        {
            await _audit.AddAsync(context, AuditActions.BackupDelete, EntityType, null,
                oldValues: new { Files = deleted }, reason: $"Пазят се най-много {keepCount} архива.", cancellationToken: cancellationToken).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<BackupSettingsDto> ReadSettingsAsync(CancellationToken cancellationToken)
    {
        string folder = await _settings.GetAsync(SettingKeys.BackupFolder, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        int keep = ParseInt(await _settings.GetAsync(SettingKeys.BackupKeepCount, cancellationToken).ConfigureAwait(false), 20);
        bool onExit = bool.TryParse(await _settings.GetAsync(SettingKeys.BackupOnExit, cancellationToken).ConfigureAwait(false), out bool flag) && flag;
        int interval = ParseInt(await _settings.GetAsync(SettingKeys.BackupIntervalHours, cancellationToken).ConfigureAwait(false), 0);
        return new BackupSettingsDto(folder, _paths.BackupsFolder, Math.Max(1, keep), onExit, Math.Max(0, interval));
    }

    private Task<UserAccess> EnsureManageAsync(CancellationToken cancellationToken) =>
        _permissions.EnsureAsync(Code(Resources.Backups, Operations.Manage), cancellationToken);

    /// <summary>Проверява, че архивът е база на тази система и не е от по-нова версия на програмата.</summary>
    private async Task<string?> CheckStructureAsync(string filePath, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = filePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var tables = new HashSet<string>(StringComparer.Ordinal);
            SqliteCommand command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
                SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        tables.Add(reader.GetString(0));
                    }
                }
            }

            if (!tables.Contains("__EFMigrationsHistory") || !tables.Contains("AuditLogs") || !tables.Contains("StockMovements"))
            {
                return "Файлът не е архив на складовата система.";
            }

            var applied = new List<string>();
            SqliteCommand migrations = connection.CreateCommand();
            await using (migrations.ConfigureAwait(false))
            {
                migrations.CommandText = "SELECT MigrationId FROM \"__EFMigrationsHistory\";";
                SqliteDataReader reader = await migrations.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        applied.Add(reader.GetString(0));
                    }
                }
            }

            await using WarehouseDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            if (applied.Any(m => !known.Contains(m)))
            {
                return "Архивът е създаден от по-нова версия на програмата. Обновете програмата, преди да го възстановите.";
            }
        }

        return null;
    }

    private static void EnsureWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "test");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new DomainException($"Няма права за запис в папката „{folder}“: {ex.Message}", ex);
        }
    }

    private static BackupKind? GuessKind(string fileName) =>
        fileName.Contains("_manual", StringComparison.OrdinalIgnoreCase) ? BackupKind.Manual
        : fileName.Contains("_auto", StringComparison.OrdinalIgnoreCase) ? BackupKind.Automatic
        : fileName.Contains("_before-restore", StringComparison.OrdinalIgnoreCase) ? BackupKind.Protective
        : fileName.Contains("_pre-migration", StringComparison.OrdinalIgnoreCase) ? BackupKind.PreMigration
        : null;

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : fallback;

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        FileStream stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return Convert.ToHexString(hash);
        }
    }
}
