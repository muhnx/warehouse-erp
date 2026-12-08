using System.Globalization;
using Warehouse.Domain.Common;
using Warehouse.Domain.Enums;

namespace Warehouse.Domain.Documents;

/// <summary>
/// Пореден номер по вид документ и година. Увеличава се в транзакцията на потвърждаването,
/// а конфликтът при едновременна работа се хваща от <see cref="Version"/>.
/// </summary>
public sealed class DocumentNumberSequence : IVersioned
{
    private DocumentNumberSequence()
    {
        Prefix = string.Empty;
    }

    public DocumentNumberSequence(DocumentType documentType, int year)
    {
        if (year < 2000 || year > 9999)
        {
            throw new DomainException("Годината на номерацията е невалидна.");
        }

        DocumentType = documentType;
        Year = year;
        Prefix = DocumentTypeRules.For(documentType).Prefix;
    }

    public DocumentType DocumentType { get; private set; }

    public int Year { get; private set; }

    public string Prefix { get; private set; }

    public long LastNumber { get; private set; }

    public long Version { get; private set; } = 1;

    /// <summary>Връща следващия номер във формат ПРЕФИКС-ГГГГ-000001.</summary>
    public string Next()
    {
        LastNumber++;
        return string.Create(CultureInfo.InvariantCulture, $"{Prefix}-{Year}-{LastNumber:D6}");
    }
}
