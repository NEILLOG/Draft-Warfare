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
        Func<Vector2, bool>? terrainSolidCheck = null)
    {
        Config ??= GameConfig.CreateDefault();

        int stepCount = ProtractorActive ? Config.GhostStepsProtractor : Config.GhostStepsDefault;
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
        QueueRedraw();
    }

    public void ClearPreview()
    {
        if (!_visiblePreview && _localPoints.Count == 0)
        {
            return;
        }

        _localPoints.Clear();
        _hasApex = false;
        _apexPointIndex = -1;
        _hitObstacle = false;
        _visiblePreview = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_visiblePreview || _localPoints.Count == 0 || Config == null)
        {
            return;
        }

        Color pencil = Config.PencilGrayColor;
        Color red = Config.CorrectionRedColor;
        Color paper = Config.PaperBackgroundColor;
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

            Font? font = ThemeDB.FallbackFont;
            if (font != null)
            {
                string apexLabel = "▲ 最高點（紅線下墜 1.5x）";
                Vector2 labelPos = apex + new Vector2(-115.0f, -22.0f);
                DrawStringOutline(font, labelPos, apexLabel, HorizontalAlignment.Center, 230.0f, 13, 4, paper);
                DrawString(font, labelPos, apexLabel, HorizontalAlignment.Center, 230.0f, 13, red);
            }
        }
    }
}
