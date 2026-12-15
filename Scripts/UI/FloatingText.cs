using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

public enum FloatingTextStyle
{
    NormalDamage = 0,
    HighArc = 1,
    PerfectSolution = 2,
    PerfectHighArc = 3,
    FallDamage = 4,
    AbyssKill = 5
}

/// <summary>
/// Teacher red-pen hand-graded floating callout with elastic bounce, double-underline flourishes,
/// and automatic vertical slot stacking so simultaneous popups never overlap (W3-02).
/// </summary>
public partial class FloatingText : Node2D
{
    private static readonly List<FloatingText> ActiveInstances = new();

    private string _mainText = string.Empty;
    private string _subBadge = string.Empty;
    private FloatingTextStyle _style = FloatingTextStyle.NormalDamage;
    private GameConfig _config = GameConfig.CreateDefault();

    private float _elapsed;
    private float _lifetime = 1.25f;
    private float _floatSpeed = 38.0f;
    private float _tiltRad;
    private int _fontSize = 22;
    private bool _initialized;

    public override void _Ready()
    {
        ZIndex = 40;
        ActiveInstances.Add(this);
    }

    public override void _ExitTree()
    {
        ActiveInstances.Remove(this);
    }

    public void Initialize(
        Vector2 worldPosition,
        string mainText,
        FloatingTextStyle style,
        string subBadge = "",
        GameConfig? config = null)
    {
        _config = config ?? GameConfig.CreateDefault();
        _mainText = mainText;
        _subBadge = subBadge;
        _style = style;
        _elapsed = 0.0f;
        _initialized = true;

        switch (style)
        {
            case FloatingTextStyle.PerfectHighArc:
                _fontSize = 32;
                _lifetime = 2.05f;
                _floatSpeed = 32.0f;
                _tiltRad = Mathf.DegToRad(-4.5f);
                break;

            case FloatingTextStyle.PerfectSolution:
                _fontSize = 30;
                _lifetime = 1.90f;
                _floatSpeed = 34.0f;
                _tiltRad = Mathf.DegToRad(-4.0f);
                break;

            case FloatingTextStyle.HighArc:
                _fontSize = 27;
                _lifetime = 1.70f;
                _floatSpeed = 36.0f;
                _tiltRad = Mathf.DegToRad(-3.0f);
                break;

            case FloatingTextStyle.FallDamage:
                _fontSize = 23;
                _lifetime = 1.50f;
                _floatSpeed = 36.0f;
                _tiltRad = Mathf.DegToRad(3.0f);
                break;

            case FloatingTextStyle.AbyssKill:
                _fontSize = 26;
                _lifetime = 1.75f;
                _floatSpeed = 30.0f;
                _tiltRad = Mathf.DegToRad(-2.5f);
                break;

            default:
                _fontSize = 21;
                _lifetime = 1.20f;
                _floatSpeed = 42.0f;
                _tiltRad = Mathf.DegToRad((float)GD.RandRange(-2.5, 2.5));
                break;
        }

        GlobalPosition = ResolveNonOverlappingPosition(worldPosition);
        Rotation = _tiltRad;
        Scale = new Vector2(0.35f, 0.35f);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (!_initialized)
        {
            return;
        }

        float dt = (float)delta;
        _elapsed += dt;

        // Elastic pop-in bounce (0.35 -> 1.32 -> 1.0) over first 0.22s
        float popScale;
        if (_elapsed < 0.11f)
        {
            float t = _elapsed / 0.11f;
            popScale = Mathf.Lerp(0.35f, IsSpecialStyle() ? 1.38f : 1.22f, 1.0f - (1.0f - t) * (1.0f - t));
        }
        else if (_elapsed < 0.24f)
        {
            float t = (_elapsed - 0.11f) / 0.13f;
            popScale = Mathf.Lerp(IsSpecialStyle() ? 1.38f : 1.22f, 1.0f, t * t * (3.0f - 2.0f * t));
        }
        else
        {
            popScale = 1.0f;
        }

        Scale = new Vector2(popScale, popScale);

        // Decelerating upward drift
        float progress = Mathf.Clamp(_elapsed / _lifetime, 0.0f, 1.0f);
        GlobalPosition += new Vector2(0.0f, -_floatSpeed * (1.0f - progress * 0.65f) * dt);

        // Smooth fade out in final 0.38s
        float remaining = _lifetime - _elapsed;
        float alpha = remaining < 0.38f ? Mathf.Clamp(remaining / 0.38f, 0.0f, 1.0f) : 1.0f;
        Modulate = new Color(1.0f, 1.0f, 1.0f, alpha);

        QueueRedraw();

        if (_elapsed >= _lifetime)
        {
            QueueFree();
        }
    }

