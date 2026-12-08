using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Documents;

/// <summary>
/// Поредни номера без пропуски: номерът се взема в транзакцията, в която документът се потвърждава.
/// Ако транзакцията се отмени, отменя се и увеличението на брояча.
/// </summary>
internal static class DocumentNumberGenerator
{
    public static async Task<string> NextAsync(IWarehouseDbContext context, DocumentType type, int year, CancellationToken cancellationToken)
    {
        DocumentNumberSequence? sequence = await context.DocumentNumberSequences
            .FirstOrDefaultAsync(s => s.DocumentType == type && s.Year == year, cancellationToken)
            .ConfigureAwait(false);
        if (sequence is null)
        {
            sequence = new DocumentNumberSequence(type, year);
            context.DocumentNumberSequences.Add(sequence);
        }

        return sequence.Next();
    }
}
