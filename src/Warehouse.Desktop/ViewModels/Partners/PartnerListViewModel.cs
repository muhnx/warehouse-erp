using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Reports;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Application.Import;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.ViewModels.Import;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Partners;

/// <summary>Контрагенти: доставчици и клиенти в общ списък с филтър по роля.</summary>
public sealed partial class PartnerListViewModel : PagedListViewModel<PartnerListItemDto>
{
    private readonly Func<ImportViewModel> _importFactory;
    private readonly IPartnerService _partners;
    private readonly Func<PartnerEditorViewModel> _editorFactory;
    private ChoiceItem<int> _selectedRole;
    private bool _includeInactive;

    public PartnerListViewModel(ViewModelServices services, IPartnerService partners, Func<PartnerEditorViewModel> editorFactory, Func<ImportViewModel> importFactory)
        : base(services)
    {
        _importFactory = importFactory;
        _partners = partners;
        _editorFactory = editorFactory;
        Roles = new List<ChoiceItem<int>>
        {
            new(0, "Всички"),
            new(1, "Доставчици"),
            new(2, "Клиенти"),
        };
        _selectedRole = Roles[0];
    }

    public override string Title => "Контрагенти";

    public IReadOnlyList<ChoiceItem<int>> Roles { get; }

    public ChoiceItem<int> SelectedRole
    {
        get => _selectedRole;
        set => SetFilter(ref _selectedRole, value);
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set => SetFilter(ref _includeInactive, value);
    }

    public bool CanEdit => Can(Code(Resources.Partners, Operations.Edit));

    /// <summary>Бутонът „Импорт“ се показва само с право за импорт.</summary>
    public bool CanImport => Can(Code(Resources.Import, Operations.Run));

    protected override Task OnFirstLoadAsync(CancellationToken cancellationToken)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanImport));
        NewCommand.NotifyCanExecuteChanged();
        return Task.CompletedTask;
    }

    protected override Task<PagedResult<PartnerListItemDto>> QueryAsync(PageRequest page, CancellationToken cancellationToken) =>
        _partners.SearchAsync(
            new PartnerSearch(
                string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                SelectedRole.Value == 1 ? true : null,
                SelectedRole.Value == 2 ? true : null,
                IncludeInactive),
            page,
            cancellationToken);

    protected override IEnumerable<ListColumn> CreateColumns() => new[]
    {
        ListColumn.For<PartnerListItemDto>("code", "Код", ReportColumnKind.Text, p => p.Code),
        ListColumn.For<PartnerListItemDto>("name", "Наименование", ReportColumnKind.Text, p => p.Name),
        ListColumn.For<PartnerListItemDto>("eik", "ЕИК", ReportColumnKind.Text, p => p.Eik),
        ListColumn.For<PartnerListItemDto>("city", "Град", ReportColumnKind.Text, p => p.City, nameof(PartnerListItemDto.City)),
        ListColumn.For<PartnerListItemDto>("phone", "Телефон", ReportColumnKind.Text, p => p.Phone),
        ListColumn.For<PartnerListItemDto>("supplier", "Доставчик", ReportColumnKind.Text, p => p.IsSupplier ? "Да" : "Не", nameof(PartnerListItemDto.IsSupplier)),
        ListColumn.For<PartnerListItemDto>("customer", "Клиент", ReportColumnKind.Text, p => p.IsCustomer ? "Да" : "Не", nameof(PartnerListItemDto.IsCustomer)),
        ListColumn.For<PartnerListItemDto>("active", "Активен", ReportColumnKind.Text, p => p.IsActive ? "Да" : "Не", nameof(PartnerListItemDto.IsActive)),
    };

    protected override void CaptureFilter(IDictionary<string, string?> values)
    {
        values["role"] = SelectedRole.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        values["inactive"] = FilterValues.From(IncludeInactive);
    }

    protected override void RestoreFilter(IReadOnlyDictionary<string, string?> values)
    {
        int? role = FilterValues.Number(values, "role");
        SelectedRole = Roles.FirstOrDefault(r => r.Value == role) ?? Roles[0];
        IncludeInactive = FilterValues.Bool(values, "inactive");
    }

    protected override string DescribeFilter()
    {
        var parts = new List<string> { base.DescribeFilter(), "Роля: " + SelectedRole.Name };
        if (IncludeInactive)
        {
            parts.Add("включително неактивни");
        }

        return string.Join("; ", parts.Where(p => p.Length > 0));
    }

    protected override long KeyOf(PartnerListItemDto item) => item.Id;

    protected override void OnSelectedItemChanged()
    {
        EditCommand.NotifyCanExecuteChanged();
        ToggleActiveCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task NewAsync() => await OpenEditorAsync(null).ConfigureAwait(true);

    [RelayCommand]
    private async Task ImportAsync()
    {
        ImportViewModel import = _importFactory();
        import.InitialKind = ImportKind.Partners;
        Services.Windows.ShowDialog(import);
        if (import.WasImported)
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task EditAsync()
    {
        if (SelectedItem is not null)
        {
            await OpenEditorAsync(SelectedItem.Id).ConfigureAwait(true);
        }
    }

    private bool CanToggleActive() => SelectedItem is not null && CanEdit;

    [RelayCommand(CanExecute = nameof(CanToggleActive))]
    private async Task ToggleActiveAsync()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        string question = item.IsActive
            ? $"Да деактивирам ли контрагента „{item.Name}“? Той няма да може да се избира в нови документи."
            : $"Да активирам ли отново контрагента „{item.Name}“?";
        if (Services.Dialogs.Confirm(question)
            && await RunAsync(ct => _partners.SetActiveAsync(item.Id, item.Version, !item.IsActive, ct), "Промяна на активност").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Изтрива избрания контрагент, ако не е използван в документи, партиди, резервации или артикули.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleActive))]
    private async Task DeleteAsync()
    {
        if (SelectedItem is not { } item
            || !Services.Dialogs.Confirm($"Да изтрия ли окончателно контрагента „{item.Name}“?\n\nИзтриването е възможно само ако той не е използван в документи.", "Изтриване на контрагент"))
        {
            return;
        }

        if (await RunAsync(ct => _partners.DeleteAsync(item.Id, item.Version, ct), "Изтриване на контрагент").ConfigureAwait(true))
        {
            SelectedItem = null;
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task OpenEditorAsync(long? partnerId)
    {
        PartnerEditorViewModel editor = _editorFactory();
        editor.PartnerId = partnerId;
        if (Services.Windows.ShowDialog(editor))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }
}
