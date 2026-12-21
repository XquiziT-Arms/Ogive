using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Ogive.Tests;

/// <summary>Package.sh made ready for Developer ID signing and notarization. The
/// entitlements stay minimal, the signing is inside out with the hardened runtime, only a zip that passed the must-not
/// list goes to Apple, notarization staples (retried) and checks with Gatekeeper, wrong settings stop before the build,
/// and a notarized build's READ ME keeps the xattr hint without "not notarized yet".</summary>
public sealed class Round82SigningTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    [Fact]
    public void The_entitlements_hold_only_the_JIT_ones()
    {
        // allow-unsigned-executable-memory as well, for .NET's W^X double mapping on an Intel Mac
        var dict = XDocument.Parse(Read("packaging", "mac", "Ogive.entitlements")).Root!.Element("dict")!;
        var keys = dict.Elements("key").Select(k => k.Value).ToArray();
        Assert.Equal(["com.apple.security.cs.allow-jit", "com.apple.security.cs.allow-unsigned-executable-memory"], keys);
        Assert.All(dict.Elements().Where(e => e.Name.LocalName != "key"), e => Assert.Equal("true", e.Name.LocalName));
        Assert.Equal(keys.Length, dict.Elements().Count(e => e.Name.LocalName == "true"));
    }

    [Fact]
    public void Package_sh_signs_inside_out_with_the_hardened_runtime_and_notarizes_only_a_checked_zip()
    {
        string package = Read("packaging", "package.sh");
        // unset: the ad hoc signature, word for word
        Assert.Contains("signed=$(codesign --force --deep --sign - \"$stage/Ogive/Ogive.app\" 2>&1)", package);
        Assert.Contains("if [ -n \"$sign_id\" ] || [ \"$sign_test\" = 1 ]; then", package);
        // each file, then the bundle with the entitlements; never --deep with an identity
        Assert.Contains("codesign --force --options runtime $stamp --sign \"$id\" \"$f\"", package);
        Assert.Contains("codesign --force --options runtime $stamp --entitlements \"$entitlements\" --sign \"$id\" \"$stage/Ogive/Ogive.app\"", package);
        Assert.DoesNotContain("--deep --sign \"$id\"", package);
        Assert.Contains("stamp=--timestamp;", package);
        // library validation is turned off for the ad hoc dry run only
        int dry = package.IndexOf("if [ \"$id\" = - ]; then", StringComparison.Ordinal);
        int off = package.IndexOf("disable-library-validation bool true", StringComparison.Ordinal);
        Assert.True(dry > 0 && off > dry && off < package.IndexOf("      fi\n", dry, StringComparison.Ordinal));
        // notarization: submit and wait, staple, zip again, Gatekeeper on the unzipped copy
        foreach (var step in new[] { "xcrun notarytool submit \"$out/$name.zip\" --keychain-profile \"$notary\" --wait --timeout 2h --output-format json",
                     "xcrun stapler staple -q \"$stage/Ogive/Ogive.app\"", "spctl -a -vv -t exec \"$check/Ogive/Ogive.app\"",
                     "source=Notarized Developer ID", "xcrun notarytool log $sub_id --keychain-profile" })
            Assert.Contains(step, package);
        // settings are checked before the build
        int publish = package.IndexOf("dotnet publish", StringComparison.Ordinal);
        foreach (var refusal in new[] { "OGIVE_NOTARY_PROFILE needs OGIVE_SIGN_ID", "OGIVE_SIGN_TEST must be 1", "more than one certificate is named OGIVE_SIGN_ID" })
            Assert.True(package.IndexOf(refusal, StringComparison.Ordinal) is > 0 and var at && at < publish, refusal);
        // The must-not list runs (check_zip) before the zip is sent to Apple, and again on the stapled zip
        int define = package.IndexOf("check_zip() {", StringComparison.Ordinal), bad = package.IndexOf("[ -z \"$bad\" ]", StringComparison.Ordinal);
        int first = package.IndexOf("\ncheck_zip\n", StringComparison.Ordinal), submit = package.IndexOf("xcrun notarytool submit", StringComparison.Ordinal);
        int staple = package.IndexOf("xcrun stapler staple", StringComparison.Ordinal), again = package.IndexOf("      check_zip\n", staple, StringComparison.Ordinal);
        Assert.True(define > 0 && define < bad && bad < first && first < submit && submit < staple && staple < again, $"{define} {bad} {first} {submit} {staple} {again}");
        int zip = package.IndexOf("rm -rf \"$stage\"\n#", StringComparison.Ordinal);
        Assert.True(again < zip && package.IndexOf("the source zip beside it", zip, StringComparison.OrdinalIgnoreCase) > zip);
        // a failed check removes the zip
        Assert.Contains("print -r -- \"$bad\" >&2; rm -f \"$out/$name.zip\"; exit 1; }", package);
        // Stapling is retried; (N5) the entitlements are checked after signing
        Assert.Contains("for n in 1 2 3 4 5; do", package);
        Assert.Contains("codesign -d --entitlements - --xml", package);
        Assert.True(package.IndexOf("for n in 1 2 3 4 5; do", StringComparison.Ordinal) is > 0 and var loop && loop < staple && staple < package.IndexOf("xcrun stapler validate", StringComparison.Ordinal));
    }

    static (int code, string err) Package(params (string name, string value)[] env)
    {
        var start = new ProcessStartInfo("zsh") { RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(Path.Combine(Root(), "packaging", "package.sh"));
        start.ArgumentList.Add("osx-arm64");
        start.ArgumentList.Add(TestHome.NewFolder("r82-out"));
        foreach (var k in new[] { "OGIVE_SIGN_ID", "OGIVE_NOTARY_PROFILE", "OGIVE_SIGN_TEST" }) start.Environment.Remove(k);
        foreach (var (name, value) in env) start.Environment[name] = value;
        using var run = Process.Start(start)!;
        string err = run.StandardError.ReadToEnd();
        run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, err);
    }

    [Fact]
    public void Wrong_signing_settings_stop_before_the_build()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Skip("package.sh's Mac builds run on a Mac"); return; }
        var (code, err) = Package(("OGIVE_NOTARY_PROFILE", "some-profile"));
        if (err.StartsWith("GmpRoot:", StringComparison.Ordinal)) { Assert.Skip("no GMP checkout beside this one"); return; }
        Assert.Equal(1, code);
        Assert.Contains("OGIVE_NOTARY_PROFILE needs OGIVE_SIGN_ID", err);
        (code, err) = Package(("OGIVE_SIGN_ID", "Developer ID Application: Nobody (XXXXXXXXXX)"), ("OGIVE_SIGN_TEST", "1"));
        Assert.Equal(1, code);
        Assert.Contains("not both", err);
        (code, err) = Package(("OGIVE_SIGN_ID", "Developer ID Application: Nobody (XXXXXXXXXX)"));
        Assert.Equal(1, code);
        Assert.Contains("not a valid signing identity", err);
        (code, err) = Package(("OGIVE_SIGN_TEST", "yes"));
        Assert.Equal(1, code);
        Assert.Contains("OGIVE_SIGN_TEST must be 1", err);
    }

    static string? Python()
    {
        foreach (var exe in new[] { "python3", "python" })
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, RedirectStandardError = true });
                if (p == null) continue;
                p.WaitForExit();
                if (p.ExitCode == 0) return exe;
            }
            catch (System.ComponentModel.Win32Exception) { }
        return null;
    }

    static string Readme(string python, string platform)
    {
        string outDir = TestHome.NewFolder("r82-readme-" + platform);
        var start = new ProcessStartInfo(python) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { Path.Combine(Root(), "packaging", "readme.py"), Path.Combine(Root(), "src", "Ogive", "Lang"), "13.0.0", outDir, platform })
            start.ArgumentList.Add(a);
        using var run = Process.Start(start)!;
        string err = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, err);
        return outDir;
    }

    [Fact]
    public void A_notarized_builds_READ_ME_is_the_Mac_one_with_the_xattr_hint_in_place_of_not_notarized_yet()
    {
        if (Python() is not { } python) { Assert.Skip("no Python on this machine"); return; }
        static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        string mac = Readme(python, "mac"), notarized = Readme(python, "mac-notarized");
        foreach (var langFile in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(langFile);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langFile))!;
            string a = Squash(File.ReadAllText(Path.Combine(mac, "READ ME languages", $"READ ME {code}.txt")));
            string b = Squash(File.ReadAllText(Path.Combine(notarized, "READ ME languages", $"READ ME {code}.txt")));
            string unsigned = Squash(texts["Readme.Mac.Unsigned"]), quarantine = Squash(texts["Readme.Mac.Quarantine"]);
            Assert.Contains(unsigned, a);
            Assert.DoesNotContain(unsigned, b);
            // App Translocation follows the quarantine flag, not notarization, so the hint stays
            Assert.DoesNotContain(quarantine, a);
            Assert.Equal(a.Replace(unsigned, quarantine), b);
        }
    }

    [Fact]
    public void The_xattr_hint_is_in_every_language_translated_with_the_command_kept()
    {
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Ogive", "Lang", "en.json"))!;
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        foreach (var langFile in files)
        {
            string code = Path.GetFileNameWithoutExtension(langFile);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langFile))!;
            Assert.True(texts.TryGetValue("Readme.Mac.Quarantine", out var text) && !string.IsNullOrWhiteSpace(text), code);
            if (code != "en") Assert.NotEqual(english["Readme.Mac.Quarantine"], text);
            Assert.DoesNotContain("{", text);
            foreach (var name in new[] { "xattr -dr com.apple.quarantine", "Ogive", "Loads", "macOS" })
                Assert.True(text.Contains(name, StringComparison.Ordinal), $"{code}: {name} stays as written");
            // it is the Unsigned paragraph's own xattr sentence, so nothing in it says "not notarized"
            Assert.DoesNotContain(texts["Readme.Mac.Unsigned"][..20], text);
        }
    }
}
