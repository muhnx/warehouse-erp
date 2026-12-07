using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Import;
using Warehouse.Desktop.Presentation;

namespace Warehouse.Desktop.ViewModels.Import;

/// <summary>Ред от съпоставянето: поле на системата и избраната колона от файла.</summary>
public sealed class ImportFieldMapping : ObservableObject
{
    private ChoiceItem<int?> _selectedColumn;

    public ImportFieldMapping(ImportField field, IReadOnlyList<ChoiceItem<int?>> columns, int? selectedIndex)
    {
        Field = field;
        Columns = columns;
        _selectedColumn = Find(columns, selectedIndex);
    }

    public ImportField Field { get; }

    public IReadOnlyList<ChoiceItem<int?>> Columns { get; }

    public ChoiceItem<int?> SelectedColumn
    {
        get => _selectedColumn;
        set => SetProperty(ref _selectedColumn, value ?? Columns[0]);
    }

    private static ChoiceItem<int?> Find(IReadOnlyList<ChoiceItem<int?>> columns, int? index)
    {
        foreach (ChoiceItem<int?> column in columns)
        {
            if (column.Value == index)
            {
                return column;
            }
        }

        return columns[0];
    }
}
