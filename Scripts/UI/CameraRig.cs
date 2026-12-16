using System.Collections.Generic;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Tactical battlefield camera rig providing:
/// - Smooth projectile tracking & dynamic high-arc auto-zoom-out so tall arcs never leave screen (A2-01)
/// - Post-impact brief linger before gliding cleanly back to battlefield center
/// - Damped screen shake, impact zoom punch, optional mouse-wheel zoom, and wall-clock-safe Hitstop (0.04s)
/// </summary>
public partial class CameraRig : Camera2D
{
    [Export] public Vector2 DefaultCenter { get; set; } = new Vector2(960.0f, 540.0f);
    [Export] public float MinUserZoom { get; set; } = 0.92f;
    [Export] public float MaxUserZoom { get; set; } = 1.16f;
    [Export] public float AutoZoomOutMin { get; set; } = 0.70f;
    [Export] public float ZoomStep { get; set; } = 0.05f;
    [Export] public float DefaultHitstopSec { get; set; } = 0.04f;

    private readonly List<Node2D> _trackedProjectiles = new();
    private Vector2 _lastImpactPos;
    private float _impactHoldTimer;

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
        RestoreTimeScale();
    }

    public void ResetCamera()
    {
        RestoreTimeScale();
        _trackedProjectiles.Clear();
        _impactHoldTimer = 0.0f;
        _shakeIntensityPx = 0.0f;
        _shakeRemainingSec = 0.0f;
        _zoomPunch = 0.0f;
        _baseZoom = 1.0f;
        GlobalPosition = DefaultCenter;
        Offset = Vector2.Zero;
        Zoom = Vector2.One;
    }

    public void TrackProjectile(Node2D projectile)
    {
        if (IsInstanceValid(projectile) && !_trackedProjectiles.Contains(projectile))
        {
            _trackedProjectiles.Add(projectile);
        }
    }

    public void NotifyImpactAt(Vector2 worldPos, float holdDurationSec = 0.65f)
    {
        _lastImpactPos = worldPos;
        _impactHoldTimer = Mathf.Max(_impactHoldTimer, holdDurationSec);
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
                _baseZoom = Mathf.Clamp(_baseZoom + ZoomStep, MinUserZoom, MaxUserZoom);
            }
            else if (mouseBtn.ButtonIndex == MouseButton.WheelDown)
            {
                _baseZoom = Mathf.Clamp(_baseZoom - ZoomStep, MinUserZoom, MaxUserZoom);
            }
        }
    }

    public override void _Process(double delta)
    {
        if (_hitstopActive && Time.GetTicksMsec() >= _hitstopEndMsec)
        {
            RestoreTimeScale();
        }

        float unscaledDt = Engine.TimeScale > 0.001
            ? Mathf.Min(0.05f, (float)(delta / Engine.TimeScale))
            : 0.016f;

        UpdateTrackingAndZoom(unscaledDt);
        UpdateShake(unscaledDt);
    }

    private void UpdateTrackingAndZoom(float dt)
    {
        // Prune finished/freed projectiles
        for (int i = _trackedProjectiles.Count - 1; i >= 0; i--)
        {
            Node2D p = _trackedProjectiles[i];
            if (!IsInstanceValid(p) || p.IsQueuedForDeletion())
            {
                _trackedProjectiles.RemoveAt(i);
            }
        }

        Vector2 desiredPos = DefaultCenter;
        float desiredZoom = _baseZoom;
        float posLerpSpeed = 3.8f;
        float zoomLerpSpeed = 4.2f;

        if (_trackedProjectiles.Count > 0)
        {
            Vector2 sumPos = Vector2.Zero;
            float minY = float.MaxValue;

            foreach (Node2D p in _trackedProjectiles)
            {
                Vector2 gp = p.GlobalPosition;
                sumPos += gp;
                if (gp.Y < minY)
                {
                    minY = gp.Y;
                }
            }

            Vector2 avgPos = sumPos / _trackedProjectiles.Count;

            // Gentle horizontal lead + upward tracking for high-arc shots
            float targetX = Mathf.Clamp(Mathf.Lerp(DefaultCenter.X, avgPos.X, 0.34f), 740.0f, 1180.0f);
            float targetY = minY < 260.0f
                ? Mathf.Clamp(Mathf.Lerp(DefaultCenter.Y, minY + 260.0f, 0.62f), 190.0f, DefaultCenter.Y)
                : Mathf.Clamp(Mathf.Lerp(DefaultCenter.Y, avgPos.Y, 0.16f), 460.0f, 575.0f);
            desiredPos = new Vector2(targetX, targetY);

            // Auto zoom-out smoothly when projectile climbs high toward/above top edge of viewport
            if (minY < 220.0f)
            {
                float heightRatio = Mathf.Clamp((220.0f - minY) / 520.0f, 0.0f, 1.0f);
                desiredZoom = Mathf.Lerp(_baseZoom, AutoZoomOutMin, heightRatio);
            }

            posLerpSpeed = 5.4f;
            zoomLerpSpeed = 4.8f;
        }
        else if (_impactHoldTimer > 0.0f)
        {
            _impactHoldTimer = Mathf.Max(0.0f, _impactHoldTimer - dt);
            float targetX = Mathf.Clamp(Mathf.Lerp(DefaultCenter.X, _lastImpactPos.X, 0.24f), 780.0f, 1140.0f);
            float targetY = Mathf.Clamp(Mathf.Lerp(DefaultCenter.Y, _lastImpactPos.Y, 0.16f), 450.0f, 580.0f);
            desiredPos = new Vector2(targetX, targetY);
            desiredZoom = _baseZoom;
            posLerpSpeed = 4.2f;
        }

        if (_zoomPunch > 0.0005f)
        {
            _zoomPunch = Mathf.Lerp(_zoomPunch, 0.0f, Mathf.Clamp(dt * 12.0f, 0.0f, 1.0f));
        }
        else
        {
            _zoomPunch = 0.0f;
        }

        GlobalPosition = GlobalPosition.Lerp(desiredPos, Mathf.Clamp(dt * posLerpSpeed, 0.0f, 1.0f));
        float targetFinalZoom = Mathf.Clamp(desiredZoom + _zoomPunch, AutoZoomOutMin, MaxUserZoom + 0.06f);
        float nextZoom = Mathf.Lerp(Zoom.X, targetFinalZoom, Mathf.Clamp(dt * zoomLerpSpeed, 0.0f, 1.0f));
        Zoom = new Vector2(nextZoom, nextZoom);
    }

    private void UpdateShake(float dt)
    {
        if (_shakeRemainingSec > 0.0f)
        {
            _shakeRemainingSec = Mathf.Max(0.0f, _shakeRemainingSec - dt);
            _shakeTime += dt * 58.0f;

            float norm = _shakeDurationSec > 0.001f ? _shakeRemainingSec / _shakeDurationSec : 0.0f;
            float env = norm * norm;
            float mag = _shakeIntensityPx * env;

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
