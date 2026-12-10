using Android.Content;
using Android.Graphics;
using Android.Views;
using Halcyon.Core;

namespace Halcyon.Droid;

public enum RowKind { Item, Caption, Strip, Text, Menu, Cover }

/// <summary>One line of any list or one tile of any grid; every screen is just a function that produces these.</summary>
public class Row
{
    public RowKind Kind;
    public string Title = "", Sub = "", Trail = "", Lead = "", Art = "";
    public int ArtShape;              // 0 no picture, 1 square, 2 poster (2:3), 3 wide (16:9)
    public Action? Click, Long;
    public Action? Swipe;             // a tile that can be swiped away sideways (an open app, to close it)
    public Track? Rate;               // shows the like/dislike heart for this song
    public Func<bool>? IsCurrent;     // drawn in the accent colour while true
    public Func<bool>? Dot;           // a home-menu word with a small accent dot after it while true (an app with a notification waiting)
    public bool Dim;
    public List<Row>? Strip;          // Kind == Strip: tiles in a sideways-scrolling row

    public static Row Caption(string text) => new() { Kind = RowKind.Caption, Title = text };
    public static Row Note(string text) => new() { Kind = RowKind.Text, Title = text };
}

/// <summary>What a page shows right now: a list, or a grid when GridDp (the tile width) is set.</summary>
public record Content(List<Row> Rows, int GridDp = 0, float Ratio = 1f, string Empty = "");

/// <summary>An image that keeps a fixed height-to-width ratio.</summary>
public class AspectImage : ImageView
{
    public float Ratio = 1f;
    public AspectImage(Context c) : base(c) => SetScaleType(ScaleType.CenterCrop);
    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var w = MeasureSpec.GetSize(widthMeasureSpec);
        SetMeasuredDimension(w, (int)(w * Ratio));
    }
}

public class TileView : LinearLayout
{
    readonly AspectImage _art;
    readonly TextView _title, _sub;
    Row? _row;

    public TileView(Context c) : base(c)
    {
        Orientation = Orientation.Vertical;
        SetPadding(Th.Dp(6), Th.Dp(6), Th.Dp(6), Th.Dp(8));
        _art = new AspectImage(c);
        _title = Ui.Text(c, "", 13, Th.Fg);
        _sub = Ui.Text(c, "", 12, Th.FgDim);
        AddView(_art, Ui.Fill());
        _title.SetPadding(0, Th.Dp(5), 0, 0);
        AddView(_title, Ui.Fill());
        AddView(_sub, Ui.Fill());
        Background = Ui.Ripple();
        Click += (_, _) => _row?.Click?.Invoke();
        LongClick += (_, e) => { e.Handled = _row?.Long != null; _row?.Long?.Invoke(); };
        _slop = ViewConfiguration.Get(c)!.ScaledTouchSlop;
    }

    // Swiping a tile away (Row.Swipe): the tile follows the finger sideways, and past a third of its width, or
    // flicked, it goes; otherwise it springs back. Up-and-down movement is left to the grid, which scrolls.
    readonly int _slop;
    float _downX, _downY, _lastX;
    long _lastAt;
    float _speed;
    bool _dragging;

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e == null || _row?.Swipe == null) return base.DispatchTouchEvent(e);
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _downX = _lastX = e.RawX; _downY = e.RawY; _lastAt = e.EventTime; _speed = 0; _dragging = false;
                break;
            case MotionEventActions.Move:
                float dx = e.RawX - _downX, dy = e.RawY - _downY;
                if (!_dragging && Math.Abs(dx) > _slop && Math.Abs(dx) > Math.Abs(dy) * 1.5f)
                {
                    _dragging = true;
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    // the press that began is called off: no tap, no long press
                    var cancel = MotionEvent.Obtain(e)!;
                    cancel.Action = MotionEventActions.Cancel;
                    base.DispatchTouchEvent(cancel);
                    cancel.Recycle();
                }
                if (_dragging)
                {
                    if (e.EventTime > _lastAt) _speed = (e.RawX - _lastX) / (e.EventTime - _lastAt);   // px per ms
                    _lastX = e.RawX; _lastAt = e.EventTime;
                    TranslationX = dx;
                    Alpha = Math.Max(0.15f, 1 - Math.Abs(dx) / Math.Max(1, Width));
                    return true;
                }
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                if (_dragging)
                {
                    _dragging = false;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    var moved = TranslationX;
                    var away = e.ActionMasked == MotionEventActions.Up && (Math.Abs(moved) > Width / 3f || (Math.Abs(_speed) > 0.9f && Math.Sign(_speed) == Math.Sign(moved)));
                    if (away)
                    {
                        var swiped = _row;
                        Animate()!.TranslationX(Math.Sign(moved) * Width * 1.2f).Alpha(0).SetDuration(140).WithEndAction(new Java.Lang.Runnable(() => swiped?.Swipe?.Invoke())).Start();
                    }
                    else Animate()!.TranslationX(0).Alpha(1).SetDuration(160).Start();
                    return true;
                }
                break;
        }
        return base.DispatchTouchEvent(e);
    }

    public void Bind(Row r, float ratio, int widthPx)
    {
        _row = r;
        // a tile used again for another row starts where a tile belongs, whatever was done to the last one
        Animate()?.Cancel();
        TranslationX = 0;
        Alpha = 1;
        _art.Ratio = ratio;
        _title.Text = r.Title;
        _sub.Text = r.Sub;
        _sub.Visibility = r.Sub == "" ? ViewStates.Gone : ViewStates.Visible;
        Art.Into(_art, r.Art, Math.Max(widthPx, Th.Dp(120)));
    }
}

