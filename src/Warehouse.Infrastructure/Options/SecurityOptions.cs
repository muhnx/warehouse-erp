namespace Warehouse.Infrastructure.Options;

/// <summary>Секция "Security" от appsettings.json.</summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>
    /// Временна парола на началния администратор (admin). Използва се само при създаване на нова база;
    /// при първия вход системата изисква смяната ѝ.
    /// </summary>
    public string InitialAdminPassword { get; set; } = string.Empty;
}
