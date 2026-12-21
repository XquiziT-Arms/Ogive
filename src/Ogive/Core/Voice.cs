using System.Globalization;

namespace Ogive.Core;

/// <summary>Why no voice speaks: none is missing, this is not Windows, Windows' speech engine is not there (or would not
/// start), or Windows has no voice for the language Ogive is shown in.</summary>
public enum VoiceGap { None, NotWindows, NoEngine, NoVoiceForLanguage }

/// <summary>What a voice can do for a language: the name of the voice that would speak it, or why none would.</summary>
public sealed record VoiceCheck(VoiceGap Gap, string Name = "")
{
    public bool Ok => Gap == VoiceGap.None;
}

/// <summary>A voice that reads numbers out at the bench. Offline only: Windows' own speech engine,
/// never a network service. Nothing here ever throws; a voice that fails stays quiet. Speaking cuts off what was still
/// being said, so the newest shot is the one heard.</summary>
public interface IVoice : IDisposable
{
    /// <summary>Whether a voice speaks <paramref name="culture"/>'s language, and which.</summary>
    VoiceCheck Check(CultureInfo culture);

    /// <summary>Says <paramref name="text"/> in <paramref name="culture"/>'s language at <paramref name="rate"/>
    /// (−10 slow … 10 fast, 0 normal) and returns at once.</summary>
    void Speak(string text, CultureInfo culture, int rate);

    /// <summary>Stops what is being said.</summary>
    void Stop();
}

public static class Voices
{
    /// <summary>The computer's own voice: Windows' speech engine (SAPI), or none elsewhere.</summary>
    public static IVoice System() => OperatingSystem.IsWindows() ? new SapiVoice() : new NoVoice(VoiceGap.NotWindows);

    /// <summary>The voice for a language among voices that each say which languages they speak (Windows LCIDs): one for
    /// the very language and region first, then one for the language, else -1. Its index in <paramref name="voices"/>.</summary>
    public static int Pick(IReadOnlyList<(string Name, IReadOnlyList<int> Lcids)> voices, CultureInfo culture)
    {
        int lcid = culture.LCID;
        string name = culture.Name, two = culture.TwoLetterISOLanguageName;
        for (int i = 0; i < voices.Count; i++)
            if (voices[i].Lcids.Any(l => l == lcid && l != CultureInfo.InvariantCulture.LCID && l != 0x1000)) return i;
        for (int i = 0; i < voices.Count; i++)
            if (voices[i].Lcids.Any(l => CultureOf(l) is { } c && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && name.Length > 0)) return i;
        if (two.Length == 0 || two == "iv") return -1;
        for (int i = 0; i < voices.Count; i++)
            if (voices[i].Lcids.Any(l => CultureOf(l)?.TwoLetterISOLanguageName == two || (lcid & 0x3FF) != 0 && (l & 0x3FF) == (lcid & 0x3FF))) return i;
        return -1;
    }

    /// <summary>A voice's "Language" attribute: LCIDs in hexadecimal, separated by ';' ("409;9"). What does not read is
    /// left out.</summary>
    public static IReadOnlyList<int> Languages(string? attribute) =>
        (attribute ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) && v > 0 && v < 0x10_0000 ? v : 0)
            .Where(v => v > 0).ToList();

    static CultureInfo? CultureOf(int lcid)
    {
        if (lcid is <= 0 or 0x1000 or 0x7F) return null;
        try { return CultureInfo.GetCultureInfo(lcid); }
        catch (Exception e) when (e is CultureNotFoundException or ArgumentException) { return null; }
    }
}

/// <summary>No voice: every check says why, nothing is said.</summary>
public sealed class NoVoice(VoiceGap gap) : IVoice
{
    public VoiceCheck Check(CultureInfo culture) => new(gap);
    public void Speak(string text, CultureInfo culture, int rate) { }
    public void Stop() { }
    public void Dispose() { }
}

/// <summary>A voice that only writes down what it was asked to say: the Mac's tests and screenshots use it in place of
/// Windows' engine. <see cref="Gap"/> sets what its check answers.</summary>
public sealed class FakeVoice : IVoice
{
    readonly List<(string Text, string Culture, int Rate)> _said = [];
    public VoiceGap Gap { get; set; }
    public string Name { get; set; } = "Test voice";
    public int Stops { get; private set; }

    public IReadOnlyList<(string Text, string Culture, int Rate)> Said { get { lock (_said) return _said.ToList(); } }
    public string? Last { get { lock (_said) return _said.Count > 0 ? _said[^1].Text : null; } }

    public VoiceCheck Check(CultureInfo culture) => Gap == VoiceGap.None ? new(VoiceGap.None, Name) : new(Gap);

    public void Speak(string text, CultureInfo culture, int rate)
    {
        if (Gap != VoiceGap.None) return;
        lock (_said) _said.Add((text, culture.Name, rate));
    }

    public void Stop() => Stops++;
    public void Clear() { lock (_said) _said.Clear(); }
    public void Dispose() { }
}
