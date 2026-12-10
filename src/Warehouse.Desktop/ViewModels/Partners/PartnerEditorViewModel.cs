using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Partners;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Partners;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Partners;

/// <summary>Форма за контрагент: тип, наименование, идентификатори, контакти, банкови данни и роля.</summary>
public sealed partial class PartnerEditorViewModel : DialogViewModelBase, ILoadable
{
    private readonly IPartnerService _partners;
    private long? _partnerId;
    private long _version;
    private string _code = string.Empty;
    private string _codePlaceholder = string.Empty;
    private ChoiceItem<PartnerType> _selectedType;
    private string _name = string.Empty;
    private string? _eik;
    private string? _vatNumber;
    private string? _address;
    private string? _city;
    private string? _contactPerson;
    private string? _phone;
    private string? _email;
    private string? _bankName;
    private string? _iban;
    private string? _bic;
    private string? _notes;
    private bool _isSupplier = true;
    private bool _isCustomer;

    public PartnerEditorViewModel(ViewModelServices services, IPartnerService partners)
        : base(services)
    {
        _partners = partners;
        Types = new List<ChoiceItem<PartnerType>>
        {
            new(PartnerType.LegalEntity, DisplayNames.Of(PartnerType.LegalEntity)),
            new(PartnerType.Individual, DisplayNames.Of(PartnerType.Individual)),
        };
        _selectedType = Types[0];
    }

    public override string Title => PartnerId is null ? "Нов контрагент" : $"Контрагент {Code}";

    public override double PreferredWidth => 820;

    public override double PreferredHeight => 620;

    public long? PartnerId
    {
        get => _partnerId;
        set
        {
            if (SetProperty(ref _partnerId, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public bool CanEdit => Can(Code(Resources.Partners, Operations.Edit));

    public IReadOnlyList<ChoiceItem<PartnerType>> Types { get; }

    public ChoiceItem<PartnerType> SelectedType
    {
        get => _selectedType;
        set
        {
            if (SetProperty(ref _selectedType, value))
            {
                OnPropertyChanged(nameof(EikLabel));
            }
        }
    }

    public string EikLabel => SelectedType.Value == PartnerType.LegalEntity ? "ЕИК:" : "ЕГН / идентификатор:";

    public string Code
    {
        get => _code;
        set => SetAndValidate(ref _code, value);
    }

    /// <summary>Сивата подсказка в празното поле „Код“, например „Автоматично: K-0007“.</summary>
    public string CodePlaceholder
    {
        get => _codePlaceholder;
        private set => SetProperty(ref _codePlaceholder, value);
    }

    public string Name
    {
        get => _name;
        set => SetAndValidate(ref _name, value);
    }

    public string? Eik
    {
        get => _eik;
        set => SetAndValidate(ref _eik, value);
    }

    public string? VatNumber
    {
        get => _vatNumber;
        set => SetProperty(ref _vatNumber, value);
    }

    public string? Address
    {
        get => _address;
        set => SetProperty(ref _address, value);
    }

    public string? City
    {
        get => _city;
        set => SetProperty(ref _city, value);
    }

    public string? ContactPerson
    {
        get => _contactPerson;
        set => SetProperty(ref _contactPerson, value);
    }

    public string? Phone
    {
        get => _phone;
        set => SetProperty(ref _phone, value);
    }

    public string? Email
    {
        get => _email;
        set => SetAndValidate(ref _email, value);
    }

    public string? BankName
    {
        get => _bankName;
        set => SetProperty(ref _bankName, value);
    }

    public string? Iban
    {
        get => _iban;
        set => SetAndValidate(ref _iban, value);
    }

    public string? Bic
    {
        get => _bic;
        set => SetProperty(ref _bic, value);
    }

    public string? Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public bool IsSupplier
    {
        get => _isSupplier;
        set => SetAndValidate(ref _isSupplier, value);
    }

    public bool IsCustomer
    {
        get => _isCustomer;
        set => SetAndValidate(ref _isCustomer, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(CanEdit));
        if (PartnerId is long id)
        {
            PartnerDetailsDto details = await _partners.GetAsync(id, cancellationToken).ConfigureAwait(true);
            PartnerEditModel data = details.Data;
            _version = details.Version;
            Code = data.Code;
            SelectedType = Types.First(t => t.Value == data.Type);
            Name = data.Name;
            Eik = data.Eik;
            VatNumber = data.VatNumber;
            Address = data.Address;
            City = data.City;
            ContactPerson = data.ContactPerson;
            Phone = data.Phone;
            Email = data.Email;
            BankName = data.BankName;
            Iban = data.Iban;
            Bic = data.Bic;
            Notes = data.Notes;
            IsSupplier = data.IsSupplier;
            IsCustomer = data.IsCustomer;
            OnPropertyChanged(nameof(Title));
        }
        else
        {
            string nextCode = await _partners.SuggestCodeAsync(cancellationToken).ConfigureAwait(true);
            CodePlaceholder = $"Автоматично: {nextCode}";
        }

        Validate();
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

        var model = new PartnerEditModel
        {
            Code = Code.Trim(),
            Type = SelectedType.Value,
            Name = Name.Trim(),
            Eik = Blank(Eik),
            VatNumber = Blank(VatNumber),
            Address = Blank(Address),
            City = Blank(City),
            ContactPerson = Blank(ContactPerson),
            Phone = Blank(Phone),
            Email = Blank(Email),
            BankName = Blank(BankName),
            Iban = Blank(Iban)?.Replace(" ", string.Empty, System.StringComparison.Ordinal),
            Bic = Blank(Bic),
            Notes = Blank(Notes),
            IsSupplier = IsSupplier,
            IsCustomer = IsCustomer,
        };

        bool saved = PartnerId is long id
            ? await RunAsync(ct => _partners.UpdateAsync(id, _version, model, ct), "Запис на контрагент").ConfigureAwait(true)
            : await RunAsync(ct => _partners.CreateAsync(model, ct), "Създаване на контрагент").ConfigureAwait(true);
        if (saved)
        {
            Close(true);
        }
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void Validate()
    {
        // Празен код = автоматичен код при създаване; при редакция кодът остава същият.
        Require(Code.Trim().Length > BusinessPartner.MaxCodeLength, nameof(Code), $"Кодът е до {BusinessPartner.MaxCodeLength} знака.");

        Require(string.IsNullOrWhiteSpace(Name), nameof(Name), "Въведете наименование.");
        Require(!IsSupplier && !IsCustomer, nameof(IsCustomer), "Изберете поне една роля – доставчик или клиент.");
        Require(!string.IsNullOrWhiteSpace(Eik) && !Eik.Trim().All(char.IsDigit), nameof(Eik), "Идентификаторът съдържа само цифри.");
        Require(!string.IsNullOrWhiteSpace(Email) && !Email.Contains('@', System.StringComparison.Ordinal), nameof(Email), "Невалиден адрес на електронна поща.");
        string? iban = Iban?.Replace(" ", string.Empty, System.StringComparison.Ordinal);
        Require(!string.IsNullOrEmpty(iban) && (iban.Length < 15 || iban.Length > 34 || !iban.All(char.IsLetterOrDigit)), nameof(Iban), "Невалиден IBAN.");
    }

    private void SetAndValidate<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            Validate();
            if (propertyName == nameof(Code))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }
}
