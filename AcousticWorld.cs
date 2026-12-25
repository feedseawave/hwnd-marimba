namespace HwndMarimba;

public enum PlayMode
{
    GravityMarbles = 0,
    OpticalLaser = 1
}

public sealed class MarbleBall
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float Radius = 8.8f;
    public Color CoreColor = Color.FromArgb(255, 253, 250);
    public Color GlowColor = Color.FromArgb(245, 208, 138);
    public IntPtr BoundHwnd;
    public float PlasmaCharge;        // 0..1 dual-window squeeze energy
    public bool IsArpeggioSpark;      // High-energy upward fountain spark
    public float Age;
    public float MaxLifetime = 22f;
    public int BounceCount;
    public float HitCooldown;
    public readonly Queue<PointF> Trail = new(22);
}

public sealed class ImpactRipple
{
    public float X;
    public float Y;
    public float Radius;
    public float MaxRadius;
    public float Life; // 1 -> 0
    public Color Color;
    public string Label = string.Empty;
    public bool IsSupernova;
}

public sealed class DustMote
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float Radius;
    public float Life;    // 1 -> 0
    public float MaxLife;
    public Color Color;
}

public sealed class SqueezeZone
{
    public required TrackedWindow LeftWindow;
    public required TrackedWindow RightWindow;
    public float GapLeft;
    public float GapRight;
    public float OverlapTop;
    public float OverlapBottom;
    public float GapWidth => GapRight - GapLeft;
    public float ClosingSpeed;
    public float MaxChargeInside;
}

public readonly record struct LaserSegment(
    PointF Start,
    PointF End,
    Color BeamColor,
    TrackedWindow? HitWindow,
    string? HitLabel);

public sealed class LaserPhotonicPulse
{
    public float DistanceAlongPath;
    public float Speed = 1320f;
    public int LastTriggeredVertex = -1;
}

public sealed class EmitterNode
{
    public int Id { get; init; }
    public float NormX { get; set; } = 0.14f;
    public float NormY { get; set; } = 0.105f;
    public float AngleDeg { get; set; } = 52f;     // Aim direction in degrees (0=right, 90=down, 180=left)
    public float LaunchSpeed { get; set; } = 195f; // Initial marble speed (px/s at 1.0x scale)
    public float SpawnAccumulator;
    public float LaserPulseTimer;
    public float LaserSweepPhase;
    public bool IsInsideWindow;
    public readonly List<LaserSegment> LaserSegments = new(12);
    public readonly List<LaserPhotonicPulse> LaserPulses = new(6);

    public PointF GetPosition(Rectangle workArea, float dpiScale = 1f)
    {
        float margin = 22f * dpiScale;
        float x = Math.Clamp(workArea.Left + workArea.Width * NormX, workArea.Left + margin, workArea.Right - margin);
        float y = Math.Clamp(workArea.Top + workArea.Height * NormY, workArea.Top + margin, workArea.Bottom - margin);
        return new PointF(x, y);
    }

    public float GetEffectiveLaserAngle(bool sweepEnabled) =>
        sweepEnabled ? AngleDeg + MathF.Sin(LaserSweepPhase) * 14f : AngleDeg;
}

public sealed class AcousticWorld
{
    private const int MaxBalls = 56;
    private const int MaxMotes = 48;
    public const int MaxEmitters = 4;

    private readonly List<EmitterNode> _emitters = new(MaxEmitters);
    private readonly List<MarbleBall> _balls = new(MaxBalls);
    private readonly List<ImpactRipple> _ripples = new(56);
    private readonly List<DustMote> _motes = new(MaxMotes);
    private readonly List<SqueezeZone> _squeezeZones = new(8);
    private readonly float[] _bassZoneFlash = new float[6];
    private readonly Random _rng = new(20261219);
    private int _nextEmitterId = 1;

    public PlayMode Mode { get; set; } = PlayMode.GravityMarbles;
    public ScaleKind Scale { get; set; } = ScaleKind.MajorPentatonic;
    public int RootPitchClass { get; set; } = 0;
    public float SpawnRatePerSec { get; set; } = 1.35f;
    public float Gravity { get; set; } = 880f;
    public bool LaserSweepEnabled { get; set; } = true;
    public bool BassFloorEnabled { get; set; } = true;
    public bool FrettedWindows { get; set; } = true;
    public bool IsPaused { get; set; }

    public IReadOnlyList<EmitterNode> Emitters => _emitters;
    public IReadOnlyList<MarbleBall> Balls => _balls;
    public IReadOnlyList<ImpactRipple> Ripples => _ripples;
    public IReadOnlyList<DustMote> Motes => _motes;
    public IReadOnlyList<SqueezeZone> SqueezeZones => _squeezeZones;
    public ReadOnlySpan<float> BassZoneFlash => _bassZoneFlash;

    // Convenience accessors mapped to primary emitter
    public float EmitterNormalizedX
    {
        get => _emitters.Count > 0 ? _emitters[0].NormX : 0.14f;
        set { if (_emitters.Count > 0) _emitters[0].NormX = Math.Clamp(value, 0.03f, 0.97f); }
    }

    public float LaserAngleDeg
    {
        get => _emitters.Count > 0 ? _emitters[0].AngleDeg : 54f;
        set { if (_emitters.Count > 0) _emitters[0].AngleDeg = WrapAngle(value); }
    }

    public int TotalCollisions { get; private set; }
    public int TotalPlasmaEruptions { get; private set; }
    public int TotalPitchBendUpdates { get; private set; }

    public int MaxActiveLaserSegments
    {
        get
        {
            int max = 0;
            for (int i = 0; i < _emitters.Count; i++)
                if (_emitters[i].LaserSegments.Count > max) max = _emitters[i].LaserSegments.Count;
            return max;
        }
    }

    public AcousticWorld()
    {
        AddEmitter(0.14f, 0.11f, 34f, 195f);
    }

