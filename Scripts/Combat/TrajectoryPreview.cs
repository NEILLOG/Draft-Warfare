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

    // High-Arc Sketch Landing Zone (M4): dashed rough impact zone + wind push arrow so high-arc isn't blind!
    private bool _hasSketchZone;
    private Vector2 _sketchZoneLocal;
    private float _sketchWind;

    // Anti-Stalemate Battlefield Overlays (M4): Red-Pen Margin Shrink + Midfield Supply Crate
    private bool _shrinkActive;
    private float _safeMinX;
    private float _safeMaxX = 1920.0f;
    private bool _hasSupplyCrate;
    private Vector2 _supplyCrateWorldPos;

    public void UpdateBattlefieldZoneOverlay(
        bool shrinkActive,
        float safeMinX,
        float safeMaxX,
        bool hasSupplyCrate,
        Vector2 supplyCrateWorldPos)
    {
        _shrinkActive = shrinkActive;
        _safeMinX = safeMinX;
        _safeMaxX = safeMaxX;
        _hasSupplyCrate = hasSupplyCrate;
        _supplyCrateWorldPos = supplyCrateWorldPos;
        QueueRedraw();
    }

    public override void _Ready()
    {
        Config ??= GameConfig.CreateDefault();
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

        // Compute rough High-Arc Sketch Zone when aiming high without full Protractor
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
                _sketchZoneLocal = ToLocal(fullSim.Points[fullSim.Points.Count - 1]);
            }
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
        _visiblePreview = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Config == null)
        {
            return;
        }

        DrawRedPenShrinkZones();
        DrawMidfieldSupplyCrate();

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

            // When Protractor is active, highlight the descending crit segment in Correction Red
            bool inCritZone = ProtractorActive && _hasApex && _apexPointIndex >= 0 && i >= _apexPointIndex;
            Color baseColor = inCritZone ? red : pencil;
            Color dotColor = new Color(baseColor.R, baseColor.G, baseColor.B, alpha);

            Vector2 pt = _localPoints[i];
            float dotRadius = Mathf.Lerp(inCritZone ? 4.0f : 3.6f, 2.2f, t);
            DrawCircle(pt, dotRadius, dotColor);

            // Faint graphite/red dash between consecutive dots
            if (i > 0)
            {
                Vector2 prev = _localPoints[i - 1];
                Vector2 segStart = prev.Lerp(pt, 0.25f);
                Vector2 segEnd = prev.Lerp(pt, 0.75f);
                DrawLine(segStart, segEnd, new Color(baseColor.R, baseColor.G, baseColor.B, alpha * 0.6f), inCritZone ? 2.0f : 1.6f, true);
            }
        }

        // Small cross at predicted impact point when hitting terrain within preview range
        if (_hitObstacle)
        {
            Vector2 impact = _localPoints[count - 1];
            bool impactInCritZone = ProtractorActive && _hasApex;
            Color markCol = impactInCritZone ? red : pencil;
            DrawLine(impact + new Vector2(-7.0f, -7.0f), impact + new Vector2(7.0f, 7.0f), markCol, 2.4f, true);
            DrawLine(impact + new Vector2(7.0f, -7.0f), impact + new Vector2(-7.0f, 7.0f), markCol, 2.4f, true);
        }

        // High-Arc Approximate Landing Zone Circle (M4): gives high-arc players readable feedback under wind!
        if (_hasSketchZone)
        {
            Vector2 z = _sketchZoneLocal;
            const float zoneR = 46.0f;
            Color zoneCol = new Color(red.R, red.G, red.B, 0.72f);
            DrawCircle(z, zoneR, new Color(red.R, red.G, red.B, 0.08f));

            // Dashed hand-sketched bracket arcs
            const int dashes = 12;
            for (int d = 0; d < dashes; d++)
            {
                float a0 = d * (Mathf.Tau / dashes);
                float a1 = a0 + (Mathf.Tau / dashes) * 0.56f;
                DrawArc(z, zoneR, a0, a1, 5, zoneCol, 2.0f, true);
            }

            // Center cross + wind drift indicator arrow
            DrawLine(z + new Vector2(-8.0f, 0.0f), z + new Vector2(8.0f, 0.0f), zoneCol, 1.8f, true);
            DrawLine(z + new Vector2(0.0f, -8.0f), z + new Vector2(0.0f, 8.0f), zoneCol, 1.8f, true);

            if (Mathf.Abs(_sketchWind) > 0.2f)
            {
                float arrowLen = Mathf.Clamp(_sketchWind * 8.0f, -38.0f, 38.0f);
                Vector2 arrowStart = z + new Vector2(0.0f, -zoneR - 10.0f);
                Vector2 arrowEnd = arrowStart + new Vector2(arrowLen, 0.0f);
                DrawLine(arrowStart, arrowEnd, zoneCol, 2.0f, true);
                float dir = Mathf.Sign(arrowLen);
                DrawLine(arrowEnd, arrowEnd + new Vector2(-dir * 6.0f, -4.0f), zoneCol, 2.0f, true);
                DrawLine(arrowEnd, arrowEnd + new Vector2(-dir * 6.0f, 4.0f), zoneCol, 2.0f, true);
            }

            if (font != null)
            {
                string label = "◎ 高拋預計落區";
                Vector2 lPos = z + new Vector2(-65.0f, -zoneR - 18.0f);
                DrawStringOutline(font, lPos, label, HorizontalAlignment.Center, 130.0f, 12, 4, paper);
                DrawString(font, lPos, label, HorizontalAlignment.Center, 130.0f, 12, red);
            }
        }

        // Clear red ▲ 最高點 marker explaining the 1.5x descending crit rule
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

    private void DrawRedPenShrinkZones()
    {
        if (!_shrinkActive || Config == null)
        {
            return;
        }

        Color red = Config.CorrectionRedColor;
        Color paper = Config.PaperBackgroundColor;
        Font? font = FontPalette.MainFont;
        float terrainW = Config.TerrainWidth;
        float topY = -420.0f;
        float botY = Config.TerrainHeight + 220.0f;

        // Translucent red-pen margin shading outside safe arena
        if (_safeMinX > 4.0f)
        {
            DrawRect(new Rect2(-400.0f, topY, _safeMinX + 400.0f, botY - topY), new Color(red.R, red.G, red.B, 0.11f), true);
            DrawDashedVerticalLine(_safeMinX, topY, botY, red);
            if (font != null)
            {
                DrawStringOutline(font, new Vector2(_safeMinX - 110.0f, 132.0f), "紅筆收圈區 -15HP", HorizontalAlignment.Right, 102.0f, 13, 4, paper);
                DrawString(font, new Vector2(_safeMinX - 110.0f, 132.0f), "紅筆收圈區 -15HP", HorizontalAlignment.Right, 102.0f, 13, red);
            }
        }

        if (_safeMaxX < terrainW - 4.0f)
        {
            DrawRect(new Rect2(_safeMaxX, topY, (terrainW + 400.0f) - _safeMaxX, botY - topY), new Color(red.R, red.G, red.B, 0.11f), true);
            DrawDashedVerticalLine(_safeMaxX, topY, botY, red);
            if (font != null)
            {
                DrawStringOutline(font, new Vector2(_safeMaxX + 8.0f, 132.0f), "紅筆收圈區 -15HP", HorizontalAlignment.Left, 130.0f, 13, 4, paper);
                DrawString(font, new Vector2(_safeMaxX + 8.0f, 132.0f), "紅筆收圈區 -15HP", HorizontalAlignment.Left, 130.0f, 13, red);
            }
        }
    }

    private void DrawDashedVerticalLine(float x, float topY, float botY, Color col)
    {
        for (float y = topY; y < botY; y += 26.0f)
        {
            DrawLine(new Vector2(x, y), new Vector2(x, Mathf.Min(botY, y + 14.0f)), col, 3.0f, true);
        }
    }

    private void DrawMidfieldSupplyCrate()
    {
        if (!_hasSupplyCrate || Config == null)
        {
            return;
        }

        Vector2 c = ToLocal(_supplyCrateWorldPos);
        Color blue = Config.PenBlueColor;
        Color red = Config.CorrectionRedColor;
        Color ink = Config.InkBlackColor;
        Color paper = Config.PaperBackgroundColor;
        Font? font = FontPalette.MainFont;

        // Hand-inked supply crate with cross & red flag marker
        var box = new Rect2(c.X - 16.0f, c.Y - 16.0f, 32.0f, 28.0f);
        DrawRect(box, new Color(0.99f, 0.97f, 0.92f, 0.96f), true);
        DrawRect(box, blue, false, 2.4f);
        DrawLine(c + new Vector2(-14.0f, -2.0f), c + new Vector2(14.0f, -2.0f), ink, 1.4f, true);
        DrawLine(c + new Vector2(0.0f, -11.0f), c + new Vector2(0.0f, 7.0f), red, 3.2f, true);
        DrawLine(c + new Vector2(-9.0f, -2.0f), c + new Vector2(9.0f, -2.0f), red, 3.2f, true);

        // Beacon arrow above crate
        DrawLine(c + new Vector2(0.0f, -22.0f), c + new Vector2(0.0f, -38.0f), blue, 2.0f, true);
        if (font != null)
        {
            const string tag = "★ 中央補給箱 (+AP/+HP/+油)";
            DrawStringOutline(font, c + new Vector2(-95.0f, -44.0f), tag, HorizontalAlignment.Center, 190.0f, 12, 4, paper);
            DrawString(font, c + new Vector2(-95.0f, -44.0f), tag, HorizontalAlignment.Center, 190.0f, 12, blue);
        }
    }
}
