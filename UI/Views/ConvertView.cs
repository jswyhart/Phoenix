using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Halcyon.Core;
using Halcyon.Services;

namespace Halcyon.UI;

/// <summary>
/// The file converter (an optional collection tab, settings → display → collection tabs): copies of songs, or the
/// sound of videos, in another format. The originals stay as they are; the copies keep their tags and cover.
/// </summary>
public class ConvertView : UserControl
{
    /// <summary>One file in the list.</summary>
    public class Job
    {
        public string Source = "";
        public string Target = "";
        public string State = "waiting";   // waiting | converting | done | failed | stopped
        public string Message = "";
        public double Progress;
        internal TextBlock? Shown;
        internal Button? Reveal;
        internal System.Windows.Shapes.Rectangle? Bar;
    }

    static Settings S => App.Settings;
    readonly ComboBox _format = new() { Width = 220, Margin = new Thickness(0, 0, 0, 0) };
    readonly TextBlock _folder = Make.Text("", 13, "FgDim", new Thickness(0, 0, 14, 0));
    readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
    readonly TextBlock _status = Make.Text("", 13, "Accent", new Thickness(0, 10, 28, 6), wrap: true);
    readonly StackPanel _list = new() { Margin = new Thickness(0, 4, 28, 30) };
    readonly List<Job> _jobs = new();
    readonly Button _go, _stop;
    CancellationTokenSource? _running;

    public IReadOnlyList<Job> Jobs => _jobs;
    public bool Busy => _running != null;

    public ConvertView()
    {
        // no heading of its own: the tab above already says "converter"
        var head = new StackPanel { Margin = new Thickness(22, 14, 0, 0) };
        head.Children.Add(Make.Text("Makes copies of songs, or of the sound of videos, in another format. The originals stay as they are, and the copies keep their tags and cover. " +
                                    "Add files with the buttons, by dragging them here (from File Explorer or from your collection), or with Convert… on a song, album or artist's menu.", 13, "FgDim", new Thickness(0, 0, 28, 12), wrap: true));

        var add = Make.Row(
            Make.Button("ADD FILES…", "PillBtn", PickFiles, "Songs or videos to convert", new Thickness(0)),
            Make.Button("ADD A FOLDER…", "PillBtn", PickFolder, "Every song and video in a folder and the folders inside it", new Thickness(10, 0, 0, 0)),
            Make.Button("CLEAR THE LIST", "PillBtn", Clear, "Takes the files out of this list (nothing is deleted)", new Thickness(10, 0, 0, 0)));
        head.Children.Add(add);

        foreach (var f in Converter.Order) _format.Items.Add(new ComboBoxItem { Content = Converter.Name(f), Tag = f });
        _format.SelectedItem = _format.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == S.ConvertFormat) ?? _format.Items[0];
        _format.SelectionChanged += (_, _) => { if (_format.SelectedItem is ComboBoxItem { Tag: int f }) { S.ConvertFormat = f; Keep(); } };
        head.Children.Add(Make.Text("FORMAT", 12, "FgDim", new Thickness(0, 18, 0, 4)));
        head.Children.Add(Make.Row(_format));

        head.Children.Add(Make.Text("SAVE THE COPIES", 12, "FgDim", new Thickness(0, 16, 0, 4)));
        var where = Make.Row(_folder,
            Make.Button("choose a folder…", "TextBtn", PickTarget, "Put every copy in one folder"),
            Make.Button("next to the originals", "TextBtn", () => { S.ConvertFolder = ""; Keep(); ShowFolder(); }, "Put each copy in the same folder as its original", new Thickness(14, 0, 0, 0)));
        where.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(where);

