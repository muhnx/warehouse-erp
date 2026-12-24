using System;
using System.Windows.Controls;
using System.Windows.Input;

namespace Warehouse.Desktop.Views.Sales;

public partial class SaleView : UserControl
{
    public SaleView()
    {
        InitializeComponent();
    }

    /// <summary>Enter в количеството връща курсора в полето за сканиране.</summary>
    private void OnQuantityPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            SearchBox.Focus();
            e.Handled = true;
        }
    }

    /// <summary>След избор на клиент или склад скенерът отново пише в полето за търсене.</summary>
    private void OnDropDownClosed(object? sender, EventArgs e) => SearchBox.Focus();
}
