using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Security;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Application.Reports;

public enum ExportFormat
{
    Csv = 1,
    Excel = 2,
    Pdf = 3,
}

/// <summary>Разширение и филтър за диалога за запис според формата.</summary>
public static class ExportFormats
{
    public static string Extension(ExportFormat format) => format switch
    {
        ExportFormat.Csv => ".csv",
        ExportFormat.Excel => ".xlsx",
        ExportFormat.Pdf => ".pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public static string DialogFilter(ExportFormat format) => format switch
    {
        ExportFormat.Csv => "CSV файл (*.csv)|*.csv",
        ExportFormat.Excel => "Excel работна книга (*.xlsx)|*.xlsx",
        ExportFormat.Pdf => "PDF документ (*.pdf)|*.pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };
}

/// <summary>Записва подредена справка или списък във файл. Реализира се в Infrastructure (CsvHelper, ClosedXML, PDFsharp/MigraDoc).</summary>
public interface IReportExporter
{
    Task ExportAsync(ReportView view, ExportFormat format, Stream output, CancellationToken cancellationToken = default);
}

/// <summary>Експорт с проверка на правото „Експорт на справки и списъци“.</summary>
public interface IExportService
{
    Task ExportAsync(ReportView view, ExportFormat format, Stream output, CancellationToken cancellationToken = default);
}

internal sealed class ExportService : IExportService
{
    private readonly IReportExporter _exporter;
    private readonly IPermissionService _permissions;
    private readonly ILogger<ExportService> _logger;

    public ExportService(IReportExporter exporter, IPermissionService permissions, ILogger<ExportService> logger)
    {
        _exporter = exporter;
        _permissions = permissions;
        _logger = logger;
    }

    public async Task ExportAsync(ReportView view, ExportFormat format, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(output);
        await _permissions.EnsureAsync(Code(Resources.Reports, Operations.Export), cancellationToken).ConfigureAwait(false);
        await _exporter.ExportAsync(view, format, output, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Експорт „{Title}“ във формат {Format}: {Rows} реда", view.Table.Title, format, view.DataRowCount);
    }
}
