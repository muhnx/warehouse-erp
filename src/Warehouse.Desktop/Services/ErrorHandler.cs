using System;
using System.Globalization;
using System.Windows;
using Microsoft.Extensions.Logging;
using Warehouse.Application.Common;
using Warehouse.Domain.Common;

namespace Warehouse.Desktop.Services;

public sealed class ErrorHandler : IErrorHandler
{
    private readonly IDialogService _dialogs;
    private readonly ILogger<ErrorHandler> _logger;

    public ErrorHandler(IDialogService dialogs, ILogger<ErrorHandler> logger)
    {
        _dialogs = dialogs;
        _logger = logger;
    }

    public void Handle(Exception exception, string operation)
    {
        ArgumentNullException.ThrowIfNull(exception);

        switch (exception)
        {
            case OperationCanceledException:
                _logger.LogInformation("Операцията {Operation} е прекратена от потребителя", operation);
                return;

            case DomainException domainException:
                _logger.LogWarning("Бизнес правило при {Operation}: {Reason}", operation, domainException.Message);
                ShowOnUiThread(() => _dialogs.ShowWarning(domainException.Message));
                return;

            case AccessDeniedException denied:
                _logger.LogWarning("Отказан достъп при {Operation}: {Reason}", operation, denied.Message);
                ShowOnUiThread(() => _dialogs.ShowWarning(denied.Message));
                return;

            case ConcurrencyConflictException conflict:
                _logger.LogWarning(conflict, "Конфликт при едновременна промяна при {Operation}", operation);
                ShowOnUiThread(() => _dialogs.ShowWarning(conflict.Message));
                return;

            default:
                string errorCode = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8].ToUpperInvariant();
                _logger.LogError(exception, "Неочаквана грешка {ErrorCode} при {Operation}", errorCode, operation);
                ShowOnUiThread(() => _dialogs.ShowError(
                    $"Възникна неочаквана грешка при „{operation}“.\n\nКод на грешката: {errorCode}\nТехническите подробности са записани в дневника на приложението."));
                return;
        }
    }

    private static void ShowOnUiThread(Action show)
    {
        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            show();
        }
        else
        {
            dispatcher.Invoke(show);
        }
    }
}
