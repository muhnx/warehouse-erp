using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Services;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.ViewModels.Catalog;

/// <summary>Списък с артикули: търсене по код, наименование, баркод, каталожен номер и производител; филтър по категория.</summary>
public sealed partial class ProductListViewModel : PagedListViewModel<ProductListItemDto>
{
    private readonly IProductService _products;
    private readonly ICatalogReferenceService _references;
    private readonly Func<ProductEditorViewModel> _editorFactory;
    private ChoiceItem<long?>? _selectedCategory;
    private bool _includeInactive;

    public ProductListViewModel(
        ViewModelServices services,
        IProductService products,
        ICatalogReferenceService references,
        Func<ProductEditorViewModel> editorFactory)
        : base(services)
    {
        _products = products;
        _references = references;
        _editorFactory = editorFactory;
    }

    public override string Title => "Артикули";

    public ObservableCollection<ChoiceItem<long?>> Categories { get; } = new();

    public ChoiceItem<long?>? SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public bool IncludeInactive
    {
        get => _includeInactive;
        set => SetProperty(ref _includeInactive, value);
    }

    public bool CanEdit => Can(Code(Resources.Products, Operations.Edit));

    protected override async Task OnFirstLoadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<CategoryDto> categories = await _references.GetCategoriesAsync(includeInactive: false, cancellationToken).ConfigureAwait(true);
        Categories.Clear();
        Categories.Add(new ChoiceItem<long?>(null, "Всички категории"));
        foreach (CategoryDto category in CategoryTree.Flatten(categories))
        {
            Categories.Add(new ChoiceItem<long?>(category.Id, CategoryTree.IndentedName(category, categories)));
        }

        SelectedCategory = Categories[0];
        OnPropertyChanged(nameof(CanEdit));
        NewCommand.NotifyCanExecuteChanged();
    }

    protected override Task<PagedResult<ProductListItemDto>> QueryAsync(PageRequest page, CancellationToken cancellationToken) =>
        _products.SearchAsync(
            new ProductSearch
            {
                Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                CategoryId = SelectedCategory?.Value,
                IncludeInactive = IncludeInactive,
            },
            page,
            cancellationToken);

    protected override long KeyOf(ProductListItemDto item) => item.Id;

    protected override void OnSelectedItemChanged()
    {
        EditCommand.NotifyCanExecuteChanged();
        ToggleActiveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task NewAsync()
    {
        ProductEditorViewModel editor = _editorFactory();
        editor.ProductId = null;
        Services.Windows.ShowDialog(editor);
        if (editor.WasSaved)
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task EditAsync()
    {
        if (SelectedItem is null)
        {
            return;
        }

        ProductEditorViewModel editor = _editorFactory();
        editor.ProductId = SelectedItem.Id;
        Services.Windows.ShowDialog(editor);
        if (editor.WasSaved)
        {
            await ReloadAsync().ConfigureAwait(true);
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
            ? $"Да деактивирам ли артикул {item.Code} „{item.Name}“? Неактивните артикули не могат да се добавят в нови документи."
            : $"Да активирам ли отново артикул {item.Code} „{item.Name}“?";
        if (!Services.Dialogs.Confirm(question))
        {
            return;
        }

        if (await RunAsync(ct => _products.SetActiveAsync(item.Id, item.Version, !item.IsActive, ct), "Промяна на активност").ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
        }
    }
}

/// <summary>Подредба на категориите като дърво за падащи менюта.</summary>
public static class CategoryTree
{
    public static IReadOnlyList<CategoryDto> Flatten(IReadOnlyList<CategoryDto> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        var result = new List<CategoryDto>(categories.Count);
        ILookup<long?, CategoryDto> byParent = categories.ToLookup(c => c.ParentId);
        HashSet<long> ids = categories.Select(c => c.Id).ToHashSet();

        void Add(long? parentId)
        {
            foreach (CategoryDto child in byParent[parentId].OrderBy(c => c.Name, StringComparer.CurrentCulture))
            {
                result.Add(child);
                Add(child.Id);
            }
        }

        Add(null);

        // Категории с неактивен (непоказан) родител също се показват.
        foreach (CategoryDto orphan in categories.Where(c => c.ParentId is long p && !ids.Contains(p)).OrderBy(c => c.Name, StringComparer.CurrentCulture))
        {
            result.Add(orphan);
            Add(orphan.Id);
        }

        return result;
    }

    public static string IndentedName(CategoryDto category, IReadOnlyList<CategoryDto> all)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(all);
        Dictionary<long, CategoryDto> byId = all.ToDictionary(c => c.Id);
        int depth = 0;
        long? parent = category.ParentId;
        while (parent is long id && byId.TryGetValue(id, out CategoryDto? next) && depth < 10)
        {
            depth++;
            parent = next.ParentId;
        }

        return new string(' ', depth * 3) + category.Name;
    }
}
