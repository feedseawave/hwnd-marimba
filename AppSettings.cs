using System.Text.Json;
using System.Text.Json.Serialization;

namespace HwndMarimba;

public enum ArrangementPreset
{
    MajorWaterfall = 0,
    PentatonicChime = 1,
    PlasmaTowers = 2,
    LaserPrism = 3
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public PlayMode Mode { get; set; } = PlayMode.GravityMarbles;
    public ScaleKind Scale { get; set; } = ScaleKind.MajorPentatonic;
    public int RootPitchClass { get; set; } = 0; // 0 = C
    public ArrangementPreset LastPreset { get; set; } = ArrangementPreset.MajorWaterfall;
    public float SpawnRatePerSec { get; set; } = 1.35f;
    public float LaserAngleDeg { get; set; } = 54f;
    public bool LaserSweepEnabled { get; set; } = true;
    public float Gravity { get; set; } = 880f;
    public float MasterVolume { get; set; } = 0.82f;
    public float ReverbMix { get; set; } = 0.36f;
    public bool BassFloorEnabled { get; set; } = true;
    public bool FrettedWindows { get; set; } = true;
    public bool MinimalHud { get; set; } = false;
    public int MonitorIndex { get; set; } = 0;
    public AppLanguage Language { get; set; } = AppLanguage.Auto;

    public static string GetDefaultPath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HwndMarimba");
        return Path.Combine(dir, "settings.json");
    }

    public void Clamp()
    {
        RootPitchClass = ((RootPitchClass % 12) + 12) % 12;
        SpawnRatePerSec = Math.Clamp(SpawnRatePerSec, 0.3f, 5.0f);
        LaserAngleDeg = Math.Clamp(LaserAngleDeg, 10f, 170f);
        Gravity = Math.Clamp(Gravity, 350f, 1600f);
        MasterVolume = Math.Clamp(MasterVolume, 0f, 1.0f);
        ReverbMix = Math.Clamp(ReverbMix, 0f, 0.75f);
        MonitorIndex = Math.Max(0, MonitorIndex);
        if (!Enum.IsDefined(Mode)) Mode = PlayMode.GravityMarbles;
        if (!Enum.IsDefined(Scale)) Scale = ScaleKind.MajorPentatonic;
        if (!Enum.IsDefined(LastPreset)) LastPreset = ArrangementPreset.MajorWaterfall;
        if (!Enum.IsDefined(Language)) Language = AppLanguage.Auto;
    }

    public static AppSettings Load(string? path = null)
    {
        string target = path ?? GetDefaultPath();
        try
        {
            if (File.Exists(target))
            {
                string json = File.ReadAllText(target);
                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (loaded != null)
                {
                    loaded.Clamp();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupt or unreadable config
        }
        return new AppSettings();
    }

    public bool Save(string? path = null)
    {
        string target = path ?? GetDefaultPath();
        try
        {
            Clamp();
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, JsonOpts);
            File.WriteAllText(target, json);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
