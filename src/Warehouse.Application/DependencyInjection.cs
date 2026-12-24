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
using Warehouse.Application.Reports;
using Warehouse.Application.Reports.Definitions;
using Warehouse.Application.Sales;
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
        services.AddSingleton<ISaleService, SaleService>();
        services.AddSingleton<IStockQueryService, StockQueryService>();
        services.AddSingleton<IInventoryService, InventoryService>();
        services.AddSingleton<IAuthenticationService, AuthenticationService>();
        services.AddSingleton<IRegistrationService, RegistrationService>();
        services.AddSingleton<IDashboardService, DashboardService>();
        services.AddSingleton<Import.IImportService, Import.ImportService>();
        services.AddSingleton<IUserAdministrationService, UserAdministrationService>();
        services.AddSingleton<IRoleService, RoleService>();
        services.AddSingleton<IAuditLogService, AuditLogService>();
        services.AddSingleton<Labels.ILabelService, Labels.LabelService>();
        AddReports(services);

        return services;
    }

    /// <summary>Справките в реда, в който се показват в екрана „Справки“.</summary>
    private static void AddReports(IServiceCollection services)
    {
        services.AddSingleton<IReportDefinition, CurrentStockReport>();
        services.AddSingleton<IReportDefinition, StockAsOfDateReport>();
        services.AddSingleton<IReportDefinition, StockByWarehouseReport>();
        services.AddSingleton<IReportDefinition, StockByLocationReport>();
        services.AddSingleton<IReportDefinition, StockByBatchReport>();
        services.AddSingleton<IReportDefinition, StockBySerialReport>();
        services.AddSingleton<IReportDefinition, WarehouseValueReport>();
        services.AddSingleton<IReportDefinition, ProductMovementsReport>();
        services.AddSingleton<IReportDefinition, StockCardReport>();
        services.AddSingleton<IReportDefinition, TurnoverSheetReport>();
        services.AddSingleton<IReportDefinition, DeliveriesReport>();
        services.AddSingleton<IReportDefinition, IssuesReport>();
        services.AddSingleton<IReportDefinition, TransfersReport>();
        services.AddSingleton<IReportDefinition, ShortagesSurplusesReport>();
        services.AddSingleton<IReportDefinition, ScrappedGoodsReport>();
        services.AddSingleton<IReportDefinition, ReservationsReport>();
        services.AddSingleton<IReportDefinition, BelowMinimumReport>();
        services.AddSingleton<IReportDefinition, DocumentRegisterReport>();
        services.AddSingleton<IReportDefinition, ProductCatalogReport>();
        services.AddSingleton<IReportDefinition, ReorderProposalReport>();
        services.AddSingleton<IReportDefinition, ExpiringBatchesReport>();
        services.AddSingleton<IReportDefinition, SlowMovingReport>();
        services.AddSingleton<IReportDefinition, SupplierReport>();
        services.AddSingleton<IReportDefinition, CustomerReport>();
        services.AddSingleton<IReportDefinition, UserActionsReport>();
        services.AddSingleton<IReportService, ReportService>();
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<Preferences.IUserPreferenceService, Preferences.UserPreferenceService>();
    }
}
