using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Administration;

/// <summary>Запис за създаден архив на базата.</summary>
public sealed class BackupHistory : Entity
{
    private BackupHistory()
    {
        FilePath = string.Empty;
        Sha256 = string.Empty;
    }

    public BackupHistory(DateTime createdAtUtc, string filePath, long fileSizeBytes, string sha256, BackupKind kind, bool integrityOk, long? userId)
    {
        CreatedAtUtc = Guard.Utc(createdAtUtc, nameof(createdAtUtc));
        FilePath = Guard.Required(filePath, "Файл", 1000);
        if (fileSizeBytes <= 0)
        {
            throw new DomainException("Размерът на архива трябва да е положителен.");
        }

        FileSizeBytes = fileSizeBytes;
        Sha256 = Guard.Required(sha256, "Контролна сума", 64);
        Kind = kind;
        IntegrityOk = integrityOk;
        UserId = userId;
    }

    public DateTime CreatedAtUtc { get; private set; }

    public string FilePath { get; private set; }

    public long FileSizeBytes { get; private set; }

    public string Sha256 { get; private set; }

    public BackupKind Kind { get; private set; }

    public bool IntegrityOk { get; private set; }

    public long? UserId { get; private set; }

    public DateTime? RestoredAtUtc { get; private set; }

    public void MarkRestored(DateTime atUtc) => RestoredAtUtc = Guard.Utc(atUtc, nameof(atUtc));
}
