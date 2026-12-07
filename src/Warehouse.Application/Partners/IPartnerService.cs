using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;

namespace Warehouse.Application.Partners;

/// <summary>Общ регистър на доставчици и клиенти.</summary>
public interface IPartnerService
{
    Task<PagedResult<PartnerListItemDto>> SearchAsync(PartnerSearch search, PageRequest page, CancellationToken cancellationToken = default);

    Task<PartnerDetailsDto> GetAsync(long partnerId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(PartnerEditModel model, CancellationToken cancellationToken = default);

    Task UpdateAsync(long partnerId, long expectedVersion, PartnerEditModel model, CancellationToken cancellationToken = default);

    Task SetActiveAsync(long partnerId, long expectedVersion, bool isActive, CancellationToken cancellationToken = default);
}
