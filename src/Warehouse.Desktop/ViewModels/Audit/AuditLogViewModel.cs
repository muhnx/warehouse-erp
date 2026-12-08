using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Audit;
using Warehouse.Application.Common;
using Warehouse.Application.Reports;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels.Audit;

/// <summary>Журнал на действията: филтри, подробности за записа и проверка на целостта на веригата.</summary>
public sealed partial class AuditLogViewModel : PagedListViewModel<AuditLogItemDto>
{
    private readonly IAuditLogService _audit;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private ChoiceItem<long?>? _selectedUser;
    private ChoiceItem<string?>? _selectedAction;
    private ChoiceItem<string?>? _selectedEntityType;
    private string? _verificationText;

    public AuditLogViewModel(ViewModelServices services, IAuditLogService audit)
        : base(services)
    {
        _audit = audit;
        _fromDate = DateTime.Today.AddDays(-7);
    }

    public override string Title => "Журнал";

    public ObservableCollection<ChoiceItem<long?>> UserChoices { get; } = new();

    public ObservableCollection<ChoiceItem<string?>> ActionChoices { get; } = new();

    public ObservableCollection<ChoiceItem<string?>> EntityTypeChoices { get; } = new();

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public ChoiceItem<long?>? SelectedUser
    {
        get => _selectedUser;
        set => SetProperty(ref _selectedUser, value);
    }

    public ChoiceItem<string?>? SelectedAction
    {
        get => _selectedAction;
        set => SetProperty(ref _selectedAction, value);
    }

    public ChoiceItem<string?>? SelectedEntityType
    {
        get => _selectedEntityType;
        set => SetProperty(ref _selectedEntityType, value);
    }

    /// <summary>Резултат от последната проверка на целостта.</summary>
    public string? VerificationText
    {
        get => _verificationText;
        private set => SetProperty(ref _verificationText, value);
    }

    protected override async Task OnFirstLoadAsync(CancellationToken cancellationToken)
    {
        AuditFilterOptions options = await _audit.GetFilterOptionsAsync(cancellationToken).ConfigureAwait(true);
        UserChoices.Clear();
        UserChoices.Add(new ChoiceItem<long?>(null, "Всички потребители"));
        foreach ((long id, string userName) in options.Users)
        {
            UserChoices.Add(new ChoiceItem<long?>(id, userName));
        }

        ActionChoices.Clear();
        ActionChoices.Add(new ChoiceItem<string?>(null, "Всички операции"));
        foreach (string action in options.Actions)
        {
            ActionChoices.Add(new ChoiceItem<string?>(action, action));
        }

        EntityTypeChoices.Clear();
        EntityTypeChoices.Add(new ChoiceItem<string?>(null, "Всички обекти"));
        foreach (string entityType in options.EntityTypes)
        {
            EntityTypeChoices.Add(new ChoiceItem<string?>(entityType, entityType));
        }

        SelectedUser ??= UserChoices[0];
        SelectedAction ??= ActionChoices[0];
        SelectedEntityType ??= EntityTypeChoices[0];
    }

    protected override Task<PagedResult<AuditLogItemDto>> QueryAsync(PageRequest page, CancellationToken cancellationToken) =>
        _audit.SearchAsync(
            new AuditSearch
            {
                From = FromDate is DateTime from ? DateOnly.FromDateTime(from) : null,
                To = ToDate is DateTime to ? DateOnly.FromDateTime(to) : null,
                UserId = SelectedUser?.Value,
                Action = SelectedAction?.Value,
                EntityType = SelectedEntityType?.Value,
                Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
            },
            page,
            cancellationToken);

