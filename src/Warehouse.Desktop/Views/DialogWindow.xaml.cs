using System.Windows;

namespace Warehouse.Desktop.Views;

/// <summary>Общ модален прозорец. Отварянето и затварянето се управляват от WindowService.</summary>
public partial class DialogWindow : Window
{
    public DialogWindow()
    {
        InitializeComponent();
    }
}
