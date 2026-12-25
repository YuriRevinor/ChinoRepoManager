using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace ChinoRepoManager.Core.Config;

/// <summary>
/// Reads and writes config.yaml next to the executable. An old config.json is migrated once
/// and kept as config.json.bak.
/// </summary>
public static class ConfigStore
{
    private const string Header = "# ChinoRepoManager configuration. Edit while the program is closed; it rewrites this file on save.\n";

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .DisableAliases()
        .Build();

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private const string BackupName = "config.yaml.multitag.bak";

    public static string ConfigPath => Path.Combine(JsonStore.AppDirectory, "config.yaml");
    public static string LegacyConfigPath => Path.Combine(JsonStore.AppDirectory, "config.json");

    public static string Serialize(AppConfig config) => Header + Serializer.Serialize(config);

    public static AppConfig? Deserialize(string yaml) => Deserializer.Deserialize<AppConfig?>(yaml);

    /// <summary>
    /// Loads config.yaml (migrating config.json when only that exists). A broken file is kept as
    /// config.yaml.broken and defaults are used.
    /// </summary>
    public static (AppConfig Config, string? Error) LoadConfig()
    {
        var path = ConfigPath;
        try
        {
            AppConfig? cfg;
            if (File.Exists(path))
            {
                cfg = Deserialize(File.ReadAllText(path));
            }
            else if (File.Exists(LegacyConfigPath))
            {
                path = LegacyConfigPath;
                cfg = JsonStore.Load<AppConfig>(LegacyConfigPath);
                if (cfg is not null)
                {
                    cfg.Normalize();
                    SaveConfig(cfg);
                    File.Move(LegacyConfigPath, LegacyConfigPath + ".bak", overwrite: true);
                }
            }
            else
            {
                cfg = null;
            }
            cfg ??= new AppConfig();
            cfg.Normalize();
            return (cfg, null);
        }
        catch (Exception ex)
        {
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { /* best effort */ }
            var cfg = new AppConfig();
            cfg.Normalize();
            return (cfg, ex.Message);
        }
    }

    /// <summary>
    /// Writes config.yaml. When the file on disk still has tag settings this version drops, it is copied
    /// first; if that fails nothing is written.
    /// </summary>
    /// <returns>Name of the backup made, or null.</returns>
    public static string? SaveConfig(AppConfig config)
    {
        string? backup = null;
        if (config.NeedsBackup && File.Exists(ConfigPath))
        {
            // Never over an earlier backup, which may be the only copy of the original tags.
            var name = BackupName;
            for (var n = 2; File.Exists(Path.Combine(JsonStore.AppDirectory, name)); n++) name = $"config.yaml.multitag-{n}.bak";
            File.Copy(ConfigPath, Path.Combine(JsonStore.AppDirectory, name));
            backup = name;
        }
        config.NeedsBackup = false;

        // Drop per-repo entries that hold nothing, so the file stays readable.
        foreach (var key in config.Repos.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
            config.Repos.Remove(key);
        var path = ConfigPath;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Serialize(config), new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
        return backup;
    }
}
