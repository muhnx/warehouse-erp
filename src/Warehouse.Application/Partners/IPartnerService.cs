using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;

namespace Warehouse.Application.Partners;

/// <summary>Общ регистър на доставчици и клиенти.</summary>
public interface IPartnerService
{
    Task<PagedResult<PartnerListItemDto>> SearchAsync(PartnerSearch search, PageRequest page, CancellationToken cancellationToken = default);

    Task<PartnerDetailsDto> GetAsync(long partnerId, CancellationToken cancellationToken = default);

    /// <summary>Кодът, който ще получи нов контрагент, ако полето „Код“ остане празно (само за показване).</summary>
    Task<string> SuggestCodeAsync(CancellationToken cancellationToken = default);

    /// <summary>Създава контрагент. Ако кодът е празен, се генерира автоматично.</summary>
    Task<long> CreateAsync(PartnerEditModel model, CancellationToken cancellationToken = default);

    Task UpdateAsync(long partnerId, long expectedVersion, PartnerEditModel model, CancellationToken cancellationToken = default);

    Task SetActiveAsync(long partnerId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Изтрива контрагент, който не е използван в документи, партиди, резервации или като доставчик по подразбиране на артикул.
    /// Използван контрагент не може да се изтрие, за да се запази историята: той се деактивира.
    /// </summary>
    Task DeleteAsync(long partnerId, long expectedVersion, CancellationToken cancellationToken = default);
}
