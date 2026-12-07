using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Warehousing;
using Warehouse.Desktop.Services;
using WarehouseEntity = Warehouse.Domain.Warehousing.Warehouse;

namespace Warehouse.Desktop.ViewModels.Warehousing;

/// <summary>Форма за склад: код, наименование, адрес и отговорно лице.</summary>
public sealed partial class WarehouseEditorViewModel : DialogViewModelBase
{
    private readonly IWarehouseService _warehouses;
    private long? _warehouseId;
    private long _version;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string? _address;
    private string? _responsiblePerson;

    public WarehouseEditorViewModel(ViewModelServices services, IWarehouseService warehouses)
        : base(services)
    {
        _warehouses = warehouses;
        Validate();
    }

    public override string Title => _warehouseId is null ? "Нов склад" : $"Склад {Code}";

    public override double PreferredWidth => 560;

    public override double PreferredHeight => 400;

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

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                Validate();
            }
        }
    }

    public string? Address
    {
        get => _address;
        set => SetProperty(ref _address, value);
    }

    public string? ResponsiblePerson
    {
        get => _responsiblePerson;
        set => SetProperty(ref _responsiblePerson, value);
    }

    public void Edit(WarehouseDto warehouse)
    {
        System.ArgumentNullException.ThrowIfNull(warehouse);
        _warehouseId = warehouse.Id;
        _version = warehouse.Version;
        Code = warehouse.Code;
        Name = warehouse.Name;
        Address = warehouse.Address;
        ResponsiblePerson = warehouse.ResponsiblePerson;
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Validate();
        if (HasErrors)
        {
            Services.Dialogs.ShowWarning(FirstError ?? "Проверете въведените данни.");
            return;
        }

        var model = new WarehouseEditModel(Code.Trim(), Name.Trim(), string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
            string.IsNullOrWhiteSpace(ResponsiblePerson) ? null : ResponsiblePerson.Trim());
        bool saved = _warehouseId is long id
            ? await RunAsync(ct => _warehouses.UpdateWarehouseAsync(id, _version, model, ct), "Запис на склад").ConfigureAwait(true)
            : await RunAsync(ct => _warehouses.CreateWarehouseAsync(model, ct), "Създаване на склад").ConfigureAwait(true);
        if (saved)
        {
            Close(true);
        }
    }

    private void Validate()
    {
        Require(string.IsNullOrWhiteSpace(Code), nameof(Code), "Въведете код.");
        if (!string.IsNullOrWhiteSpace(Code))
        {
            Require(Code.Trim().Length > WarehouseEntity.MaxCodeLength, nameof(Code), $"Кодът е до {WarehouseEntity.MaxCodeLength} знака.");
        }

        Require(string.IsNullOrWhiteSpace(Name), nameof(Name), "Въведете наименование.");
    }
}
