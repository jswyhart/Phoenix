using System.IO;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace Halcyon.Services;

/// <summary>
/// The file converter on Windows: anything Windows can play (a song, or the sound of a video) to MP3, AAC, WMA, FLAC
/// or WAV, with the encoders built into Windows (the same ones CD ripping uses). The original is never changed.
/// </summary>
public static class Converter
{
    /// <summary>The formats offered, in the order shown (indexes into <see cref="CdAudio.Formats"/>).</summary>
    public static int[] Order => CdAudio.FormatOrder;
    public static string Name(int format) => CdAudio.Formats[format];
    public static string Extension(int format) => CdAudio.Extension(format);
    static bool Lossless(int format) => format is 3 or 4;

    /// <summary>What can be put in: music and video files.</summary>
    public static readonly HashSet<string> Inputs = new(Core.Library.AudioExts.Concat(Core.Library.VideoExts), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Converts one file to <paramref name="target"/> (from <see cref="ConvertFiles.Target"/>). It is written under a
    /// temporary name and only takes its own once it is complete, so a stopped or failed one leaves nothing behind.
    /// Progress goes from 0 to 1: reading the original, then encoding.
    /// </summary>
    public static void Convert(string source, string target, int format, Action<double> progress, CancellationToken cancel)
    {
        MediaFoundationApi.Startup();
        var wav = Path.Combine(Path.GetTempPath(), $"phoenix-convert-{Guid.NewGuid():N}.wav");
        var partial = ConvertFiles.Partial(target);
        try
        {
            // 1. the original as 16-bit PCM, in a layout the encoder takes
            using (var reader = new MediaFoundationReader(source))
            {
                var pcm = new WaveFormat(RateFor(reader.WaveFormat.SampleRate, format), 16, Math.Clamp(reader.WaveFormat.Channels, 1, 2));
                using var resampler = new MediaFoundationResampler(reader, pcm) { ResamplerQuality = 60 };
                using var writer = new WaveFileWriter(wav, pcm);
                var buffer = new byte[pcm.AverageBytesPerSecond];
                var length = Math.Max(1, reader.Length);
                int read;
                while ((read = resampler.Read(buffer.AsSpan())) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    writer.Write(buffer, 0, read);
                    progress(0.5 * Math.Min(1, (double)reader.Position / length));
                }
                if (writer.Length == 0) throw new InvalidDataException("There's no sound in this file.");
            }
            // 2. encoded, then given its own name
            using (var pcm = new Following(new WaveFileReader(wav), f => progress(0.5 + 0.5 * f), cancel))
                CdAudio.Encode(pcm, partial, format);
            cancel.ThrowIfCancellationRequested();
            if (!File.Exists(partial) || new FileInfo(partial).Length == 0) throw new IOException("Windows' encoder wrote nothing.");
            ConvertFiles.CopyTags(source, partial);
            File.Move(partial, target);
            progress(1);
        }
        catch
        {
            try { File.Delete(partial); } catch { }
            throw;
        }
        finally { try { File.Delete(wav); } catch { } }
    }

    /// <summary>
    /// The sample rate to encode at. MP3 and AAC only take 44.1 and 48 kHz, so anything else goes to whichever of those
    /// it divides into (96 kHz to 48, 88.2 to 44.1); FLAC and WAV keep the original's rate where the encoder can.
    /// </summary>
    static int RateFor(int rate, int format)
    {
        if (rate is 44100 or 48000) return rate;
        if (Lossless(format) && (rate is 32000 or 88200 or 96000 or 176400 or 192000) && (format == 3 || FlacTakes(rate))) return rate;
        return rate % 44100 == 0 || rate < 44100 ? 44100 : 48000;
    }

    /// <summary>Clears out what a converting that was cut short (Phoenix closed or crashed mid-way) left in the temp folder.</summary>
    public static void Tidy()
    {
        try { foreach (var f in Directory.EnumerateFiles(Path.GetTempPath(), "phoenix-convert-*.wav")) try { File.Delete(f); } catch { } }
        catch { }
    }

    static readonly Guid FlacSubtype = new("0000F1AC-0000-0010-8000-00AA00389B71");

    static bool FlacTakes(int rate)
    {
        try { return MediaFoundationEncoder.GetOutputMediaTypes(FlacSubtype).Any(t => t.SampleRate == rate); }
        catch { return false; }
    }

    /// <summary>A WAV file being read by an encoder: tells how far it has got, and stops it when asked.</summary>
    sealed class Following(WaveFileReader inner, Action<double> progress, CancellationToken cancel) : WaveStream
    {
        long _told;
        public override WaveFormat WaveFormat => inner.WaveFormat;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            cancel.ThrowIfCancellationRequested();
            var n = inner.Read(buffer, offset, count);
            if (inner.Position - _told > inner.WaveFormat.AverageBytesPerSecond * 2 || n == 0)
            {
                _told = inner.Position;
                progress(Math.Min(1, (double)inner.Position / Math.Max(1, inner.Length)));
            }
            return n;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
