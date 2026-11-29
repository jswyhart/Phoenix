using Halcyon.Core;
using Halcyon.Services;

namespace Phoenix.Backend;

/// <summary>
/// The file converter, as on Windows (an optional collection tab): copies of songs, or the sound of videos, in another
/// format, made with VLC's own encoders. The originals stay as they are; the copies keep their tags and cover. The
/// list lives here, so it carries on while you look at other pages.
/// </summary>
public static partial class Api
{
    /// <summary>A format the converter offers: VLC's codec settings and the container it goes in.</summary>
    public record ConvertFormat(string Key, string Name, string Ext, string Transcode, string Mux);

    public static readonly ConvertFormat[] ConvertFormats =
    {
        new("mp3-320", "MP3 (320 kbps)", ".mp3", "acodec=mp3,ab=320,channels=2,samplerate=44100", "raw"),
        new("mp3-256", "MP3 (256 kbps)", ".mp3", "acodec=mp3,ab=256,channels=2,samplerate=44100", "raw"),
        new("mp3-192", "MP3 (192 kbps)", ".mp3", "acodec=mp3,ab=192,channels=2,samplerate=44100", "raw"),
        new("mp3-128", "MP3 (128 kbps)", ".mp3", "acodec=mp3,ab=128,channels=2,samplerate=44100", "raw"),
        new("aac-256", "AAC / M4A (256 kbps)", ".m4a", "acodec=mp4a,ab=256,channels=2,samplerate=44100", "mp4"),
        new("aac-192", "AAC / M4A (192 kbps)", ".m4a", "acodec=mp4a,ab=192,channels=2,samplerate=44100", "mp4"),
        new("aac-128", "AAC / M4A (128 kbps)", ".m4a", "acodec=mp4a,ab=128,channels=2,samplerate=44100", "mp4"),
        new("ogg", "Ogg Vorbis (192 kbps)", ".ogg", "acodec=vorb,ab=192,channels=2,samplerate=44100", "ogg"),
        new("opus", "Opus (160 kbps)", ".opus", "acodec=opus,ab=160,channels=2,samplerate=48000", "ogg"),
        new("flac", "FLAC (lossless)", ".flac", "acodec=flac", "raw"),
        new("wav", "WAV (lossless, uncompressed)", ".wav", "acodec=s16l", "wav"),
    };

    public class ConvertJob
    {
        public string Source = "", Target = "", State = "waiting", Message = "";   // waiting | converting | done | failed | stopped
        public double Progress;
    }

    static readonly List<ConvertJob> _convertJobs = new();
    static readonly object ConvertLock = new();
    static CancellationTokenSource? _converting;
    static string _convertStatus = "";

    /// <summary>What can be put in: music and video files.</summary>
    static readonly HashSet<string> ConvertInputs = new(Library.AudioExts.Concat(Library.VideoExts), StringComparer.OrdinalIgnoreCase);

    static ConvertFormat ConvertFormatNow => ConvertFormats.FirstOrDefault(f => f.Key == S.ConvertFormat) ?? ConvertFormats[0];

    static object ConvertState()
    {
        lock (ConvertLock)
            return new
            {
                formats = ConvertFormats.Select(f => new { key = f.Key, name = f.Name }).ToList(),
                format = ConvertFormatNow.Key,
                folder = S.ConvertFolder,
                busy = _converting != null,
                status = _convertStatus,
                jobs = _convertJobs.Select(j => new { source = j.Source, name = Path.GetFileName(j.Source), target = j.Target, targetName = j.Target == "" ? "" : Path.GetFileName(j.Target), state = j.State, message = j.Message, progress = j.Progress }).ToList()
            };
    }

    /// <summary>Files and folders (every song and video inside) to the list; returns how many were new.</summary>
    static int ConvertAdd(IEnumerable<string> paths)
    {
        var n = 0;
        lock (ConvertLock)
            foreach (var p in paths)
            {
                var files = Directory.Exists(p) ? ConvertFiles.InFolder(p, ConvertInputs) : File.Exists(p) && ConvertInputs.Contains(Path.GetExtension(p)) ? new[] { p } : Array.Empty<string>();
                foreach (var f in files)
                {
                    if (_convertJobs.Any(j => j.State is "waiting" or "converting" && j.Source == f)) continue;
                    _convertJobs.Add(new ConvertJob { Source = f });
                    n++;
                }
            }
        _convertStatus = n == 0 ? "nothing new to add: songs and videos only" : $"{n} file{(n == 1 ? "" : "s")} added";
        return n;
    }

    static void ConvertChanged() => Rpc.Emit("converter", ConvertState());

