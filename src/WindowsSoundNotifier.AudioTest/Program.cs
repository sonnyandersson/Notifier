using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WindowsSoundNotifier.AudioTest;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new AudioTestForm());
    }
}

internal sealed record Endpoint(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed class AudioTestForm : Form
{
    private readonly ComboBox devices = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox deviceId = new() { Dock = DockStyle.Top, ReadOnly = true };
    private readonly NumericUpDown volume = new() { Minimum = 0, Maximum = 100, Value = 20, Dock = DockStyle.Top };
    private readonly TextBox status = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
    private readonly Button test = new() { Text = "Spela kort testsignal", Dock = DockStyle.Top, Height = 36 };
    private bool playing;

    public AudioTestForm()
    {
        Text = "Windows Sound Notifier – Fas A: ljudtest";
        ClientSize = new Size(720, 380);
        var refresh = new Button { Text = "Uppdatera ljudenheter", Dock = DockStyle.Top, Height = 32 };
        Controls.Add(status);
        Controls.Add(test);
        Controls.Add(volume);
        Controls.Add(new Label { Text = "Testvolym (%)", Dock = DockStyle.Top });
        Controls.Add(deviceId);
        Controls.Add(devices);
        Controls.Add(refresh);
        devices.SelectedIndexChanged += (_, _) => deviceId.Text = (devices.SelectedItem as Endpoint)?.Id ?? "";
        refresh.Click += (_, _) => RefreshDevices();
        test.Click += async (_, _) => await PlayAsync();
        FormClosing += (_, e) => { if (playing) e.Cancel = true; };
        Shown += (_, _) => RefreshDevices();
    }

    private void Log(string message) => status.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");

    private void RefreshDevices()
    {
        var selected = (devices.SelectedItem as Endpoint)?.Id;
        devices.Items.Clear();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device) devices.Items.Add(new Endpoint(device.ID, device.FriendlyName));
            }
            foreach (Endpoint endpoint in devices.Items)
                if (endpoint.Id == selected) devices.SelectedItem = endpoint;
            deviceId.Text = (devices.SelectedItem as Endpoint)?.Id ?? "Välj en enhet uttryckligen";
            using var standard = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            Log($"Standardutgång: {standard.FriendlyName} [{standard.ID}]");
            if (selected != null && devices.SelectedItem == null) Log("Tidigare vald enhet saknas. Ingen reservutgång används.");
        }
        catch (Exception ex) { Log($"Kunde inte läsa ljudenheter: {ex.Message}"); }
    }

    private async Task PlayAsync()
    {
        if (playing) return;
        if (devices.SelectedItem is not Endpoint endpoint) { Log("Välj högtalare först."); return; }
        playing = true;
        test.Enabled = false;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var before = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using var device = enumerator.GetDevice(endpoint.Id);
            if (device.State != DeviceState.Active) throw new InvalidOperationException("Vald ljudenhet är inte aktiv.");
            using var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
            var tone = new SignalGenerator(48000, 2)
            {
                Gain = (double)volume.Value / 100 * 0.3,
                Frequency = 880,
                Type = SignalGeneratorType.Sin
            }.Take(TimeSpan.FromMilliseconds(250));
            var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, e) => stopped.TrySetResult(e.Exception);
            output.Init(tone);
            Log($"Spelar på {endpoint.Name} [{endpoint.Id}]");
            output.Play();
            var error = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (error != null) throw error;
            using var after = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            Log(before.ID == after.ID ? "Uppspelning klar. Windows standardutgång är oförändrad." : "Windows standardutgång ändrades under testet. Kontrollera manuellt.");
            Log("Bekräfta manuellt att signalen hördes i rätt högtalare medan headsetet var standard.");
        }
        catch (Exception ex) { Log($"Ljudtest misslyckades: {ex.Message}. Ingen reservutgång används."); }
        finally { playing = false; test.Enabled = true; }
    }
}
