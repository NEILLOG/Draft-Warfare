using System;
using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Combat;

public partial class TrajectoryPreview : Node2D
{
    [Export] public GameConfig? Config { get; set; }
    [Export] public bool ProtractorActive { get; set; }

    private readonly List<Vector2> _localPoints = new();
    private bool _hasApex;
    private Vector2 _localApex;
    private int _apexPointIndex = -1;
    private bool _hitObstacle;
    private bool _visiblePreview;

    // Smoothly-damped High-Arc Sketch Landing Zone (no erratic jumping while charging!)
    private bool _hasSketchZone;
    private Vector2 _sketchZoneTargetLocal;
    private Vector2 _sketchZoneDisplayLocal;
    private bool _sketchZoneInitialized;
    private float _sketchWind;

    // Battlefield Ink Smoke Cloud overlay around player squad when 《墨霧煙幕彈》 is active
    private bool _smokeActive;
    private readonly List<Vector2> _smokeCentersWorld = new();
    private float _animTime;

    public override void _Ready()
    {
        Config ??= GameConfig.CreateDefault();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        bool needRedraw = false;

        if (_hasSketchZone)
        {
            if (!_sketchZoneInitialized)
            {
                _sketchZoneDisplayLocal = _sketchZoneTargetLocal;
                _sketchZoneInitialized = true;
            }
            else if (_sketchZoneDisplayLocal.DistanceSquaredTo(_sketchZoneTargetLocal) > 0.25f)
            {
                // Calm smooth glide (6.5/s) so the player can track the zone comfortably
                _sketchZoneDisplayLocal = _sketchZoneDisplayLocal.Lerp(_sketchZoneTargetLocal, Mathf.Clamp(dt * 6.5f, 0.0f, 1.0f));
                needRedraw = true;
            }
        }

        if (_smokeActive && _smokeCentersWorld.Count > 0)
        {
            _animTime += dt;
            needRedraw = true;
        }

        if (needRedraw)
        {
            QueueRedraw();
        }
    }

    public void UpdateSmokeCloudOverlay(bool active, IReadOnlyList<Vector2>? squadWorldPositions = null)
    {
        _smokeActive = active;
        _smokeCentersWorld.Clear();
        if (active && squadWorldPositions != null)
        {
            foreach (Vector2 pos in squadWorldPositions)
            {
                _smokeCentersWorld.Add(pos);
            }
        }
        QueueRedraw();
    }

    public void UpdatePreview(
        Vector2 muzzleWorldPos,
        Vector2 launchVelocity,
        float wind,
        float windScale = 1.0f,
        float gravityScale = 1.0f,
        Func<Vector2, bool>? terrainSolidCheck = null,
        int? customDefaultSteps = null,
        bool showHighArcSketchZone = false)
    {
        Config ??= GameConfig.CreateDefault();

        int stepCount = ProtractorActive ? Config.GhostStepsProtractor : (customDefaultSteps ?? Config.GhostStepsDefault);
        BallisticMath.TrajectorySimulationResult result = BallisticMath.SimulateTrajectory(
            muzzleWorldPos,
            launchVelocity,
            wind,
            Config.Gravity,
            windScale,
            gravityScale,
            stepCount,
            Config.GhostStepDelta,
            Config.WindAccelFactor,
            terrainSolidCheck);

        _localPoints.Clear();
        foreach (Vector2 worldPt in result.Points)
        {
            _localPoints.Add(ToLocal(worldPt));
        }

        _hasApex = result.HasApex;
        _localApex = ToLocal(result.ApexPosition);
        _apexPointIndex = result.ApexPointIndex;
        _hitObstacle = result.HitObstacle;
        _visiblePreview = _localPoints.Count > 0;

        bool wasShowingZone = _hasSketchZone;
        _hasSketchZone = false;
        _sketchWind = wind * windScale;
        if (showHighArcSketchZone && !ProtractorActive && !_hitObstacle && terrainSolidCheck != null)
        {
            BallisticMath.TrajectorySimulationResult fullSim = BallisticMath.SimulateTrajectory(
                muzzleWorldPos,
                launchVelocity,
                wind,
                Config.Gravity,
                windScale,
                gravityScale,
                115,
                Config.GhostStepDelta,
                Config.WindAccelFactor,
                terrainSolidCheck);

            if (fullSim.HitObstacle && fullSim.Points.Count > 0)
            {
                _hasSketchZone = true;
                _sketchZoneTargetLocal = ToLocal(fullSim.Points[fullSim.Points.Count - 1]);
                if (!wasShowingZone)
                {
                    _sketchZoneDisplayLocal = _sketchZoneTargetLocal;
                    _sketchZoneInitialized = true;
                }
            }
        }

        if (!_hasSketchZone)
        {
            _sketchZoneInitialized = false;
        }

        QueueRedraw();
    }

