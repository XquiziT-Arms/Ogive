using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;

namespace Ogive.Features.Entries;

/// <summary>GMP's UBCS chart for a bullet entry (the <c>UbcsViewModel</c> of GMP's App, which Ogive does not compile; the
/// codes and their order are <see cref="Ubcs"/>, GMP's own): ten boxes, each one letter or digit picked from its list,
/// written as "H2B1B-2C4N3". Apply writes the code only when a box was changed, so a text that is not a UBCS code stays
/// as it was (GMP's <c>Changed</c>).</summary>
public sealed partial class UbcsChartViewModel : ObservableObject
{
    public UbcsChartViewModel(string name, string? code)
    {
        Name = name;
        var boxes = Ubcs.Parse(code);
        Boxes = Ubcs.Attributes.Select(a => new UbcsBoxViewModel(a.Position, boxes[a.Position - 1])).ToList();
        Attributes = Ubcs.Attributes.Select(a => new UbcsAttributeViewModel(a, this)).ToList();
        foreach (var a in Attributes) a.Refresh();
        _start = Code;
    }

    readonly string _start;

    /// <summary>A box was changed since the chart opened.</summary>
    public bool Changed => Code != _start;
    /// <summary>The bullet's maker and name, shown above the chart.</summary>
    public string Name { get; }
    public IReadOnlyList<UbcsBoxViewModel> Boxes { get; }
    public IReadOnlyList<UbcsAttributeViewModel> Attributes { get; }
    public IEnumerable<UbcsBoxViewModel> FirstBoxes => Boxes.Take(5);
    public IEnumerable<UbcsBoxViewModel> LastBoxes => Boxes.Skip(5);

    /// <summary>The code Apply writes ("H2B1B-2C4N3"; empty when no box is filled).</summary>
    public string Code => Ubcs.Format(Boxes.Select(b => b.Code).ToList());
    public string CodeText => Code.Length > 0 ? Code : "?????-?????";

    /// <summary>Puts <paramref name="code"/> into box <paramref name="position"/>.</summary>
    public void Pick(int position, char code)
    {
        Boxes[position - 1].Code = code;
        Attributes[position - 1].Refresh();
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(CodeText));
    }

    [RelayCommand]
    void Clear()
    {
        foreach (var b in Boxes) b.Code = Ubcs.Unset;
        foreach (var a in Attributes) a.Refresh();
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(CodeText));
    }
}

/// <summary>One of the ten boxes: its number and the letter or digit in it (? when none).</summary>
public sealed partial class UbcsBoxViewModel(int position, char code) : ObservableObject
{
    public int Position { get; } = position;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] char _code = code;
    public string Text => Code.ToString();
}

/// <summary>One box's list: its heading and entries.</summary>
public sealed class UbcsAttributeViewModel
{
    internal UbcsAttributeViewModel(Ubcs.Attribute a, UbcsChartViewModel owner)
    {
        Position = a.Position;
        Name = a.Name;
        Choices = new ObservableCollection<UbcsChoiceViewModel>(a.Choices.Select(c => new UbcsChoiceViewModel(c, new RelayCommand(() => owner.Pick(a.Position, c.Code)))));
        _owner = owner;
    }

    readonly UbcsChartViewModel _owner;
    public int Position { get; }
    public string Name { get; }
    public string Heading => $"{Position}  {Name}";
    public IReadOnlyList<UbcsChoiceViewModel> Choices { get; }

    internal void Refresh()
    {
        var code = _owner.Boxes[Position - 1].Code;
        foreach (var c in Choices) c.IsPicked = c.Code == code;
    }
}

/// <summary>A list entry: its letter or digit, its name, and the click that puts it in the box.</summary>
public sealed partial class UbcsChoiceViewModel(Ubcs.Choice choice, IRelayCommand pick) : ObservableObject
{
    public char Code { get; } = choice.Code;
    public string Label => $"{choice.Code}  {choice.Name}";
    public IRelayCommand PickCommand { get; } = pick;
    [ObservableProperty] bool _isPicked;
}
