using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.SelfTest;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>Late merge: the virtual lists of rows under the keyboard reach check.</summary>
public sealed class LateIntegUiTests
{
    [Fact]
    public void Tab_walks_a_virtual_list_of_rows_in_order_to_its_last_row_and_on()
    {
        HeadlessUi.Run(() =>
        {
            var list = new ItemsControl
            {
                ItemsSource = Enumerable.Range(0, 40).Select(i => $"row {i}").ToList(),
                ItemTemplate = new FuncDataTemplate<string>((_, _) => new Button { [!ContentControl.ContentProperty] = new Avalonia.Data.Binding(".") }),
            };
            list.Classes.Add("rows");
            var top = new Button { Content = "Top" };
            var bottom = new Button { Content = "Bottom" };
            var window = new Window
            {
                Width = 400, Height = 200,
                Content = new ScrollViewer { Content = new StackPanel { Children = { top, list, bottom } } },
            };
            window.Show();
            Settle();
            try
            {
                Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
                Assert.True(list.GetRealizedContainers().Count() < 40);   // only the rows in view are made
                Assert.Empty(KeyAudit.Check(window, "rows"));
                top.Focus(NavigationMethod.Tab);
                var order = new List<string>();
                for (int i = 0; i < 42; i++)
                {
                    var at = (InputElement)window.FocusManager!.GetFocusedElement()!;
                    at.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Tab, Source = at });
                    window.UpdateLayout();
                    order.Add(((Button)window.FocusManager.GetFocusedElement()!).Content?.ToString() ?? "");
                }
                Assert.Equal([.. Enumerable.Range(0, 40).Select(i => $"row {i}"), "Bottom", "Top"], order);
            }
            finally { window.Close(); }
        });
    }
}
