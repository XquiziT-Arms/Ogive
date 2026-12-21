using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>Which canvas fields carry an assistant's ★ (GMP's rows), and the assistant's title.</summary>
public static class Assistants
{
    /// <summary>The assistant's title key for a field; null when the field has none (the bore calculator is apart).</summary>
    public static string? TitleKey(FieldDef f) =>
        f == Fields.Charge ? "Assist.McTitle"
        : f == Fields.Temperature || f == Fields.ColdCoefficient || f == Fields.HotCoefficient ? "Assist.PtTitle"
        : f == Fields.StartPressure ? "Assist.PsTitle"
        : f == Fields.BulkDensity ? "Assist.PcdTitle"
        : f == Fields.TailType ? "Assist.TailTitle"
        : null;

    /// <summary>The ★ button's tooltip and spoken name: "Fill in with the assistant · Initial pressure".</summary>
    public static string Tip(FieldDef f) => TitleKey(f) is { } k ? $"{Loc.T("Assist.FillIn")} · {Loc.T(k)}" : "";
}
