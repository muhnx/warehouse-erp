using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Warehouse.Application.Labels;

namespace Warehouse.Desktop.ViewModels.Labels;

/// <summary>Ред от списъка за печат на етикети: артикул, брой етикети, партида и срок.</summary>
public sealed class LabelItemRow : ObservableObject
{
    private int _copies;
    private string? _batchNumber;
    private DateTime? _expiryDate;

    public LabelItemRow(LabelItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ProductId = item.ProductId;
        ProductCode = item.ProductCode;
        ProductName = item.ProductName;
        _copies = item.Copies;
        _batchNumber = item.BatchNumber;
        _expiryDate = item.ExpiryDate?.ToDateTime(TimeOnly.MinValue);
    }

    public long ProductId { get; }

    public string ProductCode { get; }

    public string ProductName { get; }

    public int Copies
    {
        get => _copies;
        set => SetProperty(ref _copies, Math.Clamp(value, 1, LabelLimits.MaxCopiesPerLine));
    }

    public string? BatchNumber
    {
        get => _batchNumber;
        set => SetProperty(ref _batchNumber, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public DateTime? ExpiryDate
    {
        get => _expiryDate;
        set => SetProperty(ref _expiryDate, value);
    }

    public LabelItemRequest ToRequest() =>
        new(ProductId, Copies, BatchNumber, ExpiryDate is DateTime date ? DateOnly.FromDateTime(date) : null);
}