    public EmitterNode? AddEmitter(float normX = 0.50f, float normY = 0.12f, float angleDeg = 58f, float launchSpeed = 195f)
    {
        if (_emitters.Count >= MaxEmitters) return null;
        var node = new EmitterNode
        {
            Id = _nextEmitterId++,
            NormX = Math.Clamp(normX, 0.03f, 0.97f),
            NormY = Math.Clamp(normY, 0.04f, 0.92f),
            AngleDeg = WrapAngle(angleDeg),
            LaunchSpeed = Math.Clamp(launchSpeed, 40f, 520f),
            LaserSweepPhase = _emitters.Count * 1.4f
        };
        _emitters.Add(node);
        return node;
    }

    public bool RemoveEmitter(int id)
    {
        if (_emitters.Count <= 1) return false;
        int idx = _emitters.FindIndex(e => e.Id == id);
        if (idx < 0) return false;
        _emitters.RemoveAt(idx);
        return true;
    }

    public EmitterNode? FindEmitter(int id)
    {
        for (int i = 0; i < _emitters.Count; i++)
            if (_emitters[i].Id == id) return _emitters[i];
        return null;
    }

    public void ConfigureForPreset(ArrangementPreset preset)
    {
        _emitters.Clear();
        _nextEmitterId = 1;
        switch (preset)
        {
            case ArrangementPreset.MajorWaterfall:
                AddEmitter(0.14f, 0.115f, 18f, 295f);
                break;
            case ArrangementPreset.PentatonicChime:
                AddEmitter(0.15f, 0.115f, 36f, 200f);
                AddEmitter(0.68f, 0.115f, 144f, 200f);
                break;
            case ArrangementPreset.PlasmaTowers:
                AddEmitter(0.50f, 0.12f, 90f, 110f);
                AddEmitter(0.16f, 0.14f, 42f, 210f);
                break;
            case ArrangementPreset.LaserPrism:
                AddEmitter(0.18f, 0.12f, 56f, 210f);
                AddEmitter(0.76f, 0.12f, 126f, 210f);
                break;
        }
    }

    public void ClearBalls()
    {
        _balls.Clear();
        _motes.Clear();
        for (int i = 0; i < _emitters.Count; i++)
            _emitters[i].LaserPulses.Clear();
    }

    public void SpawnBurst(Rectangle workArea, int countPerEmitter = 3, float dpiScale = 1f)
    {
        for (int e = 0; e < _emitters.Count; e++)
            SpawnBurstFromEmitter(_emitters[e], workArea, countPerEmitter, dpiScale);
    }

    public void SpawnBurstFromEmitter(EmitterNode emitter, Rectangle workArea, int count = 3, float dpiScale = 1f)
    {
        PointF pos = emitter.GetPosition(workArea, dpiScale);
        if (Mode == PlayMode.OpticalLaser)
        {
            if (emitter.LaserPulses.Count < 8)
                emitter.LaserPulses.Add(new LaserPhotonicPulse { Speed = 1350f * dpiScale });
            AddRipple(pos.X, pos.Y, 34f * dpiScale, Color.FromArgb(208, 228, 255), string.Empty);
            return;
        }

        float radBase = emitter.AngleDeg * (MathF.PI / 180f);
        float speed = emitter.LaunchSpeed * dpiScale;
        for (int i = 0; i < count; i++)
        {
            float spreadRad = (i - (count - 1) * 0.5f) * 0.18f;
            float rad = radBase + spreadRad;
            SpawnSingleBall(
                pos.X + MathF.Cos(rad) * (10f * dpiScale),
                pos.Y + MathF.Sin(rad) * (10f * dpiScale),
                MathF.Cos(rad) * speed,
                MathF.Sin(rad) * speed,
                radius: 8.8f * dpiScale);
        }
    }

    public void SpawnSingleBall(float x, float y, float vx, float vy, bool isSpark = false, float radius = 8.8f)
    {
        if (_balls.Count >= MaxBalls)
        {
            int removeIdx = 0;
            for (int i = 0; i < _balls.Count; i++)
            {
                if (!_balls[i].IsArpeggioSpark)
                {
                    removeIdx = i;
                    break;
                }
            }
            _balls.RemoveAt(removeIdx);
        }

        var ball = new MarbleBall
        {
            X = x,
            Y = y,
            Vx = vx,
            Vy = vy,
            Radius = isSpark ? Math.Max(4.2f, radius * 0.64f) : radius,
            IsArpeggioSpark = isSpark,
            MaxLifetime = isSpark ? 2.4f : 22f,
            CoreColor = Color.FromArgb(255, 253, 250),
            GlowColor = isSpark ? Color.FromArgb(228, 222, 255) : Color.FromArgb(245, 208, 138)
        };
        ball.Trail.Enqueue(new PointF(x, y));
        _balls.Add(ball);
    }

