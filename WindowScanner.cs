using System.Diagnostics;
using System.Text;

namespace HwndMarimba;

public sealed class TrackedWindow
{
    public IntPtr Hwnd { get; init; }
    public uint ProcessId { get; set; }
    public string ProcessName { get; set; } = "window";
    public string DisplayName { get; set; } = "Window";
    public string Title { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;

    public Rectangle Bounds { get; set; }
    public Rectangle PreviousBounds { get; set; }
    public int ZOrder { get; set; }

    // Instantaneous kinematics (px/sec)
    public float VxLeft { get; set; }
    public float VxRight { get; set; }
    public float VyTop { get; set; }
    public float VyBottom { get; set; }
    public float WidthVelocity { get; set; }

    // Acoustic pitch & resonance state
    public PitchInfo Pitch { get; set; }
    public TimbreKind Timbre { get; set; }
    public string MaterialShortLabel { get; set; } = string.Empty;
    public Color PrimaryColor { get; set; }
    public Color SecondaryColor { get; set; }
    public bool IsMuted { get; set; }
    public int? LockedMidi { get; set; }

    public bool IsResizing { get; set; }
    public float ResizeActivity { get; set; }      // 0..1 smooth glow while dragging width
    public float StringVibration { get; set; }     // 0..1 plucked top-edge wave amplitude
    public float StringPhase { get; set; }         // radians for standing wave animation
    public float LastHitNormalizedX { get; set; } = 0.5f;
    public int LastHitKeyIndex { get; set; } = -1;
    public string LastPlayedNoteName { get; set; } = string.Empty;
    public double LastPlayedFreqHz { get; set; }
    public float LastPlayedHighlight { get; set; }
    public readonly float[] KeyZoneFlash = new float[8];
    public bool IsInstrumentTile { get; set; }
    public int TileNumber { get; set; }
}

public sealed class WindowScanner : IDisposable
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "tooltips_class32",
        "SysShadow",
        "DropShadowWindow",
        "#32768",
        "IME",
        "MSCTFIME UI",
        "EdgeUiInputTopWndClass",
        "NativeHWNDHost"
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TextInputHost",
        "SearchHost",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "LockApp",
        "ScreenClippingHost",
        "ApplicationFrameHost",
        "SystemSettingsBroker",
        "Widgets"
    };

    private readonly uint _selfPid = (uint)Environment.ProcessId;
    private readonly Dictionary<IntPtr, TrackedWindow> _states = new();
    private readonly Dictionary<uint, string> _pidNameCache = new();
    private readonly HashSet<IntPtr> _excludedHwnds = new();
    private readonly Dictionary<IntPtr, ResonatorTileForm> _tiles = new();
    private readonly List<Rectangle> _higherRectsScratch = new(32);
    private int _nextTileNumber = 1;

    public ScaleKind Scale { get; set; } = ScaleKind.MajorPentatonic;
    public int RootPitchClass { get; set; } = 0;

    public int SummonedTileCount
    {
        get
        {
            PruneClosedTiles();
            return _tiles.Count;
        }
    }

    public event Action<ResonatorTileForm, float>? TilePluckRequested;

    public void ExcludeWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
            _excludedHwnds.Add(hwnd);
    }

    public void RemoveExcludedWindow(IntPtr hwnd)
    {
        _excludedHwnds.Remove(hwnd);
    }

    /// <summary>
    /// Scans all visible, uncloaked, non-minimized, non-occluded floating desktop windows (plus our summoned ResonatorTileForms).
    /// </summary>
    public List<TrackedWindow> ScanDesktopWindows(Rectangle screenBounds, float dt, float dpiScale = 1f)
    {
        dt = Math.Clamp(dt, 1f / 240f, 0.25f);
        PruneClosedTiles();

        var activeThisFrame = new List<TrackedWindow>(16);
        var seenHwnds = new HashSet<IntPtr>();
        _higherRectsScratch.Clear();
        int zOrder = 0;
        int minW = (int)(115 * Math.Max(0.75f, dpiScale));
        int minH = (int)(56 * Math.Max(0.75f, dpiScale));

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == IntPtr.Zero || _excludedHwnds.Contains(hwnd))
                return true;

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            ResonatorTileForm? tile = null;
            if (pid == _selfPid)
            {
                if (!_tiles.TryGetValue(hwnd, out tile) || tile.IsDisposed)
                    return true;
            }
            else
            {
                long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 ||
                    (exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0)
                    return true;

                // Skip transient owned popup windows / dialogs unless explicitly marked WS_EX_APPWINDOW
                if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero &&
                    (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0)
                    return true;
            }

            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            string className = GetWindowClassName(hwnd);
            if (string.IsNullOrEmpty(className) || IgnoredClasses.Contains(className))
                return true;

            if (NativeMethods.IsZoomed(hwnd))
            {
                // A maximized window occludes everything behind it, so stop enumerating deeper Z-order windows on this monitor
                if (NativeMethods.TryGetDwmBounds(hwnd, out Rectangle maxRect) &&
                    maxRect.IntersectsWith(screenBounds) &&
                    ComputeOverlapRatio(screenBounds, maxRect) > 0.85f)
                {
                    return false;
                }
                return true;
            }

            if (!NativeMethods.TryGetDwmBounds(hwnd, out Rectangle rect))
                return true;

            if (rect.Width < minW || rect.Height < minH)
                return true;

            if (!rect.IntersectsWith(screenBounds))
                return true;

            // Skip borderless fullscreen / quasi-maximized windows covering almost the entire screen
            if (rect.Width >= screenBounds.Width * 0.93 && rect.Height >= screenBounds.Height * 0.88 && rect.Top <= screenBounds.Top + (int)(20 * dpiScale))
            {
                _higherRectsScratch.Add(rect);
                return false;
            }

            string procName = tile != null ? "HwndMarimba" : ResolveProcessName(pid);
            if (tile == null && IgnoredProcesses.Contains(procName))
                return true;

            // Occlusion culling: if this window is almost completely buried behind higher Z-order windows, skip it
            if (_higherRectsScratch.Count > 0 && IsMostlyOccluded(rect, _higherRectsScratch))
                return true;

            _higherRectsScratch.Add(rect);
            seenHwnds.Add(hwnd);

            if (!_states.TryGetValue(hwnd, out TrackedWindow? tracked))
            {
                var (profile, friendly) = tile != null
                    ? (AcousticPitch.GetTimbreProfile(tile.Timbre), Loc.TileShort(tile.TileNumber))
                    : AcousticPitch.ClassifyProcess(procName);

                tracked = new TrackedWindow
                {
                    Hwnd = hwnd,
                    ProcessId = pid,
                    ProcessName = procName,
                    DisplayName = friendly,
                    ClassName = className,
                    Bounds = rect,
                    PreviousBounds = rect,
                    Timbre = profile.Kind,
                    MaterialShortLabel = profile.ShortLabel,
                    PrimaryColor = profile.PrimaryColor,
                    SecondaryColor = profile.SecondaryColor,
                    IsInstrumentTile = tile != null,
                    TileNumber = tile?.TileNumber ?? 0,
                    IsMuted = tile?.IsTileMuted ?? false,
                    LockedMidi = tile?.LockedMidi
                };
                _states[hwnd] = tracked;
            }
            else if (tile != null)
            {
                TimbreProfile profile = AcousticPitch.GetTimbreProfile(tile.Timbre);
                tracked.Timbre = profile.Kind;
                tracked.MaterialShortLabel = profile.ShortLabel;
                tracked.PrimaryColor = profile.PrimaryColor;
                tracked.SecondaryColor = profile.SecondaryColor;
                tracked.IsMuted = tile.IsTileMuted;
                tracked.LockedMidi = tile.LockedMidi;
                tracked.IsInstrumentTile = true;
                tracked.TileNumber = tile.TileNumber;
                tracked.DisplayName = Loc.TileShort(tile.TileNumber);
            }
            else
            {
                var (profile, friendly) = AcousticPitch.ClassifyProcess(procName);
                tracked.MaterialShortLabel = profile.ShortLabel;
                tracked.DisplayName = friendly;
            }

            UpdateTrackedKinematics(tracked, rect, screenBounds.Width, dt, zOrder++, Scale, RootPitchClass);
            tracked.Title = GetWindowTitleShort(hwnd);

            activeThisFrame.Add(tracked);
            return activeThisFrame.Count < 16;
        }, IntPtr.Zero);

        if (_states.Count > seenHwnds.Count)
        {
            var stale = new List<IntPtr>();
            foreach (IntPtr k in _states.Keys)
            {
                if (!seenHwnds.Contains(k))
                    stale.Add(k);
            }
            foreach (IntPtr k in stale)
                _states.Remove(k);
        }

        return activeThisFrame;
    }

    public void SyncTileVisuals(IReadOnlyList<TrackedWindow> activeWindows)
    {
        for (int i = 0; i < activeWindows.Count; i++)
        {
            TrackedWindow w = activeWindows[i];
            if (w.IsInstrumentTile && _tiles.TryGetValue(w.Hwnd, out ResonatorTileForm? tile) && !tile.IsDisposed)
            {
                tile.SyncAcousticState(w.Pitch, w.StringVibration, w.IsResizing, w.LastPlayedNoteName, w.LastPlayedHighlight, w.LastHitNormalizedX, w.LastPlayedFreqHz);
            }
        }
    }

    public bool TryGetTrackedWindow(IntPtr hwnd, out TrackedWindow? window) =>
        _states.TryGetValue(hwnd, out window);

    public static bool IsMostlyOccluded(Rectangle candidate, IReadOnlyList<Rectangle> occluders)
    {
        // Fast exact check: single higher window covers >= 90%
        for (int i = 0; i < occluders.Count; i++)
        {
            if (ComputeOverlapRatio(candidate, occluders[i]) >= 0.90f)
                return true;
        }

        // 5x5 interior probe grid for multi-window occlusion
        const int grid = 5;
        int covered = 0;
        for (int gy = 0; gy < grid; gy++)
        {
            int py = candidate.Top + (int)((gy + 0.5f) / grid * candidate.Height);
            for (int gx = 0; gx < grid; gx++)
            {
                int px = candidate.Left + (int)((gx + 0.5f) / grid * candidate.Width);
                for (int i = 0; i < occluders.Count; i++)
                {
                    if (occluders[i].Contains(px, py))
                    {
                        covered++;
                        break;
                    }
                }
            }
        }
        return covered >= 23; // >= 92% occluded
    }

    private static float ComputeOverlapRatio(Rectangle a, Rectangle b)
    {
        Rectangle inter = Rectangle.Intersect(a, b);
        if (inter.IsEmpty) return 0f;
        float areaA = Math.Max(1f, (float)a.Width * a.Height);
        return (inter.Width * (float)inter.Height) / areaA;
    }

    public static void UpdateTrackedKinematics(
        TrackedWindow tracked,
        Rectangle newBounds,
        double referenceScreenWidth,
        float dt,
        int zOrder,
        ScaleKind scale = ScaleKind.FreeChromatic,
        int rootPitchClass = 0)
    {
        Rectangle prev = tracked.Bounds;
        float invDt = 1f / Math.Max(dt, 0.001f);

        float rawVxLeft = (newBounds.Left - prev.Left) * invDt;
        float rawVxRight = (newBounds.Right - prev.Right) * invDt;
        float rawVyTop = (newBounds.Top - prev.Top) * invDt;
        float rawVyBottom = (newBounds.Bottom - prev.Bottom) * invDt;
        float rawWidthVel = (newBounds.Width - prev.Width) * invDt;

        tracked.VxLeft = tracked.VxLeft * 0.35f + rawVxLeft * 0.65f;
        tracked.VxRight = tracked.VxRight * 0.35f + rawVxRight * 0.65f;
        tracked.VyTop = tracked.VyTop * 0.35f + rawVyTop * 0.65f;
        tracked.VyBottom = tracked.VyBottom * 0.35f + rawVyBottom * 0.65f;
        tracked.WidthVelocity = tracked.WidthVelocity * 0.35f + rawWidthVel * 0.65f;

        tracked.PreviousBounds = prev;
        tracked.Bounds = newBounds;
        tracked.ZOrder = zOrder;

        bool widthChanged = Math.Abs(newBounds.Width - prev.Width) >= 1 || MathF.Abs(tracked.WidthVelocity) > 12f;
        if (widthChanged)
        {
            tracked.IsResizing = true;
            tracked.ResizeActivity = 1.0f;
            tracked.StringVibration = Math.Max(tracked.StringVibration, Math.Clamp(MathF.Abs(tracked.WidthVelocity) / 440f, 0.18f, 0.78f));
        }
        else
        {
            tracked.ResizeActivity = Math.Max(0f, tracked.ResizeActivity - dt * 2.8f);
            tracked.IsResizing = tracked.ResizeActivity > 0.12f;
        }

        tracked.Pitch = AcousticPitch.FromWindowWidth(
            newBounds.Width,
            referenceScreenWidth,
            scale,
            rootPitchClass,
            tracked.IsResizing,
            tracked.LockedMidi);

        tracked.StringVibration = Math.Max(0f, tracked.StringVibration - dt * 2.2f);
        tracked.LastPlayedHighlight = Math.Max(0f, tracked.LastPlayedHighlight - dt * 1.8f);
        for (int k = 0; k < tracked.KeyZoneFlash.Length; k++)
            tracked.KeyZoneFlash[k] = Math.Max(0f, tracked.KeyZoneFlash[k] - dt * 3.0f);
        tracked.StringPhase += dt * (float)(26.0 + tracked.Pitch.FrequencyHz * 0.062);
        if (tracked.StringPhase > MathF.PI * 200f)
            tracked.StringPhase -= MathF.PI * 200f;
    }

    /// <summary>
    /// Instantly summons a preset arrangement of genuine standalone resizable ResonatorTileForm windows,
    /// tuned accurately to the active scale and root pitch class with zero Windows 11 Notepad tab-merging bugs.
    /// </summary>
    public int SummonPresetTiles(ArrangementPreset preset, Rectangle workArea, double referenceScreenWidth, float dpiScale)
    {
        DismissAllTiles();

        int root = 67 + (((RootPitchClass % 12) + 12) % 12); // G4..F#5 (sleek 15%..38% widths on C3..C6 curve)
        int[] intervals = AcousticPitch.GetScaleIntervals(Scale);
        int ScaleNote(int degree)
        {
            int len = intervals.Length;
            int oct = degree >= 0 ? degree / len : -((-degree + len - 1) / len);
            int idx = ((degree % len) + len) % len;
            return Math.Clamp(root + oct * 12 + intervals[idx], 60, 84);
        }

        var specs = new List<(int Midi, TimbreKind Timbre, float NormX, float NormY, int HeightPx)>();
        int hStd = Math.Clamp((int)(workArea.Height * 0.19), (int)(128 * dpiScale), (int)(220 * dpiScale));
        int hTall = Math.Clamp((int)(workArea.Height * 0.42), (int)(250 * dpiScale), (int)(440 * dpiScale));

        switch (preset)
        {
            case ArrangementPreset.MajorWaterfall:
                specs.Add((ScaleNote(3), TimbreKind.WoodenMarimba, 0.09f, 0.22f, hStd));
                specs.Add((ScaleNote(2), TimbreKind.WoodenMarimba, 0.26f, 0.39f, hStd));
                specs.Add((ScaleNote(1), TimbreKind.MusicBox,      0.43f, 0.56f, hStd));
                specs.Add((ScaleNote(-1), TimbreKind.DeepSubBass,  0.54f, 0.73f, hStd));
                break;

            case ArrangementPreset.PentatonicChime:
                specs.Add((ScaleNote(4), TimbreKind.MusicBox,      0.10f, 0.24f, hStd));
                specs.Add((ScaleNote(3), TimbreKind.CrystalPluck,  0.34f, 0.30f, hStd));
                specs.Add((ScaleNote(2), TimbreKind.WoodenMarimba, 0.58f, 0.24f, hStd));
                specs.Add((ScaleNote(0), TimbreKind.WarmAnalogPad, 0.20f, 0.56f, hStd));
                specs.Add((ScaleNote(-1), TimbreKind.DeepSubBass,  0.48f, 0.62f, hStd));
                break;

            case ArrangementPreset.PlasmaTowers:
            {
                int midiL = ScaleNote(3);
                int midiR = ScaleNote(4);
                int wL = AcousticPitch.WidthForMidi(midiL, referenceScreenWidth);
                int gapPx = (int)(66 * dpiScale);
                float cx = workArea.Left + workArea.Width * 0.50f;
                float normLeft = Math.Clamp((cx - gapPx * 0.5f - wL - workArea.Left) / workArea.Width, 0.05f, 0.45f);
                float normRight = Math.Clamp((cx + gapPx * 0.5f - workArea.Left) / workArea.Width, 0.50f, 0.80f);
                specs.Add((midiL, TimbreKind.WarmAnalogPad, normLeft,  0.27f, hTall));
                specs.Add((midiR, TimbreKind.CyberFmBell,   normRight, 0.27f, hTall));
                specs.Add((ScaleNote(1), TimbreKind.WoodenMarimba, 0.08f, 0.66f, hStd));
                specs.Add((ScaleNote(-1), TimbreKind.DeepSubBass,  0.60f, 0.66f, hStd));
                break;
            }

            case ArrangementPreset.LaserPrism:
                specs.Add((ScaleNote(4), TimbreKind.CyberFmBell,   0.12f, 0.26f, hStd));
                specs.Add((ScaleNote(3), TimbreKind.CrystalPluck,  0.60f, 0.26f, hStd));
                specs.Add((ScaleNote(2), TimbreKind.MusicBox,      0.38f, 0.48f, hStd));
                specs.Add((ScaleNote(0), TimbreKind.WarmAnalogPad, 0.10f, 0.68f, hStd));
                specs.Add((ScaleNote(-1), TimbreKind.DeepSubBass,  0.54f, 0.68f, hStd));
                break;
        }

        _nextTileNumber = 1;
        int created = 0;

        foreach (var (midi, timbre, normX, normY, heightPx) in specs)
        {
            int desiredW = AcousticPitch.WidthForMidi(midi, referenceScreenWidth);
            desiredW = Math.Clamp(desiredW, (int)(160 * dpiScale), (int)(workArea.Width * 0.42));
            int targetX = workArea.Left + (int)Math.Round(workArea.Width * normX);
            int targetY = workArea.Top + (int)Math.Round(workArea.Height * normY);

            targetX = Math.Clamp(targetX, workArea.Left + (int)(14 * dpiScale), Math.Max(workArea.Left + 14, workArea.Right - desiredW - (int)(14 * dpiScale)));
            targetY = Math.Clamp(targetY, workArea.Top + (int)(110 * dpiScale), Math.Max(workArea.Top + 110, workArea.Bottom - heightPx - (int)(32 * dpiScale)));

            PitchInfo initPitch = AcousticPitch.FromWindowWidth(desiredW, referenceScreenWidth, Scale, RootPitchClass);
            var tile = new ResonatorTileForm(_nextTileNumber++, timbre, initPitch);
            tile.PluckRequested += (t, nx) => TilePluckRequested?.Invoke(t, nx);
            tile.Location = new Point(targetX, targetY);
            tile.Size = new Size(desiredW, heightPx);
            tile.Show();

            IntPtr hwnd = tile.Handle;
            PositionWindowToExactDwmBounds(hwnd, targetX, targetY, desiredW, heightPx);
            _tiles[hwnd] = tile;
            created++;
        }

        return created;
    }

    public ResonatorTileForm SpawnSingleTile(Rectangle workArea, double referenceScreenWidth, float dpiScale, int midi, TimbreKind timbre)
    {
        PruneClosedTiles();
        int desiredW = Math.Clamp(AcousticPitch.WidthForMidi(midi, referenceScreenWidth), (int)(160 * dpiScale), (int)(workArea.Width * 0.42));
        int h = (int)(145 * dpiScale);
        int offset = (_tiles.Count % 6) * (int)(34 * dpiScale);
        int x = Math.Clamp(workArea.Left + (workArea.Width - desiredW) / 2 + offset, workArea.Left + 16, Math.Max(workArea.Left + 16, workArea.Right - desiredW - 16));
        int y = Math.Clamp(workArea.Top + (int)(workArea.Height * 0.36) + offset, workArea.Top + 110, Math.Max(workArea.Top + 110, workArea.Bottom - h - 32));

        PitchInfo initPitch = AcousticPitch.FromWindowWidth(desiredW, referenceScreenWidth, Scale, RootPitchClass);
        var tile = new ResonatorTileForm(_nextTileNumber++, timbre, initPitch);
        tile.PluckRequested += (t, nx) => TilePluckRequested?.Invoke(t, nx);
        tile.Location = new Point(x, y);
        tile.Size = new Size(desiredW, h);
        tile.Show();
        PositionWindowToExactDwmBounds(tile.Handle, x, y, desiredW, h);
        _tiles[tile.Handle] = tile;
        return tile;
    }

    public int DismissAllTiles()
    {
        var list = _tiles.Values.ToList();
        _tiles.Clear();
        int closed = 0;
        foreach (ResonatorTileForm tile in list)
        {
            if (!tile.IsDisposed)
            {
                try
                {
                    tile.Close();
                    tile.Dispose();
                    closed++;
                }
                catch { }
            }
        }
        _nextTileNumber = 1;
        return closed;
    }

    private void PruneClosedTiles()
    {
        if (_tiles.Count == 0) return;
        List<IntPtr>? dead = null;
        foreach (var kv in _tiles)
        {
            if (kv.Value.IsDisposed || !kv.Value.IsHandleCreated || !NativeMethods.IsWindow(kv.Key))
            {
                dead ??= new List<IntPtr>();
                dead.Add(kv.Key);
            }
        }
        if (dead != null)
        {
            foreach (IntPtr k in dead)
                _tiles.Remove(k);
        }
    }

    private static void PositionWindowToExactDwmBounds(IntPtr hwnd, int dwmLeft, int dwmTop, int desiredDwmWidth, int desiredDwmHeight)
    {
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOP, dwmLeft, dwmTop, desiredDwmWidth, desiredDwmHeight,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        if (NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT winRect) &&
            NativeMethods.TryGetDwmBounds(hwnd, out Rectangle dwmRect))
        {
            int marginLeft = dwmRect.Left - winRect.Left;
            int marginTop = dwmRect.Top - winRect.Top;
            int extraW = winRect.Width - dwmRect.Width;
            int extraH = winRect.Height - dwmRect.Height;

            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOP,
                dwmLeft - marginLeft,
                dwmTop - marginTop,
                desiredDwmWidth + extraW,
                desiredDwmHeight + extraH,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }
    }

    private string ResolveProcessName(uint pid)
    {
        if (_pidNameCache.TryGetValue(pid, out string? cached))
            return cached;

        string name = "window";
        try
        {
            using Process proc = Process.GetProcessById((int)pid);
            if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                name = proc.ProcessName;
        }
        catch { }

        if (_pidNameCache.Count > 256)
            _pidNameCache.Clear();

        _pidNameCache[pid] = name;
        return name;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static string GetWindowTitleShort(IntPtr hwnd)
    {
        var sb = new StringBuilder(96);
        int len = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        if (len <= 0) return string.Empty;
        string s = sb.ToString(0, len).Trim();
        return s.Length > 34 ? s[..34] + "…" : s;
    }

    public void Dispose()
    {
        DismissAllTiles();
    }
}
