using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels.Catalog;

/// <summary>Избор на артикул при въвеждане на ред в документ: търсене по част от код, наименование или баркод.</summary>
public sealed partial class ProductPickerViewModel : DialogViewModelBase, ILoadable
{
    private const int MaxResults = 200;
    private readonly IProductService _products;
    private string _searchText = string.Empty;
    private ProductListItemDto? _selectedProduct;
    private string _resultInfo = string.Empty;

    public ProductPickerViewModel(ViewModelServices services, IProductService products)
        : base(services)
    {
        _products = products;
    }

    public override string Title => "Избор на артикул";

    public override double PreferredWidth => 820;

    public override double PreferredHeight => 560;

    public ObservableCollection<ProductListItemDto> Products { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public ProductListItemDto? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (SetProperty(ref _selectedProduct, value))
            {
                SelectCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string ResultInfo
    {
        get => _resultInfo;
        private set => SetProperty(ref _resultInfo, value);
    }

    public Task LoadAsync(CancellationToken cancellationToken) => QueryAsync(cancellationToken);

    [RelayCommand]
    private async Task SearchAsync() => await RunAsync(QueryAsync, Title).ConfigureAwait(true);

    private bool HasSelection() => SelectedProduct is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Select() => Close(true);

    private async Task QueryAsync(CancellationToken cancellationToken)
    {
        PagedResult<ProductListItemDto> result = await _products.SearchAsync(
                new ProductSearch { Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim() },
                new PageRequest(0, MaxResults),
                cancellationToken)
            .ConfigureAwait(true);
        Products.Clear();
        foreach (ProductListItemDto product in result.Items)
        {
            Products.Add(product);
        }

        SelectedProduct = Products.Count > 0 ? Products[0] : null;
        ResultInfo = result.TotalCount > MaxResults
            ? $"Показани са първите {MaxResults} от {result.TotalCount}. Уточнете търсенето."
            : $"Намерени: {result.TotalCount}";
    }
}
