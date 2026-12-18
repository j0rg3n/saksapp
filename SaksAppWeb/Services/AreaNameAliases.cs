using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

/// <summary>The spreadsheets' old names for "all common areas" (SPEC: Område is a tree).</summary>
public static class AreaNameAliases
{
    public const string AllCommonAreas = "Fellesarealer";
    private static readonly string[] Legacy = ["Fellesareal", "Fellesareal (alt!)"];

    /// <summary>The name to look up in the Område list: the folder for the two old macro names, otherwise the name as written.</summary>
    public static string Resolve(string dimension, string written) =>
        dimension == ClassificationDimensions.Area && Legacy.Contains(written.Trim(), StringComparer.OrdinalIgnoreCase)
            ? AllCommonAreas : written.Trim();
}