        _go = Make.Button("CONVERT", "PillBtn", () => _ = RunAsync(), "Converts the files in the list that are still waiting", new Thickness(0));
        _stop = Make.Button("STOP", "PillBtn", Stop, "Stops after the file being converted (that one is left out)", new Thickness(10, 0, 0, 0));
        _actions.Children.Add(_go);
        _actions.Children.Add(_stop);
        head.Children.Add(_actions);
        head.Children.Add(_status);

        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _list, Margin = new Thickness(22, 0, 0, 0) });
        Content = dock;
        Background = System.Windows.Media.Brushes.Transparent;   // so a drop anywhere on the page lands

        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || TrackDrag.Tracks(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped) Add(dropped);
            else if (TrackDrag.Tracks(e.Data) is { } tracks) Add(Files(tracks));
        };
        ShowFolder();
        Paint();
    }

    static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    static void Keep() { if (!App.SmokeMode) S.Save(); }

    void ShowFolder()
    {
        _folder.Text = S.ConvertFolder == "" ? "next to each original" : ShortPath(S.ConvertFolder);
        _folder.ToolTip = S.ConvertFolder == "" ? null : S.ConvertFolder;
    }

    /// <summary>A long folder shortened in the middle: the drive and the last two folders ("D:\…\Music\Converted").</summary>
    public static string ShortPath(string path, int max = 60)
    {
        if (path.Length <= max) return path;
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length <= 3) return path;
        var sep = Path.DirectorySeparatorChar;
        return parts[0] + sep + "…" + sep + parts[^2] + sep + parts[^1];
    }

    /// <summary>Songs (from a song, album or artist's menu) that can be converted: the ones stored on this PC.</summary>
    public static bool Any(IEnumerable<Track> tracks) => tracks.Any(t => t.IsLocal);

    static IEnumerable<string> Files(IEnumerable<Track> tracks) => tracks.Where(t => t.IsLocal && File.Exists(t.SourceId)).Select(t => t.SourceId);

    /// <summary>Songs from a menu: added to the list, and the converter shown.</summary>
    public static void Send(IEnumerable<Track> tracks)
    {
        var view = App.Win.Page<ConvertView>("converter");
        var n = view.Add(Files(tracks));
        App.Win.Navigate("converter");
        if (n == 0) App.Win.SetStatus("only songs stored on this PC can be converted");
    }

    /// <summary>Files and folders (every song and video inside) to the list; returns how many were new.</summary>
    public int Add(IEnumerable<string> paths)
    {
        var n = 0;
        foreach (var p in paths)
        {
            var files = Directory.Exists(p) ? ConvertFiles.InFolder(p, Converter.Inputs) : File.Exists(p) && Converter.Inputs.Contains(Path.GetExtension(p)) ? new[] { p } : Array.Empty<string>();
            foreach (var f in files)
            {
                if (_jobs.Any(j => j.State is "waiting" or "converting" && string.Equals(j.Source, f, StringComparison.OrdinalIgnoreCase))) continue;
                _jobs.Add(new Job { Source = f });
                n++;
            }
        }
        _status.Text = n == 0 ? "nothing new to add: songs and videos only" : $"{Count(n, "file")} added";
        Paint();
        return n;
    }

    void PickFiles()
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose songs or videos to convert", Multiselect = true,
            Filter = "Songs and videos|" + string.Join(";", Converter.Inputs.Select(e => "*" + e)) + "|All files|*.*"
        };
        if (pick.ShowDialog() == true) Add(pick.FileNames);
    }

    void PickFolder()
    {
        var pick = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder of songs or videos to convert" };
        if (pick.ShowDialog() == true) Add(new[] { pick.FolderName });
    }

    void PickTarget()
    {
        var pick = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where the converted copies go" };
        if (pick.ShowDialog() != true) return;
        S.ConvertFolder = pick.FolderName;
        Keep();
        ShowFolder();
    }

    public void Clear()
    {
        if (Busy) { _status.Text = "stop converting first"; return; }
        _jobs.Clear();
        _status.Text = "";
        Paint();
    }

    void Stop()
    {
        _running?.Cancel();
        foreach (var j in _jobs.Where(j => j.State == "waiting")) j.State = "stopped";
        Paint();
    }

    /// <summary>Converts every file still waiting, one after another.</summary>
    public async Task RunAsync()
    {
        if (Busy) return;
        foreach (var j in _jobs.Where(j => j.State == "stopped")) j.State = "waiting";
        var todo = _jobs.Where(j => j.State == "waiting").ToList();
        if (todo.Count == 0) { _status.Text = _jobs.Count == 0 ? "add some files first" : "everything in the list is done"; Paint(); return; }
        if (S.ConvertFolder != "" && !Directory.Exists(S.ConvertFolder))
        {
            try { Directory.CreateDirectory(S.ConvertFolder); }
            catch (Exception ex) { _status.Text = "The folder for the copies can't be used: " + ex.Message; return; }
        }
        Converter.Tidy();
        var format = S.ConvertFormat is var f && f >= 0 && f < CdAudio.Formats.Length ? f : 0;
        var folder = S.ConvertFolder;
        _running = new CancellationTokenSource();
        var cancel = _running.Token;
        Paint();
        int done = 0, failed = 0;
        try
        {
            foreach (var job in todo)
            {
                if (cancel.IsCancellationRequested) break;
                job.State = "converting";
                job.Progress = 0;
                _status.Text = $"converting {done + failed + 1} of {todo.Count}…";
                Paint();
                var j = job;
                try
                {
                    j.Target = ConvertFiles.Target(j.Source, folder, Converter.Extension(format));
                    var last = DateTime.MinValue;
                    await Task.Run(() => Converter.Convert(j.Source, j.Target, format, p =>
                    {
                        j.Progress = p;
                        if ((DateTime.UtcNow - last).TotalMilliseconds < 250) return;
                        last = DateTime.UtcNow;
                        Dispatcher.BeginInvoke(() => ShowJob(j));
                    }, cancel), cancel);
                    j.State = "done";
                    done++;
                }
                catch (OperationCanceledException) { j.State = "stopped"; j.Message = ""; }
                catch (Exception ex)
                {
                    j.State = "failed";
                    j.Message = ex is System.Runtime.InteropServices.COMException or InvalidDataException ? "Windows can't read or encode this file" : ex.Message;
                    failed++;
                    AppLog.Warn($"converting {Path.GetFileName(j.Source)} failed: {ex.Message}");
                }
                ShowJob(j);
            }
        }
        finally
        {
            _running = null;
            _status.Text = (cancel.IsCancellationRequested ? "stopped. " : "") + string.Join(", ", new[] { done > 0 ? $"{Count(done, "file")} converted" : "", failed > 0 ? $"{failed} couldn't be" : "" }.Where(t => t != ""));
            if (done > 0) AppLog.Info($"converter: {done} converted to {Converter.Name(format)}" + (failed > 0 ? $", {failed} failed" : ""));
            Paint();
        }
    }

    static string Describe(Job j) => j.State switch
    {
        "converting" => "converting…",
        "done" => "done → " + Path.GetFileName(j.Target),
        "failed" => "couldn't convert: " + j.Message,
        "stopped" => "stopped",
        _ => "waiting"
    };

    void ShowJob(Job j)
    {
        if (j.Shown == null) return;
        j.Shown.Text = Describe(j);
        j.Shown.SetResourceReference(TextBlock.ForegroundProperty, j.State is "failed" ? "Accent" : j.State is "converting" or "done" ? "Fg" : "FgDim");
        if (j.Reveal != null) j.Reveal.Visibility = j.State == "done" ? Visibility.Visible : Visibility.Collapsed;
        if (j.Bar != null)
        {
            ((FrameworkElement)j.Bar.Parent).Visibility = j.State == "converting" ? Visibility.Visible : Visibility.Collapsed;
            j.Bar.Width = 120 * Math.Clamp(j.Progress, 0, 1);
        }
    }

    void Paint()
    {
        _go.IsEnabled = !Busy && _jobs.Any(j => j.State is "waiting" or "stopped");
        _stop.IsEnabled = Busy;
        _list.Children.Clear();
        if (_jobs.Count == 0)
        {
            _list.Children.Add(Make.Text("Nothing to convert yet.", 13, "FgDim", new Thickness(0, 8, 0, 0)));
            return;
        }
        foreach (var job in _jobs)
        {
            var j = job;
            // the file's name, then how it's going: a bar while it converts, and "show" beside the finished copy
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 520 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var name = Make.Text(Path.GetFileName(j.Source), 14);
            name.ToolTip = j.Source;
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            var track = new Grid { Width = 120, Height = 4, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            track.SetResourceReference(Panel.BackgroundProperty, "BgAlt");
            j.Bar = Make.Bar(0, 4);
            track.Children.Add(j.Bar);
            j.Shown = Make.Text("", 13, "FgDim", new Thickness(16, 0, 0, 0));
            j.Shown.VerticalAlignment = VerticalAlignment.Center;
            j.Reveal = Make.Button("show", "TextBtn", () => { if (File.Exists(j.Target)) Process.Start("explorer.exe", $"/select,\"{j.Target}\""); }, "Show the copy in File Explorer", new Thickness(12, 0, 0, 0));
            var status = Make.Row(track, j.Shown, j.Reveal);
            Grid.SetColumn(status, 1);
            row.Children.Add(status);
            _list.Children.Add(row);
            ShowJob(j);
        }
    }
}
