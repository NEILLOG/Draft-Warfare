using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Tactical battlefield camera rig providing damped screen shake, subtle zoom punch,
/// optional mouse-wheel zoom, and wall-clock-safe Hitstop (0.04s) for W3-01.
/// </summary>
public partial class CameraRig : Camera2D
{
    [Export] public Vector2 DefaultCenter { get; set; } = new Vector2(960.0f, 540.0f);
    [Export] public float MinZoom { get; set; } = 0.95f;
    [Export] public float MaxZoom { get; set; } = 1.16f;
    [Export] public float ZoomStep { get; set; } = 0.05f;
    [Export] public float DefaultHitstopSec { get; set; } = 0.04f;

    private float _shakeIntensityPx;
    private float _shakeRemainingSec;
    private float _shakeDurationSec = 0.25f;
    private float _shakeTime;

    private float _baseZoom = 1.0f;
    private float _zoomPunch;

    private bool _hitstopActive;
    private ulong _hitstopEndMsec;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        GlobalPosition = DefaultCenter;
        Enabled = true;
        Zoom = Vector2.One;
    }

    public override void _ExitTree()
    {
        // Failsafe: never leave Engine.TimeScale modified when unloading scene
        RestoreTimeScale();
    }

    public void ResetCamera()
    {
        RestoreTimeScale();
        _shakeIntensityPx = 0.0f;
        _shakeRemainingSec = 0.0f;
        _zoomPunch = 0.0f;
        _baseZoom = 1.0f;
        GlobalPosition = DefaultCenter;
        Offset = Vector2.Zero;
        Zoom = Vector2.One;
    }

    public void AddShake(float intensityPx, float durationSec = 0.25f)
    {
        if (intensityPx <= 0.0f || durationSec <= 0.0f)
        {
            return;
        }

        if (intensityPx >= _shakeIntensityPx || _shakeRemainingSec <= 0.02f)
        {
            _shakeIntensityPx = Mathf.Min(28.0f, intensityPx);
            _shakeDurationSec = durationSec;
            _shakeRemainingSec = durationSec;
        }
        else
        {
            _shakeIntensityPx = Mathf.Min(28.0f, _shakeIntensityPx + intensityPx * 0.35f);
            _shakeRemainingSec = Mathf.Max(_shakeRemainingSec, durationSec * 0.8f);
        }
    }

    public void AddZoomPunch(float amount = 0.025f)
    {
        _zoomPunch = Mathf.Clamp(_zoomPunch + amount, 0.0f, 0.06f);
    }

    /// <summary>
    /// Briefly slows physics/game time using real wall-clock milliseconds so 0.04s hitstop
    /// feels crisp and can never lock up regardless of TimeScale.
    /// </summary>
    public void TriggerHitstop(float durationSec = -1.0f)
    {
        float dur = durationSec > 0.0f ? durationSec : DefaultHitstopSec;
        ulong nowMsec = Time.GetTicksMsec();
        ulong targetEnd = nowMsec + (ulong)Mathf.Max(10, Mathf.RoundToInt(dur * 1000.0f));

        if (!_hitstopActive || targetEnd > _hitstopEndMsec)
        {
            _hitstopEndMsec = targetEnd;
            _hitstopActive = true;
            Engine.TimeScale = 0.05;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseBtn && mouseBtn.Pressed)
        {
            if (mouseBtn.ButtonIndex == MouseButton.WheelUp)
            {
                _baseZoom = Mathf.Clamp(_baseZoom + ZoomStep, MinZoom, MaxZoom);
            }
            else if (mouseBtn.ButtonIndex == MouseButton.WheelDown)
            {
                _baseZoom = Mathf.Clamp(_baseZoom - ZoomStep, MinZoom, MaxZoom);
            }
        }
    }

    public override void _Process(double delta)
    {
        // Recover wall-clock hitstop cleanly
        if (_hitstopActive && Time.GetTicksMsec() >= _hitstopEndMsec)
        {
            RestoreTimeScale();
        }

        // Compute unscaled delta so shake & zoom recovery stay silky smooth even during hitstop
        float unscaledDt = Engine.TimeScale > 0.001
            ? Mathf.Min(0.05f, (float)(delta / Engine.TimeScale))
            : 0.016f;

        if (_shakeRemainingSec > 0.0f)
        {
            _shakeRemainingSec = Mathf.Max(0.0f, _shakeRemainingSec - unscaledDt);
            _shakeTime += unscaledDt * 58.0f;

            float norm = _shakeDurationSec > 0.001f ? _shakeRemainingSec / _shakeDurationSec : 0.0f;
            float env = norm * norm;
            float mag = _shakeIntensityPx * env;

            // Smooth high-frequency dual-axis camera tremor
            float ox = (Mathf.Sin(_shakeTime * 1.13f) + 0.5f * Mathf.Cos(_shakeTime * 2.41f)) * 0.67f * mag;
            float oy = (Mathf.Cos(_shakeTime * 1.37f) + 0.5f * Mathf.Sin(_shakeTime * 2.09f)) * 0.67f * mag;
            Offset = new Vector2(ox, oy);

            if (_shakeRemainingSec <= 0.0f)
            {
                _shakeIntensityPx = 0.0f;
                Offset = Vector2.Zero;
            }
        }
        else if (Offset != Vector2.Zero)
        {
            Offset = Vector2.Zero;
        }

        // Smoothly damp zoom punch back to base zoom
        if (_zoomPunch > 0.0005f)
        {
            _zoomPunch = Mathf.Lerp(_zoomPunch, 0.0f, Mathf.Clamp(unscaledDt * 12.0f, 0.0f, 1.0f));
        }
        else
        {
            _zoomPunch = 0.0f;
        }

        float targetZoom = _baseZoom + _zoomPunch;
        float currentZoom = Mathf.Lerp(Zoom.X, targetZoom, Mathf.Clamp(unscaledDt * 10.0f, 0.0f, 1.0f));
        Zoom = new Vector2(currentZoom, currentZoom);
    }

    private void RestoreTimeScale()
    {
        if (_hitstopActive)
        {
            _hitstopActive = false;
        }

        if (!Mathf.IsEqualApprox((float)Engine.TimeScale, 1.0f))
        {
            Engine.TimeScale = 1.0;
        }
    }
}
