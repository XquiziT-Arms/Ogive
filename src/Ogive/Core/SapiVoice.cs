using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ogive.Core;

/// <summary>Windows' own speech engine (SAPI 5, "SAPI.SpVoice"), reached by COM late binding, so
/// Ogive needs no package and nothing leaves the computer. The engine lives on one thread of its own and is only ever
/// touched there; asking it something waits at most a few seconds, and anything that goes wrong leaves it quiet. Each
/// sentence is spoken asynchronously and purges what was still being said. The voice is the installed SAPI voice whose
/// "Language" attribute matches the language Ogive is shown in (<see cref="Voices.Pick"/>). The newer voices added
/// under Windows Settings ▸ Speech (OneCore) are not offered to SAPI programs, so they are not seen (Known
/// gaps).</summary>
[SupportedOSPlatform("windows")]
sealed class SapiVoice : IVoice
{
    const int Async = 1, Purge = 2;
    readonly BlockingCollection<Action> _work = new(64);
    object? _voice;
    string _using = "";

    public SapiVoice()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Ogive voice" };
        try { thread.SetApartmentState(ApartmentState.STA); } catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException) { }
        thread.Start();
    }

    void Run()
    {
        try
        {
            if (Type.GetTypeFromProgID("SAPI.SpVoice", false) is { } type) _voice = Activator.CreateInstance(type);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _voice = null; }
        foreach (var w in _work.GetConsumingEnumerable())
            try { w(); } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { if (_voice != null && Marshal.IsComObject(_voice)) Marshal.FinalReleaseComObject(_voice); } catch (Exception e) when (e is not OutOfMemoryException) { }
        _voice = null;
    }

    T? On<T>(Func<T> f, int ms)
    {
        var done = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Work()
        {
            try { done.TrySetResult(f()); }
            catch (Exception e) when (e is not OutOfMemoryException) { done.TrySetResult(default); }
        }
        try { if (!_work.TryAdd(Work)) return default; }
        catch (InvalidOperationException) { return default; }   // disposed
        return done.Task.Wait(ms) ? done.Task.Result : default;
    }

    void Post(Action a)
    {
        try { _work.TryAdd(a); } catch (InvalidOperationException) { }   // disposed
    }

    public VoiceCheck Check(CultureInfo culture) => On(() =>
    {
        if (_voice == null) return new VoiceCheck(VoiceGap.NoEngine);
        var voices = List();
        if (voices.Count == 0) return new VoiceCheck(VoiceGap.NoEngine);
        int i = Voices.Pick(voices.Select(v => (v.Name, v.Lcids)).ToList(), culture);
        return i < 0 ? new VoiceCheck(VoiceGap.NoVoiceForLanguage) : new VoiceCheck(VoiceGap.None, voices[i].Name);
    }, 4000) ?? new VoiceCheck(VoiceGap.NoEngine);

    public void Speak(string text, CultureInfo culture, int rate) => Post(() =>
    {
        if (_voice == null || text.Length == 0) return;
        var voices = List();
        int i = Voices.Pick(voices.Select(v => (v.Name, v.Lcids)).ToList(), culture);
        if (i < 0) return;
        if (_using != voices[i].Name)
        {
            _voice.GetType().InvokeMember("Voice", BindingFlags.PutRefDispProperty, null, _voice, [voices[i].Token], CultureInfo.InvariantCulture);
            _using = voices[i].Name;
        }
        _voice.GetType().InvokeMember("Rate", BindingFlags.SetProperty, null, _voice, [Math.Clamp(rate, -10, 10)], CultureInfo.InvariantCulture);
        Call(_voice, "Speak", text, Async | Purge);
    });

    public void Stop() => Post(() => { if (_voice != null) Call(_voice, "Speak", "", Purge); });

    // every installed SAPI voice with its name and languages; a voice that does not answer is left out
    List<(string Name, IReadOnlyList<int> Lcids, object Token)> List()
    {
        var found = new List<(string, IReadOnlyList<int>, object)>();
        if (_voice == null || Call(_voice, "GetVoices", "", "") is not { } tokens) return found;
        int count = Get(tokens, "Count") is int n ? n : 0;
        for (int i = 0; i < count && i < 200; i++)
        {
            try
            {
                if (Call(tokens, "Item", i) is not { } token) continue;
                string name = Call(token, "GetDescription", 0) as string ?? "";
                string lang = Call(token, "GetAttribute", "Language") as string ?? "";
                var lcids = Voices.Languages(lang);
                if (name.Length > 0 && lcids.Count > 0) found.Add((name, lcids, token));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        return found;
    }

    static object? Call(object target, string name, params object[] args) =>
        target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args, CultureInfo.InvariantCulture);

    static object? Get(object target, string name) =>
        target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null, CultureInfo.InvariantCulture);

    public void Dispose()
    {
        Stop();
        try { _work.CompleteAdding(); } catch (ObjectDisposedException) { }
    }
}
