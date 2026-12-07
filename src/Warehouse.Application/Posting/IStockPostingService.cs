using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Posting;

/// <summary>
/// Единственият път, по който се променя наличността: приключване на документ в една транзакция (правила П01–П11).
/// </summary>
public interface IStockPostingService
{
    /// <summary>
    /// Приключва документа. Чернова се потвърждава автоматично, ако потребителят има право да я редактира.
    /// Връща номера на документа.
    /// </summary>
    Task<string> PostAsync(long documentId, long expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Създава и приключва сторниращ документ с огледални движения. Връща идентификатора на сторниращия документ.</summary>
    Task<long> ReverseAsync(long documentId, long expectedVersion, string reason, CancellationToken cancellationToken = default);
}
