using System;
using System.IO;
using Microsoft.Extensions.Configuration;

namespace Warehouse.Desktop.Services;

/// <summary>
/// Настройки на компютъра в <c>%ProgramData%\WarehouseErp\appsettings.json</c>.
/// Файлът е незадължителен и има предимство пред <c>appsettings.json</c> в папката на програмата,
/// който инсталаторът презаписва при всяко обновяване. Така промените (път до базата, папка за архиви,
/// начална парола) не се губят при инсталиране на нова версия.
/// </summary>
public static class MachineSettings
{
    public const string FileName = "appsettings.json";

    /// <summary>Пълният път до файла с настройки на компютъра.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "WarehouseErp",
        FileName);

    /// <summary>
    /// Добавя файла с настройки на компютъра, ако съществува, след което добавя отново аргументите
    /// от командния ред, за да запазят най-високото си предимство.
    /// </summary>
    public static IConfigurationBuilder AddMachineSettings(this IConfigurationBuilder builder, string path, string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(args);

        builder.AddJsonFile(path, optional: true, reloadOnChange: false);
        builder.AddCommandLine(args);
        return builder;
    }
}
