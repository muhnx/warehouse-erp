using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Warehousing;

namespace Warehouse.Desktop.ViewModels.Warehousing;

/// <summary>Ново складово място (под избраното) или смяна на наименованието на съществуващо.</summary>
public sealed partial class LocationEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IWarehouseService _warehouses;
    private long _warehouseId;
    private long? _parentId;
    private long? _locationId;
    private long _version;
    private string _code = string.Empty;
    private string _codePlaceholder = string.Empty;
    private string? _name;
    private string _parentText = string.Empty;
    private LocationLevel _level = LocationLevel.Zone;

    public LocationEditorViewModel(ViewModelServices services, IWarehouseService warehouses)
        : base(services)
    {
        _warehouses = warehouses;
    }

    public override string Title => IsRename ? "Наименование на складово място" : $"Ново място: {DisplayNames.Of(_level)}";

    public override double PreferredWidth => 500;

    public override double PreferredHeight => 370;

    public bool IsRename => _locationId is not null;

    public string ParentText
    {
        get => _parentText;
        private set => SetProperty(ref _parentText, value);
    }

    public string Code
    {
        get => _code;
        set
        {
            if (SetProperty(ref _code, value))
            {
                Validate();
            }
        }
    }

    /// <summary>Сивата подсказка в празното поле „Код“, например „Автоматично: B“ или „Автоматично: 03“.</summary>
    public string CodePlaceholder
    {
        get => _codePlaceholder;
        private set => SetProperty(ref _codePlaceholder, value);
    }

    public string? Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public void Create(long warehouseId, long? parentId, string? parentFullCode, LocationLevel level)
    {
        _warehouseId = warehouseId;
        _parentId = parentId;
        _level = level;
        ParentText = parentFullCode is null ? "(най-горно ниво – зона)" : parentFullCode;
        Validate();
        OnPropertyChanged(nameof(Title));
    }

    public void Rename(StorageLocationDto location)
    {
        System.ArgumentNullException.ThrowIfNull(location);
        _locationId = location.Id;
        _version = location.Version;
        _level = location.Level;
        _code = location.Code;
        Name = location.Name;
        ParentText = location.FullCode;
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(IsRename));
        OnPropertyChanged(nameof(Title));
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (!IsRename && _warehouseId != 0)
        {
            string nextCode = await _warehouses.SuggestLocationCodeAsync(_warehouseId, _parentId, cancellationToken).ConfigureAwait(true);
            CodePlaceholder = nextCode.Length == 0 ? string.Empty : $"Автоматично: {nextCode}";
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        string? name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim();
        if (_locationId is long id)
        {
            if (await RunAsync(ct => _warehouses.RenameLocationAsync(id, _version, name, ct), Title).ConfigureAwait(true))
            {
                Close(true);
            }

            return;
        }

        Validate();
        if (HasErrors)
        {
            Services.Dialogs.ShowWarning(FirstError ?? "Проверете въведените данни.");
            return;
        }

        if (await RunAsync(ct => _warehouses.CreateLocationAsync(_warehouseId, _parentId, Code.Trim(), name, ct), Title).ConfigureAwait(true))
        {
            Close(true);
        }
    }

    private void Validate()
    {
        // Празен код = следващият свободен код на това ниво (зони A, B…; останалите нива 01, 02…).
        Require(Code.Trim().Length > StorageLocation.MaxCodeLength, nameof(Code), $"Кодът е до {StorageLocation.MaxCodeLength} знака.");
    }
}
