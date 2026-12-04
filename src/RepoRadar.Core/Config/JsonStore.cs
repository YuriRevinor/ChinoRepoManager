using System.Text.Json;
using System.Text.Json.Serialization;

namespace RepoRadar.Core.Config;

/// <summary>
/// Reads and writes the portable JSON files that live next to the executable.
/// Writes go to a temporary file first and then replace the target, so a crash never
/// leaves a half-written config behind.
/// </summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The folder the program runs from; all portable files are stored here.</summary>
    public static string AppDirectory { get; set; } = AppContext.BaseDirectory;

    public static string ConfigPath => Path.Combine(AppDirectory, "config.json");
    public static string CachePath => Path.Combine(AppDirectory, "cache.json");

    public static T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, Options);
    }

    public static void Save<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Loads config.json; a broken file is kept as config.json.broken and defaults are used.</summary>
    public static (AppConfig Config, string? Error) LoadConfig()
    {
        try
        {
            var cfg = Load<AppConfig>(ConfigPath) ?? new AppConfig();
            cfg.Normalize();
            return (cfg, null);
        }
        catch (Exception ex)
        {
            try { File.Copy(ConfigPath, ConfigPath + ".broken", overwrite: true); } catch { /* best effort */ }
            var cfg = new AppConfig();
            cfg.Normalize();
            return (cfg, ex.Message);
        }
    }

    public static void SaveConfig(AppConfig config)
    {
        // Drop per-repo entries that hold nothing, so config.json stays readable.
        foreach (var key in config.Repos.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
            config.Repos.Remove(key);
        Save(ConfigPath, config);
    }
}
