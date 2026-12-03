using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WindowsSoundNotifier.Core;
namespace WindowsSoundNotifier.ListenerTest;

// Records what you hear and your microphone into one WAV file (see WavWriter).
// What you hear is the loopback of Windows' default output for media and for calls (usually the same device), not of
// every output: virtual outputs such as MSI Sound Tune or VB-Audio Cable pass the same sound on to a real one and
// would record it twice. Windows converts every capture to 16 kHz mono itself (AUTOCONVERTPCM).
// Two threads. The writer mixes the captures by the clock and writes the file every 50 ms; it never waits for an audio
// device. The device thread follows Windows once a second when the default output or microphone changes (headset
// plugged in, docking), and restarts a capture that fails or stops delivering. Opening a device can take long (a
// Bluetooth headset, Windows asking whether Notifier may use the microphone) without holding up the file.
// Only a failure to write the file ends a recording by itself.
internal sealed class Recorder
{
    static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(WavWriter.SampleRate, 1);
    const int Latency = WavWriter.SampleRate * 3 / 10, MaxBacklog = Latency + WavWriter.SampleRate;
    // Below this peak (about -50 dBFS) a source counts as silent; a quiet room through a headset microphone is about -65 dBFS.
    const float SoundThreshold = 0.003f;
    static readonly TimeSpan MicStale = TimeSpan.FromSeconds(3), RetryAfter = TimeSpan.FromSeconds(3), MaxGap = TimeSpan.FromSeconds(10);

    public sealed record Line(string Name, float Level, bool Sound);
    public sealed record Status(TimeSpan Length, long Bytes, IReadOnlyList<Line> Outputs, Line? Mic, string MicNote, string? Fatal, DateTime Heartbeat, bool Ended);
    public sealed record Result(string Path, TimeSpan Length, string? Problem);
    sealed record MicSetting(string Id, string Name);

    // The recording in progress, for the crash handler.
    public static Recorder? Current { get; private set; }

    readonly WavWriter writer;
    readonly Thread mixer, watcher;
    readonly ManualResetEventSlim stop = new(), ready = new();
    readonly ConcurrentQueue<string> messages = new();
    readonly Dictionary<string, DateTime> noted = [];
    readonly Dictionary<string, DateTime> failedAt = [];   // device thread only
    readonly object gate = new();                          // the captures, changed on the device thread, read by Snapshot
    readonly List<Capture> outputs = [];
    Capture? mic;
    volatile MixSource[] sources = [];
    volatile MicSetting micSetting;
    volatile string micNote = "";
    volatile string? fatal;
    volatile bool ended;
    long written, heartbeat;
    readonly object stopGate = new();
    Result? stopped;

    public string FilePath => writer.Path;
    public DateTime Started { get; }

    Recorder(WavWriter writer, DateTime started, string micId, string micName)
    {
        this.writer = writer; Started = started;
        micSetting = new(micId, micName);
        heartbeat = DateTime.UtcNow.Ticks;
        mixer = new Thread(Run) { IsBackground = true, Name = "Inspelning: fil" };
        watcher = new Thread(Watch) { IsBackground = true, Name = "Inspelning: ljudenheter" };
    }

    public static Recorder Start(string folder, string micId, string micName)
    {
        Directory.CreateDirectory(folder);
        var started = DateTime.Now;
        var recorder = new Recorder(new WavWriter(RecordingNames.Available(folder, RecordingNames.InProgress(started))), started, micId, micName);
        Current = recorder;
        recorder.watcher.Start();
        recorder.mixer.Start();
        recorder.ready.Wait(TimeSpan.FromSeconds(5)); // the captures are open (or have failed) before the start cue plays
        return recorder;
    }

    public Status Snapshot
    {
        get
        {
            var now = DateTime.UtcNow;
            var samples = Interlocked.Read(ref written);
            lock (gate)
                return new(TimeSpan.FromSeconds((double)samples / WavWriter.SampleRate), WavWriter.HeaderBytes + samples * WavWriter.BytesPerSample,
                    outputs.Select(c => c.Line(now)).ToList(), mic?.Line(now), micNote, fatal, new DateTime(Interlocked.Read(ref heartbeat), DateTimeKind.Utc), ended);
        }
    }

