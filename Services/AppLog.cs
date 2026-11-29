using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Halcyon.Services;

/// <summary>
/// Phoenix's diary for troubleshooting: when it started, and what went wrong (crashes, songs that wouldn't play,
/// updates that failed). It's kept in phoenix.log in the data folder, at most about a megabyte (the one before is
/// kept as phoenix.old.log). Settings → export logs puts it, with a short note about the device, in a zip to send.
/// Nothing secret is written to it: no passwords, keys, tokens or pairing codes.
/// </summary>
public static class AppLog
{
    const long MaxBytes = 1_000_000;
    static readonly object Gate = new();

    /// <summary>The data folder; nothing is written until it is set.</summary>
    public static string Folder { get; set; } = "";
    public static string FilePath => Path.Combine(Folder, "phoenix.log");
    public static string OldPath => Path.Combine(Folder, "phoenix.old.log");

    /// <summary>Notes the start (app, version, system) and catches crashes from here on.</summary>
    public static void Start(string folder, string app, string version)
    {
        Folder = folder;
        Info($"{app} {version} started · {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture} · .NET {Environment.Version}");
        if (_caught) return;
        _caught = true;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Error("Phoenix stopped with an error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Error("a background task failed", e.Exception); e.SetObserved(); };
    }
    static bool _caught;

    public static void Info(string message) => Write("info", message);
    public static void Warn(string message) => Write("warn", message);
    public static void Error(string what, Exception? ex = null) => Write("error", ex == null ? what : $"{what}: {ex}");

    static void Write(string level, string message)
    {
        if (Folder == "") return;
        try
        {
            lock (Gate)
            {
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes) File.Move(FilePath, OldPath, true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level,-5} {message.TrimEnd()}\n");
            }
        }
        catch { /* the log must never be the thing that breaks Phoenix */ }
    }

    /// <summary>A name for the zip: Phoenix-logs-2026-11-29-1405.zip.</summary>
    public static string SuggestedName => $"Phoenix-logs-{DateTime.Now:yyyy-MM-dd-HHmm}.zip";

    /// <summary>
    /// Writes the logs as a zip: about.txt (what to say about this device), phoenix.log and the one before,
    /// the older error.log, and any other files or texts given (the playback engine's log, Android's own log).
    /// </summary>
    public static void Export(Stream to, string about, IEnumerable<string>? files = null, IEnumerable<(string Name, string Text)>? texts = null)
    {
        Info("logs exported");
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, true);
        void Text(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Text("about.txt", about.TrimEnd() + "\n");
        var all = new List<string> { OldPath, FilePath, Path.Combine(Folder, "error.log") };
        if (files != null) all.AddRange(files);
        foreach (var path in all.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(path)) continue;
                lock (Gate)   // read while Phoenix may still be writing it
                {
                    using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var entry = zip.CreateEntry(Path.GetFileName(path), CompressionLevel.Optimal).Open();
                    from.CopyTo(entry);
                }
            }
            catch (Exception ex) { Text(Path.GetFileName(path) + ".unreadable.txt", ex.Message); }
        }
        if (texts != null) foreach (var (name, text) in texts) Text(name, text);
    }

    /// <summary>The common part of about.txt: version, system, when.</summary>
    public static string About(string app, string version, params (string Label, string Value)[] more)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{app} {version}");
        sb.AppendLine($"System: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}), .NET {Environment.Version}");
        sb.AppendLine($"Exported: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        foreach (var (label, value) in more) sb.AppendLine($"{label}: {value}");
        return sb.ToString();
    }
}
