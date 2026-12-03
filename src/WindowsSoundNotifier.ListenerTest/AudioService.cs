using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
namespace WindowsSoundNotifier.ListenerTest;
// Missing: the saved speaker while it is disconnected, shown so the choice is not lost.
internal sealed record Endpoint(string Id, string Name, bool Missing = false)
{
    public override string ToString() => Missing ? Name + " – inte ansluten" : Name;
}
internal static class AudioService
{
    public static List<Endpoint> Devices(DataFlow flow = DataFlow.Render)
    {
        using var e = new MMDeviceEnumerator();
        var result = new List<Endpoint>();
        foreach (var d in e.EnumerateAudioEndPoints(flow, DeviceState.Active)) using (d) result.Add(new(d.ID, d.FriendlyName));
        return result;
    }
    // Windows' default output for media (what you hear), or null when there is none.
    public static Endpoint? DefaultOutput()
    {
        try { using var e = new MMDeviceEnumerator(); using var d = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); return new(d.ID, d.FriendlyName); }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }
    public static Task Play(string deviceId, string file, int volume, CancellationToken cancellation = default, Action<bool>? playback = null)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) throw new InvalidOperationException("Välj ljudutgång först.");
        if (file.Length > 0) file = SoundCatalog.Resolve(file);
        if (file.Length > 0 && !Path.GetExtension(file).Equals(".wav", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Välj WAV-fil.");
        var reader = file.Length == 0 ? null : new AudioFileReader(file);
        ISampleProvider source = reader == null ? new SignalGenerator(48000,2) { Gain=.3, Frequency=880, Type=SignalGeneratorType.Sin }.Take(TimeSpan.FromMilliseconds(250)) : reader.Take(TimeSpan.FromSeconds(10));
        return PlaySource(deviceId, new VolumeSampleProvider(source) { Volume = Math.Clamp(volume,0,100)/100f }, cancellation, playback, reader);
    }
    public static async Task PlaySource(string deviceId, ISampleProvider source, CancellationToken cancellation = default, Action<bool>? playback = null, IDisposable? owned = null)
    {
        using var _ = owned;
        using var e = new MMDeviceEnumerator();
        using var d = e.GetDevice(deviceId);
        if (d.State != DeviceState.Active) throw new InvalidOperationException("Ljudutgången är frånkopplad.");
        using var output = new WasapiOut(d, AudioClientShareMode.Shared, true, 100);
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, args) => stopped.TrySetResult(args.Exception);
        output.Init(source);
        output.Play();
        playback?.Invoke(true);
        Exception? error;
        try { error = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellation); }
        catch (OperationCanceledException) { output.Stop(); return; }
        finally { playback?.Invoke(false); }
        if (error != null) throw error;
    }
}

internal enum Cue { Start, Stop, Warning, Alarm }

// Sound cues for meeting recording, generated rather than taken from the sound files so they cannot be confused with
// a notification: rising for started, falling for stopped and saved, two low beeps for a missing source while the
// recording continues, and a long two-tone alarm for a recording that stopped by itself.
internal static class RecordingCues
{
    const int Rate = 48000;
    static (int Hz, int Ms)[] Pattern(Cue cue) => cue switch
    {
        Cue.Start => [(660, 110), (0, 40), (990, 170)],
        Cue.Stop => [(990, 140), (0, 50), (740, 140), (0, 50), (494, 340)],
        Cue.Warning => [(440, 180), (0, 120), (440, 180)],
        _ => [(1175, 170), (0, 80), (880, 170), (0, 80), (1175, 170), (0, 80), (880, 170), (0, 80), (1175, 170), (0, 80), (880, 450)],
    };
    public static ISampleProvider Provider(Cue cue)
    {
        var gain = cue == Cue.Alarm ? 0.45f : 0.3f;
        var samples = new List<float>();
        foreach (var (hz, ms) in Pattern(cue))
        {
            var n = Rate * ms / 1000;
            var fade = Rate * 8 / 1000;
            for (var i = 0; i < n; i++)
            {
                var envelope = Math.Min(1f, Math.Min(i, n - 1 - i) / (float)fade);
                var v = hz == 0 ? 0f : gain * envelope * MathF.Sin(2 * MathF.PI * hz * i / Rate);
                samples.Add(v); samples.Add(v);
            }
        }
        return new ArraySource([.. samples], WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2));
    }
    // From a dying process: the alarm on Windows' default output, waiting at most a few seconds.
    public static void PlayBlocking(Cue cue)
    {
        try { if (AudioService.DefaultOutput() is { } output) AudioService.PlaySource(output.Id, Provider(cue)).Wait(TimeSpan.FromSeconds(5)); }
        catch { }
    }
    sealed class ArraySource(float[] samples, WaveFormat format) : ISampleProvider
    {
        int position;
        public WaveFormat WaveFormat => format;
        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, samples.Length - position);
            Array.Copy(samples, position, buffer, offset, n);
            position += n;
            return n;
        }
    }
}