    public void SetMicrophone(string id, string name) => micSetting = new(id, name);
    public bool TryTakeMessage(out string message) => messages.TryDequeue(out message!);

    // Ends the recording and names the file by its end time. Safe to call again: returns the first result.
    public Result Stop()
    {
        lock (stopGate)
        {
            if (stopped != null) return stopped;
            var end = DateTime.Now;
            stop.Set();
            if (!mixer.Join(TimeSpan.FromSeconds(15))) return new(writer.Path, writer.Duration, "Inspelningen svarade inte. Filen repareras och får sitt namn när Notifier startar nästa gång.");
            if (Current == this) Current = null;
            return stopped = Finish(writer.Path, end, writer.Duration);
        }
    }

    // For the crash handler: closes the file properly if the writer still runs; it is named at the next start.
    public void Abort() { stop.Set(); mixer.Join(TimeSpan.FromSeconds(3)); }

    // A file left by a crash or a forced close: the header is repaired and the file named by start + length.
    public static Result Recover(string path)
    {
        var length = WavWriter.Repair(path);
        return Finish(path, (RecordingNames.StartOf(path) ?? File.GetCreationTime(path)) + length, length);
    }

    static Result Finish(string path, DateTime end, TimeSpan length)
    {
        var target = RecordingNames.Available(Path.GetDirectoryName(path)!, RecordingNames.Finished(end));
        for (var attempt = 1; ; attempt++)
        {
            try { File.Move(path, target); return new(target, length, null); }
            catch (IOException ex) when (attempt < 10 && ex is not FileNotFoundException) { Thread.Sleep(200); } // e.g. open in a player for a moment
            catch (Exception ex) { return new(path, length, "Filen kunde inte döpas om: " + ex.Message); }
        }
    }

    // The writer thread.
    void Run()
    {
        var clock = Stopwatch.StartNew();
        var timeline = new RecordingClock(MaxGap);
        var mix = new float[WavWriter.SampleRate];
        var nextCheckpoint = TimeSpan.FromSeconds(2);
        try
        {
            while (true)
            {
                var stopping = stop.Wait(50);
                var now = clock.Elapsed;
                var due = timeline.Due(now, out var gap);
                if (gap > TimeSpan.Zero) Note($"Uppehåll på {gap.TotalSeconds:0} s (datorn sov eller hängde). Inspelningen fortsätter; uppehållet fylls inte med tystnad.");
                Mix(stopping ? due + Latency : due, mix); // when stopping, also the last buffered sound
                if (now >= nextCheckpoint || stopping) { writer.Checkpoint(); nextCheckpoint = now + TimeSpan.FromSeconds(2); }
                Interlocked.Exchange(ref heartbeat, DateTime.UtcNow.Ticks);
                if (stopping) break;
            }
        }
        catch (Exception ex)
        {
            fatal = $"Filen kunde inte skrivas: {Describe(ex)}";
            Note(fatal);
        }
        finally
        {
            stop.Set(); // ends the device thread too, after a failure
            try { writer.Dispose(); }
            catch (Exception ex) { fatal ??= $"Filen kunde inte stängas: {Describe(ex)}"; }
            Interlocked.Exchange(ref written, writer.Samples);
            ended = true;
            ready.Set();
            watcher.Join(TimeSpan.FromSeconds(5));
        }
    }

    void Mix(int due, float[] mix)
    {
        var current = sources;
        while (due > 0)
        {
            var span = mix.AsSpan(0, Math.Min(due, mix.Length));
            span.Clear();
            foreach (var s in current) s.MixInto(span);
            writer.Write(span);
            due -= span.Length;
        }
        Interlocked.Exchange(ref written, writer.Samples);
    }

