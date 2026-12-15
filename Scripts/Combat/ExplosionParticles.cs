using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Combat;

/// <summary>
/// Procedural watercolor splatter & charcoal ink burst particles (W3-01).
/// Zero external textures required; crisp on GL Compatibility across Win & macOS.
/// </summary>
public partial class ExplosionParticles : Node2D
{
    private struct Droplet
    {
        public Vector2 Position;
        public Vector2 Velocity;
        public float Radius;
        public float Life;
        public float MaxLife;
        public Color FillColor;
        public bool HasInkOutline;
        public bool IsPaperScrap;
        public float Angle;
        public float Spin;
    }

    private readonly List<Droplet> _droplets = new();
    private float _elapsed;
    private float _ringDuration = 0.34f;
    private float _blastRadius = 35.0f;
    private Color _inkColor = Color.FromHtml("#1A1715");
    private Color _accentColor = Color.FromHtml("#C83228");
    private bool _isWhiteout;
    private bool _started;

    public void PlayBurst(
        Vector2 worldPos,
        float blastRadius,
        Color accentColor,
        bool isWhiteout = false,
        GameConfig? config = null)
    {
        GameConfig cfg = config ?? GameConfig.CreateDefault();
        GlobalPosition = worldPos;
        _blastRadius = Mathf.Max(16.0f, blastRadius);
        _inkColor = cfg.InkBlackColor;
        _accentColor = accentColor;
        _isWhiteout = isWhiteout;
        _elapsed = 0.0f;
        _ringDuration = blastRadius >= 75.0f ? 0.44f : 0.30f;
        _started = true;

        _droplets.Clear();
        int count = Mathf.Clamp(Mathf.RoundToInt(blastRadius * 0.52f), 16, 46);
        float speedScale = Mathf.Lerp(1.0f, 1.65f, Mathf.Clamp((blastRadius - 25.0f) / 70.0f, 0.0f, 1.0f));

        Color ochre = Color.FromHtml("#C6A165");
        Color olive = Color.FromHtml("#7E9059");
        Color whiteout = new Color(0.99f, 0.985f, 0.965f, 0.96f);

        for (int i = 0; i < count; i++)
        {
            float angle = (float)GD.RandRange(0.0, Mathf.Tau);
            // Bias slightly upward for juicy fountain-like splatter
            Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) - 0.38f).Normalized();
            float speed = (float)GD.RandRange(90.0, 320.0) * speedScale;
            float maxLife = (float)GD.RandRange(0.32, 0.72);
            float radius = (float)GD.RandRange(3.2, isWhiteout ? 13.5 : 8.5);

            float roll = GD.Randf();
            Color fill;
            if (isWhiteout)
            {
                fill = roll < 0.55f ? whiteout : (roll < 0.80f ? cfg.PenBlueColor : ochre);
            }
            else
            {
                fill = roll < 0.42f ? accentColor : (roll < 0.72f ? ochre : olive);
            }

            _droplets.Add(new Droplet
            {
                Position = dir * (float)GD.RandRange(2.0, blastRadius * 0.25),
                Velocity = dir * speed,
                Radius = radius,
                Life = maxLife,
                MaxLife = maxLife,
                FillColor = fill,
                HasInkOutline = radius >= 5.5f,
                IsPaperScrap = roll > 0.78f,
                Angle = (float)GD.RandRange(0.0, Mathf.Tau),
                Spin = (float)GD.RandRange(-8.0, 8.0)
            });
        }

        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (!_started)
        {
            return;
        }

        float dt = (float)delta;
        _elapsed += dt;

        bool anyAlive = _elapsed < _ringDuration;
        for (int i = 0; i < _droplets.Count; i++)
        {
            Droplet d = _droplets[i];
            if (d.Life <= 0.0f)
            {
                continue;
            }

            d.Life -= dt;
            d.Velocity.Y += 540.0f * dt;
            d.Velocity *= Mathf.Pow(0.28f, dt); // Gentle air drag
            d.Position += d.Velocity * dt;
            d.Angle += d.Spin * dt;
            _droplets[i] = d;

            if (d.Life > 0.0f)
            {
                anyAlive = true;
            }
        }

        QueueRedraw();

        if (!anyAlive)
        {
            QueueFree();
        }
    }

    public override void _Draw()
    {
        if (!_started)
        {
            return;
        }

        // Expanding watercolor wash & charcoal ink shockwave ring
        if (_elapsed < _ringDuration)
        {
            float t = Mathf.Clamp(_elapsed / _ringDuration, 0.0f, 1.0f);
            float eased = 1.0f - (1.0f - t) * (1.0f - t);
            float alpha = 1.0f - t;

            float ringR = Mathf.Lerp(_blastRadius * 0.28f, _blastRadius * 1.18f, eased);
            Color wash = _isWhiteout
                ? new Color(0.99f, 0.985f, 0.96f, alpha * 0.65f)
                : new Color(_accentColor.R, _accentColor.G, _accentColor.B, alpha * 0.32f);

            DrawCircle(Vector2.Zero, ringR * 0.88f, wash);
            DrawArc(Vector2.Zero, ringR, 0.0f, Mathf.Tau, 32, new Color(_inkColor.R, _inkColor.G, _inkColor.B, alpha * 0.88f), 2.8f, true);
            DrawArc(Vector2.Zero, ringR * 0.72f, 0.0f, Mathf.Tau, 24, new Color(_accentColor.R, _accentColor.G, _accentColor.B, alpha * 0.75f), 1.8f, true);
        }

        // Watercolor droplets & torn draft-paper flecks
        for (int i = 0; i < _droplets.Count; i++)
        {
            Droplet d = _droplets[i];
            if (d.Life <= 0.0f)
            {
                continue;
            }

            float ratio = Mathf.Clamp(d.Life / d.MaxLife, 0.0f, 1.0f);
            float r = d.Radius * Mathf.Lerp(0.35f, 1.0f, ratio);
            Color fill = new Color(d.FillColor.R, d.FillColor.G, d.FillColor.B, d.FillColor.A * ratio);
            Color outline = new Color(_inkColor.R, _inkColor.G, _inkColor.B, ratio * 0.82f);

            if (d.IsPaperScrap)
            {
                Vector2 fwd = new Vector2(Mathf.Cos(d.Angle), Mathf.Sin(d.Angle)) * r;
                Vector2 side = new Vector2(-fwd.Y, fwd.X) * 0.6f;
                Vector2[] quad =
                {
                    d.Position - fwd - side,
                    d.Position + fwd - side,
                    d.Position + fwd + side,
                    d.Position - fwd + side
                };
                DrawColoredPolygon(quad, fill);
                DrawPolyline(new[] { quad[0], quad[1], quad[2], quad[3], quad[0] }, outline, 1.2f, true);
            }
            else
            {
                DrawCircle(d.Position, r, fill);
                if (d.HasInkOutline)
                {
                    DrawArc(d.Position, r, 0.0f, Mathf.Tau, 12, outline, 1.3f, true);
                }
            }
        }
    }
}
