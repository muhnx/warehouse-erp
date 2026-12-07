using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;

namespace Warehouse.Application.Documents;

/// <summary>
/// Работа с документи до приключването им: чернова, редове, потвърждаване, връщане за корекция,
/// анулиране и изтриване на чернова. Приключването и сторнирането са в IStockPostingService.
/// </summary>
public interface IDocumentService
{
    Task<PagedResult<DocumentListItemDto>> SearchAsync(DocumentSearch search, PageRequest page, CancellationToken cancellationToken = default);

    Task<DocumentDto> GetAsync(long documentId, CancellationToken cancellationToken = default);

    Task<long> CreateDraftAsync(DocumentHeaderModel header, CancellationToken cancellationToken = default);

    Task UpdateHeaderAsync(long documentId, long expectedVersion, DocumentHeaderModel header, CancellationToken cancellationToken = default);

    /// <summary>Добавя ред и връща номера му.</summary>
    Task<int> AddLineAsync(long documentId, long expectedVersion, DocumentLineModel line, CancellationToken cancellationToken = default);

    /// <summary>Променя количеството на ред (например при повторно сканиране на същия баркод).</summary>
    Task ChangeLineQuantityAsync(long documentId, long expectedVersion, int lineNo, decimal quantity, CancellationToken cancellationToken = default);

    Task RemoveLineAsync(long documentId, long expectedVersion, int lineNo, CancellationToken cancellationToken = default);

    /// <summary>Потвърждава и дава окончателен номер. Връща номера.</summary>
    Task<string> ConfirmAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default);

    Task ReturnToDraftAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default);

    Task CancelAsync(long documentId, long expectedVersion, string reason, CancellationToken cancellationToken = default);

    Task DeleteDraftAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default);
}
