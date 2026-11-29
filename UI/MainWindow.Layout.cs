using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Halcyon.Core;
using Halcyon.Services;

namespace Halcyon.UI;

/// <summary>
/// The window's layouts (settings → display → layout), and what the collection's tabs do when they don't fit.
/// "desktop": the sections across the top, as always. "tablet": a menu of the sections down the left, the page beside
/// it, as on an Android tablet. "phone": a menu of big words, one section at a time, as on an Android phone.
/// </summary>
public partial class MainWindow
{
    readonly HashSet<RadioButton> _overflow = new();
    bool _arrangeQueued;
    StackPanel? _phoneItems;
    string _lastSection = "";

    public string Layout => App.Settings.Layout is "tablet" or "phone" ? App.Settings.Layout : "desktop";

    /// <summary>The menu's sections, in order: quickplay, the collection's tabs that are on, then settings.</summary>
    public List<(string Page, string Label)> Sections()
    {
        var list = new List<(string, string)> { ("quickplay", "quickplay") };
        list.AddRange(SubNav.Children.OfType<RadioButton>()
            .Where(rb => rb.Tag is string t && (rb.Visibility == Visibility.Visible || _overflow.Contains(rb)) && (!Settings.AllTabs.Contains(t) || App.Settings.TabOn(t)))
            .Select(rb => ((string)rb.Tag, rb.Content?.ToString() ?? "")));
        list.Add(("settings", "settings"));
        return list;
    }

    /// <summary>The section a page belongs to, for lighting it in the menu (listening stats is quickplay's, library care is settings').</summary>
    string SectionOf(string page)
    {
        if (page is "stats") return "quickplay";
        if (page is "care") return "settings";
        if (page.StartsWith("web:") && WebServices.Find(page[4..]) is { } web && WebServices.PlaceOf(web) is var place && place != WebServices.OwnTab) return place;
        return page;
    }

    /// <summary>Lays the window out for the layout chosen in settings, staying on the same page.</summary>
    public void ApplyLayout()
    {
        var layout = Layout;
        TopNav.Visibility = layout == "desktop" ? Visibility.Visible : Visibility.Collapsed;
        Rail.Visibility = layout == "tablet" ? Visibility.Visible : Visibility.Collapsed;
        MinWidth = LayoutMinWidth;
        if (Width < MinWidth) Width = MinWidth;
        var page = _page;
        if (page == "") return;   // not shown yet: the first Navigate lays it out
        _page = "";
        Navigate(layout == "phone" ? "home" : page == "home" ? "quickplay" : page, push: false);
    }

    void AfterNavigate()
    {
        if (_page != "home") _lastSection = SectionOf(_page);
        PaintMenus();
        ArrangeTabsSoon();
        // scrolling sideways: the tab you're on is brought into view
        if (Layout == "desktop" && App.Settings.TabOverflow != "more")
            SubNav.Children.OfType<RadioButton>().FirstOrDefault(rb => rb.IsChecked == true)?.BringIntoView();
    }

    /// <summary>The collection's tabs changed (switched on or off, a tab of your own, a streaming service): the menus follow.</summary>
    void SectionsChanged()
    {
        PaintMenus();
        ArrangeTabsSoon();
    }

    // ---------- the tablet's menu down the left, and the phone's menu page ----------

    RadioButton MenuWord(string page, string label, double size, bool lit)
    {
        var b = new RadioButton
        {
            Content = label, Tag = page, Style = (Style)FindResource("NavBig"), FontSize = size, GroupName = "menu-" + size,
            IsChecked = lit, Margin = new Thickness(0, 0, 0, size > 40 ? 4 : 2), HorizontalAlignment = HorizontalAlignment.Left
        };
        b.Click += (_, _) => Navigate(page);
        return b;
    }

    void PaintMenus()
    {
        var lit = SectionOf(_page);
        if (Layout == "tablet")
        {
            RailItems.Children.Clear();
            foreach (var (page, label) in Sections()) RailItems.Children.Add(MenuWord(page, label, 34, page == lit));
        }
        if (_phoneItems != null)
        {
            _phoneItems.Children.Clear();
            // the section you were last in stays bright, the rest recede (as on the phone)
            foreach (var (page, label) in Sections()) _phoneItems.Children.Add(MenuWord(page, label, 54, page == _lastSection));
        }
    }

