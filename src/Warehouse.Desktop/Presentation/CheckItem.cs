using CommunityToolkit.Mvvm.ComponentModel;

namespace Warehouse.Desktop.Presentation;

/// <summary>Елемент от списък с отметки (роли, складове, права).</summary>
public sealed class CheckItem : ObservableObject
{
    private bool _isChecked;

    public CheckItem(long id, string name, string? description = null, string? group = null, bool isChecked = false)
    {
        Id = id;
        Name = name;
        Description = description;
        Group = group;
        _isChecked = isChecked;
    }

    public long Id { get; }

    public string Name { get; }

    public string? Description { get; }

    /// <summary>Група за показване (например ресурсът на правото).</summary>
    public string? Group { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}
