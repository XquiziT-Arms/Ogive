using Avalonia;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Ogive.Core;

namespace Ogive.Design;

/// <summary><c>{l:T Canvas.Curves}</c>: a text of the language in use, replaced when the language changes.</summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        (serviceProvider.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget { TargetObject: StyledElement owner }
            ? new WhileInTree(Key, owner)
            : Loc.Observe(Key)).ToBinding();

    /// <summary>The text, told of language changes only while its element is in a window's tree. Loc keeps every
    /// listener in a static list, so a text in an item template (a row of a list, a line of a sheet) that listened
    /// for good kept its control alive after the row went: 40 to 80 more per load opened were counted.
    /// Coming back into the tree, the element gets the language in use then.</summary>
    sealed class WhileInTree(string key, StyledElement owner) : IObservable<string>
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            IDisposable? live = null;
            void On(object? s, LogicalTreeAttachmentEventArgs e) => live ??= Loc.Observe(key).Subscribe(observer);
            void Off(object? s, LogicalTreeAttachmentEventArgs e) { live?.Dispose(); live = null; }
            owner.AttachedToLogicalTree += On;
            owner.DetachedFromLogicalTree += Off;
            if (((ILogical)owner).IsAttachedToLogicalTree) On(null, null!);
            else observer.OnNext(Loc.T(key));   // the text from the start, before the element is shown
            return new Unsubscribe(() =>
            {
                owner.AttachedToLogicalTree -= On;
                owner.DetachedFromLogicalTree -= Off;
                Off(null, null!);
            });
        }
    }

    sealed class Unsubscribe(Action done) : IDisposable
    {
        public void Dispose() => done();
    }
}
