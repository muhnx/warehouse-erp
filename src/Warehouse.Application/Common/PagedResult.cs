using System;
using System.Collections.Generic;

namespace Warehouse.Application.Common;

/// <summary>Страница от резултат на търсене.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int PageIndex, int PageSize)
{
    public int PageCount => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Параметри за странициране; размерът на страницата е между 1 и 500.</summary>
public sealed record PageRequest(int PageIndex = 0, int PageSize = 50)
{
    public int SafePageIndex => Math.Max(0, PageIndex);

    public int SafePageSize => Math.Clamp(PageSize, 1, 500);
}