    static void RegisterConvert()
    {
        Rpc.On("converter.state", _ => ConvertState());
        Rpc.On("converter.add", p => { ConvertAdd(p.Strs("paths")); return ConvertState(); });
        // songs from a menu: only those stored on this computer
        Rpc.On("converter.addSongs", p =>
        {
            var files = Tracks(p).Where(t => t.IsLocal && File.Exists(t.SourceId)).Select(t => t.SourceId).ToList();
            var n = ConvertAdd(files);
            return new { added = n, state = ConvertState() };
        });
        Rpc.On("converter.set", p =>
        {
            if (p.Str("format") is var f && ConvertFormats.Any(x => x.Key == f)) S.ConvertFormat = f;
            if (p.TryGetProperty("folder", out _)) S.ConvertFolder = p.Str("folder");
            Save();
            return ConvertState();
        });
        Rpc.On("converter.clear", _ =>
        {
            lock (ConvertLock)
            {
                if (_converting != null) throw new InvalidOperationException("Stop converting first.");
                _convertJobs.Clear();
                _convertStatus = "";
            }
            return ConvertState();
        });
        Rpc.On("converter.stop", _ =>
        {
            lock (ConvertLock)
            {
                _converting?.Cancel();
                foreach (var j in _convertJobs.Where(j => j.State == "waiting")) j.State = "stopped";
            }
            ConvertChanged();
            return ConvertState();
        });
        Rpc.On("converter.run", (System.Text.Json.JsonElement run) =>
        {
            lock (ConvertLock)
            {
                if (_converting != null) return ConvertState();
                foreach (var j in _convertJobs.Where(j => j.State == "stopped")) j.State = "waiting";
                if (!_convertJobs.Any(j => j.State == "waiting")) { _convertStatus = _convertJobs.Count == 0 ? "add some files first" : "everything in the list is done"; return ConvertState(); }
                if (S.ConvertFolder != "")
                    try { Directory.CreateDirectory(S.ConvertFolder); }
                    catch (Exception ex) { _convertStatus = "The folder for the copies can't be used: " + ex.Message; return ConvertState(); }
                _converting = new CancellationTokenSource();
            }
            var cancel = _converting.Token;
            var format = ConvertFormatNow;
            var folder = S.ConvertFolder;
            _ = Task.Run(() => ConvertAll(format, folder, cancel));
            return ConvertState();
        });
    }

    /// <summary>Converts every file still waiting, one after another, telling the window as it goes.</summary>
    static void ConvertAll(ConvertFormat format, string folder, CancellationToken cancel)
    {
        List<ConvertJob> todo;
        lock (ConvertLock) todo = _convertJobs.Where(j => j.State == "waiting").ToList();
        int done = 0, failed = 0;
        try
        {
            foreach (var j in todo)
            {
                if (cancel.IsCancellationRequested) break;
                lock (ConvertLock) { j.State = "converting"; j.Progress = 0; _convertStatus = $"converting {done + failed + 1} of {todo.Count}…"; }
                ConvertChanged();
                var partial = "";
                try
                {
                    j.Target = ConvertFiles.Target(j.Source, folder, format.Ext);
                    partial = ConvertFiles.Partial(j.Target);
                    var last = DateTime.MinValue;
                    Program.Engine.Transcode(j.Source, format.Transcode, format.Mux, partial, p =>
                    {
                        j.Progress = p;
                        if ((DateTime.UtcNow - last).TotalMilliseconds < 300) return;
                        last = DateTime.UtcNow;
                        ConvertChanged();
                    }, cancel);
                    if (format.Ext == ".flac" && File.Exists(partial)) ConvertFiles.FixFlacLength(partial);
                    // VLC finishes without complaint on a file it can't read: what it wrote shows whether it worked
                    if (!File.Exists(partial) || new FileInfo(partial).Length < 1024 || Seconds(partial) <= 0)
                        throw new InvalidDataException("VLC couldn't read or encode this file.");
                    ConvertFiles.CopyTags(j.Source, partial);
                    File.Move(partial, j.Target);
                    j.State = "done";
                    done++;
                }
                catch (OperationCanceledException) { j.State = "stopped"; j.Message = ""; }
                catch (Exception ex)
                {
                    j.State = "failed";
                    j.Message = ex is InvalidDataException ? "VLC can't read or encode this file" : ex.Message;
                    failed++;
                    AppLog.Warn($"converting {Path.GetFileName(j.Source)} failed: {ex.Message}");
                }
                if (j.State != "done" && partial != "") try { File.Delete(partial); } catch { }
                ConvertChanged();
            }
        }
        finally
        {
            lock (ConvertLock)
            {
                _converting = null;
                _convertStatus = (cancel.IsCancellationRequested ? "stopped. " : "") + string.Join(", ", new[] { done > 0 ? $"{done} file{(done == 1 ? "" : "s")} converted" : "", failed > 0 ? $"{failed} couldn't be" : "" }.Where(t => t != ""));
            }
            if (done > 0) AppLog.Info($"converter: {done} converted to {format.Name}" + (failed > 0 ? $", {failed} failed" : ""));
            ConvertChanged();
        }
    }

    /// <summary>How long a file plays, as its tags read it (0 when it can't be read).</summary>
    static double Seconds(string file)
    {
        try { using var f = TagLib.File.Create(file); return f.Properties?.Duration.TotalSeconds ?? 0; }
        catch { return 0; }
    }
}
