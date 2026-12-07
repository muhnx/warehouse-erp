using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Warehouse.Application.Audit;
using Warehouse.Application.Authentication;
using Warehouse.Application.Catalog;
using Warehouse.Application.Dashboard;
using Warehouse.Application.Documents;
using Warehouse.Application.Inventory;
using Warehouse.Application.Partners;
using Warehouse.Application.Posting;
using Warehouse.Application.Security;
using Warehouse.Application.Settings;
using Warehouse.Application.Stock;
using Warehouse.Application.Warehousing;

namespace Warehouse.Application;

public static class DependencyInjection
{
    /// <summary>Регистрира услугите на слоя Application.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<PermissionService>();
        services.AddSingleton<IPermissionService>(sp => sp.GetRequiredService<PermissionService>());
        services.AddSingleton<IAuditWriter, AuditWriter>();
        services.AddSingleton<IProductService, ProductService>();
        services.AddSingleton<ICatalogReferenceService, CatalogReferenceService>();
        services.AddSingleton<IPartnerService, PartnerService>();
        services.AddSingleton<IWarehouseService, WarehouseService>();
        services.AddSingleton<DocumentService>();
        services.AddSingleton<IDocumentService>(sp => sp.GetRequiredService<DocumentService>());
        services.AddSingleton<StockPostingService>();
        services.AddSingleton<IStockPostingService>(sp => sp.GetRequiredService<StockPostingService>());
        services.AddSingleton<IStockQueryService, StockQueryService>();
        services.AddSingleton<IInventoryService, InventoryService>();
        services.AddSingleton<IAuthenticationService, AuthenticationService>();
        services.AddSingleton<IDashboardService, DashboardService>();

        return services;
    }
}
