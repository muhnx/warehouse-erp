using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Reports;

namespace Warehouse.Desktop.Presentation;

/// <summary>
/// Колона на списък: ключ (съвпада с <c>GridColumn.Key</c> в XAML), заглавие, вид, видимост и стойност за експорт и печат.
/// </summary>
public sealed class ListColumn : ObservableObject
{
    private readonly Func<object, object?> _value;
    private bool _isVisible;

    public ListColumn(string key, string header, ReportColumnKind kind, Func<object, object?> value, string? groupPath = null, bool isVisible = true,
        PriceSensitivity sensitivity = PriceSensitivity.None)
    {
        Key = key;
        Header = header;
        Kind = kind;
        _value = value;
        GroupPath = groupPath;
        _isVisible = isVisible;
        DefaultVisible = isVisible;
        Sensitivity = sensitivity;
    }

    public string Key { get; }

    public string Header { get; }

    public ReportColumnKind Kind { get; }

    /// <summary>Свойство на реда, по което може да се групира; null – колоната не се предлага за групиране.</summary>
    public string? GroupPath { get; }

    public bool DefaultVisible { get; }

    public PriceSensitivity Sensitivity { get; }

    /// <summary>Колона, скрита поради права (цени); не се показва и в избора на колони.</summary>
    public bool IsAllowed { get; set; } = true;

    public bool IsVisible
    {
        get => _isVisible && IsAllowed;
        set => SetProperty(ref _isVisible, value);
    }

    public object? ValueOf(object item) => _value(item);

    public static ListColumn For<TItem>(string key, string header, ReportColumnKind kind, Func<TItem, object?> value, string? groupPath = null,
        bool isVisible = true, PriceSensitivity sensitivity = PriceSensitivity.None)
        where TItem : class =>
        new(key, header, kind, item => value((TItem)item), groupPath, isVisible, sensitivity);
}
