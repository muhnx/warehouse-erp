using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Warehouse.Application.Preferences;
using Warehouse.Application.Reports;
using Warehouse.Application.Security;
using Warehouse.Desktop.Services;
using Warehouse.Desktop.ViewModels;

namespace Warehouse.Desktop.Tests.Fakes;

/// <summary>Заместители на общите услуги на екраните: записват извикванията и връщат зададени отговори.</summary>
public sealed class TestServices
{
    public TestServices(params string[] permissions)
    {
        Permissions = new FakePermissions(permissions);
        Services = new ViewModelServices(Errors, Dialogs, Windows, Permissions, new FakePreferences(), new FakeExport(), new FakePrinter());
    }

    public FakeErrors Errors { get; } = new();

    public FakeDialogs Dialogs { get; } = new();

    public FakeWindows Windows { get; } = new();

    public FakePermissions Permissions { get; }

    public ViewModelServices Services { get; }
}

public sealed class FakeErrors : IErrorHandler
{
    public List<Exception> Handled { get; } = new();

    public void Handle(Exception exception, string operation) => Handled.Add(exception);
}

public sealed class FakeDialogs : IDialogService
{
    public Queue<bool> ConfirmAnswers { get; } = new();

    public List<string> Confirmations { get; } = new();

    public List<string> Informations { get; } = new();

    public List<string> Warnings { get; } = new();

    public string? FolderToSelect { get; set; }

    public void ShowInformation(string message, string title = "Информация") => Informations.Add(message);

    public void ShowWarning(string message, string title = "Внимание") => Warnings.Add(message);

    public void ShowError(string message, string title = "Грешка") => Warnings.Add(message);

    public bool Confirm(string message, string title = "Потвърждение")
    {
        Confirmations.Add(message);
        return ConfirmAnswers.Count > 0 && ConfirmAnswers.Dequeue();
    }

    public string? OpenFile(string title, string filter) => null;

    public string? SaveFile(string title, string filter, string defaultFileName) => null;

    public string? SelectFolder(string title, string? initialFolder) => FolderToSelect;
}

public sealed class FakeWindows : IWindowService
{
    public bool DialogResult { get; set; }

    /// <summary>Действие при показване на диалог (например попълване на полета, преди да „се затвори“).</summary>
    public Action<DialogViewModelBase>? OnShow { get; set; }

    public List<DialogViewModelBase> Shown { get; } = new();

    public int ShutdownCount { get; private set; }

    public bool IsMainWindowVisible { get; private set; } = true;

    public bool ShowDialog(DialogViewModelBase viewModel)
    {
        Shown.Add(viewModel);
        OnShow?.Invoke(viewModel);
        return DialogResult;
    }

    public void ShutdownApplication() => ShutdownCount++;

    public void HideMainWindow() => IsMainWindowVisible = false;

    public void ShowMainWindow() => IsMainWindowVisible = true;
}

public sealed class FakePermissions : IPermissionService
{
    private readonly UserAccess _access;

    public FakePermissions(IEnumerable<string> permissions)
    {
        _access = new UserAccess(1, "admin", new HashSet<string>(permissions, StringComparer.Ordinal), true, new HashSet<long>(), false);
    }

    public Task<UserAccess> GetAccessAsync(CancellationToken cancellationToken = default) => Task.FromResult(_access);

    public Task<UserAccess> EnsureAsync(string permissionCode, CancellationToken cancellationToken = default) =>
        _access.Has(permissionCode) ? Task.FromResult(_access) : throw new Warehouse.Application.Common.AccessDeniedException();

    public Task EnsureWarehouseAsync(long warehouseId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public void Invalidate()
    {
        // Правата в теста са постоянни.
    }
}

internal sealed class FakePreferences : IUserPreferenceService
{
    public Task<ViewPreferences> GetAsync(string viewKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(ViewPreferences.Empty);

    public Task SaveFilterAsync(string viewKey, SavedFilter filter, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DeleteFilterAsync(string viewKey, string name, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SaveVisibleColumnsAsync(string viewKey, IReadOnlyList<string>? columns, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class FakeExport : IExportService
{
    public Task ExportAsync(ReportView view, ExportFormat format, Stream output, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class FakePrinter : IReportPrinter
{
    public bool Print(ReportView view) => true;
}
