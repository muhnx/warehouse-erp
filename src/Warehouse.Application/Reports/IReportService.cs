using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Application.Reports;

/// <summary>Справките на системата. Колоните с цени се премахват според правата на потребителя.</summary>
public interface IReportService
{
    /// <summary>Справките, до които текущият потребител има достъп, в реда на менюто.</summary>
    Task<IReadOnlyList<ReportDescriptor>> GetAvailableAsync(CancellationToken cancellationToken = default);

    Task<ReportTable> RunAsync(string reportCode, ReportParameters parameters, CancellationToken cancellationToken = default);

    /// <summary>Потребителите за филтъра на справката „Действия на потребителите“ (изисква право за преглед на журнала).</summary>
    Task<IReadOnlyList<ReportUserChoice>> GetUsersAsync(CancellationToken cancellationToken = default);
}

public sealed record ReportUserChoice(long Id, string UserName, string FullName);

/// <summary>Една справка: описание и заявка, която връща редовете.</summary>
internal interface IReportDefinition
{
    ReportDescriptor Descriptor { get; }

    Task<ReportTable> BuildAsync(ReportContext context, ReportParameters parameters, CancellationToken cancellationToken);
}
