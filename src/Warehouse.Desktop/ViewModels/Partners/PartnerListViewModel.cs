using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Partners;

/// <summary>Контрагенти: доставчици и клиенти в общ списък с филтър по роля.</summary>
public sealed partial class PartnerListViewModel : PagedListViewModel<PartnerListItemDto>
{
    private readonly IPartnerService _partners;
    private readonly Func<PartnerEditorViewModel> _editorFactory;
    private ChoiceItem<int> _selectedRole;
    private bool _includeInactive;

    public PartnerListViewModel(ViewModelServices services, IPartnerService partners, Func<PartnerEditorViewModel> editorFactory)
        : base(services)
    {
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
        set => SetProperty(ref _selectedRole, value);
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set => SetProperty(ref _includeInactive, value);
    }

    public bool CanEdit => Can(Code(Resources.Partners, Operations.Edit));

    protected override Task OnFirstLoadAsync(CancellationToken cancellationToken)
    {
        OnPropertyChanged(nameof(CanEdit));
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

    protected override long KeyOf(PartnerListItemDto item) => item.Id;

    protected override void OnSelectedItemChanged()
    {
        EditCommand.NotifyCanExecuteChanged();
        ToggleActiveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task NewAsync() => await OpenEditorAsync(null).ConfigureAwait(true);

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
