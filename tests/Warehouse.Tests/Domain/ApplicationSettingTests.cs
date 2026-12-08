using System;
using Warehouse.Domain.Common;
using Warehouse.Domain.Settings;
using Xunit;

namespace Warehouse.Tests.Domain;

public sealed class ApplicationSettingTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyKey_ThrowsDomainException(string key)
    {
        // Arrange
        // Act
        Action act = () => _ = new ApplicationSetting(key, "value", Now);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void Constructor_LocalTime_ThrowsDomainException()
    {
        // Arrange
        DateTime localTime = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Local);

        // Act
        Action act = () => _ = new ApplicationSetting("Ui.Theme", "Light", localTime);

        // Assert
        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void ChangeValue_NewValue_UpdatesValueAndKeepsVersionForInfrastructure()
    {
        // Arrange
        var setting = new ApplicationSetting("Ui.Theme", "Light", Now);
        DateTime later = Now.AddMinutes(5);

        // Act
        bool changed = setting.ChangeValue("Dark", later, changedByUserId: 7);

        // Assert
        Assert.True(changed);
        Assert.Equal("Dark", setting.Value);
        Assert.Equal(1, setting.Version);
        Assert.Equal(later, setting.ModifiedAtUtc);
        Assert.Equal(7, setting.ModifiedByUserId);
    }

    [Fact]
    public void ChangeValue_SameValue_ReturnsFalseAndKeepsVersion()
    {
        // Arrange
        var setting = new ApplicationSetting("Ui.Theme", "Light", Now);

        // Act
        bool changed = setting.ChangeValue("Light", Now.AddMinutes(1), changedByUserId: 7);

        // Assert
        Assert.False(changed);
        Assert.Equal(1, setting.Version);
    }

    [Fact]
    public void ChangeValue_TooLongValue_ThrowsDomainException()
    {
        // Arrange
        var setting = new ApplicationSetting("Ui.Theme", "Light", Now);
        string tooLong = new('x', ApplicationSetting.MaxValueLength + 1);

        // Act
        Action act = () => setting.ChangeValue(tooLong, Now, null);

        // Assert
        Assert.Throws<DomainException>(act);
    }
}
