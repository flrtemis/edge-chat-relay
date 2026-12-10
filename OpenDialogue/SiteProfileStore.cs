using System.Text.Json;

namespace OpenDialogue;

internal sealed record SiteProfile(string Host, string ComposerSelector, string AssistantSelector);

internal sealed class SiteProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenDialogue", "site-profiles.json");
    private readonly Dictionary<string, SiteProfile> _profiles;

    public SiteProfileStore()
    {
        try
        {
            _profiles = File.Exists(_path)
                ? JsonSerializer.Deserialize<Dictionary<string, SiteProfile>>(File.ReadAllText(_path), JsonOptions)
                    ?? new Dictionary<string, SiteProfile>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, SiteProfile>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            _profiles = new Dictionary<string, SiteProfile>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public SiteProfile? Get(string host)
        => _profiles.TryGetValue(host.ToLowerInvariant(), out var profile) ? profile : null;

    public void Save(SiteProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Host) ||
            string.IsNullOrWhiteSpace(profile.ComposerSelector)) return;
        _profiles[profile.Host.ToLowerInvariant()] = profile;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_profiles, JsonOptions));
    }
}
