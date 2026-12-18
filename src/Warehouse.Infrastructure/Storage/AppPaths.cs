using System;
using System.IO;
using Microsoft.Extensions.Options;
using Warehouse.Infrastructure.Options;

namespace Warehouse.Infrastructure.Storage;

/// <summary>
/// Пълни пътища до папките на приложението след заместване на променливите на средата.
/// Данните никога не се записват в папката на програмата (Program Files).
/// </summary>
public sealed class AppPaths
{
    public AppPaths(IOptions<DatabaseOptions> databaseOptions, IOptions<StorageOptions> storageOptions)
    {
        ArgumentNullException.ThrowIfNull(databaseOptions);
        ArgumentNullException.ThrowIfNull(storageOptions);

        DatabasePath = Resolve(databaseOptions.Value.Path, nameof(DatabaseOptions.Path));
        BackupsFolder = Resolve(storageOptions.Value.BackupsFolder, nameof(StorageOptions.BackupsFolder));
        ImagesFolder = Resolve(storageOptions.Value.ImagesFolder, nameof(StorageOptions.ImagesFolder));
        LogsFolder = Resolve(storageOptions.Value.LogsFolder, nameof(StorageOptions.LogsFolder));
        DataFolder = Path.GetDirectoryName(DatabasePath)
            ?? throw new InvalidOperationException("Пътят до базата данни няма папка.");
    }

    public string DatabasePath { get; }

    public string DataFolder { get; }

    public string BackupsFolder { get; }

    public string ImagesFolder { get; }

    public string LogsFolder { get; }

    /// <summary>Създава липсващите папки. Безопасно е да се извиква многократно.</summary>
    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(BackupsFolder);
        Directory.CreateDirectory(ImagesFolder);
        Directory.CreateDirectory(LogsFolder);
    }

    /// <summary>
    /// Замества променливите на средата и връща абсолютен път. Относителен път (напр. <c>Data\warehouse.db</c>)
    /// се отнася към папката на програмата, а не към текущата папка – така преносимата версия работи и от пряк път.
    /// </summary>
    public static string Resolve(string configuredPath, string settingName)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException($"Настройката {settingName} е празна.");
        }

        string expanded = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
        if (expanded.Contains('%', StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Настройката {settingName} съдържа неизвестна променлива на средата: {configuredPath}");
        }

        return Path.IsPathRooted(expanded)
            ? Path.GetFullPath(expanded)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, expanded));
    }
}
