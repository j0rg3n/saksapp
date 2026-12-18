using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

public static class PlanAreaGroups
{
    public const string None = "(uten område)";

    /// <summary>The top-level Område folder of the item's first area (by name), or <see cref="None"/>.</summary>
    public static string GroupOf(IReadOnlyCollection<ClassificationValue> areaValues, PlanItem item)
    {
        var byId = areaValues.ToDictionary(v => v.Id);
        var first = item.Areas.Select(a => a.ClassificationValue?.Name is null ? null : byId.GetValueOrDefault(a.ClassificationValueId))
            .Where(v => v is not null).OrderBy(v => v!.Name, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault();
        for (var guard = 0; first is not null && guard < 20; guard++)
        {
            if (first.ParentId is not { } p || !byId.TryGetValue(p, out var parent)) return first.Name;
            first = parent;
        }
        return None;
    }
}
