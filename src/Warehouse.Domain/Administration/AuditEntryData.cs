using System;

namespace Warehouse.Domain.Administration;

/// <summary>Данни за нов запис в журнала.</summary>
public sealed record AuditEntryData
{
    public required DateTime OccurredAtUtc { get; init; }

    public long? UserId { get; init; }

    public required string UserName { get; init; }

    public required string MachineName { get; init; }

    public Guid? SessionId { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public string? EntityId { get; init; }

    public string? OldValuesJson { get; init; }

    public string? NewValuesJson { get; init; }

    public string? Reason { get; init; }
}