public class RowView : LinearLayout
{
    readonly TextView _lead, _title, _sub, _trail;
    readonly ImageView _art, _heart;
    Row? _row;

    public RowView(Context c) : base(c)
    {
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.CenterVertical);
        SetPadding(Th.Dp(16), Th.Dp(7), Th.Dp(6), Th.Dp(7));
        SetMinimumHeight(Th.Dp(52));
        _lead = Ui.Text(c, "", 14, Th.FgFaint);
        _art = new ImageView(c);
        _art.SetScaleType(ImageView.ScaleType.CenterCrop);
        _title = Ui.Text(c, "", 16, Th.Fg);
        _sub = Ui.Text(c, "", 13, Th.FgDim, null, 3);
        _trail = Ui.Text(c, "", 13, Th.FgDim);
        _heart = new ImageView(c);
        _heart.SetPadding(Th.Dp(10), Th.Dp(10), Th.Dp(10), Th.Dp(10));
        _heart.Background = Ui.Ripple(true);
        _heart.Click += (_, _) => { if (_row?.Rate is { } t) App.Lib.Rate(new[] { t }, t.Rating == 0 ? 1 : t.Rating == 1 ? -1 : 0); };

        AddView(_lead, new LayoutParams(Th.Dp(36), ViewGroup.LayoutParams.WrapContent));
        AddView(_art);
        var text = Ui.Column(c, _title, _sub);
        text.SetPadding(0, 0, Th.Dp(8), 0);
        AddView(text, Ui.Weight());
        AddView(_trail, Ui.Wrap());
        AddView(_heart, new LayoutParams(Th.Dp(42), Th.Dp(42)));
        var spacer = new View(c);
        AddView(spacer, new LayoutParams(Th.Dp(10), 1));

        Background = Ui.Ripple();
        Click += (_, _) => _row?.Click?.Invoke();
        LongClick += (_, e) => { e.Handled = _row?.Long != null; _row?.Long?.Invoke(); };
    }

    public void Bind(Row r)
    {
        _row = r;
        var current = r.IsCurrent?.Invoke() == true;
        _title.Text = r.Title;
        _title.SetTextColor(current ? Th.Accent : r.Dim ? Th.FgFaint : Th.Fg);
        _sub.Text = r.Sub;
        _sub.Visibility = r.Sub == "" ? ViewStates.Gone : ViewStates.Visible;
        _trail.Text = r.Trail;
        _lead.Text = r.Lead;
        _lead.Visibility = r.Lead == "" ? ViewStates.Gone : ViewStates.Visible;

        if (r.ArtShape == 0) _art.Visibility = ViewStates.Gone;
        else
        {
            int h = Th.Dp(r.ArtShape == 2 ? 66 : 46), w = r.ArtShape == 2 ? Th.Dp(44) : r.ArtShape == 3 ? Th.Dp(82) : h;
            _art.Visibility = ViewStates.Visible;
            _art.LayoutParameters = new LayoutParams(w, h) { RightMargin = Th.Dp(12) };
            Art.Into(_art, r.Art, Th.Dp(96));
        }

        if (r.Rate is { } t)
        {
            _heart.Visibility = ViewStates.Visible;
            Ui.SetIcon(_heart, t.Rating > 0 ? IconKind.HeartFull : t.Rating < 0 ? IconKind.HeartBroken : IconKind.Heart,
                t.Rating > 0 ? Th.Accent : t.Rating < 0 ? Th.FgDim : Th.FgFaint);
        }
        else _heart.Visibility = ViewStates.Gone;
    }
}

