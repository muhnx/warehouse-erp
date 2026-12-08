using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Backups;

/// <summary>Настройки на архивирането.</summary>
/// <param name="Folder">Избраната папка; празно – папката по подразбиране.</param>
/// <param name="DefaultFolder">Папката по подразбиране от appsettings.json.</param>
/// <param name="KeepCount">Колко ръчни и автоматични архива се пазят; по-старите се изтриват.</param>
/// <param name="OnExit">Автоматичен архив при затваряне на приложението.</param>
/// <param name="IntervalHours">Автоматичен архив на всеки N часа, докато приложението работи; 0 – изключено.</param>
public sealed record BackupSettingsDto(string Folder, string DefaultFolder, int KeepCount, bool OnExit, int IntervalHours)
{
    public string EffectiveFolder => string.IsNullOrWhiteSpace(Folder) ? DefaultFolder : Folder;
}

/// <summary>Архив от историята или открит в папката.</summary>
public sealed record BackupItemDto(
    long? Id,
    string FilePath,
    DateTime CreatedAtUtc,
    long SizeBytes,
    BackupKind? Kind,
    bool? IntegrityOk,
    bool FileExists,
    string? UserName)
{
    public string FileName => System.IO.Path.GetFileName(FilePath);

    public string KindName => Kind switch
    {
        BackupKind.Manual => "Ръчен",
        BackupKind.Automatic => "Автоматичен",
        BackupKind.Protective => "Защитен (преди възстановяване)",
        BackupKind.PreMigration => "Преди миграция",
        _ => "Външен файл",
    };

    public string SizeText => SizeBytes >= 1024 * 1024
        ? $"{SizeBytes / 1024d / 1024d:0.0} MB"
        : $"{Math.Max(1, SizeBytes / 1024)} KB";
}

/// <summary>Резултат от проверката на архив.</summary>
public sealed record BackupVerificationDto(bool IsValid, string Message);

/// <summary>Резултат от възстановяване: защитният архив на базата отпреди възстановяването.</summary>
public sealed record RestoreResultDto(string RestoredFrom, string ProtectiveBackupPath);

/// <summary>
/// Архивиране и възстановяване на базата. Копието се прави със SQLite Online Backup API, което никога не включва
/// незавършена транзакция; всеки архив се проверява с PRAGMA integrity_check и SHA-256.
/// </summary>
public interface IBackupService
{
    Task<BackupSettingsDto> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(BackupSettingsDto settings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BackupItemDto>> GetBackupsAsync(CancellationToken cancellationToken = default);

    /// <summary>Ръчен архив (изисква право „Архивиране и възстановяване“).</summary>
    Task<BackupItemDto> CreateBackupAsync(CancellationToken cancellationToken = default);

    /// <summary>Автоматичен архив при затваряне, ако е включен в настройките. Не изисква специално право.</summary>
    Task<BackupItemDto?> CreateOnExitBackupAsync(CancellationToken cancellationToken = default);

    /// <summary>Автоматичен архив по график, ако е настъпил моментът. Не изисква специално право.</summary>
    Task<BackupItemDto?> RunScheduledBackupAsync(CancellationToken cancellationToken = default);

    Task<BackupVerificationDto> VerifyAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Възстановява базата от архив след защитен архив на текущата база. След възстановяването приложението трябва да се рестартира.
    /// </summary>
    Task<RestoreResultDto> RestoreAsync(string filePath, CancellationToken cancellationToken = default);
}