    public void ClearPreview()
    {
        if (!_visiblePreview && _localPoints.Count == 0 && !_hasSketchZone)
        {
            return;
        }

        _localPoints.Clear();
        _hasApex = false;
        _apexPointIndex = -1;
        _hitObstacle = false;
        _hasSketchZone = false;
        _sketchZoneInitialized = false;
        _visiblePreview = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Config == null)
        {
            return;
        }

        DrawInkSmokeClouds();

        if (!_visiblePreview || _localPoints.Count == 0)
        {
            return;
        }

        Color pencil = Config.PencilGrayColor;
        Color red = Config.CorrectionRedColor;
        Color paper = Config.PaperBackgroundColor;
        Font? font = FontPalette.MainFont;
        int count = _localPoints.Count;

        for (int i = 0; i < count; i++)
        {
            float t = count > 1 ? i / (float)(count - 1) : 0.0f;
            float alpha = Mathf.Lerp(0.92f, 0.34f, t);

            bool inCritZone = ProtractorActive && _hasApex && _apexPointIndex >= 0 && i >= _apexPointIndex;
            Color baseColor = inCritZone ? red : pencil;
            Color dotColor = new Color(baseColor.R, baseColor.G, baseColor.B, alpha);

            Vector2 pt = _localPoints[i];
            float dotRadius = Mathf.Lerp(inCritZone ? 4.0f : 3.6f, 2.2f, t);
            DrawCircle(pt, dotRadius, dotColor);

            if (i > 0)
            {
                Vector2 prev = _localPoints[i - 1];
                Vector2 segStart = prev.Lerp(pt, 0.25f);
                Vector2 segEnd = prev.Lerp(pt, 0.75f);
                DrawLine(segStart, segEnd, new Color(baseColor.R, baseColor.G, baseColor.B, alpha * 0.6f), inCritZone ? 2.0f : 1.6f, true);
            }
        }

        if (_hitObstacle)
        {
            Vector2 impact = _localPoints[count - 1];
            bool impactInCritZone = ProtractorActive && _hasApex;
            Color markCol = impactInCritZone ? red : pencil;
            DrawLine(impact + new Vector2(-7.0f, -7.0f), impact + new Vector2(7.0f, 7.0f), markCol, 2.4f, true);
            DrawLine(impact + new Vector2(7.0f, -7.0f), impact + new Vector2(-7.0f, 7.0f), markCol, 2.4f, true);
        }

