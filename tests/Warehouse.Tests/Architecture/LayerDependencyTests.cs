using System.Linq;
using NetArchTest.Rules;
using Warehouse.Application.Abstractions;
using Warehouse.Domain.Common;
using Warehouse.Infrastructure.Persistence;
using Xunit;
using TestResult = NetArchTest.Rules.TestResult;

namespace Warehouse.Tests.Architecture;

/// <summary>Проверява посоката на зависимостите в Clean Architecture.</summary>
public sealed class LayerDependencyTests
{
    [Fact]
    public void Domain_DoesNotDependOnOtherLayersOrFrameworks()
    {
        // Arrange
        Types domainTypes = Types.InAssembly(typeof(DomainException).Assembly);

        // Act
        TestResult result = domainTypes
            .ShouldNot()
            .HaveDependencyOnAny("Warehouse.Application", "Warehouse.Infrastructure", "Warehouse.Desktop", "Microsoft.EntityFrameworkCore", "System.Windows")
            .GetResult();

        // Assert
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypes.Select(t => t.FullName)));
    }

    [Fact]
    public void Application_DoesNotDependOnInfrastructureOrDesktop()
    {
        // Arrange
        Types applicationTypes = Types.InAssembly(typeof(IWarehouseDbContext).Assembly);

        // Act
        TestResult result = applicationTypes
            .ShouldNot()
            .HaveDependencyOnAny("Warehouse.Infrastructure", "Warehouse.Desktop", "Microsoft.Data.Sqlite", "System.Windows")
            .GetResult();

        // Assert
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypes.Select(t => t.FullName)));
    }

    [Fact]
    public void Infrastructure_DoesNotDependOnDesktop()
    {
        // Arrange
        Types infrastructureTypes = Types.InAssembly(typeof(WarehouseDbContext).Assembly);

        // Act
        TestResult result = infrastructureTypes
            .ShouldNot()
            .HaveDependencyOnAny("Warehouse.Desktop", "System.Windows")
            .GetResult();

        // Assert
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypes.Select(t => t.FullName)));
    }
}
