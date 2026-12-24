using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Warehouse.Application;
using Warehouse.Application.Abstractions;
using Warehouse.Desktop.Navigation;
using Warehouse.Desktop.Services;
using Warehouse.Application.Authentication;
using Warehouse.Application.Stock;
using Warehouse.Desktop.ViewModels;
using Warehouse.Desktop.ViewModels.Catalog;
using Warehouse.Desktop.ViewModels.Documents;
using Warehouse.Desktop.ViewModels.Inventory;
using Warehouse.Desktop.ViewModels.Audit;
using Warehouse.Desktop.ViewModels.Backups;
using Warehouse.Desktop.ViewModels.Import;
using Warehouse.Desktop.ViewModels.Labels;
using Warehouse.Desktop.ViewModels.Reports;
using Warehouse.Desktop.ViewModels.Partners;
using Warehouse.Desktop.ViewModels.Sales;
using Warehouse.Desktop.ViewModels.Security;
using Warehouse.Desktop.ViewModels.Warehousing;
using Warehouse.Desktop.Views;
using Warehouse.Infrastructure;
using Warehouse.Infrastructure.Storage;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Warehouse.Desktop;

/// <summary>
/// Composition root: изгражда Generic Host, DI контейнера, логването и показва основния прозорец.
/// </summary>
public partial class App : System.Windows.Application
{
    private IHost? _host;
    private DispatcherTimer? _backupTimer;
    private bool _scheduledBackupRunning;