    protected override IEnumerable<ListColumn> CreateColumns() => new[]
    {
        ListColumn.For<AuditLogItemDto>("time", "Дата и час", ReportColumnKind.DateTime, a => a.OccurredAtUtc.ToLocalTime()),
        ListColumn.For<AuditLogItemDto>("user", "Потребител", ReportColumnKind.Text, a => a.UserName, nameof(AuditLogItemDto.UserName)),
        ListColumn.For<AuditLogItemDto>("action", "Операция", ReportColumnKind.Text, a => a.Action, nameof(AuditLogItemDto.Action)),
        ListColumn.For<AuditLogItemDto>("entity", "Обект", ReportColumnKind.Text, a => a.EntityType, nameof(AuditLogItemDto.EntityType)),
        ListColumn.For<AuditLogItemDto>("id", "Идентификатор", ReportColumnKind.Text, a => a.EntityId),
        ListColumn.For<AuditLogItemDto>("reason", "Причина", ReportColumnKind.Text, a => a.Reason),
        ListColumn.For<AuditLogItemDto>("machine", "Компютър", ReportColumnKind.Text, a => a.MachineName, nameof(AuditLogItemDto.MachineName)),
        ListColumn.For<AuditLogItemDto>("changes", "Промени", ReportColumnKind.Text, a => Shorten(a.Summary), isVisible: false),
    };

    protected override void CaptureFilter(IDictionary<string, string?> values)
    {
        values["from"] = FilterValues.From(FromDate);
        values["to"] = FilterValues.From(ToDate);
        values["user"] = FilterValues.From(SelectedUser?.Value);
        values["action"] = SelectedAction?.Value;
        values["entity"] = SelectedEntityType?.Value;
    }

    protected override void RestoreFilter(IReadOnlyDictionary<string, string?> values)
    {
        FromDate = FilterValues.Date(values, "from");
        ToDate = FilterValues.Date(values, "to");
        long? user = FilterValues.Id(values, "user");
        SelectedUser = UserChoices.FirstOrDefault(u => u.Value == user) ?? UserChoices.FirstOrDefault();
        string? action = values.GetValueOrDefault("action");
        SelectedAction = ActionChoices.FirstOrDefault(a => a.Value == action) ?? ActionChoices.FirstOrDefault();
        string? entity = values.GetValueOrDefault("entity");
        SelectedEntityType = EntityTypeChoices.FirstOrDefault(e => e.Value == entity) ?? EntityTypeChoices.FirstOrDefault();
    }

    protected override string DescribeFilter()
    {
        var parts = new List<string> { base.DescribeFilter() };
        if (FromDate is DateTime from)
        {
            parts.Add("От: " + from.ToShortDateString());
        }

        if (ToDate is DateTime to)
        {
            parts.Add("До: " + to.ToShortDateString());
        }

        if (SelectedUser?.Value is not null)
        {
            parts.Add("Потребител: " + SelectedUser.Name);
        }

        if (SelectedAction?.Value is not null)
        {
            parts.Add("Операция: " + SelectedAction.Name);
        }

        if (SelectedEntityType?.Value is not null)
        {
            parts.Add("Обект: " + SelectedEntityType.Name);
        }

        return string.Join("; ", parts.Where(p => p.Length > 0));
    }

    protected override long KeyOf(AuditLogItemDto item) => item.Id;

    /// <summary>Проверява веригата от хешове: открива променени или изтрити записи.</summary>
    [RelayCommand]
    private async Task VerifyAsync()
    {
        AuditVerificationResult? result = null;
        if (await RunAsync(async ct => result = await _audit.VerifyAsync(ct).ConfigureAwait(true), "Проверка на журнала").ConfigureAwait(true)
            && result is not null)
        {
            VerificationText = result.Message;
            if (result.IsValid)
            {
                Services.Dialogs.ShowInformation(result.Message, "Проверка на журнала");
            }
            else
            {
                Services.Dialogs.ShowWarning(result.Message, "Проверка на журнала");
            }
        }
    }

    private static string? Shorten(string? text) =>
        text is null ? null : text.Length <= 300 ? text.Replace(Environment.NewLine, " ", StringComparison.Ordinal) : text[..300].Replace(Environment.NewLine, " ", StringComparison.Ordinal) + "…";
}
