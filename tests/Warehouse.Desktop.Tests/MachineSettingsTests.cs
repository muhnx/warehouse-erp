using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Configuration;
using Warehouse.Desktop.Services;
using Xunit;

namespace Warehouse.Desktop.Tests;

/// <summary>Етап 9: настройките на компютъра надделяват над appsettings.json от инсталацията.</summary>
public sealed class MachineSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WarehouseErpTests", Guid.NewGuid().ToString("N"));

    public MachineSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void AddMachineSettings_FileExists_OverridesInstalledSettings()
    {
        // Arrange
        string path = Path.Combine(_folder, MachineSettings.FileName);
        File.WriteAllText(path, """{ "Database": { "Path": "D:\\Data\\warehouse.db" } }""");
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Path"] = @"%ProgramData%\WarehouseErp\Data\warehouse.db",
            ["Database:JournalMode"] = "Wal",
        });

        // Act
        IConfiguration configuration = builder.AddMachineSettings(path, []).Build();

        // Assert
        Assert.Equal(@"D:\Data\warehouse.db", configuration["Database:Path"]);
        Assert.Equal("Wal", configuration["Database:JournalMode"]);
    }

    [Fact]
    public void AddMachineSettings_FileMissing_KeepsInstalledSettings()
    {
        // Arrange
        string path = Path.Combine(_folder, "missing.json");
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:InitialAdminPassword"] = "Admin12345!",
        });

        // Act
        IConfiguration configuration = builder.AddMachineSettings(path, []).Build();

        // Assert
        Assert.Equal("Admin12345!", configuration["Security:InitialAdminPassword"]);
    }

    [Fact]
    public void AddMachineSettings_CommandLine_HasHighestPriority()
    {
        // Arrange
        string path = Path.Combine(_folder, MachineSettings.FileName);
        File.WriteAllText(path, """{ "Serilog": { "MinimumLevel": "Warning" } }""");
        var builder = new ConfigurationBuilder();

        // Act
        IConfiguration configuration = builder.AddMachineSettings(path, ["--Serilog:MinimumLevel=Debug"]).Build();

        // Assert
        Assert.Equal("Debug", configuration["Serilog:MinimumLevel"]);
    }

    [Fact]
    public void DefaultPath_IsInProgramDataNotInProgramFiles()
    {
        // Arrange
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        // Act
        string path = MachineSettings.DefaultPath;

        // Assert
        Assert.StartsWith(programData, path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("WarehouseErp", "appsettings.json"), path, StringComparison.OrdinalIgnoreCase);
    }
}