    /// <summary>
    /// Българската култура се задава още в конструктора, преди диспечерът на WPF да е запомнил контекста на изпълнение.
    /// Иначе операциите, поставени в опашката преди OnStartup, работят с културата на Windows (напр. en-US).
    /// </summary>
    public App()
    {
        SetBulgarianCulture();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        RegisterGlobalExceptionHandlers();

        try
        {
            _host = BuildHost(e.Args);
            await _host.StartAsync().ConfigureAwait(true);

            if (!await InitializeDatabaseAsync(_host.Services).ConfigureAwait(true))
            {
                Shutdown(0);
                return;
            }

            await _host.Services.GetRequiredService<IThemeService>().LoadSavedThemeAsync().ConfigureAwait(true);

            // Вход преди основния прозорец; без успешен вход приложението се затваря.
            LoginViewModel login = _host.Services.GetRequiredService<LoginViewModel>();
            if (!_host.Services.GetRequiredService<IWindowService>().ShowDialog(login))
            {
                Shutdown(0);
                return;
            }

            MainWindow window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();

            await _host.Services.GetRequiredService<MainViewModel>().InitializeAsync().ConfigureAwait(true);
            await RunPeriodicTasksAsync().ConfigureAwait(true);
            StartBackupSchedule();
        }
        catch (Exception ex)
        {
            ReportStartupFailure(ex);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _backupTimer?.Stop();
        BackupOnExit();
        SignOut();
        _host?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }

    /// <summary>
    /// На всеки 15 минути освобождава изтеклите резервации и проверява дали е време за автоматичен архив по график.
    /// </summary>
    private void StartBackupSchedule()
    {
        _backupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _backupTimer.Tick += OnBackupTimerTick;
        _backupTimer.Start();
    }

    private async void OnBackupTimerTick(object? sender, EventArgs e) => await RunPeriodicTasksAsync().ConfigureAwait(true);

    /// <summary>Освобождава изтеклите резервации и прави архив по график, ако е време. Грешките само се записват в дневника.</summary>
    private async Task RunPeriodicTasksAsync()
    {
        if (_scheduledBackupRunning || _host is null)
        {
            return;
        }

        _scheduledBackupRunning = true;
        ILogger? logger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("Scheduler");
        try
        {
            IStockQueryService stock = _host.Services.GetRequiredService<IStockQueryService>();
            await Task.Run(() => stock.ExpireReservationsAsync(CancellationToken.None)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Изтеклите резервации не бяха освободени");
        }

        try
        {
            Warehouse.Application.Backups.IBackupService backups = _host.Services.GetRequiredService<Warehouse.Application.Backups.IBackupService>();
            await Task.Run(() => backups.RunScheduledBackupAsync(CancellationToken.None)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Неуспешният автоматичен архив не прекъсва работата; опитва се отново при следващата проверка.
            logger?.LogError(ex, "Автоматичният архив по график не беше създаден");
        }
        finally
        {
            _scheduledBackupRunning = false;
        }
    }

    /// <summary>Автоматичен архив при затваряне, ако е включен. Изчаква най-много 2 минути.</summary>
    private void BackupOnExit()
    {
        if (_host?.Services.GetService<CurrentUserContext>() is not { UserId: not null })
        {
            return;
        }

        ILogger? logger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("Backup");
        try
        {
            Warehouse.Application.Backups.IBackupService backups = _host.Services.GetRequiredService<Warehouse.Application.Backups.IBackupService>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            if (!Task.Run(() => backups.CreateOnExitBackupAsync(timeout.Token), timeout.Token).Wait(TimeSpan.FromMinutes(2)))
            {
                logger?.LogWarning("Архивът при затваряне не завърши навреме");
            }
        }
        catch (AggregateException ex)
        {
            logger?.LogError(ex, "Архивът при затваряне не беше създаден");
        }
        catch (OperationCanceledException ex)
        {
            logger?.LogWarning(ex, "Архивът при затваряне беше прекъснат");
        }
    }

    /// <summary>Записва изхода в журнала. Изчаква най-много 3 секунди, за да не забави затварянето.</summary>
    private void SignOut()
    {
        if (_host?.Services.GetService<CurrentUserContext>() is not { UserId: not null })
        {
            return;
        }

        try
        {
            IAuthenticationService authentication = _host.Services.GetRequiredService<IAuthenticationService>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Task.Run(() => authentication.SignOutAsync(timeout.Token), timeout.Token).Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException ex)
        {
            _host.Services.GetService<ILoggerFactory>()?.CreateLogger("Shutdown").LogWarning(ex, "Изходът от системата не беше записан");
        }
        catch (OperationCanceledException ex)
        {
            _host.Services.GetService<ILoggerFactory>()?.CreateLogger("Shutdown").LogWarning(ex, "Изходът от системата не беше записан навреме");
        }
    }

    private static IHost BuildHost(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ApplicationName = "WarehouseErp",
            ContentRootPath = AppContext.BaseDirectory,
        });

        ConfigurationManager configuration = builder.Configuration;
        configuration.AddMachineSettings(MachineSettings.DefaultPath, args);

        builder.Services.AddSerilog((services, logger) =>
        {
            AppPaths paths = services.GetRequiredService<AppPaths>();
            Directory.CreateDirectory(paths.LogsFolder);

            LogEventLevel minimumLevel = Enum.TryParse(configuration["Serilog:MinimumLevel"], ignoreCase: true, out LogEventLevel parsed)
                ? parsed
                : LogEventLevel.Information;
            int retainedFiles = int.TryParse(configuration["Serilog:RetainedFileCountLimit"], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
                ? count
                : 30;

            logger
                .MinimumLevel.Is(minimumLevel)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("MachineName", Environment.MachineName)
                .WriteTo.File(
                    path: Path.Combine(paths.LogsFolder, "warehouse-.log"),
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj} {Properties:j}{NewLine}{Exception}",
                    formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: retainedFiles,
                    shared: true,
                    encoding: Encoding.UTF8);
        });

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(configuration);

        // Услуги на потребителския интерфейс
        builder.Services.AddSingleton<CurrentUserContext>();
        builder.Services.AddSingleton<ICurrentUserContext>(sp => sp.GetRequiredService<CurrentUserContext>());
        builder.Services.AddSingleton<IDialogService, MessageBoxDialogService>();
        builder.Services.AddSingleton<IErrorHandler, ErrorHandler>();
        builder.Services.AddSingleton<IThemeService, ThemeService>();
        builder.Services.AddSingleton<INavigationService, NavigationService>();
        builder.Services.AddSingleton<IWindowService, WindowService>();
        builder.Services.AddSingleton<IReportPrinter, ReportPrinter>();
        builder.Services.AddSingleton<ILabelPrinter, LabelPrinter>();
        builder.Services.AddSingleton<ViewModelServices>();

        // Основен прозорец и екрани от менюто
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainWindow>();
        builder.Services.AddTransient<HomeViewModel>();
        // Един екземпляр: започнатата продажба се пази, докато потребителят разглежда други екрани.
        builder.Services.AddSingleton<SaleViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<HelpViewModel>();
        builder.Services.AddTransient<ProductListViewModel>();
        builder.Services.AddTransient<PartnerListViewModel>();
        builder.Services.AddTransient<WarehouseListViewModel>();
        builder.Services.AddTransient<DeliveriesViewModel>();
        builder.Services.AddTransient<IssuesViewModel>();
        builder.Services.AddTransient<TransfersViewModel>();
        builder.Services.AddTransient<InventoryListViewModel>();
        builder.Services.AddTransient<ReportsViewModel>();
        builder.Services.AddTransient<UsersViewModel>();
        builder.Services.AddTransient<AuditLogViewModel>();
        builder.Services.AddTransient<BackupViewModel>();

        // Модални прозорци: създават се при всяко отваряне чрез Func<T>
        AddDialog<LoginViewModel>(builder.Services);
        AddDialog<ChangePasswordViewModel>(builder.Services);
        AddDialog<RegisterViewModel>(builder.Services);
        AddDialog<ProductEditorViewModel>(builder.Services);
        AddDialog<ProductPickerViewModel>(builder.Services);
        AddDialog<PartnerEditorViewModel>(builder.Services);
        AddDialog<WarehouseEditorViewModel>(builder.Services);
        AddDialog<LocationEditorViewModel>(builder.Services);
        AddDialog<DocumentEditorViewModel>(builder.Services);
        AddDialog<InventoryCreateViewModel>(builder.Services);
        AddDialog<InventoryEditorViewModel>(builder.Services);
        AddDialog<ImportViewModel>(builder.Services);
        AddDialog<LabelPrintViewModel>(builder.Services);
        AddDialog<UserEditorViewModel>(builder.Services);
        AddDialog<ResetPasswordViewModel>(builder.Services);
        AddDialog<RoleEditorViewModel>(builder.Services);

        return builder.Build();
    }

    private static void AddDialog<TViewModel>(IServiceCollection services)
        where TViewModel : class
    {
        services.AddTransient<TViewModel>();
        services.AddTransient<Func<TViewModel>>(sp => () => sp.GetRequiredService<TViewModel>());
    }

    /// <summary>
    /// Създава базата при първо стартиране. Неприложени миграции към съществуваща база
    /// се прилагат само след изрично потвърждение и защитен архив.
    /// </summary>
    private static async Task<bool> InitializeDatabaseAsync(IServiceProvider services)
    {
        IDatabaseInitializer initializer = services.GetRequiredService<IDatabaseInitializer>();
        IDialogService dialogs = services.GetRequiredService<IDialogService>();

        DatabaseInitializationResult result = await initializer.InitializeAsync(CancellationToken.None).ConfigureAwait(true);
        if (result.Status != DatabaseInitializationStatus.PendingMigrations)
        {
            return true;
        }

        bool confirmed = dialogs.Confirm(
            $"Базата данни изисква обновяване ({result.PendingMigrationCount} промени в структурата).\n\n" +
            "Преди обновяването ще бъде създаден защитен архив. Всички други работни места трябва да са затворени.\n\n" +
            "Да продължа ли?",
            "Обновяване на базата данни");

        if (!confirmed)
        {
            dialogs.ShowWarning("Приложението не може да работи с необновена база данни и ще бъде затворено.");
            return false;
        }

        string backupPath = await initializer.ApplyPendingMigrationsAsync(CancellationToken.None).ConfigureAwait(true);
        dialogs.ShowInformation($"Базата данни е обновена успешно.\n\nЗащитен архив: {backupPath}");
        return true;
    }

    private static void SetBulgarianCulture()
    {
        var culture = CultureInfo.GetCultureInfo("bg-BG");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        IErrorHandler? handler = _host?.Services.GetService<IErrorHandler>();
        if (handler is null)
        {
            ReportStartupFailure(e.Exception);
            return;
        }

        handler.Handle(e.Exception, "Работа с приложението");
        e.Handled = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        ILogger? logger = _host?.Services.GetService<ILoggerFactory>()?.CreateLogger("UnobservedTask");
        logger?.LogError(e.Exception, "Необработена грешка във фонова задача");
        e.SetObserved();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        ILogger? logger = _host?.Services.GetService<ILoggerFactory>()?.CreateLogger("Application");
        if (e.ExceptionObject is Exception exception)
        {
            logger?.LogCritical(exception, "Фатална грешка. Приложението ще бъде затворено: {IsTerminating}", e.IsTerminating);
        }

        Log.CloseAndFlush();
    }

    /// <summary>
    /// Грешка преди логването да е готово: записва се в резервен файл и се показва кратко съобщение.
    /// </summary>
    private void ReportStartupFailure(Exception exception)
    {
        ILogger? logger = _host?.Services.GetService<ILoggerFactory>()?.CreateLogger("Startup");
        string? fallbackFile = null;

        if (logger is not null)
        {
            logger.LogCritical(exception, "Грешка при стартиране");
        }
        else
        {
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WarehouseErp");
                Directory.CreateDirectory(folder);
                fallbackFile = Path.Combine(folder, "startup-error.log");
                File.AppendAllText(fallbackFile, $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}", Encoding.UTF8);
            }
            catch (IOException)
            {
                fallbackFile = null;
            }
            catch (UnauthorizedAccessException)
            {
                fallbackFile = null;
            }
        }

        string details = fallbackFile is null
            ? "Подробностите са записани в дневника на приложението."
            : $"Подробностите са записани във файла:\n{fallbackFile}";

        MessageBox.Show(
            $"Приложението не може да стартира.\n\n{details}",
            "Грешка при стартиране",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