    public (double FreqHz, string NoteName) StrikeWindowAtX(
        TrackedWindow win,
        float hitX,
        float hitY,
        float velocity,
        Rectangle workArea,
        MarimbaSynth synth,
        float dpiScale = 1f,
        float rippleRadius = 56f)
    {
        float normScreenX = Math.Clamp((hitX - workArea.Left) / Math.Max(1f, workArea.Width), 0f, 1f);
        float localU = Math.Clamp((hitX - win.Bounds.Left) / Math.Max(1f, win.Bounds.Width), 0f, 0.9999f);

        float ratio = 1.0f;
        double playedHz = win.Pitch.FrequencyHz;
        string noteName = win.Pitch.NoteName;

        if (FrettedWindows && !win.LockedMidi.HasValue)
        {
            int keyCount = AcousticPitch.GetWindowKeyCount(win.Bounds.Width, dpiScale);
            int[] keys = AcousticPitch.GetWindowKeyMidis(win.Pitch.NearestMidi, keyCount, Scale, RootPitchClass);
            int keyIdx = Math.Clamp((int)(localU * keyCount), 0, keyCount - 1);
            int keyMidi = keys[keyIdx];
            ratio = (float)Math.Pow(2.0, (keyMidi - win.Pitch.NearestMidi) / 12.0);
            playedHz = win.Pitch.FrequencyHz * ratio;
            noteName = AcousticPitch.MidiToNoteName(keyMidi);
            win.KeyZoneFlash[keyIdx] = 1.0f;
            win.LastHitKeyIndex = keyIdx;
        }
        else
        {
            win.LastHitKeyIndex = -1;
        }

        win.LastPlayedNoteName = noteName;
        win.LastPlayedFreqHz = playedHz;
        win.LastPlayedHighlight = 1.0f;
        win.LastHitNormalizedX = Math.Clamp(localU, 0.05f, 0.95f);

        if (!win.IsMuted)
        {
            synth.TriggerNote(win.Hwnd, win.Timbre, win.Pitch.FrequencyHz, velocity, normScreenX, ratio);
            win.StringVibration = Math.Clamp(win.StringVibration + velocity * 0.85f, 0.30f, 1.0f);
            AddRipple(hitX, hitY, rippleRadius * dpiScale, win.PrimaryColor, noteName);
            SpawnDustMotes(hitX, hitY - 2f * dpiScale, 3 + _rng.Next(3), win.PrimaryColor, dpiScale);
        }
        else
        {
            win.StringVibration = Math.Max(win.StringVibration, 0.18f);
            AddRipple(hitX, hitY, 26f * dpiScale, Color.FromArgb(148, 152, 162), string.Empty);
        }

        return (playedHz, noteName);
    }

    public (double FreqHz, string NoteName) PluckWindow(TrackedWindow win, Rectangle workArea, MarimbaSynth synth, float dpiScale = 1f, float localNormX = 0.5f)
    {
        float hx = win.Bounds.Left + Math.Clamp(localNormX, 0.02f, 0.98f) * win.Bounds.Width;
        win.StringVibration = 0.4f;
        return StrikeWindowAtX(win, hx, win.Bounds.Top, 0.78f, workArea, synth, dpiScale, rippleRadius: 64f);
    }

    public void Step(Rectangle workArea, IReadOnlyList<TrackedWindow> windows, MarimbaSynth synth, float dt, float dpiScale = 1f)
    {
        dt = Math.Clamp(dt, 1f / 240f, 0.05f);
        synth.BeginPitchFrame();

        // Decay bass floor zone flashes even if paused
        for (int i = 0; i < _bassZoneFlash.Length; i++)
            _bassZoneFlash[i] = Math.Max(0f, _bassZoneFlash[i] - dt * 2.8f);

        // Advance impact ripples
        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            ImpactRipple r = _ripples[i];
            r.Life -= dt * (r.IsSupernova ? 0.95f : 1.38f);
            if (r.Life <= 0f)
            {
                _ripples.RemoveAt(i);
                continue;
            }
            float progress = 1f - r.Life;
            r.Radius = 7f + (r.MaxRadius - 7f) * (1f - MathF.Pow(1f - progress, 2.5f));
        }

        // Advance gentle floating dust motes
        for (int i = _motes.Count - 1; i >= 0; i--)
        {
            DustMote m = _motes[i];
            m.Life -= dt / m.MaxLife;
            if (m.Life <= 0f)
            {
                _motes.RemoveAt(i);
                continue;
            }
            m.X += m.Vx * dt;
            m.Y += m.Vy * dt;
            m.Vx *= 1f - Math.Min(0.5f, 2.4f * dt);
            m.Vy = m.Vy * (1f - Math.Min(0.5f, 2.0f * dt)) - 22f * dpiScale * dt;
        }

        // Update live trombone pitch-bend for every tracked window
        for (int i = 0; i < windows.Count; i++)
        {
            TrackedWindow w = windows[i];
            float normX = (w.Bounds.Left + w.Bounds.Width * 0.5f - workArea.Left) / Math.Max(1f, workArea.Width);
            synth.UpdateWindowPitch(w.Hwnd, w.Pitch.FrequencyHz, IsPaused ? 0f : w.WidthVelocity, w.Timbre, normX, w.IsMuted);
            if (w.IsResizing && !IsPaused)
                TotalPitchBendUpdates++;
        }

        // Detect dual-window squeeze corridors (with 3rd-window blocking check)
        DetectSqueezeZones(windows, dpiScale);

        // Mark whether each emitter sits inside a window
        for (int e = 0; e < _emitters.Count; e++)
        {
            EmitterNode em = _emitters[e];
            PointF pos = em.GetPosition(workArea, dpiScale);
            bool inside = false;
            for (int w = 0; w < windows.Count; w++)
            {
                if (windows[w].Bounds.Contains((int)pos.X, (int)pos.Y))
                {
                    inside = true;
                    break;
                }
            }
            em.IsInsideWindow = inside;
        }

        if (IsPaused)
        {
            // Keep laser geometry updated visually while frozen so dragging windows shows live reflections
            if (Mode == PlayMode.OpticalLaser)
                UpdateLaserGeometryOnly(workArea, windows, dpiScale);
            return;
        }

