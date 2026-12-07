using System;

namespace Warehouse.Desktop.Services;

/// <summary>Централизирана обработка на грешки: запис в дневника и разбираемо съобщение за потребителя.</summary>
public interface IErrorHandler
{
    void Handle(Exception exception, string operation);
}
