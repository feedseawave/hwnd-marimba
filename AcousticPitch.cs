namespace HwndMarimba;

public enum TimbreKind
{
    WoodenMarimba = 0, // Rosewood concert marimba (notepad, editors)
    WarmAnalogPad = 1, // Lush detuned SVF synth pad (explorer, system)
    CyberFmBell = 2,   // DX7 metallic cyber FM bell (terminals)
    CrystalPluck = 3,  // Shimmering glass harp pluck (browsers, IDEs, others)
    DeepSubBass = 4,   // Warm resonant bass pulse (media, large tiles)
    MusicBox = 5       // Delicate celesta / music box (chat, notes)
}

public enum ScaleKind
{
    FreeChromatic = 0,   // Pure continuous microtonal trombone
    MajorPentatonic = 1, // 0, 2, 4, 7, 9
    MinorPentatonic = 2, // 0, 3, 5, 7, 10
    Dorian = 3,          // 0, 2, 3, 5, 7, 9, 10
    Lydian = 4,          // 0, 2, 4, 6, 7, 9, 11
    Hirajoshi = 5,       // 0, 2, 3, 7, 8
    Chromatic12Tet = 6   // 0..11 snapped to semitones
}

public readonly record struct PitchInfo(
    double FrequencyHz,      // Active frequency (continuous while resizing, snapped when resting in a scale)
    double RawFrequencyHz,   // Unquantized continuous f(W) frequency
    double ContinuousMidi,   // Unquantized continuous MIDI
    int NearestMidi,         // Nearest scale (or semitone) MIDI note
    string NoteName,         // e.g. "C5"
    int CentsOffset,         // Raw offset from NearestMidi (-50..+50 or wider when far from scale note)
    bool IsScaleSnapped,     // True when resting frequency is snapped to a scale degree
    double NormalizedWidth);

public readonly record struct TimbreProfile(
    TimbreKind Kind,
    string ShortLabel,
    string FullLabel,
    Color PrimaryColor,
    Color SecondaryColor);

