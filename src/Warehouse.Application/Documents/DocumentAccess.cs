using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Common;
using Warehouse.Application.Security;
using Warehouse.Domain.Documents;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Security;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Documents;

/// <summary>Общи проверки на права за документи.</summary>
internal static class DocumentAccess
{
    /// <summary>Документи, в които цената е продажна.</summary>
    public static bool UsesSalePrice(DocumentType type) =>
        type is DocumentType.Sale or DocumentType.CustomerReturn or DocumentType.Reservation or DocumentType.ReservationRelease;

    public static bool CanSeePrices(UserAccess access, DocumentType type) =>
        access.Has(UsesSalePrice(type) ? Code(Resources.Reports, Operations.ViewSalePrice) : Code(Resources.Reports, Operations.ViewCost));

    public static async Task<UserAccess> EnsureAsync(IPermissionService permissions, DocumentType type, string operation, CancellationToken cancellationToken) =>
        await permissions.EnsureAsync(PermissionFor(type, operation), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Код на правото за операция с документ. Сторниращите документи се преглеждат с правото за преглед на корекции,
    /// защото ресурсът „Документи“ има само право за сторниране.
    /// </summary>
    public static string PermissionFor(DocumentType type, string operation) =>
        type == DocumentType.Reversal && operation == Operations.View
            ? Code(Resources.Corrections, Operations.View)
            : Code(ResourceFor(type), operation);

    public static void EnsureWarehouses(UserAccess access, StockDocument document)
    {
        if (document.SourceWarehouseId is long source && !access.CanAccessWarehouse(source))
        {
            throw new AccessDeniedException("Нямате достъп до склада източник на документа.");
        }

        if (document.TargetWarehouseId is long target && !access.CanAccessWarehouse(target))
        {
            throw new AccessDeniedException("Нямате достъп до склада получател на документа.");
        }
    }
}
