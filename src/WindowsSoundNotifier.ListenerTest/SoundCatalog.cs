namespace WindowsSoundNotifier.ListenerTest;

internal sealed record SoundChoice(string Value, string Label);

internal static class SoundCatalog
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "sounds");
    public static string Resolve(string value) => Path.IsPathRooted(value) ? value : Path.Combine(AppContext.BaseDirectory, value);

    public static List<SoundChoice> Choices(string emptyLabel, IEnumerable<string> configured)
    {
        var choices = new List<SoundChoice> { new("", emptyLabel) };
        if (Directory.Exists(Folder))
            foreach (var path in Directory.EnumerateFiles(Folder, "*.wav").OrderBy(Path.GetFileName))
                choices.Add(new(Path.Combine("sounds", Path.GetFileName(path)), Path.GetFileNameWithoutExtension(path).Replace("mixkit-", "").Replace('-', ' ')));
        foreach (var path in configured.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct())
            if (!choices.Any(c => c.Value == path)) choices.Add(new(path, Path.GetFileNameWithoutExtension(path) + " (egen fil)"));
        return choices;
    }
}