        if (Mode == PlayMode.GravityMarbles)
        {
            for (int e = 0; e < _emitters.Count; e++)
            {
                _emitters[e].LaserSegments.Clear();
                _emitters[e].LaserPulses.Clear();
            }
            StepGravityMarbles(workArea, windows, synth, dt, dpiScale);
        }
        else
        {
            StepOpticalLasers(workArea, windows, synth, dt, dpiScale);
            if (_balls.Count > 0)
                StepExistingBallsOnly(workArea, windows, synth, dt, dpiScale);
        }
    }

    private void DetectSqueezeZones(IReadOnlyList<TrackedWindow> windows, float dpiScale)
    {
        _squeezeZones.Clear();
        float minGap = 14f * dpiScale;
        float maxGap = 160f * dpiScale;
        float minOverlap = 48f * dpiScale;

        for (int i = 0; i < windows.Count; i++)
        {
            TrackedWindow a = windows[i];
            for (int j = 0; j < windows.Count; j++)
            {
                if (i == j) continue;
                TrackedWindow b = windows[j];
                float gap = b.Bounds.Left - a.Bounds.Right;
                if (gap < minGap || gap > maxGap) continue;

                float overlapTop = Math.Max(a.Bounds.Top, b.Bounds.Top);
                float overlapBottom = Math.Min(a.Bounds.Bottom, b.Bounds.Bottom);
                if (overlapBottom - overlapTop < minOverlap) continue;

                // Ensure no 3rd window bridges/blocks the gap corridor
                var corridor = Rectangle.FromLTRB(a.Bounds.Right + 2, (int)overlapTop + 4, b.Bounds.Left - 2, (int)overlapBottom - 4);
                bool blocked = false;
                if (corridor.Width > 4 && corridor.Height > 4)
                {
                    for (int k = 0; k < windows.Count; k++)
                    {
                        if (k == i || k == j) continue;
                        if (windows[k].Bounds.IntersectsWith(corridor))
                        {
                            blocked = true;
                            break;
                        }
                    }
                }
                if (blocked) continue;

                _squeezeZones.Add(new SqueezeZone
                {
                    LeftWindow = a,
                    RightWindow = b,
                    GapLeft = a.Bounds.Right,
                    GapRight = b.Bounds.Left,
                    OverlapTop = overlapTop,
                    OverlapBottom = overlapBottom,
                    ClosingSpeed = a.VxRight - b.VxLeft
                });

                if (_squeezeZones.Count >= 6) return;
            }
        }
    }

    private void StepGravityMarbles(Rectangle workArea, IReadOnlyList<TrackedWindow> windows, MarimbaSynth synth, float dt, float dpiScale)
    {
        float perEmitterRate = SpawnRatePerSec / MathF.Sqrt(Math.Max(1, _emitters.Count));
        for (int e = 0; e < _emitters.Count; e++)
        {
            EmitterNode em = _emitters[e];
            if (em.IsInsideWindow) continue;
            em.SpawnAccumulator += dt * perEmitterRate;
            PointF pos = em.GetPosition(workArea, dpiScale);

            while (em.SpawnAccumulator >= 1f)
            {
                em.SpawnAccumulator -= 1f;
                float jitterRad = ((float)_rng.NextDouble() - 0.5f) * 0.24f;
                float rad = em.AngleDeg * (MathF.PI / 180f) + jitterRad;
                float speed = em.LaunchSpeed * dpiScale * (0.94f + (float)_rng.NextDouble() * 0.14f);
                SpawnSingleBall(
                    pos.X + MathF.Cos(rad) * (8f * dpiScale),
                    pos.Y + MathF.Sin(rad) * (8f * dpiScale),
                    MathF.Cos(rad) * speed,
                    MathF.Sin(rad) * speed,
                    radius: 8.8f * dpiScale);
            }
        }

        StepExistingBallsOnly(workArea, windows, synth, dt, dpiScale);
    }

    private void StepExistingBallsOnly(Rectangle workArea, IReadOnlyList<TrackedWindow> windows, MarimbaSynth synth, float dt, float dpiScale)
    {
        const int subSteps = 4;
        float subDt = dt / subSteps;
        float scaledGravity = Gravity * dpiScale;

        for (int i = _balls.Count - 1; i >= 0; i--)
        {
            MarbleBall ball = _balls[i];
            ball.Age += dt;
            ball.HitCooldown = Math.Max(0f, ball.HitCooldown - dt);

            if (ball.Age >= ball.MaxLifetime || ball.Y > workArea.Bottom + 140f * dpiScale)
            {
                _balls.RemoveAt(i);
                continue;
            }

            SqueezeZone? activeGap = FindContainingSqueezeZone(ball, dpiScale);

            for (int step = 0; step < subSteps; step++)
            {
                float gravScale = 1.0f;
                if (activeGap != null && !ball.IsArpeggioSpark)
                {
                    gravScale = 0.22f;
                    float minVx = 280f * dpiScale;
                    if (MathF.Abs(ball.Vx) < minVx)
                        ball.Vx = (ball.Vx >= 0f ? 1f : -1f) * (320f * dpiScale);
                }
                else
                {
                    SqueezeZone? mouthGap = FindNearbyGapMouth(ball, dpiScale);
                    if (mouthGap != null && !ball.IsArpeggioSpark)
                    {
                        float gapCenter = (mouthGap.GapLeft + mouthGap.GapRight) * 0.5f;
                        ball.Vx += (gapCenter - ball.X) * 4.5f * subDt;
                    }
                }

                ball.Vy += scaledGravity * gravScale * subDt;
                ball.Vx *= (1f - 0.06f * subDt);
                ball.X += ball.Vx * subDt;
                ball.Y += ball.Vy * subDt;

                // Soft top ceiling bounce so erupted sparks stay visible on screen
                if (ball.Y - ball.Radius < workArea.Top + 4f && ball.Vy < 0f)
                {
                    ball.Y = workArea.Top + 4f + ball.Radius;
                    ball.Vy = MathF.Abs(ball.Vy) * 0.55f;
                }

                // Left/right boundary elastic reflection
                if (ball.X - ball.Radius < workArea.Left + 4f)
                {
                    ball.X = workArea.Left + 4f + ball.Radius;
                    ball.Vx = MathF.Abs(ball.Vx) * 0.88f;
                }
                else if (ball.X + ball.Radius > workArea.Right - 4f)
                {
                    ball.X = workArea.Right - 4f - ball.Radius;
                    ball.Vx = -MathF.Abs(ball.Vx) * 0.88f;
                }

                ResolveWindowCollisions(ball, activeGap, workArea, windows, synth, dpiScale);
            }

            if (activeGap == null)
            {
                ball.PlasmaCharge = Math.Max(0f, ball.PlasmaCharge - dt * 0.45f);
            }
            else if (!ball.IsArpeggioSpark)
            {
                float normGap = activeGap.GapWidth / Math.Max(0.5f, dpiScale);
                float tightness = Math.Clamp((145f - normGap) / 110f, 0.1f, 1.25f);
                float closingBoost = Math.Max(0f, activeGap.ClosingSpeed / Math.Max(0.5f, dpiScale)) * 0.0026f;
                ball.PlasmaCharge += dt * (0.34f * tightness + closingBoost);
                activeGap.MaxChargeInside = Math.Max(activeGap.MaxChargeInside, Math.Min(1f, ball.PlasmaCharge));

                if (ball.PlasmaCharge >= 1.0f)
                    EruptPlasmaSupernova(ball, activeGap, workArea, synth, dpiScale);
            }

            // Desktop Acoustic Bass Floor at bottom of workArea
            float floorY = workArea.Bottom - 8f * dpiScale;
            if (ball.Y + ball.Radius >= floorY)
            {
                if (BassFloorEnabled && ball.BounceCount < 7 && !ball.IsArpeggioSpark && MathF.Abs(ball.Vy) > 145f * dpiScale)
                {
                    ball.Y = floorY - ball.Radius;
                    ball.Vy = -MathF.Abs(ball.Vy) * 0.62f;
                    ball.BounceCount++;

                    float normX = Math.Clamp((ball.X - workArea.Left) / Math.Max(1f, workArea.Width), 0f, 1f);
                    int[] bassNotes = AcousticPitch.GetBassFloorMidis(Scale, RootPitchClass);
                    int zoneIdx = Math.Clamp((int)(normX * bassNotes.Length), 0, bassNotes.Length - 1);
                    int midi = bassNotes[zoneIdx];
                    _bassZoneFlash[zoneIdx] = 1.0f;

                    if (ball.HitCooldown <= 0f)
                    {
                        double freq = AcousticPitch.MidiToFreq(midi);
                        synth.TriggerNote(IntPtr.Zero, TimbreKind.DeepSubBass, freq, 0.44f, normX);
                        var bassTint = Color.FromArgb(215, 228, 245);
                        AddRipple(ball.X, floorY, 36f * dpiScale, bassTint, AcousticPitch.MidiToNoteName(midi));
                        SpawnDustMotes(ball.X, floorY - 2f * dpiScale, 3, bassTint, dpiScale, 0.65f);
                        ball.HitCooldown = 0.06f;
                    }
                }
                else
                {
                    _balls.RemoveAt(i);
                    continue;
                }
            }

            ball.Trail.Enqueue(new PointF(ball.X, ball.Y));
            while (ball.Trail.Count > (ball.IsArpeggioSpark ? 14 : 20))
                ball.Trail.Dequeue();
        }
    }

    private void ResolveWindowCollisions(
        MarbleBall ball,
        SqueezeZone? activeGap,
        Rectangle workArea,
        IReadOnlyList<TrackedWindow> windows,
        MarimbaSynth synth,
        float dpiScale)
    {
        for (int wIdx = 0; wIdx < windows.Count; wIdx++)
        {
            TrackedWindow win = windows[wIdx];
            Rectangle r = win.Bounds;

            float closestX = Math.Clamp(ball.X, r.Left, r.Right);
            float closestY = Math.Clamp(ball.Y, r.Top, r.Bottom);
            float dx = ball.X - closestX;
            float dy = ball.Y - closestY;
            if (dx * dx + dy * dy >= ball.Radius * ball.Radius)
                continue;

            float penTop = (ball.Y + ball.Radius) - r.Top;
            float penBottom = r.Bottom - (ball.Y - ball.Radius);
            float penLeft = (ball.X + ball.Radius) - r.Left;
            float penRight = r.Right - (ball.X - ball.Radius);

            float minPen = Math.Min(Math.Min(penTop, penBottom), Math.Min(penLeft, penRight));
            float normX = Math.Clamp((ball.X - workArea.Left) / Math.Max(1f, workArea.Width), 0f, 1f);

            if (minPen == penTop && ball.Vy >= win.VyTop - 40f * dpiScale)
            {
                ball.Y = r.Top - ball.Radius - 0.5f;
                float impactSpeed = MathF.Abs(ball.Vy - win.VyTop);
                ball.Vy = -Math.Max(230f * dpiScale, impactSpeed * 0.74f) + Math.Min(0f, win.VyTop * 0.45f);

                if (MathF.Abs(ball.Vx) < 70f * dpiScale)
                    ball.Vx = (ball.Vx >= 0f ? 1f : -1f) * (110f * dpiScale);

                ball.BoundHwnd = win.Hwnd;
                ball.CoreColor = Color.FromArgb(255, 253, 250);
                ball.GlowColor = win.IsMuted ? Color.FromArgb(148, 152, 162) : win.PrimaryColor;
                ball.BounceCount++;

                if (ball.HitCooldown <= 0f)
                {
                    float vel = Math.Clamp(impactSpeed / (680f * dpiScale), 0.24f, 0.95f);
                    StrikeWindowAtX(win, ball.X, r.Top, vel, workArea, synth, dpiScale, rippleRadius: 56f);
                    ball.HitCooldown = 0.048f;
                    TotalCollisions++;
                }
            }
            else if (minPen == penLeft)
            {
                ball.X = r.Left - ball.Radius - 0.5f;
                float wallInwardSpeed = Math.Max(0f, -win.VxLeft);
                if (activeGap != null && !ball.IsArpeggioSpark)
                {
                    ball.Vx = -Math.Clamp(MathF.Abs(ball.Vx) * 1.14f + wallInwardSpeed * 0.75f + 45f * dpiScale, 320f * dpiScale, 1480f * dpiScale);
                    OnSqueezeWallBounce(ball, activeGap, win, normX, synth, dpiScale);
                }
                else
                {
                    ball.Vx = -Math.Max(150f * dpiScale, MathF.Abs(ball.Vx) * 0.82f + wallInwardSpeed * 0.6f);
                    TriggerSideWallChime(ball, win, normX, synth, dpiScale);
                }
            }
            else if (minPen == penRight)
            {
                ball.X = r.Right + ball.Radius + 0.5f;
                float wallInwardSpeed = Math.Max(0f, win.VxRight);
                if (activeGap != null && !ball.IsArpeggioSpark)
                {
                    ball.Vx = Math.Clamp(MathF.Abs(ball.Vx) * 1.14f + wallInwardSpeed * 0.75f + 45f * dpiScale, 320f * dpiScale, 1480f * dpiScale);
                    OnSqueezeWallBounce(ball, activeGap, win, normX, synth, dpiScale);
                }
                else
                {
                    ball.Vx = Math.Max(150f * dpiScale, MathF.Abs(ball.Vx) * 0.82f + wallInwardSpeed * 0.6f);
                    TriggerSideWallChime(ball, win, normX, synth, dpiScale);
                }
            }
            else
            {
                ball.Y = r.Bottom + ball.Radius + 0.5f;
                float wallDownSpeed = Math.Max(0f, win.VyBottom);
                ball.Vy = Math.Max(120f * dpiScale, MathF.Abs(ball.Vy) * 0.72f + wallDownSpeed * 0.5f);
            }

            break;
        }
    }

    private void OnSqueezeWallBounce(MarbleBall ball, SqueezeZone gap, TrackedWindow hitWin, float normX, MarimbaSynth synth, float dpiScale)
    {
        float closingBonus = Math.Clamp((gap.ClosingSpeed / Math.Max(0.5f, dpiScale)) / 600f, 0f, 0.22f);
        float tightBonus = Math.Clamp((135f - gap.GapWidth / Math.Max(0.5f, dpiScale)) / 500f, 0.04f, 0.22f);
        ball.PlasmaCharge = Math.Min(1.05f, ball.PlasmaCharge + 0.13f + closingBonus + tightBonus);
        gap.MaxChargeInside = Math.Max(gap.MaxChargeInside, Math.Min(1f, ball.PlasmaCharge));

        ball.GlowColor = Color.FromArgb(218, 204, 255);
        ball.CoreColor = Color.FromArgb(255, 255, 255);
        hitWin.StringVibration = Math.Max(hitWin.StringVibration, 0.65f);

        if (ball.HitCooldown <= 0f)
        {
            if (!hitWin.IsMuted)
            {
                double baseFreq = (gap.LeftWindow.Pitch.FrequencyHz + gap.RightWindow.Pitch.FrequencyHz) * 0.5;
                float riserRatio = MathF.Pow(2f, ball.PlasmaCharge * 1.30f);
                // Pass IntPtr.Zero so UpdateWindowPitch doesn't snap the rising harmonic back down
                synth.TriggerNote(IntPtr.Zero, TimbreKind.CyberFmBell, baseFreq, 0.42f + 0.44f * ball.PlasmaCharge, normX, riserRatio);
            }
            AddRipple(ball.X, ball.Y, (24f + 22f * ball.PlasmaCharge) * dpiScale, Color.FromArgb(220, 208, 255), string.Empty);
            ball.HitCooldown = 0.055f + (0.018f - 0.055f) * Math.Clamp(ball.PlasmaCharge, 0f, 1f);
            TotalCollisions++;
        }
    }

    private void TriggerSideWallChime(MarbleBall ball, TrackedWindow win, float normX, MarimbaSynth synth, float dpiScale)
    {
        if (ball.HitCooldown > 0f) return;
        if (!win.IsMuted)
        {
            // Keep ratio 1.5 (perfect fifth) bound to window so dragging bends the fifth proportionally!
            synth.TriggerNote(win.Hwnd, win.Timbre, win.Pitch.FrequencyHz, 0.34f, normX, pitchRatio: 1.5f);
        }
        AddRipple(ball.X, ball.Y, 30f * dpiScale, win.IsMuted ? Color.FromArgb(130, 145, 168) : win.SecondaryColor, string.Empty);
        ball.HitCooldown = 0.055f;
        TotalCollisions++;
    }

    private void EruptPlasmaSupernova(MarbleBall ball, SqueezeZone gap, Rectangle workArea, MarimbaSynth synth, float dpiScale)
    {
        ball.PlasmaCharge = 0f;
        ball.Y = gap.OverlapTop - ball.Radius - 8f * dpiScale;
        ball.Vy = -900f * dpiScale;
        ball.Vx = ((float)_rng.NextDouble() - 0.5f) * 240f * dpiScale;
        ball.GlowColor = Color.FromArgb(245, 208, 138);

        float normX = Math.Clamp((ball.X - workArea.Left) / Math.Max(1f, workArea.Width), 0f, 1f);
        double avgFreq = (gap.LeftWindow.Pitch.FrequencyHz + gap.RightWindow.Pitch.FrequencyHz) * 0.5;
        synth.TriggerPlasmaArpeggio(gap.LeftWindow.Hwnd, avgFreq, normX, Scale);
        bool recentSupernova = _ripples.Any(r => r.IsSupernova && r.Life > 0.55f);
        var bloomColor = Color.FromArgb(238, 226, 255);
        AddRipple(ball.X, gap.OverlapTop - 10f * dpiScale, 146f * dpiScale, bloomColor,
            recentSupernova ? string.Empty : Loc.T("和弦共鸣", "Chord Bloom"), isSupernova: true);
        SpawnDustMotes(ball.X, gap.OverlapTop - 6f * dpiScale, 12, bloomColor, dpiScale, 1.55f);

        for (int k = -2; k <= 2; k++)
        {
            float angleRad = (-90f + k * 19f) * (MathF.PI / 180f);
            float speed = (640f + Math.Abs(k) * 52f) * dpiScale;
            SpawnSingleBall(
                ball.X + k * 5f * dpiScale,
                gap.OverlapTop - 6f * dpiScale,
                MathF.Cos(angleRad) * speed,
                MathF.Sin(angleRad) * speed,
                isSpark: true,
                radius: 8.8f * dpiScale);
        }

        TotalPlasmaEruptions++;
    }

    private SqueezeZone? FindContainingSqueezeZone(MarbleBall ball, float dpiScale)
    {
        float pad = 12f * dpiScale;
        for (int i = 0; i < _squeezeZones.Count; i++)
        {
            SqueezeZone z = _squeezeZones[i];
            if (ball.X >= z.GapLeft - ball.Radius - 2f &&
                ball.X <= z.GapRight + ball.Radius + 2f &&
                ball.Y >= z.OverlapTop - pad &&
                ball.Y <= z.OverlapBottom + pad)
                return z;
        }
        return null;
    }

    private SqueezeZone? FindNearbyGapMouth(MarbleBall ball, float dpiScale)
    {
        float rx = 135f * dpiScale;
        float ry = 130f * dpiScale;
        for (int i = 0; i < _squeezeZones.Count; i++)
        {
            SqueezeZone z = _squeezeZones[i];
            float cx = (z.GapLeft + z.GapRight) * 0.5f;
            if (MathF.Abs(ball.X - cx) < rx &&
                ball.Y >= z.OverlapTop - ry &&
                ball.Y < z.OverlapTop)
                return z;
        }
        return null;
    }

    private void UpdateLaserGeometryOnly(Rectangle workArea, IReadOnlyList<TrackedWindow> windows, float dpiScale)
    {
        for (int e = 0; e < _emitters.Count; e++)
            TraceEmitterLaser(_emitters[e], workArea, windows, dpiScale, exciteWindows: false);
    }

    private void StepOpticalLasers(Rectangle workArea, IReadOnlyList<TrackedWindow> windows, MarimbaSynth synth, float dt, float dpiScale)
    {
        float perEmitterRate = SpawnRatePerSec * 0.90f / MathF.Sqrt(Math.Max(1, _emitters.Count));
        Span<float> cumulative = stackalloc float[16];

        for (int e = 0; e < _emitters.Count; e++)
        {
            EmitterNode em = _emitters[e];
            if (LaserSweepEnabled)
                em.LaserSweepPhase += dt * 0.78f;

            TraceEmitterLaser(em, workArea, windows, dpiScale, exciteWindows: true);

            if (em.IsInsideWindow || em.LaserSegments.Count == 0)
            {
                em.LaserPulses.Clear();
                continue;
            }

            em.LaserPulseTimer += dt * perEmitterRate;
            while (em.LaserPulseTimer >= 1f)
            {
                em.LaserPulseTimer -= 1f;
                if (em.LaserPulses.Count < 6)
                    em.LaserPulses.Add(new LaserPhotonicPulse { Speed = 1320f * dpiScale });
            }

            float totalLength = 0f;
            int segCount = Math.Min(em.LaserSegments.Count, cumulative.Length - 1);
            cumulative[0] = 0f;
            for (int s = 0; s < segCount; s++)
            {
                totalLength += Distance(em.LaserSegments[s].Start, em.LaserSegments[s].End);
                cumulative[s + 1] = totalLength;
            }

            for (int p = em.LaserPulses.Count - 1; p >= 0; p--)
            {
                LaserPhotonicPulse pulse = em.LaserPulses[p];
                pulse.DistanceAlongPath += pulse.Speed * dt;

                for (int s = 0; s < segCount; s++)
                {
                    if (s > pulse.LastTriggeredVertex && pulse.DistanceAlongPath >= cumulative[s + 1])
                    {
                        pulse.LastTriggeredVertex = s;
                        LaserSegment seg = em.LaserSegments[s];
                        if (seg.HitWindow != null)
                        {
                            TrackedWindow w = seg.HitWindow;
                            StrikeWindowAtX(w, seg.End.X, seg.End.Y, 0.56f, workArea, synth, dpiScale, rippleRadius: 44f);
                            TotalCollisions++;
                        }
                        else if (BassFloorEnabled && s == segCount - 1 && seg.End.Y >= workArea.Bottom - 16f * dpiScale)
                        {
                            float normX = Math.Clamp((seg.End.X - workArea.Left) / Math.Max(1f, workArea.Width), 0f, 1f);
                            int[] bassNotes = AcousticPitch.GetBassFloorMidis(Scale, RootPitchClass);
                            int zoneIdx = Math.Clamp((int)(normX * bassNotes.Length), 0, bassNotes.Length - 1);
                            _bassZoneFlash[zoneIdx] = 0.85f;
                            synth.TriggerNote(IntPtr.Zero, TimbreKind.DeepSubBass, AcousticPitch.MidiToFreq(bassNotes[zoneIdx]), 0.32f, normX);
                        }
                    }
                }

                if (pulse.DistanceAlongPath >= totalLength || totalLength <= 1f)
                    em.LaserPulses.RemoveAt(p);
            }
        }
    }

    private void TraceEmitterLaser(EmitterNode em, Rectangle workArea, IReadOnlyList<TrackedWindow> windows, float dpiScale, bool exciteWindows)
    {
        em.LaserSegments.Clear();
        if (em.IsInsideWindow) return;

        PointF origin = em.GetPosition(workArea, dpiScale);
        float rad = em.GetEffectiveLaserAngle(LaserSweepEnabled) * (MathF.PI / 180f);
        float dx = MathF.Cos(rad);
        float dy = MathF.Sin(rad);

        Color currentColor = Color.FromArgb(242, 244, 250);
        PointF cur = origin;

        const int maxBounces = 10;
        for (int b = 0; b < maxBounces; b++)
        {
            if (!CastRay(cur, dx, dy, workArea, windows, dpiScale, out PointF hitPt, out float nx, out float ny, out TrackedWindow? hitWin, out bool hitBottom))
                break;

            string? label = hitWin != null && !hitWin.IsMuted ? hitWin.Pitch.NoteName : null;
            em.LaserSegments.Add(new LaserSegment(cur, hitPt, currentColor, hitWin, label));

            if (hitWin != null)
            {
                currentColor = hitWin.IsMuted ? Color.FromArgb(148, 163, 184) : hitWin.PrimaryColor;
                if (exciteWindows)
                    hitWin.StringVibration = Math.Max(hitWin.StringVibration, 0.20f);
            }

            if (hitBottom) break;

            float dot = dx * nx + dy * ny;
            dx -= 2f * dot * nx;
            dy -= 2f * dot * ny;
            cur = new PointF(hitPt.X + nx * 1.5f, hitPt.Y + ny * 1.5f);
        }
    }

    private static bool CastRay(
        PointF origin,
        float dx,
        float dy,
        Rectangle workArea,
        IReadOnlyList<TrackedWindow> windows,
        float dpiScale,
        out PointF hitPoint,
        out float normalX,
        out float normalY,
        out TrackedWindow? hitWindow,
        out bool hitBottomFloor)
    {
        float bestT = float.MaxValue;
        normalX = 0f;
        normalY = -1f;
        hitWindow = null;
        hitBottomFloor = false;
        float pad = 6f * dpiScale;

        if (dx < -1e-5f)
        {
            float t = (workArea.Left + pad - origin.X) / dx;
            if (t > 1f && t < bestT) { bestT = t; normalX = 1f; normalY = 0f; hitWindow = null; hitBottomFloor = false; }
        }
        else if (dx > 1e-5f)
        {
            float t = (workArea.Right - pad - origin.X) / dx;
            if (t > 1f && t < bestT) { bestT = t; normalX = -1f; normalY = 0f; hitWindow = null; hitBottomFloor = false; }
        }

        if (dy < -1e-5f)
        {
            float t = (workArea.Top + pad - origin.Y) / dy;
            if (t > 1f && t < bestT) { bestT = t; normalX = 0f; normalY = 1f; hitWindow = null; hitBottomFloor = false; }
        }
        else if (dy > 1e-5f)
        {
            float t = (workArea.Bottom - 8f * dpiScale - origin.Y) / dy;
            if (t > 1f && t < bestT) { bestT = t; normalX = 0f; normalY = -1f; hitWindow = null; hitBottomFloor = true; }
        }

        for (int i = 0; i < windows.Count; i++)
        {
            TrackedWindow w = windows[i];
            if (RayIntersectsRect(origin, dx, dy, w.Bounds, out float tHit, out float nx, out float ny) && tHit > 1.5f && tHit < bestT)
            {
                bestT = tHit;
                normalX = nx;
                normalY = ny;
                hitWindow = w;
                hitBottomFloor = false;
            }
        }

        if (bestT < float.MaxValue && bestT < 16000f)
        {
            hitPoint = new PointF(origin.X + dx * bestT, origin.Y + dy * bestT);
            return true;
        }

        hitPoint = origin;
        return false;
    }

    private static bool RayIntersectsRect(PointF o, float dx, float dy, Rectangle r, out float tNear, out float nx, out float ny)
    {
        tNear = float.MinValue;
        float tFar = float.MaxValue;
        nx = 0f;
        ny = 0f;

        if (MathF.Abs(dx) < 1e-6f)
        {
            if (o.X < r.Left || o.X > r.Right) return false;
        }
        else
        {
            float t1 = (r.Left - o.X) / dx;
            float t2 = (r.Right - o.X) / dx;
            float n1 = -1f;
            if (t1 > t2) { (t1, t2) = (t2, t1); n1 = 1f; }
            if (t1 > tNear) { tNear = t1; nx = n1; ny = 0f; }
            tFar = Math.Min(tFar, t2);
            if (tNear > tFar || tFar < 0f) return false;
        }

        if (MathF.Abs(dy) < 1e-6f)
        {
            if (o.Y < r.Top || o.Y > r.Bottom) return false;
        }
        else
        {
            float t1 = (r.Top - o.Y) / dy;
            float t2 = (r.Bottom - o.Y) / dy;
            float n1 = -1f;
            if (t1 > t2) { (t1, t2) = (t2, t1); n1 = 1f; }
            if (t1 > tNear) { tNear = t1; nx = 0f; ny = n1; }
            tFar = Math.Min(tFar, t2);
            if (tNear > tFar || tFar < 0f) return false;
        }

        return tNear > 0f;
    }

    private static float Distance(PointF a, PointF b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static float WrapAngle(float deg)
    {
        deg %= 360f;
        if (deg < 0f) deg += 360f;
        return deg;
    }

    public void AddRipple(float x, float y, float maxRadius, Color color, string label, bool isSupernova = false)
    {
        if (_ripples.Count >= 56)
            _ripples.RemoveAt(0);

        _ripples.Add(new ImpactRipple
        {
            X = x,
            Y = y,
            Radius = 7f,
            MaxRadius = maxRadius,
            Life = 1.0f,
            Color = color,
            Label = label,
            IsSupernova = isSupernova
        });
    }

    private void SpawnDustMotes(float x, float y, int count, Color color, float dpiScale, float speedScale = 1f)
    {
        for (int i = 0; i < count; i++)
        {
            if (_motes.Count >= MaxMotes)
                _motes.RemoveAt(0);

            float angle = -MathF.PI * (0.14f + (float)_rng.NextDouble() * 0.72f);
            float speed = (28f + (float)_rng.NextDouble() * 68f) * speedScale * dpiScale;
            _motes.Add(new DustMote
            {
                X = x + ((float)_rng.NextDouble() - 0.5f) * 10f * dpiScale,
                Y = y,
                Vx = MathF.Cos(angle) * speed,
                Vy = MathF.Sin(angle) * speed,
                Radius = (1.05f + (float)_rng.NextDouble() * 1.15f) * dpiScale,
                Life = 1.0f,
                MaxLife = 0.65f + (float)_rng.NextDouble() * 0.55f,
                Color = color
            });
        }
    }
}
