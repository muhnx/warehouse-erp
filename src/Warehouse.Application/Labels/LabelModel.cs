using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Warehouse.Application.Labels;

/// <summary>Оформление на етикета (съхранява се като JSON в шаблона).</summary>
public sealed record LabelLayout
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public bool ShowCode { get; init; } = true;

    public bool ShowName { get; init; } = true;

    public bool ShowPrice { get; init; } = true;

    public bool ShowBatch { get; init; } = true;

    public bool ShowExpiry { get; init; } = true;

    public BarcodeSymbology Barcode { get; init; } = BarcodeSymbology.Auto;

    /// <summary>Размер на шрифта на наименованието в пунктове (останалите текстове са с 80 % от него).</summary>
    public decimal FontSize { get; init; } = 9m;

    /// <summary>Колони етикети на лист A4; 0 – по един етикет на страница (принтер за етикети).</summary>
    public int SheetColumns { get; init; }

    /// <summary>Редове етикети на лист A4; 0 – по един етикет на страница.</summary>
    public int SheetRows { get; init; }

    /// <summary>Поле на листа A4 в мм.</summary>
    public decimal SheetMarginMm { get; init; } = 8m;

    public bool UsesSheet => SheetColumns > 0 && SheetRows > 0;

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static LabelLayout FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new LabelLayout();
        }

        try
        {
            return JsonSerializer.Deserialize<LabelLayout>(json, JsonOptions) ?? new LabelLayout();
        }
        catch (JsonException)
        {
            return new LabelLayout();
        }
    }
}

/// <summary>Шаблон за етикет. Id 0 е вграденият шаблон, който се използва, докато не бъде записан собствен.</summary>
public sealed record LabelTemplateDto(long Id, long Version, string Name, decimal WidthMm, decimal HeightMm, LabelLayout Layout, bool IsDefault)
{
    public string DisplayName => $"{Name} ({WidthMm:0.##}×{HeightMm:0.##} мм){(IsDefault ? " – по подразбиране" : string.Empty)}";
}

/// <summary>Данни за запис на шаблон; Id null създава нов.</summary>
public sealed record LabelTemplateModel(long? Id, long Version, string Name, decimal WidthMm, decimal HeightMm, LabelLayout Layout, bool IsDefault);

/// <summary>Артикул и брой етикети; партидата и срокът са по избор (напр. от ред на документ).</summary>
public sealed record LabelItemRequest(long ProductId, int Copies, string? BatchNumber = null, DateOnly? ExpiryDate = null);

/// <summary>Ред от списъка за печат, както се показва и редактира в прозореца за етикети.</summary>
public sealed record LabelItemDto(long ProductId, string ProductCode, string ProductName, int Copies, string? BatchNumber, DateOnly? ExpiryDate);

/// <summary>Готов за печат етикет.</summary>
public sealed record LabelData(
    string ProductCode,
    string ProductName,
    string? PriceText,
    string? BatchNumber,
    DateOnly? ExpiryDate,
    BarcodePattern? Barcode,
    string? BarcodeError);

/// <summary>Етикетите за печат и шаблонът им.</summary>
public sealed record LabelSheet(LabelTemplateDto Template, IReadOnlyList<LabelData> Labels);

/// <summary>Ограничения при печат на етикети.</summary>
public static class LabelLimits
{
    /// <summary>Най-много етикети в една заявка за печат.</summary>
    public const int MaxLabels = 5000;

    /// <summary>Най-много етикети за един ред.</summary>
    public const int MaxCopiesPerLine = 1000;
}