public class LongAction(Action act) : Java.Lang.Object, View.IOnLongClickListener
{
    public bool OnLongClick(View? v) { act(); return true; }
}

/// <summary>A click listener that can be replaced each time a recycled view is bound to another row.</summary>
public class ClickAction(Action act) : Java.Lang.Object, View.IOnClickListener
{
    public void OnClick(View? v) => act();
}

public class RowAdapter : BaseAdapter
{
    readonly Context _c;
    List<Row> _rows = new();
    public float Ratio = 1f;
    public bool Tiles;
    public int TileWidthPx;

    public RowAdapter(Context c) => _c = c;

    public void Set(List<Row> rows) { _rows = rows; NotifyDataSetChanged(); }
    public override int Count => _rows.Count;
    public override Java.Lang.Object? GetItem(int position) => null;
    public override long GetItemId(int position) => position;
    public override int ViewTypeCount => 6;
    public override int GetItemViewType(int position) => (int)_rows[position].Kind;
    public override bool IsEnabled(int position) => false;   // rows handle their own taps
    public override bool AreAllItemsEnabled() => false;

    public override View? GetView(int position, View? convertView, ViewGroup? parent)
    {
        var r = _rows[position];
        if (Tiles)
        {
            var tile = convertView as TileView ?? new TileView(_c);
            tile.Bind(r, Ratio, TileWidthPx);
            return tile;
        }
        switch (r.Kind)
        {
            case RowKind.Menu:
                // One entry of the home menu: a very large light lowercase word on its own line.
                var word = convertView as TextView ?? Ui.Text(_c, "", 54, Th.Fg, Th.Light);
                // Sized so the whole menu fills the screen: as tall as an even share of the height allows,
                // but never so big that the longest word ("quickplay") runs off the side.
                var share = (Th.MenuH - Th.Dp(170)) / Math.Max(1, _rows.Count);
                var widest = (Th.MenuW - Th.Dp(40)) / 4.75f;
                // As the phone's home screen (on a phone, not beside the page on a tablet) the words are as big as the
                // width allows and stacked tightly, like a Zune's menu; the menu scrolls.
                var zune = HomeScreen.On && !Th.Wide;
                var size = zune ? widest : Math.Min(share * 0.72f, widest);
                word.SetTextSize(Android.Util.ComplexUnitType.Px, size);
                // tightly: each line is barely taller than its letters. The font leaves room above lowercase letters
                // that the line above's descenders can use, so the word is drawn a little higher in a shorter row.
                if (zune) { word.SetPadding(Th.Dp(20), -(int)(size * 0.10f), Th.Dp(12), 0); word.SetHeight((int)(size * 1.04f)); }
                else word.SetPadding(Th.Dp(20), 0, Th.Dp(12), (int)(size * 0.12f));
                word.SetIncludeFontPadding(false);
                if (r.Dot?.Invoke() == true)
                {
                    var dotted = new Android.Text.SpannableString(r.Title + " ●");
                    dotted.SetSpan(new Android.Text.Style.ForegroundColorSpan(Th.Accent), r.Title.Length, dotted.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
                    dotted.SetSpan(new Android.Text.Style.SuperscriptSpan(), r.Title.Length, dotted.Length(), Android.Text.SpanTypes.ExclusiveExclusive);   // raised, so it isn't read as a full stop
                    dotted.SetSpan(new Android.Text.Style.RelativeSizeSpan(0.28f), r.Title.Length, dotted.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
                    word.TextFormatted = dotted;
                    word.ContentDescription = r.Title + ", has notifications";
                }
                else { word.Text = r.Title; word.ContentDescription = null; }
                word.SetTextColor(r.IsCurrent?.Invoke() == false ? Th.FgDim : Th.Fg);
                word.Background = Ui.Ripple();
                word.SetOnClickListener(null);
                word.Clickable = true;
                word.Tag = null;
                var menuRow = r;
                word.SetOnClickListener(new ClickAction(() => menuRow.Click?.Invoke()));
                word.SetOnLongClickListener(menuRow.Long == null ? null : new LongAction(menuRow.Long));
                word.LongClickable = menuRow.Long != null;
                return word;
            case RowKind.Cover:
                // An album's cover at the top of its page, large: a little over half the page's width (less on a wide
                // screen, where it would push the songs off the page). A tap plays the album.
                var frame = convertView as FrameLayout;
                AspectImage picture;
                if (frame == null)
                {
                    frame = new FrameLayout(_c);
                    frame.SetPadding(Th.Dp(16), Th.Dp(6), Th.Dp(16), Th.Dp(14));
                    picture = new AspectImage(_c);
                    picture.SetBackgroundColor(Th.BgAlt);
                    frame.AddView(picture);
                }
                else picture = (AspectImage)frame.GetChildAt(0)!;
                var side = Math.Min((int)((parent?.Width > 0 ? parent.Width : Th.ScreenW) * 0.58f), Th.Dp(300));
                picture.LayoutParameters = new FrameLayout.LayoutParams(side, side);
                Art.Into(picture, r.Art, side);
                picture.ContentDescription = r.Title;
                var coverRow = r;
                picture.SetOnClickListener(new ClickAction(() => coverRow.Click?.Invoke()));
                picture.SetOnLongClickListener(coverRow.Long == null ? null : new LongAction(coverRow.Long));
                picture.LongClickable = coverRow.Long != null;
                return frame;
            case RowKind.Caption:
                var cap = convertView as TextView ?? Ui.Caption(_c, "");
                cap.Text = r.Title;
                return cap;
            case RowKind.Text:
                var note = convertView as TextView ?? Ui.Text(_c, "", 14, Th.FgDim, null, 0);
                note.SetPadding(Th.Dp(16), Th.Dp(6), Th.Dp(16), Th.Dp(10));
                note.Text = r.Title;
                return note;
            case RowKind.Strip:
                // tiles wrap onto as many lines as they need: nothing scrolls sideways
                var line = convertView as FlowLayout ?? new FlowLayout(_c) { TileDp = 124 };
                line.RemoveAllViews();
                line.SetPadding(Th.Dp(10), 0, Th.Dp(10), 0);
                foreach (var t in r.Strip ?? new())
                {
                    var tile = new TileView(_c);
                    tile.Bind(t, 1f, Th.Dp(124));
                    line.AddView(tile);
                }
                return line;
            default:
                var row = convertView as RowView ?? new RowView(_c);
                row.Bind(r);
                return row;
        }
    }
}

/// <summary>
/// A screen: optional back arrow + big lowercase title, optional action links and filter chips, then a list or grid
/// that is rebuilt from a function whenever the library changes.
/// </summary>
public class Page : LinearLayout
{
    public readonly MainActivity A;
    readonly FlowLayout _actions, _chips;
    readonly ListView _list;
    readonly GridView _grid, _cols;
    readonly RowAdapter _colsAdapter;
    readonly View? _back;
    readonly TextView _empty, _subtitle;
    readonly TextView? _title;
    readonly RowAdapter _listAdapter, _gridAdapter;
    Func<Content>? _content;
    Func<IEnumerable<string>>? _chipSource;
    Func<string>? _chipCurrent;
    Action<string>? _chipSelect;

    /// <summary>Rebuild (not just repaint) when a rating changes: for screens that list liked songs.</summary>
    public bool ReloadOnRatings;
    /// <summary>The downloads page: redrawn as the song being downloaded arrives.</summary>
    public bool ShowsDownloads;
    public Func<string>? Subtitle;
    public Func<string>? TitleSource;
    public Action? Closed;
    /// <summary>
    /// A page of the phone's own settings: what it shows can change behind its back (one of Android's pages it sent
    /// the user to, the pull-down, another app), so it is read again whenever Phoenix is come back to.
    /// </summary>
    public bool FollowsPhone;

    public Page(MainActivity a, string? title = null) : base(a)
    {
        A = a;
        Orientation = Orientation.Vertical;
        SetBackgroundColor(Th.Bg);
        Clickable = true;

        if (title != null)
        {
            // as the phone's home screen, a page's name is much bigger too, as on a Zune
            _title = Ui.Text(a, title.ToLowerInvariant(), HomeScreen.On && !Th.Wide ? 46 : 30, Th.Fg, Th.Light);
            _title.SetPadding(0, 0, Th.Dp(16), Th.Dp(2));
            if (HomeScreen.On && !Th.Wide)
            {
                // a name too long for the screen at this size runs off the edge and fades out, as on a Zune, rather
                // than losing its end to "…" after nine letters
                _title.Ellipsize = null;
                _title.SetHorizontallyScrolling(true);
                _title.HorizontalFadingEdgeEnabled = true;
                _title.SetFadingEdgeLength(Th.Dp(40));
            }
            _back = Ui.Icon(a, IconKind.Back, Th.Fg, 22, a.Pop, 12);
            var head = Ui.RowOf(a, _back, _title);
            head.SetPadding(Th.Dp(2), Th.Dp(2), 0, 0);
            // on a phone the bar with the search button is only on the menu, so every page carries one of its own
            if (!Th.Wide && !title.Equals("search", StringComparison.OrdinalIgnoreCase))
            {
                _title.LayoutParameters = Ui.Weight();
                var find = Ui.Icon(a, IconKind.Search, Th.Fg, 20, () => a.Push(Screens.Search(a)), 11);
                find.ContentDescription = "search";
                head.AddView(find);
            }
            AddView(head, Ui.Fill());
        }
        _subtitle = Ui.Text(a, "", 13, Th.FgDim, null, 2);   // a second line when it must: its end (where an album says "downloaded") used to be cut off on a phone
        _subtitle.SetPadding(Th.Dp(16), 0, Th.Dp(16), Th.Dp(4));
        _subtitle.Visibility = ViewStates.Gone;
        AddView(_subtitle, Ui.Fill());

        // As on the desktop, top to bottom: the page's tabs, its action links, then the bar to filter, show and sort by.
        // tabs and action links wrap onto a second line when they don't fit: nothing scrolls sideways
        _chips = new FlowLayout(a) { Visibility = ViewStates.Gone };
        _chips.SetPadding(Th.Dp(8), 0, Th.Dp(8), 0);
        AddView(_chips, Ui.Fill());

        _actions = new FlowLayout(a);
        _actions.SetPadding(Th.Dp(4), 0, Th.Dp(4), 0);
        AddView(_actions, Ui.Fill());

        _filterReload = Reload;
        _filter = Ui.Input(a, "filter");
        _filter.SetTextSize(Android.Util.ComplexUnitType.Sp, 14 * Th.Scale);
        _filter.SetPadding(Th.Dp(10), Th.Dp(6), Th.Dp(10), Th.Dp(6));
        var box = new Android.Graphics.Drawables.GradientDrawable();
        box.SetColor(Th.BgAlt);
        _filter.Background = box;
        _filter.TextChanged += (_, _) =>
        {
            if (_settingFilter || _view == null || _view.Text == (_filter.Text ?? "")) return;
            _view.Text = _filter.Text ?? "";
            // redraw a moment after the last key, so typing stays smooth on a long list
            HalcyonApp.Main.RemoveCallbacks(_filterReload);
            HalcyonApp.Main.PostDelayed(_filterReload, 220);
        };
        _showLink = Ui.Link(a, "", () => PickShow());
        _sortLink = Ui.Link(a, "", () => PickSort());
        _directionLink = Ui.Link(a, "▲", () => { if (_view != null) { _view.SortBy(_view.Sort); Reload(); } });
        _bar = Ui.RowOf(a);
        // the box in line with the list under it, at both ends (the links beside it bring their own space)
        _bar.SetPadding(Th.Dp(16), Th.Dp(2), Th.Dp(6), Th.Dp(4));
        var filterAt = Ui.Weight();
        filterAt.RightMargin = Th.Dp(10);
        _bar.AddView(_filter, filterAt);
        _bar.AddView(_showLink);
        _bar.AddView(_sortLink);
        _bar.AddView(_directionLink);
        _bar.Visibility = ViewStates.Gone;
        AddView(_bar, Ui.Fill());

        var body = new FrameLayout(a);
        _listAdapter = new RowAdapter(a);
        _list = new ListView(a) { Divider = null, Adapter = _listAdapter };
        _list.SetSelector(Android.Resource.Color.Transparent);
        _gridAdapter = new RowAdapter(a) { Tiles = true };
        _grid = new GridView(a) { Adapter = _gridAdapter, Visibility = ViewStates.Gone };
        _grid.SetNumColumns(-1);   // auto-fit
        _grid.StretchMode = StretchMode.StretchColumnWidth;
        _grid.SetSelector(Android.Resource.Color.Transparent);
        _grid.SetPadding(Th.Dp(8), 0, Th.Dp(8), 0);
        // on a wide screen, a plain list (artists, albums, songs) flows into side-by-side columns instead of one stretched one
        _colsAdapter = new RowAdapter(a);
        _cols = new GridView(a) { Adapter = _colsAdapter, Visibility = ViewStates.Gone };
        _cols.SetNumColumns(-1);
        _cols.SetColumnWidth(Th.Dp(380));
        _cols.StretchMode = StretchMode.StretchColumnWidth;
        _cols.SetSelector(Android.Resource.Color.Transparent);
        _cols.SetPadding(Th.Dp(4), 0, Th.Dp(4), 0);
        _empty = Ui.Text(a, "", 15, Th.FgDim, null, 0);
        _empty.SetPadding(Th.Dp(24), Th.Dp(40), Th.Dp(24), 0);
        _empty.Gravity = GravityFlags.CenterHorizontal;
        _empty.Visibility = ViewStates.Gone;
        body.AddView(_list);
        body.AddView(_grid);
        body.AddView(_cols);
        body.AddView(_empty);
        AddView(body, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
    }

    // ---------- the filter / show / sort bar ----------

    readonly LinearLayout _bar;
    readonly EditText _filter;
    readonly TextView _showLink, _sortLink, _directionLink;
    readonly Action _filterReload;
    Halcyon.Core.ViewChoice? _view;
    (string Key, string Label)[] _sorts = Array.Empty<(string, string)>(), _shows = Array.Empty<(string, string)>();
    bool _barUsed, _settingFilter;

    /// <summary>
    /// Says what this page can be filtered, shown and sorted by; the bar under the tabs is set up to match. Called
    /// while the page's rows are being built (a page whose current tab does not call it shows no bar). Returns no
    /// links: the bar has taken their place.
    /// </summary>
    public List<(string label, Action act)> Opts(Halcyon.Core.ViewChoice view, (string Key, string Label)[] sorts, (string Key, string Label)[] shows)
    {
        _view = view; _sorts = sorts; _shows = shows;
        _barUsed = true;
        return new List<(string, Action)>();
    }

    static string LabelOf((string Key, string Label)[] choices, string key) => choices.FirstOrDefault(c => c.Key == key).Label ?? choices.FirstOrDefault().Label ?? "";

    void ShowBar()
    {
        _bar.Visibility = _barUsed && _view != null ? ViewStates.Visible : ViewStates.Gone;
        if (!_barUsed || _view == null) return;
        if ((_filter.Text ?? "") != _view.Text) { _settingFilter = true; _filter.Text = _view.Text; _settingFilter = false; }
        _showLink.Visibility = _shows.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        _showLink.Text = LabelOf(_shows, _view.Show) + " ▾";
        _showLink.SetTextColor(_view.Show == "" ? Th.Fg : Th.Accent);
        _sortLink.Visibility = _directionLink.Visibility = _sorts.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        _sortLink.Text = "by " + LabelOf(_sorts, _view.Sort) + " ▾";
        _directionLink.Text = _view.Descending ? "▼" : "▲";
        _directionLink.SetTextColor(_view.Descending ? Th.Accent : Th.Fg);
    }

    void PickShow()
    {
        if (_view == null) return;
        var view = _view;
        Ui.Menu(Context!, "Show", _shows.Select(c => ((view.Show == c.Key ? "●  " : "") + c.Label, (Action)(() => { view.ShowOnly(c.Key); Reload(); }))).ToArray());
    }

    void PickSort()
    {
        if (_view == null) return;
        var view = _view;
        Ui.Menu(Context!, "Sort by", _sorts.Select(c => ((view.Sort == c.Key ? "●  " : "") + c.Label, (Action)(() => { if (view.Sort != c.Key) view.SortBy(c.Key); Reload(); }))).ToArray());
    }

    int _topCount;

    /// <summary>Adds a view (e.g. a search box) under the title, above the list.</summary>
    public Page Above(View v)
    {
        var lp = Ui.Fill();
        lp.LeftMargin = lp.RightMargin = Th.Dp(14);
        AddView(v, (_title != null ? 1 : 0) + _topCount++, lp);
        return this;
    }

    public Page Actions(params (string label, Action act)[] buttons)
    {
        _actions.RemoveAllViews();
        foreach (var (label, act) in buttons) _actions.AddView(Ui.Link(Context!, label, act, true));
        return this;
    }

    public Page Chips(Func<IEnumerable<string>> all, Func<string> current, Action<string> select)
    {
        _chipSource = all; _chipCurrent = current; _chipSelect = select;
        _chips.Visibility = ViewStates.Visible;
        return this;
    }

    public Page Show(Func<Content> content) { _content = content; Reload(); return this; }
    /// <summary>The rows the page would show now (for finding a setting across pages).</summary>
    public List<Row> RowsNow() { try { return _content?.Invoke().Rows ?? new(); } catch { return new(); } }
    public Page List(Func<List<Row>> rows, string empty = "") => Show(() => new Content(rows(), 0, 1f, empty));
    public Page Grid(Func<List<Row>> rows, int tileDp, float ratio, string empty = "") => Show(() => new Content(rows(), tileDp, ratio, empty));

    /// <summary>A section's first page beside the menu on a wide screen: there is nothing to go back to from it.</summary>
    public void HideBack()
    {
        if (_back == null || _title == null) return;
        _back.Visibility = ViewStates.Gone;
        _title.SetPadding(Th.Dp(14), _title.PaddingTop, _title.PaddingRight, _title.PaddingBottom);
    }

    /// <summary>Back to the top of the list (the Home button, on the menu).</summary>
    public void ToTop() => _list.Post(() => { _list.SetSelection(0); _list.SmoothScrollBy(0, 0); });   // after a reload under way has settled; and stops a fling

    /// <summary>Rebuilds the rows from the library.</summary>
    public void Reload()
    {
        if (_content == null) return;
        _barUsed = false;
        var c = _content();   // first: building the content may settle which chip is selected
        ShowBar();
        if (TitleSource != null && _title != null) _title.Text = TitleSource().ToLowerInvariant();
        if (Subtitle != null)
        {
            var s = Subtitle();
            _subtitle.Text = s;
            _subtitle.Visibility = s == "" ? ViewStates.Gone : ViewStates.Visible;
        }
        if (_chipSource != null)
        {
            _chips.RemoveAllViews();
            var cur = _chipCurrent!();
            foreach (var chip in _chipSource())
            {
                var t = Ui.Text(Context!, chip, 19, chip == cur ? Th.Fg : Th.FgFaint, Th.Light);
                t.SetPadding(Th.Dp(8), Th.Dp(2), Th.Dp(10), Th.Dp(8));
                t.Click += (_, _) => { _chipSelect!(chip); Reload(); };
                _chips.AddView(t);
            }
        }
        var grid = c.GridDp > 0;
        var cols = !grid && Th.Wide && c.Rows.Count >= 6 && c.Rows.All(r => r.Kind == RowKind.Item);
        _grid.Visibility = grid ? ViewStates.Visible : ViewStates.Gone;
        _cols.Visibility = cols ? ViewStates.Visible : ViewStates.Gone;
        _list.Visibility = grid || cols ? ViewStates.Gone : ViewStates.Visible;
        if (cols) _colsAdapter.Set(c.Rows);
        if (grid)
        {
            _grid.SetColumnWidth(Th.Dp(c.GridDp));
            _gridAdapter.Ratio = c.Ratio;
            _gridAdapter.TileWidthPx = Th.Dp(c.GridDp);
            _gridAdapter.Set(c.Rows);
        }
        else if (!cols) _listAdapter.Set(c.Rows);
        _list.VerticalScrollBarEnabled = !c.Rows.Any(r => r.Kind == RowKind.Menu);   // the home menu scrolls without a bar beside it
        _empty.Text = c.Empty;
        _empty.Visibility = c.Rows.Count == 0 && c.Empty != "" ? ViewStates.Visible : ViewStates.Gone;
    }

    /// <summary>Repaints the visible rows (current-song highlight, hearts) without rebuilding them.</summary>
    public void Repaint()
    {
        _listAdapter.NotifyDataSetChanged();
        _colsAdapter.NotifyDataSetChanged();
    }
}