    /// <summary>The phone layout's home: the sections as one tall column of big lowercase words.</summary>
    FrameworkElement PhoneMenu()
    {
        _phoneItems = new StackPanel { Margin = new Thickness(28, 0, 0, 24) };
        PaintMenus();
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _phoneItems };
    }

    /// <summary>The words on the menu now (tablet: the rail; phone: the home page), for the self-test.</summary>
    public List<string> MenuShown => (Layout == "tablet" ? RailItems : _phoneItems)?.Children.OfType<RadioButton>().Select(b => (string)b.Tag).ToList() ?? new();

    /// <summary>The narrowest the window may be in this layout.</summary>
    public double LayoutMinWidth => Layout switch { "phone" => 640, "tablet" => 900, _ => 1080 };

    /// <summary>Whether the bar at the bottom is folded in two (a narrow window).</summary>
    public bool BarFolded { get; private set; }

    /// <summary>
    /// The bar at the bottom: on a wide window, the drop targets, what's playing and the buttons side by side; on a
    /// narrow one, what's playing across the top and the drop targets and buttons below it, so nothing is cut off.
    /// </summary>
    void ArrangeTransport()
    {
        var fold = ActualWidth > 0 && ActualWidth < 1180;
        if (fold == BarFolded && BarGrid.Tag != null) return;
        BarFolded = fold;
        BarGrid.Tag = "arranged";
        BarGrid.Height = fold ? double.NaN : 80;
        BarGrid.ColumnDefinitions[0].Width = fold ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        BarGrid.ColumnDefinitions[1].Width = fold ? new GridLength(0) : new GridLength(460);
        BarGrid.RowDefinitions[0].Height = fold ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(BarNow, fold ? 0 : 1);
        Grid.SetColumnSpan(BarNow, fold ? 3 : 1);
        BarNow.Margin = fold ? new Thickness(18, 10, 22, 0) : new Thickness(0);
        Grid.SetRow(BarLeft, fold ? 1 : 0);
        Grid.SetRow(BarRight, fold ? 1 : 0);
        BarLeft.Margin = fold ? new Thickness(18, 4, 0, 8) : new Thickness(18, 0, 0, 0);
        BarRight.Margin = fold ? new Thickness(0, 4, 22, 8) : new Thickness(0, 0, 22, 0);
        if (BarNow.Visibility != Visibility.Visible) BarNow.Visibility = fold ? Visibility.Collapsed : Visibility.Hidden;
    }

    // ---------- collection tabs that don't fit ----------

    void ArrangeTabsSoon()
    {
        if (_arrangeQueued) return;
        _arrangeQueued = true;
        Dispatcher.BeginInvoke(() => { _arrangeQueued = false; ArrangeTabs(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The tabs put under "more" because they don't fit (for the self-test).</summary>
    public List<string> TabsUnderMore => _overflow.Select(rb => (string)rb.Tag).ToList();

    /// <summary>
    /// With "more": the tabs that fit stay, and the rest go in the "more" menu (the tab you're on always stays).
    /// With scrolling: every tab stays on its line, and the line scrolls sideways (the mouse wheel moves it).
    /// </summary>
    public void ArrangeTabs()
    {
        foreach (var rb in _overflow)
            if (rb.Tag is string t && (!Settings.AllTabs.Contains(t) || App.Settings.TabOn(t))) rb.Visibility = Visibility.Visible;
        _overflow.Clear();
        MoreTab.Visibility = Visibility.Collapsed;
        if (Layout != "desktop" || App.Settings.TabOverflow != "more") return;

        var shown = SubNav.Children.OfType<RadioButton>().Where(rb => rb.Visibility == Visibility.Visible).ToList();
        double Width(FrameworkElement e) { e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return e.DesiredSize.Width; }
        var room = SubNavRow.ActualWidth > 0 ? SubNavRow.ActualWidth : HeaderArea.ActualWidth - 28;
        if (room <= 0 || shown.Sum(Width) <= room) return;
        MoreTab.Visibility = Visibility.Visible;
        room -= Width(MoreTab) + MoreTab.Margin.Right;
        var lit = shown.FirstOrDefault(rb => rb.IsChecked == true);
        var used = lit != null ? Width(lit) : 0;
        foreach (var rb in shown.Where(rb => rb != lit))
        {
            var w = Width(rb);
            if (used + w <= room) { used += w; continue; }
            _overflow.Add(rb);
            rb.Visibility = Visibility.Collapsed;
        }
        if (_overflow.Count == 0) MoreTab.Visibility = Visibility.Collapsed;
    }

    void MoreTab_Click(object sender, RoutedEventArgs e)
    {
        MoreTab.IsChecked = false;
        var m = new ContextMenu { PlacementTarget = MoreTab, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var rb in SubNav.Children.OfType<RadioButton>().Where(_overflow.Contains))
        {
            var page = (string)rb.Tag;
            m.Items.Add(Menus.Item(rb.Content?.ToString() ?? page, () => Navigate(page)));
        }
        m.IsOpen = true;
    }

    /// <summary>What the back button does.</summary>
    public void GoBack() => Back_Click(this, new RoutedEventArgs());

    void SubNav_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (SubNavScroll.ExtentWidth <= SubNavScroll.ViewportWidth) return;
        SubNavScroll.ScrollToHorizontalOffset(SubNavScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }
}
