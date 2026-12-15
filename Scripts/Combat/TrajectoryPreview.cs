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
        int count = _localPoints.Count;

        for (int i = 0; i < count; i++)
        {
            float t = count > 1 ? i / (float)(count - 1) : 0.0f;
            float alpha = Mathf.Lerp(0.92f, 0.28f, t);
            Color dotColor = new Color(pencil.R, pencil.G, pencil.B, alpha);

            Vector2 pt = _localPoints[i];
            float dotRadius = Mathf.Lerp(3.6f, 2.1f, t);
            DrawCircle(pt, dotRadius, dotColor);

            // Faint graphite dash between consecutive dots
            if (i > 0)
            {
                Vector2 prev = _localPoints[i - 1];
                Vector2 segStart = prev.Lerp(pt, 0.25f);
                Vector2 segEnd = prev.Lerp(pt, 0.75f);
                DrawLine(segStart, segEnd, new Color(pencil.R, pencil.G, pencil.B, alpha * 0.55f), 1.6f, true);
            }
        }

        // Small pencil cross at predicted impact point when hitting terrain within preview range
        if (_hitObstacle)
        {
            Vector2 impact = _localPoints[count - 1];
            Color markCol = ProtractorActive ? red : pencil;
            DrawLine(impact + new Vector2(-6.0f, -6.0f), impact + new Vector2(6.0f, 6.0f), markCol, 2.0f, true);
            DrawLine(impact + new Vector2(6.0f, -6.0f), impact + new Vector2(-6.0f, 6.0f), markCol, 2.0f, true);
        }

        // Red ▲ Vertex marker when Protractor mode is active
        if (ProtractorActive && _hasApex)
        {
            Vector2 apex = _localApex;
            Vector2[] triangle =
            {
                apex + new Vector2(0.0f, -15.0f),
                apex + new Vector2(-6.5f, -4.0f),
                apex + new Vector2(6.5f, -4.0f)
            };
            DrawColoredPolygon(triangle, red);

            Font? font = ThemeDB.FallbackFont;
            if (font != null)
            {
                DrawString(
                    font,
                    apex + new Vector2(-24.0f, -20.0f),
                    "Vertex",
                    HorizontalAlignment.Center,
                    48.0f,
                    12,
                    red);
            }
        }
    }
}
