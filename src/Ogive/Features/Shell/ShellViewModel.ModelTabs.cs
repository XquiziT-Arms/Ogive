using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The Model panel's "Model applies to: All load tabs | This tab only".
/// With This tab only (the default, GMP; older settings files move to it too) each open load keeps
/// its own model and Kolbe options (a <see cref="ModelChoice"/>), the panel shows the active tab's and a change changes
/// that tab alone (All load tabs: one model runs every open load, as before); the load remembers it in its file with GMP's <see cref="LoadModel"/>, so a load saved by GMP with its
/// own model opens in Ogive in that model, and the other way round. The app's model (the one kept in the settings) is
/// left alone; every tab running Kolbe's model shows a small "Kolbe" tag.</summary>
public sealed partial class ShellViewModel
{
    bool _showingTab;

    /// <summary>"This tab only" instead of "All load tabs"; kept in the settings.</summary>
    [ObservableProperty] bool _modelPerTab;
    public bool ModelAllTabs => !ModelPerTab;

    /// <summary>The model and options the panel shows: the app's, or with This tab only the active tab's.</summary>
    public ModelChoice Choice => new(Bnp1 ? InteriorModel.Bnp1 : InteriorModel.Grt, Compare, HeatLoss, Covolume);

    [RelayCommand] void ModelForAllTabs() => ModelPerTab = false;
    [RelayCommand] void ModelForThisTab() => ModelPerTab = true;

    partial void OnModelPerTabChanged(bool value)
    {
        OnPropertyChanged(nameof(ModelAllTabs));
        Prefs.ModelPerTab = value;
        Prefs.Save();
        if (value)
        {
            var m = Choice;   // every tab ran the shared model: each keeps it as its own (GMP)
            foreach (var t in Tabs) Give(t, m, switched: t == ActiveTab);   // The choice is made for the tab in front
            RefreshTags();
            ShowTitle();
        }
        else
        {
            // back to All load tabs: every tab takes the model the panel shows (the active tab's), with no question (GMP)
            foreach (var t in Tabs) { t.Model = null; t.Session.ForgetModel(); t.Refresh(); }
            ApplyModel();
            ShowTitle();
        }
    }

    /// <summary>The model switch, Compare, heat loss or covolume changed in the panel: for every tab, or with This tab
    /// only for the active tab alone, which keeps it in its load.</summary>
    void ModelChanged()
    {
        if (_showingTab) return;
        if (!ModelPerTab || ActiveTab is not { } tab)
        {
            ApplyModel();
            return;
        }
        Give(tab, Choice, switched: true);
        Model.Store.SeedSettings = tab.Session.Settings;   // GMP: a seed is worked out in the shown tab's model
        RefreshTags();
        ShowTitle();   // The load counts as unsaved now, or no longer
        RefreshAfterModel();
    }

    /// <summary>The engine settings a model runs with: the app's, with that model and its Kolbe options over them (GMP's
    /// <see cref="ModelChoice.Apply"/>); Compare counts only with Kolbe's model, as the app's own settings keep it.
    /// The app's own settings object when they come out the same, so nothing is worked out again for nothing.</summary>
    public Grt.Engine.Settings SettingsFor(ModelChoice? m)
    {
        if (m == null) return Settings;
        var s = m.Apply(Settings) with { CompareGrt = m.Model == InteriorModel.Bnp1 && m.CompareGrt };
        return s == Settings ? Settings : s;
    }

    /// <summary>The settings a tab's load runs with: its own model's, or the app's.</summary>
    Grt.Engine.Settings SettingsOf(TabViewModel tab) => SettingsFor(tab.Model);

    /// <summary>The tab runs <paramref name="m"/> on its own and its load keeps it (GMP's <see cref="LoadModel.WriteQuiet"/>).
    /// <paramref name="switched"/> by the user it counts as unsaved when the load's file keeps another; a load
    /// opened never does (<see cref="LoadSession.KeepModel"/>).</summary>
    void Give(TabViewModel tab, ModelChoice m, bool switched)
    {
        tab.Model = m;
        var s = SettingsFor(m);
        if (tab.Session.Settings != s) tab.Session.Settings = s;
        tab.Session.KeepModel(m, switched);
    }

    /// <summary>The tab takes a model that came with other inputs (a recovered draft, a "what if" copy kept); the
    /// panel follows when it is the tab in front.</summary>
    void TakeModel(TabViewModel tab, ModelChoice m)
    {
        Give(tab, m, switched: true);
        if (tab == ActiveTab) ShowTab(tab);
        RefreshTags();
        tab.Refresh();
    }

    /// <summary>With This tab only, the panel shows <paramref name="tab"/>'s model (the active tab changed); nothing
    /// else changes.</summary>
    void ShowTab(TabViewModel tab)
    {
        if (!ModelPerTab) return;
        var m = tab.Model ?? Choice;
        _showingTab = true;
        try
        {
            Bnp1 = m.Model == InteriorModel.Bnp1;
            Compare = m.CompareGrt;
            HeatLoss = m.Bnp1HeatLoss;
            Covolume = m.Bnp1Covolume;
        }
        finally { _showingTab = false; }
        Model.Store.SeedSettings = tab.Session.Settings;
    }

    /// <summary>Each tab's tag: "Kolbe" on every tab running Kolbe's model, whatever the app's model is.</summary>
    void RefreshTags()
    {
        foreach (var t in Tabs)
            t.ModelTag = (t.Model?.Model ?? Settings.Model) == InteriorModel.Bnp1 ? Loc.T("W79Model.TagKolbe") : "";
    }
}
