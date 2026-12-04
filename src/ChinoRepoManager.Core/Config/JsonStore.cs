using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChinoRepoManager.Core.Config;

/// <summary>
/// Reads and writes the portable JSON files (the scan cache) that live next to the executable.
/// Writes go to a temporary file first and then replace the target, so a crash never
/// leaves a half-written file behind. The configuration itself is YAML: see <see cref="ConfigStore"/>.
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
}
