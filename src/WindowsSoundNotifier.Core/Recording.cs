using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
namespace WindowsSoundNotifier.Core;

// Meeting recordings are 16 kHz mono 16-bit PCM WAV: the format Whisper works in, so nothing is lost or converted
// before transcription (about 115 MB per hour). The file is written while recording and its header is brought up to
// date every few seconds, so a crash, a forced update or a power cut leaves a playable file that lacks at most the
// last seconds.
public sealed class WavWriter : IDisposable
{
    public const int SampleRate = 16000, BytesPerSample = 2, HeaderBytes = 44;
    readonly FileStream stream;
    readonly byte[] scratch = new byte[SampleRate * BytesPerSample];
    public string Path { get; }
    public long Samples { get; private set; }
    public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples / SampleRate);
    public long Bytes => HeaderBytes + Samples * BytesPerSample;

    public WavWriter(string path)
    {
        Path = path;
        // Others may read (play) the file while it is being recorded, but not write or delete it.
        stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16);
        stream.Write(Header(0));
        Checkpoint();
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        while (samples.Length > 0)
        {
            var n = Math.Min(samples.Length, scratch.Length / BytesPerSample);
            for (var i = 0; i < n; i++)
                BinaryPrimitives.WriteInt16LittleEndian(scratch.AsSpan(i * BytesPerSample), (short)MathF.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue));
            stream.Write(scratch, 0, n * BytesPerSample);
            Samples += n;
            samples = samples[n..];
        }
    }

    // Writes the current length into the header and forces everything to disk.
    public void Checkpoint()
    {
        var end = stream.Position;
        stream.Position = 0;
        stream.Write(Header(Samples * BytesPerSample));
        stream.Position = end;
        stream.Flush(true);
    }

    public void Dispose()
    {
        try { Checkpoint(); }
        finally { stream.Dispose(); }
    }

    public static byte[] Header(long dataBytes)
    {
        var data = (uint)Math.Clamp(dataBytes, 0, uint.MaxValue - 36);
        var h = new byte[HeaderBytes];
        "RIFF"u8.CopyTo(h); BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), data + 36);
        "WAVEfmt "u8.CopyTo(h.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(20), 1); // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(22), 1); // mono
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(24), SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(28), SampleRate * BytesPerSample);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(32), BytesPerSample);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(34), 16);
        "data"u8.CopyTo(h.AsSpan(36)); BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), data);
        return h;
    }

    // After a crash: makes the header cover everything that reached the disk (whole samples) and returns the length.
    // Only touches files in this writer's own format.
    public static TimeSpan Repair(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var head = new byte[HeaderBytes];
        if (s.Length < HeaderBytes || s.Read(head, 0, HeaderBytes) != HeaderBytes || !SameFormat(head))
            throw new InvalidDataException("Inte en ljudinspelning från Notifier.");
        var data = (s.Length - HeaderBytes) / BytesPerSample * BytesPerSample;
        s.SetLength(HeaderBytes + data);
        s.Position = 0;
        s.Write(Header(data));
        s.Flush(true);
        return TimeSpan.FromSeconds((double)(data / BytesPerSample) / SampleRate);
    }

    // Same format block; the sizes in RIFF and data may be anything.
    static bool SameFormat(byte[] head)
    {
        var expected = Header(0);
        return head.AsSpan(0, 4).SequenceEqual(expected.AsSpan(0, 4)) && head.AsSpan(8, 28).SequenceEqual(expected.AsSpan(8, 28)) && head.AsSpan(36, 4).SequenceEqual(expected.AsSpan(36, 4));
    }
}

// Thread-safe FIFO of samples: a capture thread writes, the recording thread reads. When full it keeps the newest.
public sealed class SampleQueue(int capacity)
{
    readonly float[] buffer = new float[capacity];
    readonly object gate = new();
    int start, count;
    public int Count { get { lock (gate) return count; } }

    public void Write(ReadOnlySpan<float> samples)
    {
        lock (gate)
        {
            if (samples.Length >= buffer.Length) { samples = samples[^buffer.Length..]; start = 0; count = 0; }
            var overflow = count + samples.Length - buffer.Length;
            if (overflow > 0) { start = (start + overflow) % buffer.Length; count -= overflow; }
            var end = (start + count) % buffer.Length;
            var first = Math.Min(samples.Length, buffer.Length - end);
            samples[..first].CopyTo(buffer.AsSpan(end));
            samples[first..].CopyTo(buffer);
            count += samples.Length;
        }
    }

    // Adds the oldest samples onto target (mixing) and removes them. Returns how many there were.
    public int AddTo(Span<float> target)
    {
        lock (gate)
        {
            var n = Math.Min(count, target.Length);
            for (var i = 0; i < n; i++) target[i] += buffer[(start + i) % buffer.Length];
            start = (start + n) % buffer.Length;
            count -= n;
            return n;
        }
    }

