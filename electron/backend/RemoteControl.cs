using System.Text.Json;
using Halcyon.Core;

namespace Phoenix.Backend;

/// <summary>
/// The phone as a remote control, as on Windows: a small page the phone app (or any browser on your network) opens
/// from this computer, showing what is playing with buttons to work it. It rides on the phone sync server, so it is
/// only there while phone sync is on, and every request must carry the same pairing code.
/// </summary>
public static class RemoteControl
{
    static Player P => App.Player;

    static T Ui<T>(Func<T> f) { T r = default!; MainLoop.Invoke(() => r = f()); return r; }

    /// <summary>What is playing, as the remote page shows it.</summary>
    public static string StateJson() => Ui(() =>
    {
        var cur = P.Current;
        var index = P.CurrentIndex;
        // the queue around what is playing: a long queue is not sent whole every second
        var from = Math.Max(0, index - 3);
        var queue = P.Queue.Skip(from).Take(60).Select((q, i) => new { index = from + i, title = q.Title, artist = q.Subtitle, current = from + i == index }).ToList();
        return JsonSerializer.Serialize(new
        {
            pc = Environment.MachineName,
            title = cur?.Title ?? "", artist = cur?.Subtitle ?? "", album = cur?.Album ?? "",
            playing = P.IsPlaying, position = P.PositionMs / 1000.0, duration = P.DurationMs / 1000.0,
            volume = P.Volume, muted = Program.Engine.Muted, shuffle = P.Shuffle, repeat = P.Repeat,
            rating = cur?.Track?.Rating ?? 0, canRate = cur?.Track != null,
            art = cur == null ? "" : ArtId(cur), sleep = P.SleepText, casting = P.Cast?.Name ?? "",
            queue, queueCount = P.Queue.Count
        });
    });

    static string ArtId(PlayItem item) => string.IsNullOrEmpty(item.ArtPath) ? "" : ((uint)item.ArtPath.GetHashCode()).ToString();

    /// <summary>The cover of what is playing, if it is a picture file on this computer.</summary>
    public static string? ArtFile() => Ui(() =>
    {
        var art = P.Current?.ArtPath ?? "";
        return art != "" && !art.Contains("://") && !art.StartsWith("thumb:") && File.Exists(art) ? art : null;
    });

    /// <summary>Carries out a button press from the remote. Returns false for something it does not know.</summary>
    public static bool Command(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var cmd = doc.RootElement.TryGetProperty("cmd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "";
        var value = doc.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        // songs chosen on the remote, by their ids in the collection
        var ids = doc.RootElement.TryGetProperty("ids", out var idList) && idList.ValueKind == JsonValueKind.Array
            ? idList.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt64()).Take(5000).ToList() : new List<long>();
        var start = doc.RootElement.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt32() : 0;
        var shuffled = doc.RootElement.TryGetProperty("shuffle", out var sh) && sh.ValueKind == JsonValueKind.True;
        return Ui(() =>
        {
            switch (cmd)
            {
                case "toggle": P.Toggle(); break;
                case "next": P.Next(); break;
                case "prev": P.Previous(); break;
                case "seek": P.Seek((long)(Math.Max(0, value) * 1000)); break;
                case "volume": P.Volume = Math.Clamp(value, 0, 1); break;
                case "mute": Program.Engine.Muted = !Program.Engine.Muted; break;
                case "shuffle": P.Shuffle = !P.Shuffle; break;
                case "repeat": P.Repeat = (P.Repeat + 1) % 3; break;
                case "like": if (P.Current?.Track is { } t) App.Lib.Rate(new[] { t }, t.Rating > 0 ? 0 : 1); break;
                case "play": P.PlayAt((int)value); break;
                case "sleep": P.SetSleep(value > 0 ? TimeSpan.FromMinutes(value) : null); break;
                case "playTracks" or "playNext" or "enqueue":
                    var items = ids.Where(App.Lib.ById.ContainsKey).Select(id => Player.From(App.Lib.ById[id])).ToList();
                    if (items.Count == 0) return false;
                    if (cmd == "playNext") P.PlayNext(items);
                    else if (cmd == "enqueue") P.Enqueue(items);
                    else
                    {
                        if (shuffled) P.Shuffle = true;
                        P.Play(items, shuffled ? Random.Shared.Next(items.Count) : Math.Clamp(start, 0, items.Count - 1));
                    }
                    break;
                default: return false;
            }
            Api.PlayerChanged();
            return true;
        });
    }

    /// <summary>The page itself: the collection, and where the music plays (see RemotePage).</summary>
    public static string Page => Halcyon.Services.RemotePage.Html;
}
