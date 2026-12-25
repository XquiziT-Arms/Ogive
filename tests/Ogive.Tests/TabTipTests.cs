using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>A tab shows at most 190 px of the load's name; its tip gave only the file, so a long name
/// (".30-06 Spring. HXP 77 (30-06 Springfield, …)") could not be read whole anywhere on the tab. The tip leads with it.</summary>
public sealed class TabTipTests
{
    [Fact]
    public void The_tab_tip_leads_with_the_whole_name_then_the_file()
    {
        using var session = LoadSession.Open(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"));
        var tab = new TabViewModel(session, _ => { }, _ => { });
        tab.Refresh();
        Assert.Equal(new[] { session.Title, session.Path! }, tab.Tip.Split('\n'));
    }
}
