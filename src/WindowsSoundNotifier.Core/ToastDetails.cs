using System.Xml.Linq;
namespace WindowsSoundNotifier.Core;

// Details from a toast's raw XML that UserNotificationListener does not expose:
// the attribution line (Chrome puts the site there), the logo image and, for
// Chromium browsers, the originating site from the launch arguments.
public sealed record ToastDetails(IReadOnlyList<string> Texts, string Attribution, string Image, string Site, string Profile)
{
    public static readonly ToastDetails Empty = new([], "", "", "", "");

    public static ToastDetails Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return Empty;
        XDocument doc;
        try { doc = XDocument.Parse(xml); } catch (System.Xml.XmlException) { return Empty; }
        var toast = doc.Root;
        if (toast == null) return Empty;
        var binding = toast.Descendants("binding").FirstOrDefault(b => string.Equals((string?)b.Attribute("template"), "ToastGeneric", StringComparison.OrdinalIgnoreCase))
            ?? toast.Descendants("binding").FirstOrDefault();
        if (binding == null) return Empty;
        static string Placement(XElement e) => ((string?)e.Attribute("placement") ?? "").Trim();
        var texts = binding.Elements("text").Where(t => Placement(t).Length == 0).Select(t => t.Value.Trim()).Where(t => t.Length > 0).ToList();
        var attribution = binding.Elements("text").Where(t => Placement(t).Equals("attribution", StringComparison.OrdinalIgnoreCase)).Select(t => t.Value.Trim()).FirstOrDefault(t => t.Length > 0) ?? "";
        var image = binding.Elements("image").Where(i => Placement(i).Equals("appLogoOverride", StringComparison.OrdinalIgnoreCase)).Select(i => LocalPath((string?)i.Attribute("src"))).FirstOrDefault(p => p.Length > 0) ?? "";
        var (site, profile) = Launch((string?)toast.Attribute("launch"));
        return new(texts, Cap(attribution, 200), image, site, profile);
    }

    // Only local files are used. Web images (e.g. Slack avatars) would require a network request.
    public static string LocalPath(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return "";
        src = src.Trim();
        // Windows apps write both file:///C:/x.png and file:///C%3A%5Cx.png; System.Uri misreads the latter.
        if (src.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            src = Uri.UnescapeDataString(src[5..]).TrimStart('/').Replace('/', '\\');
        return src.Length > 2 && src[1] == ':' && Path.IsPathFullyQualified(src) && !src.StartsWith(@"\\", StringComparison.Ordinal) ? src : "";
    }

    // Chromium launch arguments: "0|0|<profile dir>|<browser>|0|<origin>|<notification id>".
    static (string Site, string Profile) Launch(string? launch)
    {
        if (string.IsNullOrEmpty(launch)) return ("", "");
        var parts = launch.Split('|');
        if (parts.Length < 6) return ("", "");
        if (!Uri.TryCreate(parts[5], UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return ("", "");
        var profile = parts[2].Trim();
        if (profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || profile is "." or "..") profile = "";
        return (uri.GetLeftPart(UriPartial.Authority) + "/", profile);
    }

    static string Cap(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd() + "…";

    // Picks the stored toast belonging to a notice: same Windows ID with matching headline, otherwise
    // the same app with matching headline closest in time. Headline-less notices only match by ID.
    public static ToastDetails? Pick(IEnumerable<StoredToast> rows, string appId, uint id, DateTimeOffset created, string title)
    {
        ToastDetails? best = null; var bestDistance = TimeSpan.MaxValue;
        foreach (var row in rows)
        {
            var parsed = Parse(row.Xml);
            var sameText = title.Length == 0 || (parsed.Texts.Count > 0 && Same(parsed.Texts[0], title));
            if (row.Id == id && sameText && (title.Length > 0 || string.Equals(row.AppId, appId, StringComparison.OrdinalIgnoreCase))) return parsed;
            if (title.Length == 0 || !sameText || !string.Equals(row.AppId, appId, StringComparison.OrdinalIgnoreCase)) continue;
            var distance = (row.Arrival - created).Duration();
            if (distance <= TimeSpan.FromMinutes(1) && distance < bestDistance) { best = parsed; bestDistance = distance; }
        }
        return best;
    }

    // The listener caps headlines at 200 characters; compare the part both sides have.
    static bool Same(string stored, string title) =>
        stored == title || (title.EndsWith('…') && stored.StartsWith(title[..^1].TrimEnd(), StringComparison.Ordinal));
}

public readonly record struct StoredToast(uint Id, string AppId, DateTimeOffset Arrival, string Xml);
