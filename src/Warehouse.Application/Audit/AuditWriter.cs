using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Administration;

namespace Warehouse.Application.Audit;

internal sealed class AuditWriter : IAuditWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    // Последният хеш, добавен в контекст, който още не е записан, за да се продължи веригата правилно.
    private readonly ConditionalWeakTable<IWarehouseDbContext, StrongBox<string?>> _pendingHashes = new();

    private readonly ICurrentUserContext _currentUser;
    private readonly TimeProvider _timeProvider;

    public AuditWriter(ICurrentUserContext currentUser, TimeProvider timeProvider)
    {
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task AddAsync(
        IWarehouseDbContext context,
        string action,
        string entityType,
        string? entityId,
        object? oldValues = null,
        object? newValues = null,
        string? reason = null,
        AuditActor? actor = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        string? previousHash;
        if (_pendingHashes.TryGetValue(context, out StrongBox<string?>? pending))
        {
            previousHash = pending.Value;
        }
        else
        {
            previousHash = await context.AuditLogs
                .OrderByDescending(a => a.Id)
                .Select(a => a.Hash)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            pending = new StrongBox<string?>(previousHash);
            _pendingHashes.Add(context, pending);
        }

        AuditLog entry = AuditLog.Create(
            new AuditEntryData
            {
                OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                UserId = actor is null ? _currentUser.UserId : actor.UserId,
                UserName = actor?.UserName ?? _currentUser.UserName ?? "(система)",
                MachineName = _currentUser.MachineName,
                SessionId = actor is null ? _currentUser.SessionId : null,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                OldValuesJson = Serialize(oldValues),
                NewValuesJson = Serialize(newValues),
                Reason = reason,
            },
            previousHash);

        context.AuditLogs.Add(entry);
        pending.Value = entry.Hash;
    }

    private static string? Serialize(object? values) =>
        values is null ? null : JsonSerializer.Serialize(values, values.GetType(), JsonOptions);
}