    public override void _Draw()
    {
        Font? font = ThemeDB.FallbackFont;
        if (!_initialized || font == null)
        {
            return;
        }

        Color red = _config.CorrectionRedColor;
        Color paperHalo = _config.PaperBackgroundColor;
        Color ink = _config.InkBlackColor;

        const float boxWidth = 340.0f;
        Vector2 origin = new Vector2(-boxWidth * 0.5f, 0.0f);

        // Crisp warm-paper halo stroke so red-pen text stays legible over dark terrain outlines
        DrawStringOutline(font, origin, _mainText, HorizontalAlignment.Center, boxWidth, _fontSize, 6, paperHalo);
        DrawString(font, origin, _mainText, HorizontalAlignment.Center, boxWidth, _fontSize, red);

        // Optional secondary badge line above main text (e.g. "100分! Q.E.D." / "漂亮! 高拋x2")
        if (!string.IsNullOrEmpty(_subBadge))
        {
            Vector2 badgePos = new Vector2(-boxWidth * 0.5f, -(_fontSize + 4.0f));
            int badgeSize = Mathf.Max(16, _fontSize - 4);
            DrawStringOutline(font, badgePos, _subBadge, HorizontalAlignment.Center, boxWidth, badgeSize, 6, paperHalo);
            DrawString(font, badgePos, _subBadge, HorizontalAlignment.Center, boxWidth, badgeSize, red);
        }

        // Teacher red-pen flourishes for special hits
        if (_style == FloatingTextStyle.PerfectSolution || _style == FloatingTextStyle.PerfectHighArc)
        {
            // Double red grading underline
            DrawLine(new Vector2(-78.0f, 7.0f), new Vector2(78.0f, 5.0f), red, 3.0f, true);
            DrawLine(new Vector2(-64.0f, 13.0f), new Vector2(68.0f, 11.0f), red, 2.0f, true);
            // Small red grading ring on right corner
            DrawArc(new Vector2(96.0f, -14.0f), 9.0f, 0.0f, Mathf.Tau, 16, red, 2.2f, true);
        }
        else if (_style == FloatingTextStyle.HighArc)
        {
            // Hand-drawn red accent underline
            DrawLine(new Vector2(-60.0f, 7.0f), new Vector2(60.0f, 5.0f), red, 2.6f, true);
        }
        else if (_style == FloatingTextStyle.FallDamage)
        {
            DrawLine(new Vector2(-46.0f, 7.0f), new Vector2(46.0f, 7.0f), ink, 1.8f, true);
        }
    }

    private bool IsSpecialStyle()
    {
        return _style == FloatingTextStyle.PerfectSolution
            || _style == FloatingTextStyle.PerfectHighArc
            || _style == FloatingTextStyle.HighArc
            || _style == FloatingTextStyle.AbyssKill;
    }

    private Vector2 ResolveNonOverlappingPosition(Vector2 desiredPos)
    {
        Vector2 candidate = desiredPos;
        const float horizontalThreshold = 155.0f;
        const float verticalThreshold = 46.0f;
        const float bumpStepY = 48.0f;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            bool collided = false;
            foreach (FloatingText other in ActiveInstances)
            {
                if (other == this || !IsInstanceValid(other))
                {
                    continue;
                }

                Vector2 diff = candidate - other.GlobalPosition;
                if (Mathf.Abs(diff.X) < horizontalThreshold && Mathf.Abs(diff.Y) < verticalThreshold)
                {
                    candidate.Y -= bumpStepY;
                    collided = true;
                    break;
                }
            }

            if (!collided)
            {
                break;
            }
        }

        // Keep neatly below the top HUD bar and inside horizontal screen bounds
        candidate.X = Mathf.Clamp(candidate.X, 150.0f, _config.TerrainWidth - 150.0f);
        candidate.Y = Mathf.Clamp(candidate.Y, 108.0f, _config.TerrainHeight - 130.0f);
        return candidate;
    }
}
