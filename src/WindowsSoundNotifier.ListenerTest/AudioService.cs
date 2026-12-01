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
    public static List<Endpoint> Devices()
    {
        using var e = new MMDeviceEnumerator();
        var result = new List<Endpoint>();
        foreach (var d in e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) using (d) result.Add(new(d.ID, d.FriendlyName));
        return result;
    }
    public static async Task Play(string deviceId, string file, int volume, CancellationToken cancellation = default, Action<bool>? playback = null)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) throw new InvalidOperationException("Välj ljudutgång först.");
        if (file.Length > 0) file = SoundCatalog.Resolve(file);
        using var e = new MMDeviceEnumerator();
        using var d = e.GetDevice(deviceId);
        if (d.State != DeviceState.Active) throw new InvalidOperationException("Ljudutgången är frånkopplad.");
        if (file.Length > 0 && !Path.GetExtension(file).Equals(".wav", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Välj WAV-fil.");
        using var reader = file.Length == 0 ? null : new AudioFileReader(file);
        ISampleProvider source = reader == null ? new SignalGenerator(48000,2) { Gain=.3, Frequency=880, Type=SignalGeneratorType.Sin }.Take(TimeSpan.FromMilliseconds(250)) : reader.Take(TimeSpan.FromSeconds(10));
        using var output = new WasapiOut(d, AudioClientShareMode.Shared, true, 100);
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, args) => stopped.TrySetResult(args.Exception);
        output.Init(new VolumeSampleProvider(source) { Volume = Math.Clamp(volume,0,100)/100f });
        output.Play();
        playback?.Invoke(true);
        Exception? error;
        try { error = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellation); }
        catch (OperationCanceledException) { output.Stop(); return; }
        finally { playback?.Invoke(false); }
        if (error != null) throw error;
    }
}
