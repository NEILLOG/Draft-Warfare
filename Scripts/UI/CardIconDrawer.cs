using DraftWarfare.Cards;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Hand-inked miniature notebook sketch icons for all 10 Draft Warfare cards (A2-04).
/// Zero external textures required; scales crisply in both BattleHud and RewardOverlay.
/// </summary>
public static class CardIconDrawer
{
    public static void DrawCardIcon(CanvasItem c, CardData card, Vector2 center, float size, Color accent, Color ink)
    {
        float r = size * 0.5f;
        switch (card.CardId)
        {
            case "main_cannon":
                // Cannon barrel + tiny burst star
                c.DrawLine(center + new Vector2(-r * 0.8f, r * 0.4f), center + new Vector2(r * 0.6f, -r * 0.5f), ink, 3.2f, true);
                c.DrawCircle(center + new Vector2(-r * 0.45f, r * 0.45f), r * 0.35f, accent);
                c.DrawCircle(center + new Vector2(r * 0.78f, -r * 0.62f), r * 0.22f, accent);
                break;

            case "whiteout_bomb":
                // Correction-fluid bottle + big crater circle
                c.DrawRect(new Rect2(center + new Vector2(-r * 0.45f, -r * 0.2f), new Vector2(r * 0.9f, r * 0.95f)), new Color(0.99f, 0.985f, 0.96f, 0.95f), true);
                c.DrawRect(new Rect2(center + new Vector2(-r * 0.45f, -r * 0.2f), new Vector2(r * 0.9f, r * 0.95f)), ink, false, 1.8f);
                c.DrawRect(new Rect2(center + new Vector2(-r * 0.25f, -r * 0.75f), new Vector2(r * 0.5f, r * 0.55f)), accent, true);
                c.DrawArc(center + new Vector2(0.0f, r * 0.3f), r * 0.24f, 0.0f, Mathf.Tau, 12, accent, 1.8f, true);
                break;

            case "protractor":
                // Classic semicircle protractor + apex dot
                c.DrawArc(center + new Vector2(0.0f, r * 0.45f), r * 0.85f, Mathf.Pi, Mathf.Tau, 16, accent, 2.2f, true);
                c.DrawLine(center + new Vector2(-r * 0.85f, r * 0.45f), center + new Vector2(r * 0.85f, r * 0.45f), ink, 1.8f, true);
                c.DrawCircle(center + new Vector2(0.0f, -r * 0.45f), r * 0.20f, accent);
                break;

            case "high_arc_red_pen":
                // Steep red parabolic arc + downward impact arrow
                Vector2[] arc =
                {
                    center + new Vector2(-r * 0.8f, r * 0.6f),
                    center + new Vector2(-r * 0.25f, -r * 0.65f),
                    center + new Vector2(r * 0.35f, -r * 0.6f),
                    center + new Vector2(r * 0.75f, r * 0.55f)
                };
                c.DrawPolyline(arc, accent, 2.4f, true);
                c.DrawCircle(center + new Vector2(r * 0.75f, r * 0.55f), r * 0.22f, accent);
                break;

            case "wind_needle":
                // Crossed-out wind wave with vertical pin
                c.DrawLine(center + new Vector2(0.0f, -r * 0.85f), center + new Vector2(0.0f, r * 0.85f), ink, 2.2f, true);
                c.DrawCircle(center + new Vector2(0.0f, -r * 0.7f), r * 0.22f, accent);
                c.DrawLine(center + new Vector2(-r * 0.75f, 0.0f), center + new Vector2(r * 0.75f, 0.0f), accent, 1.8f, true);
                break;

            case "set_square_split":
                // Triangle + 3 diverging split dots
                Vector2[] tri =
                {
                    center + new Vector2(0.0f, -r * 0.75f),
                    center + new Vector2(-r * 0.75f, r * 0.55f),
                    center + new Vector2(r * 0.75f, r * 0.55f),
                    center + new Vector2(0.0f, -r * 0.75f)
                };
                c.DrawPolyline(tri, ink, 1.8f, true);
                c.DrawCircle(center + new Vector2(-r * 0.55f, r * 0.65f), r * 0.18f, accent);
                c.DrawCircle(center + new Vector2(0.0f, r * 0.72f), r * 0.18f, accent);
                c.DrawCircle(center + new Vector2(r * 0.55f, r * 0.65f), r * 0.18f, accent);
                break;

            case "heavy_eraser":
                // Rectangular eraser block + downward drill arrow
                var block = new Rect2(center + new Vector2(-r * 0.55f, -r * 0.72f), new Vector2(r * 1.1f, r * 0.72f));
                c.DrawRect(block, new Color(accent.R, accent.G, accent.B, 0.28f), true);
                c.DrawRect(block, ink, false, 1.8f);
                c.DrawLine(center + new Vector2(0.0f, r * 0.05f), center + new Vector2(0.0f, r * 0.82f), accent, 2.4f, true);
                c.DrawLine(center + new Vector2(-r * 0.3f, r * 0.52f), center + new Vector2(0.0f, r * 0.82f), accent, 2.2f, true);
                c.DrawLine(center + new Vector2(r * 0.3f, r * 0.52f), center + new Vector2(0.0f, r * 0.82f), accent, 2.2f, true);
                break;

            case "washi_tape_repair":
                // Tape roll ring + small repair plus sign
                c.DrawArc(center + new Vector2(-r * 0.15f, 0.0f), r * 0.62f, 0.0f, Mathf.Tau, 16, accent, 2.6f, true);
                c.DrawArc(center + new Vector2(-r * 0.15f, 0.0f), r * 0.25f, 0.0f, Mathf.Tau, 12, ink, 1.5f, true);
                c.DrawLine(center + new Vector2(r * 0.45f, -r * 0.25f), center + new Vector2(r * 0.95f, -r * 0.25f), accent, 2.2f, true);
                c.DrawLine(center + new Vector2(r * 0.70f, -r * 0.50f), center + new Vector2(r * 0.70f, 0.0f), accent, 2.2f, true);
                break;

            case "draft_redraw":
                // Circular refresh loop arrows
                c.DrawArc(center, r * 0.62f, 0.35f, Mathf.Pi * 1.75f, 16, accent, 2.2f, true);
                c.DrawLine(center + new Vector2(r * 0.52f, -r * 0.48f), center + new Vector2(r * 0.72f, -r * 0.12f), accent, 2.0f, true);
                c.DrawLine(center + new Vector2(r * 0.52f, -r * 0.48f), center + new Vector2(r * 0.18f, -r * 0.42f), accent, 2.0f, true);
                break;

            case "double_notes":
                // Twin parallel shells / ×2 burst
                c.DrawLine(center + new Vector2(-r * 0.72f, r * 0.35f), center + new Vector2(r * 0.22f, -r * 0.58f), accent, 2.5f, true);
                c.DrawLine(center + new Vector2(-r * 0.18f, r * 0.65f), center + new Vector2(r * 0.75f, -r * 0.28f), accent, 2.5f, true);
                break;

            case "armor_piercer":
                // Sharp steel fountain-pen nib dart
                Vector2[] nib =
                {
                    center + new Vector2(r * 0.85f, -r * 0.65f),
                    center + new Vector2(-r * 0.15f, -r * 0.35f),
                    center + new Vector2(-r * 0.75f, r * 0.65f),
                    center + new Vector2(r * 0.35f, r * 0.15f)
                };
                c.DrawColoredPolygon(nib, new Color(accent.R, accent.G, accent.B, 0.38f));
                c.DrawPolyline(new[] { nib[0], nib[1], nib[2], nib[3], nib[0] }, ink, 1.8f, true);
                break;

            case "cluster_ink":
                // 5-way ink cluster fan
                c.DrawCircle(center + new Vector2(0.0f, -r * 0.62f), r * 0.20f, ink);
                for (int k = -2; k <= 2; k++)
                {
                    c.DrawCircle(center + new Vector2(k * r * 0.36f, r * 0.52f - Mathf.Abs(k) * r * 0.08f), r * 0.16f, accent);
                }
                break;

            case "paper_shield":
                // Origami folded shield emblem
                Vector2[] shield =
                {
                    center + new Vector2(0.0f, -r * 0.78f),
                    center + new Vector2(r * 0.68f, -r * 0.35f),
                    center + new Vector2(r * 0.50f, r * 0.42f),
                    center + new Vector2(0.0f, r * 0.82f),
                    center + new Vector2(-r * 0.50f, r * 0.42f),
                    center + new Vector2(-r * 0.68f, -r * 0.35f)
                };
                c.DrawColoredPolygon(shield, new Color(accent.R, accent.G, accent.B, 0.25f));
                c.DrawPolyline(new[] { shield[0], shield[1], shield[2], shield[3], shield[4], shield[5], shield[0] }, accent, 2.0f, true);
                break;

            case "overcharge_ink":
                // Lightning ink drop
                Vector2[] bolt =
                {
                    center + new Vector2(r * 0.18f, -r * 0.82f),
                    center + new Vector2(-r * 0.42f, r * 0.05f),
                    center + new Vector2(r * 0.05f, r * 0.05f),
                    center + new Vector2(-r * 0.22f, r * 0.82f)
                };
                c.DrawPolyline(bolt, accent, 2.6f, true);
                break;

            case "squad_relay":
                // Twin radio signal arcs + target dot
                c.DrawCircle(center + new Vector2(-r * 0.45f, r * 0.35f), r * 0.22f, ink);
                c.DrawArc(center + new Vector2(-r * 0.45f, r * 0.35f), r * 0.55f, -Mathf.Pi * 0.55f, 0.15f, 10, accent, 1.9f, true);
                c.DrawArc(center + new Vector2(-r * 0.45f, r * 0.35f), r * 0.92f, -Mathf.Pi * 0.55f, 0.15f, 12, accent, 1.9f, true);
                break;

            case "gravity_anchor":
                // Heavy iron plumb bob pulling straight down
                c.DrawLine(center + new Vector2(0.0f, -r * 0.82f), center + new Vector2(0.0f, r * 0.18f), ink, 1.8f, true);
                Vector2[] weight =
                {
                    center + new Vector2(-r * 0.45f, r * 0.15f),
                    center + new Vector2(r * 0.45f, r * 0.15f),
                    center + new Vector2(0.0f, r * 0.82f)
                };
                c.DrawColoredPolygon(weight, accent);
                break;

            case "ink_smoke_screen":
                // Swirling charcoal ink smoke puffs
                Color puffFill = new Color(accent.R, accent.G, accent.B, 0.35f);
                c.DrawCircle(center + new Vector2(-r * 0.38f, r * 0.18f), r * 0.42f, puffFill);
                c.DrawCircle(center + new Vector2(r * 0.05f, -r * 0.16f), r * 0.52f, puffFill);
                c.DrawCircle(center + new Vector2(r * 0.44f, r * 0.22f), r * 0.38f, puffFill);
                c.DrawArc(center + new Vector2(-r * 0.38f, r * 0.18f), r * 0.42f, 0.0f, Mathf.Tau, 12, ink, 1.6f, true);
                c.DrawArc(center + new Vector2(r * 0.05f, -r * 0.16f), r * 0.52f, 0.0f, Mathf.Tau, 14, ink, 1.6f, true);
                c.DrawArc(center + new Vector2(r * 0.44f, r * 0.22f), r * 0.38f, 0.0f, Mathf.Tau, 12, ink, 1.6f, true);
                break;

            default:
                c.DrawArc(center, r * 0.6f, 0.0f, Mathf.Tau, 12, accent, 2.0f, true);
                break;
        }
    }
}
