using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Warehouse.Application.Catalog;
using Warehouse.Application.Common;
using Warehouse.Application.Partners;
using Warehouse.Application.Reports;
using Warehouse.Desktop.Presentation;
using Warehouse.Desktop.Tests.Fakes;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Desktop.Views.Catalog;
using Xunit;
using static Warehouse.Domain.Security.PermissionCatalog;

namespace Warehouse.Desktop.Tests;

/// <summary>
/// Количеството на артикулите на екраните. Дефект: „Артикули“, картата на артикула и изборът на артикул
/// не показваха колко е наличното количество.
/// </summary>
public sealed class ProductStockViewTests
{
    private static readonly ProductListItemDto Item =
        new(1, "ART-00001", "Мишка", null, "бр", null, null, null, null, 13m, 11m, 12m, true, 1);

    private static readonly string[] ResourceDictionaries = { "Themes/Light.xaml", "Themes/Styles.xaml", "Views/ViewTemplates.xaml" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Views_ShowStockQuantity()
    {
        // Arrange
        var services = new TestServices(Code(Resources.Products, Operations.View), Code(Resources.Reports, Operations.View));
        IProductService products = Products();
        ICatalogReferenceService references = References();
        var list = new ProductListViewModel(services.Services, products, references, NotUsed<ProductEditorViewModel>,
            NotUsed<ViewModels.Import.ImportViewModel>, NotUsed<ViewModels.Labels.LabelPrintViewModel>);
        var picker = new ProductPickerViewModel(services.Services, products);
        var editor = new ProductEditorViewModel(services.Services, products, references, Partners()) { ProductId = 1 };
        await list.LoadAsync(Ct);
        await picker.LoadAsync(Ct);
        await editor.LoadAsync(Ct);

        // Act
        IReadOnlyList<string> listTexts = Array.Empty<string>();
        IReadOnlyList<string> pickerTexts = Array.Empty<string>();
        IReadOnlyList<string> editorTexts = Array.Empty<string>();
        RunOnStaThread(() =>
        {
            // Ресурсите от App.xaml, но без самия клас App: неговият OnStartup отваря истинската база.
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string dictionary in ResourceDictionaries)
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/WarehouseErp;component/" + dictionary, UriKind.Relative) });
            }

            listTexts = Render(new ProductListView { DataContext = list });
            pickerTexts = Render(new ProductPickerView { DataContext = picker });
            editorTexts = Render(new ProductEditorView { DataContext = editor });
        });

        // Assert
        Assert.Contains("Наличност", listTexts);
        Assert.Contains("Свободно", listTexts);
        Assert.Contains("13", listTexts);
        Assert.Contains("11", listTexts);
        Assert.DoesNotContain("Минимум", listTexts);
        Assert.Contains("11", pickerTexts);
        Assert.Contains("13 бр (свободно: 11)", editorTexts);
    }

    [Theory]
    [InlineData(11, 12, true, true)]
    [InlineData(12, 12, true, false)]
    [InlineData(0, 0, true, false)]
    [InlineData(0, 5, false, false)]
    public void IsBelowMinimum_ComparesAvailableWithMinimum(int available, int minimum, bool isActive, bool expected)
    {
        // Act
        ProductListItemDto item = Item with { AvailableQuantity = available, MinQuantity = minimum, IsActive = isActive };

        // Assert
        Assert.Equal(expected, item.IsBelowMinimum);
    }

    [Fact]
    public void SavedColumns_WithoutLaterAddedColumn_KeepItVisibleUntilUserHidesIt()
    {
        // Arrange: избор, запазен от версия, в която колоната „Наличност“ не съществува
        string[] oldChoice = { "code" };
        ListColumn[] columns = Columns();

        // Act
        Restore(columns, oldChoice);
        bool stockVisible = columns[2].IsVisible;
        columns[2].IsVisible = false;
        IReadOnlyList<string> saved = ListColumn.CaptureVisible(columns);
        ListColumn[] reopened = Columns();
        Restore(reopened, saved);

        // Assert
        Assert.True(stockVisible);
        Assert.False(columns[1].IsVisible);
        Assert.True(reopened[0].IsVisible);
        Assert.False(reopened[2].IsVisible);
    }

    private static ListColumn[] Columns() => new[]
    {
        ListColumn.For<ProductListItemDto>("code", "Код", ReportColumnKind.Text, p => p.Code),
        ListColumn.For<ProductListItemDto>("barcode", "Баркод", ReportColumnKind.Text, p => p.PrimaryBarcode),
        ListColumn.For<ProductListItemDto>("stock", "Наличност", ReportColumnKind.Quantity, p => p.StockQuantity, addedLater: true),
    };

    private static void Restore(IEnumerable<ListColumn> columns, IReadOnlyList<string> saved)
    {
        foreach (ListColumn column in columns)
        {
            column.RestoreVisible(saved);
        }
    }

    private static T NotUsed<T>() => throw new NotSupportedException();

    private static IProductService Products() => Stub<IProductService>.Create(method => method switch
    {
        nameof(IProductService.SearchAsync) => Task.FromResult(new PagedResult<ProductListItemDto>(new[] { Item }, 1, 0, 50)),
        nameof(IProductService.GetAsync) => Task.FromResult(new ProductDetailsDto
        {
            Id = 1,
            Version = 1,
            Data = new ProductEditModel { Code = "ART-00001", Name = "Мишка", BaseUnitId = 1 },
            StockQuantity = 13m,
            AvailableQuantity = 11m,
            IsActive = true,
            HasMovements = true,
            BaseUnitDecimalPlaces = 0,
            Units = Array.Empty<ProductUnitDto>(),
            Barcodes = Array.Empty<ProductBarcodeDto>(),
            CreatedAtUtc = DateTime.UnixEpoch,
        }),
        _ => throw new NotSupportedException(method),
    });

    private static ICatalogReferenceService References() => Stub<ICatalogReferenceService>.Create(method => method switch
    {
        nameof(ICatalogReferenceService.GetCategoriesAsync) => Task.FromResult<IReadOnlyList<CategoryDto>>(Array.Empty<CategoryDto>()),
        nameof(ICatalogReferenceService.GetUnitsAsync) => Task.FromResult<IReadOnlyList<UnitOfMeasureDto>>(new[] { new UnitOfMeasureDto(1, "бр", "Брой", 0, true, true) }),
        nameof(ICatalogReferenceService.GetTaxGroupsAsync) => Task.FromResult<IReadOnlyList<TaxGroupDto>>(Array.Empty<TaxGroupDto>()),
        _ => throw new NotSupportedException(method),
    });

    private static IPartnerService Partners() => Stub<IPartnerService>.Create(
        _ => Task.FromResult(new PagedResult<PartnerListItemDto>(Array.Empty<PartnerListItemDto>(), 0, 0, 500)));

    /// <summary>Подрежда изгледа извън екрана и връща всички показани текстове.</summary>
    private static List<string> Render(FrameworkElement view)
    {
        var size = new Size(1500, 800);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        view.UpdateLayout();
        return Descendants(view).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text).ToList();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

/// <summary>Заместител на услуга, от която тестът използва само няколко метода: отговорът се избира по името на метода.</summary>
public class Stub<T> : DispatchProxy
    where T : class
{
    private Func<string, object> _answer = _ => throw new NotSupportedException();

    internal static T Create(Func<string, object> answer)
    {
        T proxy = Create<T, Stub<T>>();
        ((Stub<T>)(object)proxy)._answer = answer;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => _answer(targetMethod!.Name);
}
