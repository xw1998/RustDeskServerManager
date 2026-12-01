using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustDeskServerManager;

/// <summary>持久化配置。</summary>
internal sealed class AppConfig
{
    public string PublicHost { get; set; } = "";
    public int IdPort { get; set; } = 21116;
    public int RelayPort { get; set; } = 21117;
    public bool StartOnLaunch { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;

    [JsonIgnore] public int NatTestPort => IdPort - 1;
    [JsonIgnore] public int IdWebSocketPort => IdPort + 2;
    [JsonIgnore] public int RelayWebSocketPort => RelayPort + 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), Options);
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new AppConfig();
    }

    public void Save()
    {
        try { File.WriteAllText(AppPaths.ConfigFile, JsonSerializer.Serialize(this, Options)); }
        catch { }
    }
}
