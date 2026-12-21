using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>A note that explains the "user verified" marks, what they are, why they matter and
/// what to do, with the values still left to verify, and a "Don't show this again" tick box. It comes once per opening
/// action, for the load that ended up on top among those with values not verified yet (several files opened together
/// are one action), and once for a new load when its caliber, projectile and powder are all picked (they are defaults
/// from the database). It does not come for a file already open, a restored draft, a load with every value verified, a
/// copy or a what-if, nor with the switch off. The switch is in the settings file (<see cref="Prefs.VerifyNotice"/>,
/// on unless it says otherwise), on the About page and one search away.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The note is on.</summary>
    [ObservableProperty] bool _verifyNotice;

    partial void OnVerifyNoticeChanged(bool value)
    {
        Prefs.VerifyNotice = value;
        Prefs.Save();
    }

    [RelayCommand] public void ToggleVerifyNotice() => VerifyNotice = !VerifyNotice;

    /// <summary>The loads opened by the opening action under way (null: none is).</summary>
    List<LoadSession>? _fresh;

    /// <summary>The new loads still waiting for their caliber, projectile and powder.</summary>
    readonly ConditionalWeakTable<LoadSession, object> _awaitsPicks = new();

    void WatchNewLoad(LoadSession s)
    {
        if (s.Path == null && s.WhatIfOf == null && !HasComponents(s)) _awaitsPicks.AddOrUpdate(s, s);
    }

    void ForgetNewLoad(LoadSession s) => _awaitsPicks.Remove(s);

    static bool HasComponents(LoadSession s) => new[] { "caliber", "projectile", "propellant" }
        .All(t => DbEntry.NameInput(t) is { } name && !string.IsNullOrWhiteSpace(s.Doc.Get(t, name)));

    /// <summary>A pick has landed in <paramref name="s"/>: once a new load has all three, it is told they are defaults.</summary>
    void TellNewLoad(LoadSession s)
    {
        if (!_awaitsPicks.TryGetValue(s, out _) || !HasComponents(s)) return;
        _awaitsPicks.Remove(s);
        Tell(s, Loc.T("Verify.NoticeNew"));
    }

    /// <summary>The opening action is done: one note, about the last load opened that still has values to verify.</summary>
    void TellOpened()
    {
        var opened = _fresh;
        _fresh = null;
        if (opened == null) return;
        var last = opened.FindLast(s => Verify.NotVerified(s.Doc).Count > 0);
        if (last != null) Tell(last, Loc.F("Verify.NoticeOpen", last.Title));
    }

    void Tell(LoadSession s, string intro)
    {
        if (!VerifyNotice || Verify.Note(s.Doc) is not { Length: > 0 } left) return;
        string text = string.Join("\n\n", intro, Loc.T("Verify.Legend"), Loc.T("Verify.NoticeHow"), Loc.T("Verify.NoticeWhy"), left);
        _notices.Add(new(Loc.T("Verify.NoticeTitle"), text, null, Loc.T("Verify.DontShow"), () => VerifyNotice = false));
        NextNotice();
    }
}