public static class AcousticPitch
{
    private static readonly string[] NoteNames =
        ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];

    public static readonly int[] SelectableRoots = [0, 2, 3, 4, 5, 7, 9, 10]; // C, D, Eb, E, F, G, A, Bb

    private static readonly int[] ScaleFree = [0, 2, 4, 7, 9]; // Landmarks shown on ruler in free mode
    private static readonly int[] ScaleMajPenta = [0, 2, 4, 7, 9];
    private static readonly int[] ScaleMinPenta = [0, 3, 5, 7, 10];
    private static readonly int[] ScaleDorian = [0, 2, 3, 5, 7, 9, 10];
    private static readonly int[] ScaleLydian = [0, 2, 4, 6, 7, 9, 11];
    private static readonly int[] ScaleHirajoshi = [0, 2, 3, 7, 8];
    private static readonly int[] ScaleChromatic = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];

    public static int[] GetScaleIntervals(ScaleKind scale) => scale switch
    {
        ScaleKind.FreeChromatic => ScaleFree,
        ScaleKind.MajorPentatonic => ScaleMajPenta,
        ScaleKind.MinorPentatonic => ScaleMinPenta,
        ScaleKind.Dorian => ScaleDorian,
        ScaleKind.Lydian => ScaleLydian,
        ScaleKind.Hirajoshi => ScaleHirajoshi,
        ScaleKind.Chromatic12Tet => ScaleChromatic,
        _ => ScaleMajPenta
    };

    public static string GetScaleLabel(ScaleKind scale) => scale switch
    {
        ScaleKind.FreeChromatic => Loc.T("自由滑音", "Free Glide"),
        ScaleKind.MajorPentatonic => Loc.T("大调五声", "Major Pent"),
        ScaleKind.MinorPentatonic => Loc.T("小调五声", "Minor Pent"),
        ScaleKind.Dorian => Loc.T("多利亚", "Dorian"),
        ScaleKind.Lydian => Loc.T("利底亚", "Lydian"),
        ScaleKind.Hirajoshi => Loc.T("平调子", "Hirajoshi"),
        ScaleKind.Chromatic12Tet => Loc.T("半音阶", "Chromatic"),
        _ => Loc.T("大调五声", "Major Pent")
    };

    public static string GetShortScaleLabel(ScaleKind scale) => scale switch
    {
        ScaleKind.FreeChromatic => Loc.T("自由", "Free"),
        ScaleKind.MajorPentatonic => Loc.T("大五声", "Maj Pent"),
        ScaleKind.MinorPentatonic => Loc.T("小五声", "Min Pent"),
        ScaleKind.Dorian => Loc.T("多利亚", "Dorian"),
        ScaleKind.Lydian => Loc.T("利底亚", "Lydian"),
        ScaleKind.Hirajoshi => Loc.T("平调子", "Hirajoshi"),
        ScaleKind.Chromatic12Tet => Loc.T("半音", "12-TET"),
        _ => Loc.T("大五声", "Maj Pent")
    };

    public static string GetRootName(int rootPitchClass) => NoteNames[((rootPitchClass % 12) + 12) % 12];

    public static string GetPresetLabel(ArrangementPreset preset) => preset switch
    {
        ArrangementPreset.MajorWaterfall => Loc.T("瀑布", "Waterfall"),
        ArrangementPreset.PentatonicChime => Loc.T("风铃", "Wind Chime"),
        ArrangementPreset.PlasmaTowers => Loc.T("共鸣腔", "Chamber"),
        ArrangementPreset.LaserPrism => Loc.T("棱镜", "Prism"),
        _ => Loc.T("瀑布", "Waterfall")
    };

    public static bool IsInScale(int midi, ScaleKind scale, int rootPitchClass)
    {
        int pc = (((midi - rootPitchClass) % 12) + 12) % 12;
        int[] intervals = GetScaleIntervals(scale);
        for (int i = 0; i < intervals.Length; i++)
        {
            if (intervals[i] == pc) return true;
        }
        return false;
    }

    public static int QuantizeMidiToScale(double continuousMidi, ScaleKind scale, int rootPitchClass)
    {
        if (scale == ScaleKind.FreeChromatic || scale == ScaleKind.Chromatic12Tet)
            return Math.Clamp((int)Math.Round(continuousMidi), 36, 96);

        int[] intervals = GetScaleIntervals(scale);
        int root = ((rootPitchClass % 12) + 12) % 12;
        int baseOct = (int)Math.Floor((continuousMidi - root) / 12.0) - 1;

        int bestMidi = (int)Math.Round(continuousMidi);
        double bestDist = double.MaxValue;

        for (int oct = baseOct; oct <= baseOct + 2; oct++)
        {
            for (int i = 0; i < intervals.Length; i++)
            {
                int candidate = oct * 12 + root + intervals[i];
                if (candidate < 36 || candidate > 96) continue;
                double dist = Math.Abs(candidate - continuousMidi);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestMidi = candidate;
                }
            }
        }
        return bestMidi;
    }

    /// <summary>
    /// Computes continuous trombone pitch f(W) from exact DWM window width W (px).
    /// When isResizing is true (or scale is FreeChromatic), plays raw continuous frequency for true trombone glissando.
    /// When resting in a musical scale, snaps cleanly onto the nearest scale note so arbitrary windows harmonize!
    /// </summary>
    public static PitchInfo FromWindowWidth(
        double widthPx,
        double referenceScreenWidth = 1920.0,
        ScaleKind scale = ScaleKind.FreeChromatic,
        int rootPitchClass = 0,
        bool isResizing = false,
        int? lockedMidi = null)
    {
        // Map comfortable real desktop widths (12%..92% of monitor width) into the crisp, audible C3..C6 range (130..1046 Hz)
        // so normal 1200-2100px app windows never sink into muddy inaudible sub-bass.
        double refW = Math.Max(800.0, referenceScreenWidth);
        double w0 = refW * 0.12; // C6 (MIDI 84) at 12% screen width
        double clampedW = Math.Clamp(widthPx, refW * 0.08, refW * 0.96);

        double continuousMidi = Math.Clamp(84.0 - 12.0 * Math.Log2(clampedW / w0), 48.0, 92.0);
        double rawFreqHz = MidiToFreq(continuousMidi);

        if (lockedMidi.HasValue)
        {
            int lm = Math.Clamp(lockedMidi.Value, 36, 96);
            return new PitchInfo(
                FrequencyHz: MidiToFreq(lm),
                RawFrequencyHz: rawFreqHz,
                ContinuousMidi: continuousMidi,
                NearestMidi: lm,
                NoteName: MidiToNoteName(lm),
                CentsOffset: 0,
                IsScaleSnapped: true,
                NormalizedWidth: clampedW / (refW / 1920.0));
        }

        int nearestSemitone = (int)Math.Round(continuousMidi);
        int nearestScaleMidi = QuantizeMidiToScale(continuousMidi, scale, rootPitchClass);

        bool snap = scale != ScaleKind.FreeChromatic && !isResizing;
        int displayMidi = snap ? nearestScaleMidi : nearestSemitone;
        double activeFreq = snap ? MidiToFreq(nearestScaleMidi) : rawFreqHz;
        int cents = (int)Math.Round((continuousMidi - displayMidi) * 100.0);

        return new PitchInfo(
            FrequencyHz: activeFreq,
            RawFrequencyHz: rawFreqHz,
            ContinuousMidi: continuousMidi,
            NearestMidi: displayMidi,
            NoteName: MidiToNoteName(displayMidi),
            CentsOffset: cents,
            IsScaleSnapped: snap,
            NormalizedWidth: clampedW / (refW / 1920.0));
    }

    /// <summary>
    /// Inverse mapping W(midi): exact DWM pixel width required to resonate at targetMidi.
    /// </summary>
    public static int WidthForMidi(double targetMidi, double referenceScreenWidth = 1920.0)
    {
        double refW = Math.Max(800.0, referenceScreenWidth);
        double w0 = refW * 0.12;
        double width = w0 * Math.Pow(2.0, (84.0 - targetMidi) / 12.0);
        return (int)Math.Round(width);
    }

    /// <summary>
    /// Returns how many playable pitch zones fit across a window's top edge in Fretted mode (2..8).
    /// Wider windows unlock more ascending keys while lowering their root pitch.
    /// </summary>
    public static int GetWindowKeyCount(int widthPx, float dpiScale = 1f)
    {
        float logicalW = widthPx / Math.Max(0.6f, dpiScale);
        return Math.Clamp((int)Math.Round(logicalW / 118f), 2, 8);
    }

    /// <summary>
    /// Builds ascending left-to-right scale MIDI notes along a window's top edge starting from baseMidi.
    /// </summary>
    public static int[] GetWindowKeyMidis(int baseMidi, int keyCount, ScaleKind scale, int rootPitchClass)
    {
        int count = Math.Clamp(keyCount, 1, 8);
        var result = new int[count];
        int[] intervals = GetScaleIntervals(scale);
        int root = ((rootPitchClass % 12) + 12) % 12;

        int startMidi = Math.Clamp(baseMidi, 48, 84);
        int cur = startMidi;
        if (scale != ScaleKind.Chromatic12Tet)
        {
            for (int m = Math.Max(48, startMidi - 1); m <= 96; m++)
            {
                int pc = (((m - root) % 12) + 12) % 12;
                if (Array.IndexOf(intervals, pc) >= 0)
                {
                    cur = m;
                    break;
                }
            }
        }

        int placed = 0;
        for (int m = cur; m <= 96 && placed < count; m++)
        {
            int pc = (((m - root) % 12) + 12) % 12;
            if (scale == ScaleKind.Chromatic12Tet || Array.IndexOf(intervals, pc) >= 0)
                result[placed++] = m;
        }
        while (placed < count)
        {
            result[placed] = placed > 0 ? Math.Min(96, result[placed - 1] + 2) : cur;
            placed++;
        }
        return result;
    }

    /// <summary>
    /// Returns the 6 bass-floor MIDI notes (around C3..C4) belonging to the active scale and root.
    /// </summary>
    public static int[] GetBassFloorMidis(ScaleKind scale, int rootPitchClass)
    {
        int root = 48 + (((rootPitchClass % 12) + 12) % 12); // C3..B3
        int[] intervals = GetScaleIntervals(scale);
        var result = new int[6];
        for (int i = 0; i < 6; i++)
        {
            int oct = i / intervals.Length;
            int idx = i % intervals.Length;
            result[i] = root + oct * 12 + intervals[idx];
        }
        return result;
    }

    /// <summary>
    /// Returns ascending semitone offsets for a lush 6-note add9/maj9/min9 arpeggio fitting the current scale.
    /// </summary>
    public static int[] GetArpeggioSemitones(ScaleKind scale) => scale switch
    {
        ScaleKind.MinorPentatonic => [0, 3, 7, 10, 14, 17],
        ScaleKind.Dorian => [0, 3, 7, 9, 14, 17],
        ScaleKind.Lydian => [0, 4, 7, 11, 14, 18],
        ScaleKind.Hirajoshi => [0, 2, 3, 7, 12, 14],
        _ => [0, 4, 7, 11, 14, 19]
    };

    public static double MidiToFreq(double midi) =>
        440.0 * Math.Pow(2.0, (midi - 69.0) / 12.0);

    public static string MidiToNoteName(int midi)
    {
        int clamped = Math.Clamp(midi, 12, 119);
        int noteIndex = ((clamped % 12) + 12) % 12;
        int octave = (clamped / 12) - 1;
        return $"{NoteNames[noteIndex]}{octave}";
    }

    // Refined Apple Titanium / Mineral Pastel acoustic palette
    public static TimbreProfile GetTimbreProfile(TimbreKind kind) => kind switch
    {
        TimbreKind.WoodenMarimba => new(kind, Loc.T("温润木琴", "Marimba"), Loc.T("温润玫瑰木琴", "Warm Marimba"), Color.FromArgb(245, 208, 138), Color.FromArgb(226, 168, 87)),
        TimbreKind.WarmAnalogPad => new(kind, Loc.T("毛毡钢琴", "Felt Piano"), Loc.T("柔和毛毡钢琴", "Soft Felt Piano"), Color.FromArgb(240, 238, 232), Color.FromArgb(196, 210, 230)),
        TimbreKind.CyberFmBell => new(kind, Loc.T("颤音琴", "Vibraphone"), Loc.T("流光铝片颤音琴", "Concert Vibraphone"), Color.FromArgb(154, 213, 255), Color.FromArgb(100, 168, 240)),
        TimbreKind.CrystalPluck => new(kind, Loc.T("玻璃琴", "Glass Harp"), Loc.T("水晶玻璃竖琴", "Crystal Glass Harp"), Color.FromArgb(203, 184, 255), Color.FromArgb(154, 139, 242)),
        TimbreKind.DeepSubBass => new(kind, Loc.T("丝绒低音", "Velvet Bass"), Loc.T("丝绒共鸣低音", "Velvet Sub Bass"), Color.FromArgb(242, 167, 190), Color.FromArgb(201, 123, 156)),
        TimbreKind.MusicBox => new(kind, Loc.T("钢片琴", "Celesta"), Loc.T("晶莹钢片八音盒", "Crystal Celesta"), Color.FromArgb(163, 232, 206), Color.FromArgb(100, 199, 168)),
        _ => GetTimbreProfile(TimbreKind.CrystalPluck)
    };

    public static TimbreKind NextTimbre(TimbreKind current) => (TimbreKind)(((int)current + 1) % 6);

    public static (TimbreProfile Profile, string DisplayName) ClassifyProcess(string processName)
    {
        string raw = (processName ?? string.Empty).Trim();
        string lower = raw.ToLowerInvariant();
        if (lower.EndsWith(".exe"))
            lower = lower[..^4];

        string friendly = lower switch
        {
            "notepad" => "Notepad",
            "notepad++" => "Notepad++",
            "explorer" => "Explorer",
            "windowsterminal" or "wt" => "Terminal",
            "powershell" => "PowerShell",
            "pwsh" => "PowerShell",
            "cmd" => "CMD",
            "code" => "VS Code",
            "cursor" => "Cursor",
            "devenv" => "VS",
            "chrome" => "Chrome",
            "msedge" => "Edge",
            "firefox" => "Firefox",
            "wechat" or "weixin" => "WeChat",
            "qq" => "QQ",
            "discord" => "Discord",
            "spotify" => "Spotify",
            "cloudmusic" => Loc.T("网易云", "NetEase"),
            "obsidian" => "Obsidian",
            "taskmgr" => "TaskMgr",
            "calculatorapp" or "calc" => "Calc",
            "mspaint" => "Paint",
            "hwndmarimba" => Loc.T("音砖", "Tile"),
            _ => string.IsNullOrEmpty(raw)
                ? "Window"
                : raw.Length > 10 ? raw[..9] + "…" : raw
        };

        TimbreKind kind = lower switch
        {
            "notepad" or "wordpad" or "notepad++" or "winword" or "obsidian" or "typora" =>
                TimbreKind.WoodenMarimba,
            "explorer" or "taskmgr" or "control" or "systemsettings" or "mmc" =>
                TimbreKind.WarmAnalogPad,
            "cmd" or "powershell" or "pwsh" or "windowsterminal" or "wt" or "conhost" or "mintty" or "wezterm-gui" or "alacritty" =>
                TimbreKind.CyberFmBell,
            "spotify" or "cloudmusic" or "vlc" or "potplayermini64" or "foobar2000" or "wmplayer" =>
                TimbreKind.DeepSubBass,
            "wechat" or "weixin" or "qq" or "discord" or "telegram" or "slack" or "calculatorapp" or "calc" =>
                TimbreKind.MusicBox,
            _ =>
                TimbreKind.CrystalPluck
        };

        return (GetTimbreProfile(kind), friendly);
    }
}