    // The device thread.
    void Watch()
    {
        MMDeviceEnumerator? devices = null;
        try
        {
            devices = new MMDeviceEnumerator();
            do
            {
                try { Scan(devices); }
                catch (Exception ex) { Note($"Ljudenheterna kunde inte läsas: {Describe(ex)}"); }
                ready.Set();
            }
            while (!stop.Wait(1000));
        }
        catch (Exception ex) { Note($"Ljudenheterna kunde inte läsas: {Describe(ex)}"); }
        finally
        {
            List<Capture> all;
            lock (gate)
            {
                all = [.. outputs, .. mic is null ? Array.Empty<Capture>() : [mic]];
                outputs.Clear(); mic = null; sources = [];
            }
            foreach (var c in all) c.Dispose();
            devices?.Dispose();
            ready.Set();
        }
    }

    void Scan(MMDeviceEnumerator devices)
    {
        var now = DateTime.UtcNow;
        var wanted = new List<string>();
        foreach (var role in new[] { Role.Multimedia, Role.Communications })
            if (Default(devices, DataFlow.Render, role) is { } output && !wanted.Contains(output.Id)) wanted.Add(output.Id);
        foreach (var c in outputs.ToList())
        {
            if (c.Failed is { } why) Note($"Datorns ljud från {c.Name} avbröts ({why}). Startas igen.");
            else if (!wanted.Contains(c.Id)) Note($"Windows standardutgång har bytts. {c.Name} spelas inte längre in.");
            else continue;
            Change(() => outputs.Remove(c));
            c.Dispose();
        }
        foreach (var id in wanted.Where(id => outputs.All(c => c.Id != id) && Due(id, now)))
            if (Open(devices, id, true, "datorns ljud") is { } c) { Change(() => outputs.Add(c)); Note($"Spelar in datorns ljud från {c.Name}."); }

        var target = Microphone(devices, micSetting);
        if (mic is { } current)
        {
            var reason = current.Failed is { } why ? $"avbröts ({why})" : current.Stale(now) ? "gav inget ljud på 3 sekunder" : current.Id != target?.Id ? "används inte längre" : null;
            if (reason != null) { Note($"Mikrofonen {current.Name} {reason}."); Change(() => mic = null); current.Dispose(); }
        }
        if (mic == null && target != null && Due(target.Id, now) && Open(devices, target.Id, false, "mikrofonen") is { } m) { Change(() => mic = m); Note($"Spelar in mikrofonen {m.Name}."); }
    }

    // Every change reaches the writer at once: system sound is already in the file while the microphone is still opening.
    void Change(Action change)
    {
        lock (gate)
        {
            change();
            sources = [.. outputs.Select(c => c.Source), .. mic is null ? Array.Empty<MixSource>() : [mic.Source]];
        }
    }

    AudioEndpoint? Microphone(MMDeviceEnumerator devices, MicSetting setting)
    {
        if (setting.Id == RecordingMicrophone.None) { micNote = "Ingen mikrofon vald. Bara datorns ljud spelas in."; return null; }
        var specific = setting.Id.Length + setting.Name.Length > 0;
        var choice = RecordingMicrophone.Choose(setting.Id, setting.Name, specific ? Active(devices, DataFlow.Capture) : [], Default(devices, DataFlow.Capture, Role.Multimedia));
        micNote = choice.Use == null ? "Ingen mikrofon ansluten." : choice.ChosenMissing ? $"{setting.Name} är inte ansluten. Windows standardmikrofon används." : "";
        return choice.Use;
    }

    bool Due(string id, DateTime now) => !failedAt.TryGetValue(id, out var at) || now - at >= RetryAfter;

    Capture? Open(MMDeviceEnumerator devices, string id, bool loopback, string what)
    {
        try { var c = new Capture(devices.GetDevice(id), loopback); failedAt.Remove(id); return c; }
        catch (Exception ex)
        {
            failedAt[id] = DateTime.UtcNow;
            Note($"Kunde inte starta {what}: {Describe(ex)}. Försöker igen om {RetryAfter.TotalSeconds:0} s.");
            return null;
        }
    }