    // Drops the oldest samples so that at most `keep` remain.
    public void Trim(int keep)
    {
        lock (gate)
        {
            if (count <= keep) return;
            start = (start + count - keep) % buffer.Length;
            count = keep;
        }
    }
}

// One capture (an output's loopback or the microphone) on its way into the recording. Captures deliver packets in
// bursts, and an output delivers nothing at all while it is silent, so the recording advances by the clock instead and
// each source runs a little behind. A source contributes silence while it has nothing, and fills up its buffer again
// before it continues, so a device clock that runs slow gives a rare short gap instead of a click every packet.
// A backlog over the limit (a fast device clock, a stall) is dropped down to the normal buffer.
public sealed class MixSource(int latency, int maxBacklog)
{
    public SampleQueue Queue { get; } = new(maxBacklog + latency + WavWriter.SampleRate * 10);
    bool buffering = true;
    public bool Buffering => buffering;

    public void MixInto(Span<float> mix)
    {
        if (buffering)
        {
            if (Queue.Count < latency) return;
            buffering = false;
        }
        if (Queue.AddTo(mix) < mix.Length) buffering = true;
        if (Queue.Count > maxBacklog) Queue.Trim(latency);
    }
}

// How many samples the recording should have written by now. A jump longer than maxGap (the computer slept, the
// process stalled) is skipped instead of filled with silence.
public sealed class RecordingClock(TimeSpan maxGap)
{
    long produced, skipped;
    public TimeSpan Skipped => TimeSpan.FromSeconds((double)skipped / WavWriter.SampleRate);

    public int Due(TimeSpan elapsed, out TimeSpan gap)
    {
        gap = TimeSpan.Zero;
        var due = (long)(elapsed.TotalSeconds * WavWriter.SampleRate) - skipped - produced;
        if (due <= 0) return 0;
        if (due > maxGap.TotalSeconds * WavWriter.SampleRate)
        {
            skipped += due;
            gap = TimeSpan.FromSeconds((double)due / WavWriter.SampleRate);
            return 0;
        }
        produced += due;
        return (int)due;
    }
}

// File names. While recording: "Ljudinspelning pågår <start>.wav". When finished: "Ljudinspelning <end>.wav", with the
// end time like the screen recorder's files, which is what mp42txt's recordings tool reads as the recording's ID.
public static partial class RecordingNames
{
    const string Stamp = "yyyy-MM-dd HHmmss";
    [GeneratedRegex(@"^Ljudinspelning pågår (\d{4}-\d{2}-\d{2} \d{6})( \(\d+\))?\.wav$", RegexOptions.IgnoreCase)] private static partial Regex InProgressName();
    public static string InProgress(DateTime start) => $"Ljudinspelning pågår {start.ToString(Stamp, CultureInfo.InvariantCulture)}.wav";
    public static string Finished(DateTime end) => $"Ljudinspelning {end.ToString(Stamp, CultureInfo.InvariantCulture)}.wav";
    public static bool IsInProgress(string path) => InProgressName().IsMatch(System.IO.Path.GetFileName(path));
    public static DateTime? StartOf(string path)
    {
        var m = InProgressName().Match(System.IO.Path.GetFileName(path));
        return m.Success && DateTime.TryParseExact(m.Groups[1].Value, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ? start : null;
    }
    // The name in the folder, with " (2)", " (3)"… when it is taken.
    public static string Available(string folder, string name)
    {
        var path = System.IO.Path.Combine(folder, name);
        for (var i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(folder, $"{System.IO.Path.GetFileNameWithoutExtension(name)} ({i}){System.IO.Path.GetExtension(name)}");
        return path;
    }
    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Skärminspelningar");
    public static string Folder(Settings s) => s.RecordingFolder.Length > 0 ? s.RecordingFolder : DefaultFolder;
    public static string Clock(TimeSpan t) => $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
}

// Which microphone to record. Empty ID: Windows' default microphone, followed when it changes. "none": no microphone.
// A chosen microphone is found again by name like the speakers; while it is missing Windows' default one is used,
// because a meeting recording without your own voice is worse than one through another microphone.
public static class RecordingMicrophone
{
    public const string None = "none";
    public sealed record Choice(AudioEndpoint? Use, bool ChosenMissing);
    public static Choice Choose(string id, string name, IEnumerable<AudioEndpoint> active, AudioEndpoint? windowsDefault)
    {
        if (id == None) return new(null, false);
        if (id.Length == 0 && name.Length == 0) return new(windowsDefault, false);
        var chosen = Speakers.Resolve(id, name, active);
        return chosen != null ? new(chosen, false) : new(windowsDefault, true);
    }
}
