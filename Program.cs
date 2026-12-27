using System.Drawing.Imaging;
using System.Text.Json;

namespace HwndMarimba;

internal static class Program
{
    private const string ActivateMessageName = "HwndMarimba_ActivateCapsule_v1";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i].Trim(), "--lang", StringComparison.OrdinalIgnoreCase))
                {
                    string v = args[i + 1].Trim().ToLowerInvariant();
                    if (v is "en" or "en-us") Loc.SetLanguage(AppLanguage.EnUs);
                    else if (v is "zh" or "zh-cn") Loc.SetLanguage(AppLanguage.ZhCn);
                }
            }

            if (!Console.IsOutputRedirected)
                NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].Trim();
                if (string.Equals(arg, "--selftest", StringComparison.OrdinalIgnoreCase))
                    return RunOfflineSelfTest();

                if (string.Equals(arg, "--probe", StringComparison.OrdinalIgnoreCase))
                    return RunDesktopProbe();

                if (string.Equals(arg, "--render-preview", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: --render-preview requires an output PNG file path.");
                        return 2;
                    }
                    string outPath = args[++i];
                    bool laserMode = args.Any(a => string.Equals(a, "--laser", StringComparison.OrdinalIgnoreCase));
                    bool expanded = args.Any(a => string.Equals(a, "--expanded", StringComparison.OrdinalIgnoreCase));
                    return RenderPreviewPng(outPath, laserMode, expanded);
                }
            }
        }

        uint activateMsg = NativeMethods.RegisterWindowMessage(ActivateMessageName);

        using var singleInstance = new Mutex(true, @"Local\HwndMarimba_DesktopOverlay_v1", out bool createdNew);
        if (!createdNew)
        {
            if (activateMsg != 0)
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, activateMsg, IntPtr.Zero, IntPtr.Zero);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new ControlCapsuleForm(activateMsg));
        return 0;
    }

    private static int RunDesktopProbe()
    {
        ApplicationConfiguration.Initialize();
        Screen s = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var cfg = AppSettings.Load();
        var scanner = new WindowScanner { Scale = cfg.Scale, RootPitchClass = cfg.RootPitchClass };
        var wins = scanner.ScanDesktopWindows(s.Bounds, 1f / 60f, 1.5f);

        // Simulate 300 frames of MajorWaterfall at 2560x1600 @ 1.5x DPI to inspect actual triggered notes & frequencies
        const int rw = 2560, rh = 1600;
        var wa = new Rectangle(0, 0, rw, rh - 72);
        var world = new AcousticWorld { Scale = cfg.Scale, RootPitchClass = cfg.RootPitchClass };
        world.ConfigureForPreset(ArrangementPreset.MajorWaterfall);
        using var synth = new MarimbaSynth(offlineMode: true);
        var tiles = new List<TrackedWindow>
        {
            MakeVirtualWindow(0x101, "HwndMarimba", "t1", new Rectangle(205, 336, AcousticPitch.WidthForMidi(69, rw), 290), true, 1, rw, cfg.Scale, TimbreKind.WoodenMarimba),
            MakeVirtualWindow(0x102, "HwndMarimba", "t2", new Rectangle(640, 611, AcousticPitch.WidthForMidi(65, rw), 290), true, 2, rw, cfg.Scale, TimbreKind.WoodenMarimba),
            MakeVirtualWindow(0x103, "HwndMarimba", "t3", new Rectangle(1100, 855, AcousticPitch.WidthForMidi(63, rw), 290), true, 3, rw, cfg.Scale, TimbreKind.MusicBox),
            MakeVirtualWindow(0x104, "HwndMarimba", "t4", new Rectangle(1433, 1100, AcousticPitch.WidthForMidi(60, rw), 290), true, 4, rw, cfg.Scale, TimbreKind.DeepSubBass),
        };
        var labels = new List<string>();
        int prevRipples = 0;
        for (int f = 0; f < 300; f++)
        {
            for (int i = 0; i < tiles.Count; i++)
                WindowScanner.UpdateTrackedKinematics(tiles[i], tiles[i].Bounds, rw, 1f / 60f, i, cfg.Scale, cfg.RootPitchClass);
            world.Step(wa, tiles, synth, 1f / 60f, 1.5f);
            foreach (var r in world.Ripples)
            {
                if (r.Life > 0.96f && !string.IsNullOrEmpty(r.Label))
                    labels.Add($"f{f}:({r.X:F0},{r.Y:F0}) {r.Label}");
            }
            _ = prevRipples;
        }

        // Measure actual zero-crossing frequency of ALL 6 timbres across 4 target frequencies
        var synthFreqs = new List<object>();
        foreach (TimbreKind tk in Enum.GetValues<TimbreKind>())
        {
            var row = new Dictionary<string, double>();
            foreach (double hz in new[] { 196.0, 261.63, 392.0, 523.25 })
            {
                using var ts = new MarimbaSynth(offlineMode: true) { ReverbMix = 0f };
                ts.TriggerNote(IntPtr.Zero, tk, hz, 0.9f, 0.5f);
                short[] pcm = new short[8820 * 2]; // 0.2s
                ts.RenderStereoPcm16(pcm, 8820);
                int zc = 0;
                for (int i = 2000; i < 8000; i++)
                    if (pcm[i * 2] <= 0 && pcm[(i + 1) * 2] > 0) zc++;
                row[$"{hz:F0}"] = Math.Round(zc / (6000.0 / 44100.0), 1);
            }
            synthFreqs.Add(new { timbre = tk.ToString(), measured = row });
        }

        var info = new
        {
            highDpiMode = Application.HighDpiMode.ToString(),
            screenBounds = $"{s.Bounds.Left},{s.Bounds.Top},{s.Bounds.Width}x{s.Bounds.Height}",
            scale = cfg.Scale.ToString(),
            root = cfg.RootPitchClass,
            tilePitches = tiles.Select(t => new { t.Title, t.Bounds.Width, t.Pitch.NoteName, hz = Math.Round(t.Pitch.FrequencyHz, 1), t.Timbre }),
            first20Hits = labels.Take(20),
            synthFreqs
        };
        Console.WriteLine(JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static int RunOfflineSelfTest()
    {
        var checks = new Dictionary<string, bool>();

        // 1. AcousticPitch scale snapping & inverse width accuracy
        bool pitchOk = true;
        foreach (ScaleKind scale in Enum.GetValues<ScaleKind>())
        {
            foreach (int root in AcousticPitch.SelectableRoots)
            {
                PitchInfo rest = AcousticPitch.FromWindowWidth(367, 1920, scale, root, isResizing: false);
                PitchInfo drag = AcousticPitch.FromWindowWidth(367, 1920, scale, root, isResizing: true);
                if (scale != ScaleKind.FreeChromatic && !AcousticPitch.IsInScale(rest.NearestMidi, scale, root))
                    pitchOk = false;
                if (Math.Abs(drag.FrequencyHz - drag.RawFrequencyHz) > 0.01)
                    pitchOk = false;
            }
        }
        int wC5 = AcousticPitch.WidthForMidi(72, 1920);
        PitchInfo pC5 = AcousticPitch.FromWindowWidth(wC5, 1920, ScaleKind.FreeChromatic);
        pitchOk &= Math.Abs(pC5.ContinuousMidi - 72.0) < 0.1;
        checks["pitch_and_scales"] = pitchOk;

        // 2. CapsuleLayout overlap check across 0.85x..2.0x DPI (compact, mid-morph, expanded)
        bool layoutOk = true;
        string? layoutErr = null;
        foreach (float sc in new[] { 0.85f, 1.0f, 1.25f, 1.5f, 2.0f })
        {
            foreach (float expT in new[] { 0f, 0.5f, 1f })
            {
                var lay = new CapsuleLayout(sc, expT, hasToast: true);
                if (!lay.ValidateNoOverlaps(out string? err))
                {
                    layoutOk = false;
                    layoutErr ??= err;
                }
            }
        }
        checks["capsule_dpi_layout"] = layoutOk;

        // 3. MarimbaSynth: all 6 timbres, PitchRatio preservation, plasma arpeggio separation,
        //    stale SlideResonator fade-out, smooth mute ramp (no hard step), and WAV recording export.
        string wavPath = Path.Combine(Path.GetTempPath(), $"hwnd_marimba_test_{Guid.NewGuid():N}.wav");
        bool allTimbresOk = true;
        bool ratioPreservedOk;
        bool arpeggioDistinctOk;
        bool staleSlideCleanedOk;
        bool muteSmoothOk;
        bool wavOk = false;
        int peakPcm = 0;
        double rms = 0;

        try
        {
            using var synth = new MarimbaSynth(offlineMode: true);
            short[] buf = new short[735 * MarimbaSynth.Channels];

            foreach (TimbreKind tk in Enum.GetValues<TimbreKind>())
            {
                synth.TriggerNote(IntPtr.Zero, tk, 330.0, 0.85f, 0.5f);
                int localPeak = 0;
                for (int b = 0; b < 3; b++)
                {
                    synth.RenderStereoPcm16(buf, 735);
                    for (int i = 0; i < buf.Length; i++)
                        localPeak = Math.Max(localPeak, Math.Abs((int)buf[i]));
                }
                if (localPeak < 300) allTimbresOk = false;
                peakPcm = Math.Max(peakPcm, localPeak);
            }

            // PitchRatio preservation during window resize
            IntPtr h1 = new(0x7001);
            synth.BeginPitchFrame();
            synth.TriggerNote(h1, TimbreKind.WoodenMarimba, 400.0, 0.7f, 0.5f, pitchRatio: 1.0f);
            synth.TriggerNote(h1, TimbreKind.WoodenMarimba, 400.0, 0.7f, 0.5f, pitchRatio: 1.5f);
            synth.UpdateWindowPitch(h1, 300.0, 0f, TimbreKind.WoodenMarimba, 0.5f);
            float[] targets = synth.SnapshotActiveVoiceTargetFrequencies();
            ratioPreservedOk = targets.Any(f => MathF.Abs(f - 300f) < 1f) && targets.Any(f => MathF.Abs(f - 450f) < 1f);

            // Plasma arpeggio distinct frequencies (must NOT collapse to unison!)
            IntPtr h2 = new(0x7002);
            synth.TriggerPlasmaArpeggio(h2, 261.63, 0.5f, ScaleKind.MajorPentatonic);
            for (int f = 0; f < 25; f++)
            {
                synth.BeginPitchFrame();
                synth.UpdateWindowPitch(h2, 261.63, 0f, TimbreKind.WoodenMarimba, 0.5f);
                synth.RenderStereoPcm16(buf, 735);
            }
            float[] arpFreqs = synth.SnapshotActiveVoiceTargetFrequencies().Select(x => MathF.Round(x / 5f) * 5f).Distinct().ToArray();
            arpeggioDistinctOk = arpFreqs.Length >= 4;

            // Stale SlideResonator auto fade-out when window vanishes mid-drag
            IntPtr h3 = new(0x7003);
            synth.BeginPitchFrame();
            synth.UpdateWindowPitch(h3, 440.0, 320f, TimbreKind.WoodenMarimba, 0.5f);
            bool slideStarted = synth.GetActiveSlideCount() >= 1;
            for (int f = 0; f < 160; f++)
            {
                synth.BeginPitchFrame(); // h3 intentionally NOT updated (window closed mid-drag)
                synth.RenderStereoPcm16(buf, 735);
            }
            staleSlideCleanedOk = slideStarted && synth.GetActiveSlideCount() == 0;

            // WAV recording export
            synth.StartRecording(wavPath);
            synth.TriggerNote(IntPtr.Zero, TimbreKind.WoodenMarimba, 523.25, 0.9f, 0.5f);
            double sumSq = 0;
            long count = 0;
            for (int f = 0; f < 15; f++)
            {
                synth.RenderStereoPcm16(buf, 735);
                for (int i = 0; i < buf.Length; i++)
                {
                    double n = buf[i] / 32768.0;
                    sumSq += n * n;
                    count++;
                }
            }
            rms = Math.Sqrt(sumSq / Math.Max(1, count));
            string? saved = synth.StopRecording();
            if (saved != null && File.Exists(saved))
            {
                byte[] header = File.ReadAllBytes(saved);
                wavOk = header.Length == 44 + 15 * 735 * 4
                     && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
                     && header[8] == 'W' && header[9] == 'A' && header[10] == 'V' && header[11] == 'E';
            }

            // Smooth mute ramp (toggling mute must not create a full-scale single-sample jump)
            synth.TriggerNote(IntPtr.Zero, TimbreKind.DeepSubBass, 180.0, 0.95f, 0.5f);
            synth.RenderStereoPcm16(buf, 735);
            synth.IsMuted = true;
            short[] muteBuf = new short[735 * MarimbaSynth.Channels];
            synth.RenderStereoPcm16(muteBuf, 735);
            int maxJump = Math.Abs(muteBuf[0] - buf[^2]);
            muteSmoothOk = maxJump < 6000;
        }
        finally
        {
            if (File.Exists(wavPath))
            {
                try { File.Delete(wavPath); } catch { }
            }
        }

        checks["synth_all_6_timbres"] = allTimbresOk;
        checks["synth_pitch_ratio_preserved"] = ratioPreservedOk;
        checks["synth_arpeggio_not_unison"] = arpeggioDistinctOk;
        checks["synth_stale_slide_cleaned"] = staleSlideCleanedOk;
        checks["synth_mute_ramp_smooth"] = muteSmoothOk;
        checks["synth_wav_recording"] = wavOk;

        // 3b. DeepSubBass monotonic pitch check (no 260Hz octave-jump inversion)
        var bassMeasured = new List<double>();
        foreach (double hz in new[] { 196.0, 261.63, 392.0, 523.25 })
        {
            using var bs = new MarimbaSynth(offlineMode: true) { ReverbMix = 0f };
            bs.TriggerNote(IntPtr.Zero, TimbreKind.DeepSubBass, hz, 0.9f, 0.5f);
            short[] bp = new short[8820 * 2];
            bs.RenderStereoPcm16(bp, 8820);
            int zc = 0;
            for (int i = 2000; i < 8000; i++)
                if (bp[i * 2] <= 0 && bp[(i + 1) * 2] > 0) zc++;
            bassMeasured.Add(zc / (6000.0 / 44100.0));
        }
        checks["synth_deep_bass_monotonic"] = bassMeasured[1] > bassMeasured[0] * 1.15
                                           && bassMeasured[2] > bassMeasured[1] * 1.15
                                           && bassMeasured[3] > bassMeasured[2] * 1.15;

        // 3c. Different real desktop window widths at 2560px map to distinct audible C3..C6 pitches
        double[] sampleWidths = [307, 614, 1229, 1738, 2100];
        double[] sampleHz = sampleWidths.Select(w => AcousticPitch.FromWindowWidth(w, 2560, ScaleKind.Dorian, 0).FrequencyHz).ToArray();
        checks["window_different_widths_distinct"] = sampleHz.All(h => h >= 125.0 && h <= 1100.0)
                                                  && sampleHz.Select(h => Math.Round(h)).Distinct().Count() == sampleWidths.Length;

        // 4. AcousticWorld: 180 frames multi-emitter + squeeze blocking + plasma eruption + laser reflection + occlusion culling
        const int width = 1280, height = 800;
        var workArea = new Rectangle(0, 0, width, height - 42);
        using var worldSynth = new MarimbaSynth(offlineMode: true);
        var world = new AcousticWorld { Scale = ScaleKind.MajorPentatonic, RootPitchClass = 0, SpawnRatePerSec = 3.2f };
        world.AddEmitter(0.75f, 0.12f, 130f, 195f);

        List<TrackedWindow> wins = CreateVirtualDesktopWindows(width, ScaleKind.FreeChromatic);
        // Check squeeze zone occlusion: insert a blocker between Explorer(3) and Terminal(4)
        var blocker = MakeVirtualWindow(0x9999, "notepad", "Blocker", new Rectangle(860, 260, 60, 140), false, 0, width);
        var withBlocker = new List<TrackedWindow>(wins) { blocker };
        world.Step(workArea, withBlocker, worldSynth, 1f / 60f);
        bool squeezeBlockedOk = !world.SqueezeZones.Any(z => z.LeftWindow.Hwnd == wins[3].Hwnd && z.RightWindow.Hwnd == wins[4].Hwnd);

        // Occlusion culling check
        bool occlusionOk = WindowScanner.IsMostlyOccluded(
            new Rectangle(200, 200, 200, 150),
            [new Rectangle(180, 180, 260, 200)]);

        world.SpawnSingleBall(205f, 125f, 120f, 90f);
        world.SpawnSingleBall(410f, 240f, 95f, 80f);
        world.SpawnSingleBall(890f, 340f, 430f, -20f);

        double initFreq = wins[0].Pitch.FrequencyHz;
        double endFreq = initFreq;
        int maxLaser = 0;
        int maxMotes = 0;

        for (int frame = 0; frame < 160; frame++)
        {
            for (int w = 0; w < wins.Count; w++)
            {
                Rectangle r = wins[w].Bounds;
                if (w == 0 && frame is >= 20 and <= 70)
                    r = new Rectangle(r.Left, r.Top, r.Width + 3, r.Height);
                else if (w == 4 && frame is >= 10 and <= 70 && r.Left > wins[3].Bounds.Right + 32)
                    r = new Rectangle(r.Left - 2, r.Top, r.Width, r.Height);
                WindowScanner.UpdateTrackedKinematics(wins[w], r, width, 1f / 60f, w, ScaleKind.FreeChromatic);
            }
            if (frame == 70) endFreq = wins[0].Pitch.FrequencyHz;
            if (frame == 120)
            {
                world.Mode = PlayMode.OpticalLaser;
                world.LaserAngleDeg = 48f;
            }
            world.Step(workArea, wins, worldSynth, 1f / 60f);
            maxLaser = Math.Max(maxLaser, world.MaxActiveLaserSegments);
            maxMotes = Math.Max(maxMotes, world.Motes.Count);
        }

        checks["world_squeeze_blocker"] = squeezeBlockedOk;
        checks["world_occlusion_culling"] = occlusionOk;
        checks["world_pitch_bend"] = endFreq < initFreq * 0.85;
        checks["world_collisions"] = world.TotalCollisions >= 6;
        checks["world_dust_motes"] = maxMotes >= 1;
        checks["world_plasma_eruption"] = world.TotalPlasmaEruptions >= 1;
        checks["world_laser_bounces"] = maxLaser >= 2;
        checks["world_multi_emitter"] = world.Emitters.Count == 2;

        // 4b. Fretted window: striking left, middle, right of the SAME window yields strictly ascending pitches
        var fretWin = MakeVirtualWindow(0x8888, "explorer", "Explorer", new Rectangle(200, 300, 640, 200), false, 0, 1280, ScaleKind.MajorPentatonic);
        var (hzL, _) = world.PluckWindow(fretWin, workArea, worldSynth, 1f, 0.10f);
        var (hzM, _) = world.PluckWindow(fretWin, workArea, worldSynth, 1f, 0.50f);
        var (hzR, _) = world.PluckWindow(fretWin, workArea, worldSynth, 1f, 0.90f);
        checks["window_fretted_distinct_pitches"] = hzL < hzM && hzM < hzR;

        // 5. LayeredSurface Format32bppPArgb premultiplied alpha invariant check
        int premulViolations;
        using (var surf = new LayeredSurface(640, 400))
        using (var rend = new SceneRenderer(1.5f))
        {
            surf.RenderToBuffer(g =>
            {
                rend.RenderOverlay(g, new Rectangle(0, 0, 640, 360), wins, world, 1280, 1.5f, drawTurretsOnOverlay: true);
            });
            premulViolations = surf.CountPremultiplyViolations();
        }
        checks["surface_pargb_invariant"] = premulViolations == 0;

        // 6. Settings JSON round-trip persistence & bilingual localization completeness
        string cfgPath = Path.Combine(Path.GetTempPath(), $"hwnd_marimba_cfg_{Guid.NewGuid():N}.json");
        bool cfgOk = false;
        try
        {
            var s1 = new AppSettings { Scale = ScaleKind.Hirajoshi, RootPitchClass = 7, MasterVolume = 0.63f, ReverbMix = 0.42f, Gravity = 1150f, MinimalHud = true, Language = AppLanguage.EnUs };
            if (s1.Save(cfgPath))
            {
                AppSettings s2 = AppSettings.Load(cfgPath);
                cfgOk = s2.Scale == ScaleKind.Hirajoshi && s2.RootPitchClass == 7 && MathF.Abs(s2.MasterVolume - 0.63f) < 0.001f && s2.MinimalHud && s2.Language == AppLanguage.EnUs;
            }
        }
        finally
        {
            if (File.Exists(cfgPath)) { try { File.Delete(cfgPath); } catch { } }
        }
        checks["settings_roundtrip"] = cfgOk;

        bool locOk = true;
        AppLanguage prevLang = Loc.Setting;
        try
        {
            Loc.SetLanguage(AppLanguage.EnUs);
            bool HasCjk(string s) => s.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF);
            foreach (ScaleKind sk in Enum.GetValues<ScaleKind>())
                locOk &= !HasCjk(AcousticPitch.GetScaleLabel(sk)) && !HasCjk(AcousticPitch.GetShortScaleLabel(sk));
            foreach (ArrangementPreset pr in Enum.GetValues<ArrangementPreset>())
                locOk &= !HasCjk(AcousticPitch.GetPresetLabel(pr));
            foreach (TimbreKind tk in Enum.GetValues<TimbreKind>())
            {
                var p = AcousticPitch.GetTimbreProfile(tk);
                locOk &= !HasCjk(p.ShortLabel) && !HasCjk(p.FullLabel);
            }
            Loc.SetLanguage(AppLanguage.ZhCn);
            locOk &= AcousticPitch.GetPresetLabel(ArrangementPreset.MajorWaterfall) == "瀑布"
                  && AcousticPitch.GetTimbreProfile(TimbreKind.WoodenMarimba).ShortLabel == "温润木琴";
        }
        finally
        {
            Loc.SetLanguage(prevLang);
        }
        checks["localization_bilingual_complete"] = locOk;

        // 7. Concurrent MarimbaSynth Dispose + WavRecorder race stress test & embedded single-file icon check
        bool disposeRaceOk = true;
        for (int iter = 0; iter < 12 && disposeRaceOk; iter++)
        {
            string raceWav = Path.Combine(Path.GetTempPath(), $"hwnd_marimba_race_{Guid.NewGuid():N}.wav");
            try
            {
                var raceSynth = new MarimbaSynth(offlineMode: true);
                raceSynth.StartRecording(raceWav);
                using var started = new ManualResetEventSlim(false);
                var renderTask = Task.Run(() =>
                {
                    short[] tmp = new short[512 * MarimbaSynth.Channels];
                    started.Set();
                    for (int k = 0; k < 40; k++)
                    {
                        raceSynth.TriggerNote(IntPtr.Zero, TimbreKind.WoodenMarimba, 440.0 + k * 5, 0.7f, 0.5f);
                        raceSynth.RenderStereoPcm16(tmp, 512);
                    }
                });
                started.Wait(1000);
                Thread.Sleep(iter % 4);
                raceSynth.Dispose();
                raceSynth.Dispose(); // Idempotent double-dispose must never throw
                if (raceSynth.StartRecording(raceWav))
                    disposeRaceOk = false; // Must reject recording after Dispose
                renderTask.Wait(2000);
            }
            catch
            {
                disposeRaceOk = false;
            }
            finally
            {
                if (File.Exists(raceWav)) { try { File.Delete(raceWav); } catch { } }
            }
        }
        checks["synth_dispose_concurrent_safe"] = disposeRaceOk;

        bool embeddedIconOk = false;
        using (Stream? iconStream = typeof(Program).Assembly.GetManifestResourceStream("HwndMarimba.app.ico"))
        {
            if (iconStream != null && iconStream.Length > 1000)
            {
                using var ico = new Icon(iconStream);
                embeddedIconOk = ico.Width >= 16 && ico.Height >= 16;
            }
        }
        checks["embedded_icon_resource"] = embeddedIconOk;

        bool passed = checks.Values.All(v => v);
        var report = new
        {
            status = passed ? "PASS" : "FAIL",
            checks,
            layoutError = layoutErr,
            premulViolations,
            peakPcm16 = peakPcm,
            rms = Math.Round(rms, 4),
            totalCollisions = world.TotalCollisions,
            totalPlasmaEruptions = world.TotalPlasmaEruptions,
            totalPitchBendUpdates = world.TotalPitchBendUpdates,
            maxLaserSegments = maxLaser,
            pitchBendHz = new { initial = Math.Round(initFreq, 2), final = Math.Round(endFreq, 2) }
        };

        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return passed ? 0 : 1;
    }

    private static int RenderPreviewPng(string outputPath, bool laserMode, bool expandedDrawer)
    {
        const int width = 1280, height = 800;
        var workArea = new Rectangle(0, 0, width, height - 42);
        const float dt = 1f / 60f;

        using var synth = new MarimbaSynth(offlineMode: true);
        using var renderer = new SceneRenderer(1.0f);

        var world = new AcousticWorld
        {
            Mode = laserMode ? PlayMode.OpticalLaser : PlayMode.GravityMarbles,
            Scale = ScaleKind.MajorPentatonic,
            RootPitchClass = 0,
            SpawnRatePerSec = 3.2f,
            LaserAngleDeg = 54f,
            LaserSweepEnabled = !laserMode
        };

        if (laserMode)
        {
            world.ConfigureForPreset(ArrangementPreset.LaserPrism);
            world.Emitters[0].AngleDeg = 52f;
            world.Emitters[1].AngleDeg = 128f;
            world.Emitters[0].LaserPulses.Add(new LaserPhotonicPulse { DistanceAlongPath = 260f });
            world.Emitters[1].LaserPulses.Add(new LaserPhotonicPulse { DistanceAlongPath = 410f });
        }

        List<TrackedWindow> windows = laserMode
            ? CreateLaserShowcaseWindows(width)
            : CreatePreviewShowcaseWindows(width);

        if (!laserMode)
        {
            world.SpawnRatePerSec = 1.65f;
            world.Emitters[0].NormX = 0.095f;
            world.Emitters[0].NormY = 0.145f;
            world.Emitters[0].AngleDeg = 26f;
            world.SpawnSingleBall(155f, 150f, 118f, 60f);
            world.SpawnSingleBall(300f, 305f, 112f, 92f);
            world.SpawnSingleBall(495f, 470f, 108f, 88f);
        }

        for (int frame = 0; frame < 76; frame++)
        {
            for (int w = 0; w < windows.Count; w++)
            {
                Rectangle rect = windows[w].Bounds;
                if (!laserMode && w == 1 && frame >= 58)
                    rect = new Rectangle(rect.Left, rect.Top, rect.Width + 2, rect.Height);
                else if (!laserMode && w == 4 && frame <= 66 && rect.Left > windows[3].Bounds.Right + 56)
                    rect = new Rectangle(rect.Left - 1, rect.Top, rect.Width, rect.Height);
                WindowScanner.UpdateTrackedKinematics(windows[w], rect, width, dt, w, ScaleKind.MajorPentatonic, 0);
            }
            if (!laserMode && frame == 58)
            {
                float gx = (windows[3].Bounds.Right + windows[4].Bounds.Left) * 0.5f;
                world.SpawnSingleBall(gx, 385f, 460f, -12f);
            }
            world.Step(workArea, windows, synth, dt, 1.0f);
        }

        var layout = new CapsuleLayout(1.0f, expandedDrawer, hasToast: expandedDrawer);
        float capX = (width - layout.TotalWidth) * 0.5f;
        float capY = 2f;
        float capBottom = expandedDrawer && !layout.ToastRect.IsEmpty ? layout.ToastRect.Bottom : layout.CardRect.Bottom;
        var capExcl = new RectangleF(capX + layout.CardRect.Left, capY + layout.CardRect.Top,
            layout.CardRect.Width, capBottom - layout.CardRect.Top);

        string fullPath = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        bitmap.SetResolution(96f, 96f);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            renderer.RenderSimulatedDesktopBackdrop(g, width, height, windows, hoveredTileNumber: expandedDrawer ? 1 : 0);
            renderer.RenderOverlay(g, workArea, windows, world, width, 2.35f, minimalHud: false, capExcl, drawTurretsOnOverlay: true);

            var capState = new CapsuleRenderState(
                ActiveWindowCount: windows.Count,
                SummonedTileCount: windows.Count(w => w.IsInstrumentTile),
                EmitterCount: world.Emitters.Count,
                MonitorIndex: 0,
                MonitorCount: 1,
                Mode: world.Mode,
                LastPreset: laserMode ? ArrangementPreset.LaserPrism : ArrangementPreset.MajorWaterfall,
                Scale: ScaleKind.MajorPentatonic,
                RootPitchClass: 0,
                IsPaused: false,
                IsMuted: false,
                AudioDeviceOpen: true,
                IsRecording: expandedDrawer,
                RecordingSeconds: 12.4,
                DrawerExpanded: expandedDrawer,
                BassFloorEnabled: true,
                FrettedWindows: true,
                MinimalHud: false,
                LaserSweepEnabled: world.LaserSweepEnabled,
                SpawnRatePerSec: 1.35f,
                LaserAngleDeg: 52f,
                Gravity: 880f,
                MasterVolume: 0.82f,
                ReverbMix: 0.36f,
                MeterL: 0.68f,
                MeterR: 0.56f,
                ExpandT: expandedDrawer ? 1f : 0f,
                ModeThumbT: laserMode ? 1f : 0f,
                ToastAlpha: expandedDrawer ? 1f : 0f,
                AnimTime: 2.35f,
                Hovered: CapsuleControlId.None,
                ToastText: expandedDrawer ? Loc.T("已召唤「瀑布」· 4 扇玻璃音砖", "Summoned Waterfall · 4 glass tiles") : null);

            g.TranslateTransform(capX, capY);
            CapsuleLayout.Paint(g, layout, capState);
            g.ResetTransform();
        }

        bitmap.Save(fullPath, ImageFormat.Png);
        Console.WriteLine($"Saved preview PNG: {fullPath}");
        return 0;
    }

    private static List<TrackedWindow> CreateVirtualDesktopWindows(double refWidth, ScaleKind scale = ScaleKind.MajorPentatonic)
    {
        return
        [
            MakeVirtualWindow(0x1001, "HwndMarimba", $"{Loc.TileShort(1)} · C5", new Rectangle(75, 200, AcousticPitch.WidthForMidi(72, refWidth), 150), true, 1, refWidth, scale, TimbreKind.WoodenMarimba),
            MakeVirtualWindow(0x1002, "HwndMarimba", $"{Loc.TileShort(2)} · G4", new Rectangle(255, 370, AcousticPitch.WidthForMidi(67, refWidth), 150), true, 2, refWidth, scale, TimbreKind.WoodenMarimba),
            MakeVirtualWindow(0x1003, "HwndMarimba", $"{Loc.TileShort(3)} · E4", new Rectangle(455, 540, AcousticPitch.WidthForMidi(64, refWidth), 150), true, 3, refWidth, scale, TimbreKind.MusicBox),
            MakeVirtualWindow(0x2001, "explorer", "hwnd-marimba — Explorer", new Rectangle(560, 230, 275, 225), false, 0, refWidth, scale),
            MakeVirtualWindow(0x3001, "WindowsTerminal", "Windows PowerShell", new Rectangle(945, 220, 290, 240), false, 0, refWidth, scale)
        ];
    }

    private static List<TrackedWindow> CreatePreviewShowcaseWindows(double refWidth)
    {
        int w1 = AcousticPitch.WidthForMidi(76, refWidth); // E5
        int w2 = AcousticPitch.WidthForMidi(72, refWidth); // C5
        int w3 = AcousticPitch.WidthForMidi(69, refWidth); // A4
        return
        [
            MakeVirtualWindow(0x10A1, "HwndMarimba", $"{Loc.TileShort(1)} · E5", new Rectangle(42, 225, w1, 148), true, 1, refWidth, ScaleKind.MajorPentatonic, TimbreKind.WoodenMarimba),
            MakeVirtualWindow(0x10A2, "HwndMarimba", $"{Loc.TileShort(2)} · C5", new Rectangle(168, 405, w2 - 36, 148), true, 2, refWidth, ScaleKind.MajorPentatonic, TimbreKind.MusicBox),
            MakeVirtualWindow(0x10A3, "HwndMarimba", $"{Loc.TileShort(3)} · A4", new Rectangle(328, 580, w3, 140), true, 3, refWidth, ScaleKind.MajorPentatonic, TimbreKind.DeepSubBass),
            MakeVirtualWindow(0x20B1, "explorer", "hwnd-marimba", new Rectangle(636, 250, 258, 250), false, 0, refWidth, ScaleKind.MajorPentatonic),
            MakeVirtualWindow(0x30C1, "WindowsTerminal", "Terminal", new Rectangle(960, 272, 278, 240), false, 0, refWidth, ScaleKind.MajorPentatonic)
        ];
    }

    private static List<TrackedWindow> CreateLaserShowcaseWindows(double refWidth)
    {
        return
        [
            MakeVirtualWindow(0x2101, "HwndMarimba", $"{Loc.TileShort(1)} · E5", new Rectangle(140, 235, AcousticPitch.WidthForMidi(76, refWidth), 132), true, 1, refWidth, ScaleKind.MajorPentatonic, TimbreKind.CyberFmBell),
            MakeVirtualWindow(0x2102, "HwndMarimba", $"{Loc.TileShort(2)} · D5", new Rectangle(790, 235, AcousticPitch.WidthForMidi(74, refWidth), 132), true, 2, refWidth, ScaleKind.MajorPentatonic, TimbreKind.CrystalPluck),
            MakeVirtualWindow(0x2103, "HwndMarimba", $"{Loc.TileShort(3)} · C5", new Rectangle(470, 400, AcousticPitch.WidthForMidi(72, refWidth), 132), true, 3, refWidth, ScaleKind.MajorPentatonic, TimbreKind.MusicBox),
            MakeVirtualWindow(0x2104, "HwndMarimba", $"{Loc.TileShort(4)} · A4", new Rectangle(130, 565, AcousticPitch.WidthForMidi(69, refWidth), 132), true, 4, refWidth, ScaleKind.MajorPentatonic, TimbreKind.WarmAnalogPad),
            MakeVirtualWindow(0x2105, "HwndMarimba", $"{Loc.TileShort(5)} · G4", new Rectangle(710, 565, AcousticPitch.WidthForMidi(67, refWidth), 132), true, 5, refWidth, ScaleKind.MajorPentatonic, TimbreKind.DeepSubBass)
        ];
    }

    private static TrackedWindow MakeVirtualWindow(
        int handleId, string procName, string title, Rectangle rect,
        bool isTile, int tileNum, double refWidth,
        ScaleKind scale = ScaleKind.MajorPentatonic, TimbreKind? overrideTimbre = null)
    {
        var (prof, friendly) = isTile && overrideTimbre.HasValue
            ? (AcousticPitch.GetTimbreProfile(overrideTimbre.Value), Loc.TileShort(tileNum))
            : AcousticPitch.ClassifyProcess(procName);

        return new TrackedWindow
        {
            Hwnd = new IntPtr(handleId),
            ProcessId = (uint)(1000 + handleId),
            ProcessName = procName,
            DisplayName = friendly,
            Title = title,
            ClassName = "Window",
            Bounds = rect,
            PreviousBounds = rect,
            Timbre = prof.Kind,
            MaterialShortLabel = prof.ShortLabel,
            PrimaryColor = prof.PrimaryColor,
            SecondaryColor = prof.SecondaryColor,
            Pitch = AcousticPitch.FromWindowWidth(rect.Width, refWidth, scale, 0),
            IsInstrumentTile = isTile,
            TileNumber = tileNum
        };
    }
}
