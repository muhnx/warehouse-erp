namespace Warehouse.Domain.Common;

/// <summary>
/// Обект с маркер за optimistic concurrency. Версията се увеличава от инфраструктурата при всеки запис на промяна.
/// </summary>
public interface IVersioned
{
    long Version { get; }
}
