using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Warehouse.Domain.Common;

namespace Warehouse.Domain.Administration;

/// <summary>
/// Запис в журнала на действията. Само се добавя; всеки запис съдържа хеша на предишния,
/// така че подмяна или изтриване в средата на веригата се открива при проверка.
/// </summary>
public sealed class AuditLog : Entity
{
    private AuditLog()
    {
        UserName = string.Empty;
        MachineName = string.Empty;
        Action = string.Empty;
        EntityType = string.Empty;
        Hash = string.Empty;
    }

    private AuditLog(AuditEntryData data, string? previousHash)
    {
        OccurredAtUtc = Guard.Utc(data.OccurredAtUtc, nameof(data.OccurredAtUtc));
        UserId = data.UserId;
        UserName = Guard.Required(data.UserName, "Потребител", 100);
        MachineName = Guard.Required(data.MachineName, "Компютър", 100);
        SessionId = data.SessionId;
        Action = Guard.Required(data.Action, "Действие", 100);
        EntityType = Guard.Required(data.EntityType, "Обект", 100);
        EntityId = Guard.Optional(data.EntityId, "Идентификатор", 100);
        OldValuesJson = data.OldValuesJson;
        NewValuesJson = data.NewValuesJson;
        Reason = Guard.Optional(data.Reason, "Причина", 1000);
        PreviousHash = previousHash;
        Hash = ComputeHash();
    }

    public DateTime OccurredAtUtc { get; private set; }

    public long? UserId { get; private set; }

    public string UserName { get; private set; }

    public string MachineName { get; private set; }

    public Guid? SessionId { get; private set; }

    public string Action { get; private set; }

    public string EntityType { get; private set; }

    public string? EntityId { get; private set; }

    public string? OldValuesJson { get; private set; }

    public string? NewValuesJson { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Хешът на предходния запис; null само за първия запис.</summary>
    public string? PreviousHash { get; private set; }

    /// <summary>SHA-256 (шестнадесетичен запис) върху съдържанието и предходния хеш.</summary>
    public string Hash { get; private set; }

    public static AuditLog Create(AuditEntryData data, string? previousHash)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new AuditLog(data, previousHash);
    }

    /// <summary>Проверява дали съхраненият хеш отговаря на съдържанието.</summary>
    public bool HasValidHash() => string.Equals(Hash, ComputeHash(), StringComparison.Ordinal);

    private string ComputeHash()
    {
        var builder = new StringBuilder();
        Append(builder, PreviousHash);
        Append(builder, OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture));
        Append(builder, UserId?.ToString(CultureInfo.InvariantCulture));
        Append(builder, UserName);
        Append(builder, MachineName);
        Append(builder, SessionId?.ToString("D"));
        Append(builder, Action);
        Append(builder, EntityType);
        Append(builder, EntityId);
        Append(builder, OldValuesJson);
        Append(builder, NewValuesJson);
        Append(builder, Reason);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash);
    }

    private static void Append(StringBuilder builder, string? value)
    {
        // Дължината пред всяка стойност прави сериализацията еднозначна.
        builder.Append(value is null ? -1 : value.Length).Append(':').Append(value).Append('|');
    }
}
