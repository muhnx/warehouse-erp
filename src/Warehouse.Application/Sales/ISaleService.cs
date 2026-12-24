using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Sales;

/// <summary>
/// Бърза продажба: намиране на артикул с едно поле и записване на цялата продажба наведнъж.
/// Резултатът е обикновен документ „Продажба“, видим в „Изписвания“.
/// </summary>
public interface ISaleService
{
    /// <summary>Код на служебния клиент за продажби без избран клиент. Създава се автоматично при първата такава продажба.</summary>
    const string RetailCustomerCode = "DREBNO";

    /// <summary>
    /// Намира артикули за продажба от склада. Точен баркод, сериен номер или код връща само съвпадащия артикул;
    /// иначе се търси по част от наименование, код или баркод. Артикул със серийни номера се връща като отделен резултат за всеки наличен номер.
    /// </summary>
    Task<IReadOnlyList<SaleItemDto>> FindItemsAsync(string text, long warehouseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Записва продажбата с днешна дата и я приключва в една транзакция: или всичко е записано, или нищо.
    /// Без право за приключване остава чернова, която управителят приключва от „Изписвания“.
    /// </summary>
    Task<SaleResultDto> SellAsync(SaleModel sale, CancellationToken cancellationToken = default);
}