    static AudioEndpoint? Default(MMDeviceEnumerator devices, DataFlow flow, Role role)
    {
        try { using var d = devices.GetDefaultAudioEndpoint(flow, role); return new(d.ID, d.FriendlyName); }
        catch (COMException) { return null; } // no such device
    }

    static List<AudioEndpoint> Active(MMDeviceEnumerator devices, DataFlow flow)
    {
        var list = new List<AudioEndpoint>();
        foreach (var d in devices.EnumerateAudioEndPoints(flow, DeviceState.Active)) using (d) list.Add(new(d.ID, d.FriendlyName));
        return list;
    }

    // To the log; the same message at most once a minute, so a device that keeps failing does not flood it.
    void Note(string message)
    {
        var now = DateTime.UtcNow;
        lock (noted)
        {
            if (noted.TryGetValue(message, out var at) && now - at < TimeSpan.FromMinutes(1)) return;
            noted[message] = now;
        }
        messages.Enqueue(message);
    }

    static string Describe(Exception ex) => ex.HResult == unchecked((int)0x80070005)
        ? "Windows nekar åtkomst. Tillåt mikrofonen för Windows Sound Notifier i Inställningar → Sekretess och säkerhet → Mikrofon"
        : $"0x{ex.HResult:X8} {ex.Message}";

    sealed class Capture : IDisposable
    {
        sealed class LoopbackCapture(MMDevice device) : WasapiLoopbackCapture(device)
        {
            protected override AudioClientStreamFlags GetAudioClientStreamFlags() => AudioClientStreamFlags.Loopback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        }
        sealed class MicrophoneCapture(MMDevice device) : WasapiCapture(device, false, 100)
        {
            protected override AudioClientStreamFlags GetAudioClientStreamFlags() => AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        }

        readonly MMDevice device;
        readonly WasapiCapture wasapi;
        readonly DateTime opened = DateTime.UtcNow;
        long lastData, lastSound;
        float level;
        volatile string? failed;
        volatile bool closing;
        public string Id { get; }
        public string Name { get; }
        public string? Failed => failed;
        public MixSource Source { get; } = new(Latency, MaxBacklog);

        public Capture(MMDevice device, bool loopback)
        {
            this.device = device;
            WasapiCapture? capture = null;
            try
            {
                Id = device.ID; Name = device.FriendlyName;
                // Opening a microphone fails with "access denied" until Windows has allowed Notifier to use it.
                capture = loopback ? new LoopbackCapture(device) : new MicrophoneCapture(device);
                capture.WaveFormat = Format;
                capture.DataAvailable += OnData;
                capture.RecordingStopped += (_, e) => { if (!closing) failed = e.Exception?.Message ?? "stoppade"; };
                capture.StartRecording();
                wasapi = capture;
            }
            catch { closing = true; capture?.Dispose(); device.Dispose(); throw; }
        }

        void OnData(object? sender, WaveInEventArgs e)
        {
            var samples = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded - e.BytesRecorded % 4));
            Source.Queue.Write(samples);
            var peak = 0f;
            foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
            // Peak meter falling about 20 dB per second.
            level = Math.Max(peak, level * MathF.Pow(0.1f, samples.Length / (float)WavWriter.SampleRate));
            var now = DateTime.UtcNow.Ticks;
            Interlocked.Exchange(ref lastData, now);
            if (peak >= SoundThreshold) Interlocked.Exchange(ref lastSound, now);
        }

        // A microphone delivers packets all the time, silence included; none for a while means it has hung.
        public bool Stale(DateTime now) => now - opened > MicStale && now.Ticks - Interlocked.Read(ref lastData) > MicStale.Ticks;

        public Line Line(DateTime now) => new(Name,
            now.Ticks - Interlocked.Read(ref lastData) < TimeSpan.FromMilliseconds(300).Ticks ? level : 0f,
            now.Ticks - Interlocked.Read(ref lastSound) < TimeSpan.FromSeconds(1.5).Ticks);

        public void Dispose()
        {
            closing = true;
            try { wasapi.StopRecording(); } catch { }
            try { wasapi.Dispose(); } catch { }
            device.Dispose();
        }
    }
}
