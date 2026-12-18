using System;
using System.IO;
using Microsoft.Extensions.Options;
using Warehouse.Infrastructure.Options;
using Warehouse.Infrastructure.Storage;
using Xunit;

namespace Warehouse.Tests.Infrastructure;

public sealed class AppPathsTests
{
    [Fact]
    public void Resolve_EnvironmentVariable_IsExpanded()
    {
        // Arrange
        string variable = "WAREHOUSE_TEST_" + Guid.NewGuid().ToString("N");
        string folder = Path.Combine(Path.GetTempPath(), "wh-paths");
        Environment.SetEnvironmentVariable(variable, folder);

        try
        {
            // Act
            string resolved = AppPaths.Resolve($"%{variable}%{Path.DirectorySeparatorChar}warehouse.db", "Database:Path");

            // Assert
            Assert.Equal(Path.GetFullPath(Path.Combine(folder, "warehouse.db")), resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public void Resolve_RelativePath_IsRelativeToApplicationFolder()
    {
        // Act
        string resolved = AppPaths.Resolve(Path.Combine("Data", "warehouse.db"), "Database:Path");

        // Assert
        Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data", "warehouse.db")), resolved);
    }

    [Fact]
    public void Resolve_UnknownVariable_ThrowsInvalidOperationException()
    {
        // Arrange
        string configured = "%WAREHOUSE_UNDEFINED_VARIABLE_12345%/warehouse.db";

        // Act
        Action act = () => AppPaths.Resolve(configured, "Database:Path");

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Fact]
    public void EnsureDirectories_CreatesAllFolders()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), "wh-paths-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(
            Options.Create(new DatabaseOptions { Path = Path.Combine(root, "Data", "warehouse.db") }),
            Options.Create(new StorageOptions
            {
                BackupsFolder = Path.Combine(root, "Backups"),
                ImagesFolder = Path.Combine(root, "Images"),
                LogsFolder = Path.Combine(root, "Logs"),
            }));

        try
        {
            // Act
            paths.EnsureDirectories();

            // Assert
            Assert.True(Directory.Exists(paths.DataFolder));
            Assert.True(Directory.Exists(paths.BackupsFolder));
            Assert.True(Directory.Exists(paths.ImagesFolder));
            Assert.True(Directory.Exists(paths.LogsFolder));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
