using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>A load whose read fails once (a sync tool holding the file for a moment) must not stay
/// "Moved" until the file changes; the next check reads it again. A read that worked is still kept (S8).</summary>
public sealed class Review120RecheckTests
{
    [Fact]
    public void A_load_that_failed_to_read_once_is_read_again_and_then_found()
    {
        string path = Path.Combine(TestHome.NewFolder("recheck-r3"), "Held.grtload");
        File.WriteAllText(path, "held");
        var id = new LoadIdentity("6.5 Test", "Maker B 140", "Maker P 1", "Held");
        var link = new LoadLink { Path = path, Caliber = id.Caliber, Bullet = id.Bullet, Powder = id.Powder, FileName = id.FileName, Fingerprint = id.Fingerprint };
        int reads = 0;
        bool held = true;
        var checks = new LinkChecks { Reader = _ => { reads++; return held ? null : id; } };
        Assert.Equal(LinkState.Moved, checks.Check(link));
        held = false;   // the file is let go, unchanged
        Assert.Equal(LinkState.Found, checks.Check(link));
        Assert.Equal(2, reads);
        Assert.Equal(LinkState.Found, checks.Check(link));
        Assert.Equal(2, reads);   // a good read is kept while the file does not change
    }
}
