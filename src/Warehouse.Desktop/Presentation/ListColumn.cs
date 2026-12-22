using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Reports;

namespace Warehouse.Desktop.Presentation;

/// <summary>
/// Колона на списък: ключ (съвпада с <c>GridColumn.Key</c> в XAML), заглавие, вид, видимост и стойност за експорт и печат.
/// </summary>
public sealed class ListColumn : ObservableObject
{
    private const string HiddenPrefix = "-";
    private readonly Func<object, object?> _value;
    private bool _isVisible;

    public ListColumn(string key, string header, ReportColumnKind kind, Func<object, object?> value, string? groupPath = null, bool isVisible = true,
        PriceSensitivity sensitivity = PriceSensitivity.None, bool addedLater = false)
    {
        Key = key;
        Header = header;
        Kind = kind;
        _value = value;
        GroupPath = groupPath;
        _isVisible = isVisible;
        DefaultVisible = isVisible;
        Sensitivity = sensitivity;
        AddedLater = addedLater;
    }

    public string Key { get; }

    public string Header { get; }

    public ReportColumnKind Kind { get; }

    /// <summary>Свойство на реда, по което може да се групира; null – колоната не се предлага за групиране.</summary>
    public string? GroupPath { get; }

    public bool DefaultVisible { get; }

    public PriceSensitivity Sensitivity { get; }

    /// <summary>
    /// Колона, добавена след като потребителите вече може да са запазили избор на колони. Липсата ѝ в стар избор
    /// не означава, че е скрита, затова тя остава видима, докато потребителят не я скрие изрично.
    /// </summary>
    public bool AddedLater { get; }

    /// <summary>Колона, скрита поради права (цени); не се показва и в избора на колони.</summary>
    public bool IsAllowed { get; set; } = true;

    public bool IsVisible
    {
        get => _isVisible && IsAllowed;
        set => SetProperty(ref _isVisible, value);
    }

    public object? ValueOf(object item) => _value(item);

    /// <summary>Избраните колони за запазване: ключовете на видимите и „-ключ“ за изрично скритите по-късно добавени.</summary>
    public static IReadOnlyList<string> CaptureVisible(IEnumerable<ListColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        return columns.Where(c => c.IsVisible || c.AddedLater).Select(c => c.IsVisible ? c.Key : HiddenPrefix + c.Key).ToList();
    }

    /// <summary>Възстановява видимостта от запазен избор (<see cref="CaptureVisible"/>).</summary>
    public void RestoreVisible(IReadOnlyList<string> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        IsVisible = saved.Contains(Key) || (AddedLater && !saved.Contains(HiddenPrefix + Key));
    }

    public static ListColumn For<TItem>(string key, string header, ReportColumnKind kind, Func<TItem, object?> value, string? groupPath = null,
        bool isVisible = true, PriceSensitivity sensitivity = PriceSensitivity.None, bool addedLater = false)
        where TItem : class =>
        new(key, header, kind, item => value((TItem)item), groupPath, isVisible, sensitivity, addedLater);
}
