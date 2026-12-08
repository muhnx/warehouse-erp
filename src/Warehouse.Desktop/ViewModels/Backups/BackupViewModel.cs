using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Warehouse.Application.Backups;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;

namespace Warehouse.Desktop.ViewModels.Backups;

/// <summary>Архивиране: настройки, история, ръчен архив, проверка и възстановяване.</summary>
public sealed partial class BackupViewModel : WorkspaceViewModel, ILoadable
{
    private readonly IBackupService _backups;
    private BackupItemDto? _selectedBackup;
    private string _folder = string.Empty;
    private string _defaultFolder = string.Empty;
    private string _keepCount = string.Empty;
    private bool _onExit;
    private string _intervalHours = string.Empty;

    public BackupViewModel(ViewModelServices services, IBackupService backups)
        : base(services)
    {
        _backups = backups;
    }

    public override string Title => "Архивиране";

    public ObservableCollection<BackupItemDto> Backups { get; } = new();

    public BackupItemDto? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetProperty(ref _selectedBackup, value))
            {
                VerifyCommand.NotifyCanExecuteChanged();
                RestoreCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Избраната папка за архиви; празно – папката по подразбиране.</summary>
    public string Folder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value))
            {
                OnPropertyChanged(nameof(FolderHint));
            }
        }
    }

    public string FolderHint => string.IsNullOrWhiteSpace(Folder)
        ? $"Използва се папката по подразбиране: {_defaultFolder}"
        : $"Папка по подразбиране: {_defaultFolder}";

    public string KeepCount
    {
        get => _keepCount;
        set => SetProperty(ref _keepCount, value);
    }

    public bool OnExit
    {
        get => _onExit;
        set => SetProperty(ref _onExit, value);
    }

    public string IntervalHours
    {
        get => _intervalHours;
        set => SetProperty(ref _intervalHours, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await LoadAccessAsync(cancellationToken).ConfigureAwait(true);
        BackupSettingsDto settings = await _backups.GetSettingsAsync(cancellationToken).ConfigureAwait(true);
        _defaultFolder = settings.DefaultFolder;
        Folder = settings.Folder;
        KeepCount = settings.KeepCount.ToString(CultureInfo.CurrentCulture);
        OnExit = settings.OnExit;
        IntervalHours = settings.IntervalHours.ToString(CultureInfo.CurrentCulture);
        OnPropertyChanged(nameof(FolderHint));
        await LoadBackupsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        string? folder = Services.Dialogs.SelectFolder("Папка за архиви", string.IsNullOrWhiteSpace(Folder) ? _defaultFolder : Folder);
        if (folder is not null)
        {
            Folder = folder;
        }
    }

    [RelayCommand]
    private void UseDefaultFolder() => Folder = string.Empty;

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (!int.TryParse(KeepCount, NumberStyles.Integer, CultureInfo.CurrentCulture, out int keep)
            || !int.TryParse(IntervalHours, NumberStyles.Integer, CultureInfo.CurrentCulture, out int interval))
        {
            Services.Dialogs.ShowWarning("Въведете цели числа за броя пазени архиви и интервала в часове.");
            return;
        }

        var settings = new BackupSettingsDto(Folder.Trim(), _defaultFolder, keep, OnExit, interval);
        if (await RunAsync(ct => _backups.SaveSettingsAsync(settings, ct), "Настройки на архивирането").ConfigureAwait(true))
        {
            Services.Dialogs.ShowInformation("Настройките на архивирането са записани.");
            await RunAsync(LoadBackupsAsync, Title).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RunAsync(LoadBackupsAsync, Title).ConfigureAwait(true);

    [RelayCommand]
    private async Task CreateAsync()
    {
        BackupItemDto? created = null;
        if (await RunAsync(async ct => created = await _backups.CreateBackupAsync(ct).ConfigureAwait(true), "Създаване на архив").ConfigureAwait(true)
            && created is not null)
        {
            Services.Dialogs.ShowInformation($"Архивът е създаден и проверен.\n\n{created.FilePath}\n{created.SizeText}");
            await RunAsync(LoadBackupsAsync, Title).ConfigureAwait(true);
        }
    }

    private bool HasExistingFile() => SelectedBackup is { FileExists: true };

    [RelayCommand(CanExecute = nameof(HasExistingFile))]
    private async Task VerifyAsync()
    {
        if (SelectedBackup is not { } backup)
        {
            return;
        }

        BackupVerificationDto? result = null;
        if (await RunAsync(async ct => result = await _backups.VerifyAsync(backup.FilePath, ct).ConfigureAwait(true), "Проверка на архив").ConfigureAwait(true)
            && result is not null)
        {
            if (result.IsValid)
            {
                Services.Dialogs.ShowInformation(result.Message, "Проверка на архив");
            }
            else
            {
                Services.Dialogs.ShowWarning(result.Message, "Проверка на архив");
            }
        }
    }

    [RelayCommand(CanExecute = nameof(HasExistingFile))]
    private async Task RestoreAsync()
    {
        if (SelectedBackup is { } backup)
        {
            await RestoreFromAsync(backup.FilePath, backup.CreatedAtUtc).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RestoreFromFileAsync()
    {
        string? path = Services.Dialogs.OpenFile("Възстановяване от архив", "Архив на базата (*.db)|*.db|Всички файлове (*.*)|*.*");
        if (path is not null)
        {
            await RestoreFromAsync(path, null).ConfigureAwait(true);
        }
    }

    private async Task RestoreFromAsync(string path, DateTime? createdAtUtc)
    {
        string when = createdAtUtc is DateTime created ? created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : "неизвестна дата";
        string warning =
            "ВНИМАНИЕ! Възстановяването заменя ЦЯЛАТА текуща база данни със съдържанието на архива.\n\n" +
            $"Архив: {path}\nСъздаден: {when}\n\n" +
            "Всички документи, движения и промени след създаването на архива ще изчезнат от работната база. " +
            "Преди възстановяването автоматично се прави защитен архив на текущата база, от който можете да се върнете.\n\n" +
            "Всички други работни места трябва да са затворени. След възстановяването приложението ще се затвори и трябва да бъде стартирано отново.\n\n" +
            "Да продължа ли?";
        if (!Services.Dialogs.Confirm(warning, "Възстановяване на базата данни")
            || !Services.Dialogs.Confirm("Потвърдете отново: текущите данни ще бъдат заменени с тези от архива.", "Последно потвърждение"))
        {
            return;
        }

        RestoreResultDto? result = null;
        if (await RunAsync(async ct => result = await _backups.RestoreAsync(path, ct).ConfigureAwait(true), "Възстановяване от архив").ConfigureAwait(true)
            && result is not null)
        {
            Services.Dialogs.ShowInformation(
                $"Базата е възстановена от:\n{result.RestoredFrom}\n\nЗащитен архив на предишното състояние:\n{result.ProtectiveBackupPath}\n\n" +
                "Приложението ще се затвори. Стартирайте го отново и влезте.",
                "Възстановяване завършено");
            Services.Windows.ShutdownApplication();
        }
    }

    private async Task LoadBackupsAsync(CancellationToken cancellationToken)
    {
        string? selected = SelectedBackup?.FilePath;
        var items = await _backups.GetBackupsAsync(cancellationToken).ConfigureAwait(true);
        Backups.Clear();
        BackupItemDto? reselect = null;
        foreach (BackupItemDto item in items)
        {
            Backups.Add(item);
            if (string.Equals(item.FilePath, selected, StringComparison.OrdinalIgnoreCase))
            {
                reselect = item;
            }
        }

        SelectedBackup = reselect;
    }
}
