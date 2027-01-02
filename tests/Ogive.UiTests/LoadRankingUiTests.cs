using Avalonia.Controls;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.GroupStats;
using Xunit;

namespace Ogive.Tests;

/// <summary>The load ranking card on Group statistics: shown in ladder mode under the ladder, a row per charge, the target
/// distance box and the weights set by hand in turn, and the line that it is no charge advice.</summary>
public sealed class LoadRankingUiTests
{
    const double Grain = 64.79891e-6;
    static readonly (double X, double Y)[] Pattern =
        [(0, 0), (3, 1), (-2, 2), (1, -3), (-1, -1), (2, 3), (-3, -2), (4, -1), (-2, 4), (1, 2)];

    static void Ladder(LoadSession s)
    {
        double gr = LoadEdit.GetBase(s.Doc, Fields.Charge) / Grain;
        string N(double d) => (gr + d).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " gr";
        var sheet = ShotGroups.NewSheet("Rank ladder", N(-1), 100);
        var groups = new List<ShotGroup>();
        foreach (var (d, k) in new[] { (-1.0, 1.0), (0.0, 6.0), (1.0, 1.3) })
        {
            var g = new ShotGroup(N(d));
            foreach (var (x, y) in Pattern) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, 50 + x * k, 50 + d * 3 + y * k)!] };
            groups.Add(g);
        }
        ShotGroups.Add(s.Doc, sheet with { Groups = groups });
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void The_card_shows_under_the_ladder_and_turns_to_weights(string lang)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(lang);
            try
            {
                string path = Path.Combine(TestHome.NewFolder("rank-ui-" + lang), "load.grtload");
                File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
                using var session = LoadSession.Open(path);
                Ladder(session);
                var store = new SideStore(TestHome.NewFolder("rank-ui-store-" + lang));
                var vm = new GroupStatsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
                vm.Open(UnitSet.Metric);
                vm.ShowLadderCommand.Execute(null);
                Assert.True(vm.HasRanking);
                var window = new Window { Content = new GroupStatsView { DataContext = vm }, Width = 1100, Height = 1400 };
                window.Show();
                for (int i = 0; i < 6; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var view = (GroupStatsView)window.Content!;
                Control Named(string n) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == n);
                Assert.True(Named("RankSection").IsEffectivelyVisible);
                Assert.True(Named("RankTable").IsEffectivelyVisible);
                Assert.True(Named("RankTargetBox").IsEffectivelyVisible);
                Assert.True(Named("RankWeightsButton").IsEffectivelyVisible);
                Assert.False(Named("RankBackButton").IsEffectivelyVisible);
                Assert.False(Named("RankWeightMr").IsEffectivelyVisible);
                var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                Assert.Contains(Loc.T("GroupStats.RankNotAdvice"), texts);
                Assert.Contains(vm.RankVerdict, texts);
                foreach (var line in vm.RankLines) Assert.Contains(line.Standing, texts);

                vm.SetWeightsCommand.Execute(null);
                for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(Named("RankBackButton").IsEffectivelyVisible);
                Assert.True(Named("RankWeightMr").IsEffectivelyVisible);
                Assert.False(Named("RankTargetBox").IsEffectivelyVisible);
                Assert.False(Named("RankWeightsButton").IsEffectivelyVisible);
                vm.BackToDistanceCommand.Execute(null);
                for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(Named("RankTargetBox").IsEffectivelyVisible);

                // not in the single-group view
                vm.ShowOneCommand.Execute(null);
                for (int i = 0; i < 4; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(Named("RankSection").IsEffectivelyVisible);
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }
}
