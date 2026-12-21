using Grt.Core;

namespace Ogive.Core;

/// <summary>GMP's "User verified" marks on its eleven inputs to measure with the user's own gun and
/// components (<see cref="Measured"/>, compiled from GMP). Red: unverified; orange: user entered; green: user verified.
/// The marks live in the load as GMP stores them (<c>name_measured</c>, <c>name_entered</c>), so a load moves between
/// GMP and Ogive with them. The words are GMP's own (its <c>Field_Measure_*</c> strings, in every language).</summary>
public static class Verify
{
    /// <summary>The eleven inputs, in GMP's order (<see cref="Measured.Fields"/>).</summary>
    public static IReadOnlyList<FieldDef> Inputs { get; } =
    [
        Fields.CaseLength, Fields.CaseVolume, Fields.Oal, Fields.GrooveDiameter, Fields.BarrelLength,
        Fields.BulletDiameter, Fields.BulletLength, Fields.Cbto, Fields.Bbto, Fields.BulkDensity, Fields.Charge,
    ];

    public static bool Applies(FieldDef f) => Measured.Applies(f.Section, f.Name);

    public static MeasureState State(LoadDocument doc, FieldDef f) =>
        Applies(f) ? Measured.State(doc, f.Section, f.Name) : MeasureState.Verified;

    /// <summary>The inputs not verified yet, in GMP's order.</summary>
    public static IReadOnlyList<FieldDef> NotVerified(LoadDocument doc) =>
        Measured.Unconfirmed(doc).Select(m => Inputs.First(f => f.Section == m.Section && f.Name == m.Name)).ToList();

    /// <summary>GMP's "Not verified yet: …" with the inspector's labels; "" when all eleven are verified.</summary>
    public static string Note(LoadDocument doc) =>
        NotVerified(doc) is { Count: > 0 } left ? Loc.F("Verify.Note", string.Join(", ", left.Select(f => f.FullLabel))) : "";

    /// <summary>GMP's tip for the state, then its legend: "Unverified: measure this …" and "Red: unverified …".</summary>
    public static string Tip(MeasureState state) => Loc.T(state switch
    {
        MeasureState.Verified => "Verify.TipVerified",
        MeasureState.Entered => "Verify.TipEntered",
        _ => "Verify.Tip",
    }) + "\n\n" + Loc.T("Verify.Legend");

    /// <summary>The state's name, as GMP's tip starts ("Unverified", "User entered", "User verified").</summary>
    public static string Word(MeasureState state) => Loc.T(state switch
    {
        MeasureState.Verified => "Verify.Verified",
        MeasureState.Entered => "Verify.Entered",
        _ => "Verify.Unverified",
    });

    /// <summary>The state's icon: a warning triangle, a pen, a tick. Each state has its own shape, so colour is
    /// never the only cue.</summary>
    public static string Icon(MeasureState state) => state switch
    {
        MeasureState.Verified => "check",
        MeasureState.Entered => "pen",
        _ => "alert",
    };

    /// <summary>The state's tone class (tone-danger, tone-entered, tone-ok).</summary>
    public static string Tone(MeasureState state) => state switch
    {
        MeasureState.Verified => "ok",
        MeasureState.Entered => "entered",
        _ => "danger",
    };
}