        // Smoothly damped High-Arc Approximate Landing Zone Circle
        if (_hasSketchZone)
        {
            Vector2 z = _sketchZoneDisplayLocal;
            const float zoneR = 48.0f;
            Color zoneCol = new Color(red.R, red.G, red.B, 0.70f);
            DrawCircle(z, zoneR, new Color(red.R, red.G, red.B, 0.08f));

            const int dashes = 12;
            for (int d = 0; d < dashes; d++)
            {
                float a0 = d * (Mathf.Tau / dashes);
                float a1 = a0 + (Mathf.Tau / dashes) * 0.56f;
                DrawArc(z, zoneR, a0, a1, 5, zoneCol, 2.0f, true);
            }

            DrawLine(z + new Vector2(-8.0f, 0.0f), z + new Vector2(8.0f, 0.0f), zoneCol, 1.8f, true);
            DrawLine(z + new Vector2(0.0f, -8.0f), z + new Vector2(0.0f, 8.0f), zoneCol, 1.8f, true);

            if (Mathf.Abs(_sketchWind) > 0.2f)
            {
                float arrowLen = Mathf.Clamp(_sketchWind * 9.0f, -44.0f, 44.0f);
                Vector2 arrowStart = z + new Vector2(0.0f, -zoneR - 10.0f);
                Vector2 arrowEnd = arrowStart + new Vector2(arrowLen, 0.0f);
                DrawLine(arrowStart, arrowEnd, zoneCol, 2.1f, true);
                float dir = Mathf.Sign(arrowLen);
                DrawLine(arrowEnd, arrowEnd + new Vector2(-dir * 6.0f, -4.0f), zoneCol, 2.1f, true);
                DrawLine(arrowEnd, arrowEnd + new Vector2(-dir * 6.0f, 4.0f), zoneCol, 2.1f, true);
            }

            if (font != null)
            {
                string label = "◎ 高拋預計落區";
                Vector2 lPos = z + new Vector2(-65.0f, -zoneR - 18.0f);
                DrawStringOutline(font, lPos, label, HorizontalAlignment.Center, 130.0f, 12, 4, paper);
                DrawString(font, lPos, label, HorizontalAlignment.Center, 130.0f, 12, red);
            }
        }

        if (ProtractorActive && _hasApex)
        {
            Vector2 apex = _localApex;
            DrawLine(apex + new Vector2(0.0f, -2.0f), apex + new Vector2(0.0f, 16.0f), new Color(red.R, red.G, red.B, 0.5f), 1.4f, true);
            Vector2[] triangle =
            {
                apex + new Vector2(0.0f, -16.0f),
                apex + new Vector2(-7.0f, -4.0f),
                apex + new Vector2(7.0f, -4.0f)
            };
            DrawColoredPolygon(triangle, red);

            if (font != null)
            {
                string apexLabel = "▲ 最高點（紅線下墜 1.5x）";
                Vector2 labelPos = apex + new Vector2(-115.0f, -22.0f);
                DrawStringOutline(font, labelPos, apexLabel, HorizontalAlignment.Center, 230.0f, 13, 4, paper);
                DrawString(font, labelPos, apexLabel, HorizontalAlignment.Center, 230.0f, 13, red);
            }
        }
    }

    private void DrawInkSmokeClouds()
    {
        if (!_smokeActive || _smokeCentersWorld.Count == 0 || Config == null)
        {
            return;
        }

        Color pencil = Config.PencilGrayColor;
        Color ink = Config.InkBlackColor;

        foreach (Vector2 worldPos in _smokeCentersWorld)
        {
            Vector2 c = ToLocal(worldPos) + new Vector2(0.0f, -10.0f);
            for (int i = 0; i < 6; i++)
            {
                float phase = _animTime * 1.4f + i * 1.05f;
                float ox = Mathf.Cos(phase * 0.7f + i) * 34.0f + (i - 2.5f) * 14.0f;
                float oy = Mathf.Sin(phase * 1.1f) * 10.0f - (i % 2) * 14.0f;
                float r = 24.0f + (i % 3) * 8.0f + Mathf.Sin(phase) * 3.0f;
                Vector2 puffCenter = c + new Vector2(ox, oy);
                DrawCircle(puffCenter, r, new Color(pencil.R, pencil.G, pencil.B, 0.16f));
                DrawArc(puffCenter, r, 0.0f, Mathf.Tau, 16, new Color(ink.R, ink.G, ink.B, 0.24f), 1.3f, true);
            }
        }
    }
}
