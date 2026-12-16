using System;
using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Hand-drawn 5-column branching draft-paper route map overlay (B3).
/// Lets the player choose between Normal Battle, Elite Battle, Red-Pen Shop, Rest Station, and Final Boss.
/// Strictly uses translucent draft-paper styling (zero opaque black boxes).
/// </summary>
public partial class MapOverlay : Control
{
    public event Action<MapNodeInfo>? NodeSelected;

    [Export] public GameConfig? Config { get; set; }

    private RunManager? _run;
    private readonly Dictionary<string, Button> _nodeButtons = new();
    private float _animTime;

    public override void _Ready()
    {
        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
        Resized += LayoutNodeButtons;
    }

    public override void _Process(double delta)
    {
        if (Visible)
        {
            _animTime += (float)delta;
            QueueRedraw();
        }
    }

    public void ShowMap(RunManager run)
    {
        _run = run;
        RebuildNodeButtons();
        LayoutNodeButtons();
        Visible = true;
        QueueRedraw();
    }

    public void HideOverlay()
    {
        Visible = false;
    }

    private void RebuildNodeButtons()
    {
        foreach (Button btn in _nodeButtons.Values)
        {
            btn.QueueFree();
        }
        _nodeButtons.Clear();

        if (_run == null)
        {
            return;
        }

        foreach (MapNodeInfo node in _run.MapNodes)
        {
            MapNodeInfo captured = node;
            var btn = new Button
            {
                Name = $"MapNode_{node.NodeId}",
                FocusMode = FocusModeEnum.None,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                Flat = true,
                Text = string.Empty,
                Disabled = node.Column != _run.CurrentColumn
            };

            var empty = new StyleBoxEmpty();
            btn.AddThemeStyleboxOverride("normal", empty);
            btn.AddThemeStyleboxOverride("hover", empty);
            btn.AddThemeStyleboxOverride("pressed", empty);
            btn.AddThemeStyleboxOverride("disabled", empty);
            btn.AddThemeStyleboxOverride("focus", empty);

            btn.Pressed += () =>
            {
                HideOverlay();
                NodeSelected?.Invoke(captured);
            };
            AddChild(btn);
            _nodeButtons[node.NodeId] = btn;
        }
    }

    private void LayoutNodeButtons()
    {
        if (_run == null)
        {
            return;
        }

        Vector2 view = Size.X >= 320.0f ? Size : new Vector2(1920.0f, 1080.0f);
        const float nodeW = 246.0f;
        const float nodeH = 122.0f;

        float leftX = view.X * 0.5f - 690.0f;
        float colStep = 345.0f;
        float centerY = view.Y * 0.5f + 26.0f;

        foreach (MapNodeInfo node in _run.MapNodes)
        {
            if (!_nodeButtons.TryGetValue(node.NodeId, out Button? btn))
            {
                continue;
            }

            List<MapNodeInfo> sameCol = _run.GetNodesInColumn(node.Column);
            float yOffset = sameCol.Count == 1 ? 0.0f : (node.Lane == 0 ? -128.0f : 128.0f);
            Vector2 center = new Vector2(leftX + node.Column * colStep, centerY + yOffset);
            btn.Size = new Vector2(nodeW, nodeH);
            btn.Position = center - btn.Size * 0.5f;
        }
    }

    public override void _Draw()
    {
        if (Config == null || _run == null)
        {
            return;
        }

        Vector2 view = Size.X >= 320.0f ? Size : new Vector2(1920.0f, 1080.0f);
        Vector2 center = view * 0.5f;
        Font? font = FontPalette.MainFont;

        Color paper = Config.PaperBackgroundColor;
        Color blue = Config.PenBlueColor;
        Color red = Config.CorrectionRedColor;
        Color ink = Config.InkBlackColor;
        Color pencil = Config.PencilGrayColor;

        // Warm translucent paper overlay (no opaque black background)
        DrawRect(new Rect2(Vector2.Zero, view), new Color(paper.R, paper.G, paper.B, 0.88f), true);

        // Notebook outer border frame
        var frame = new Rect2(center.X - 850.0f, center.Y - 385.0f, 1700.0f, 770.0f);
        DrawRect(frame, new Color(0.990f, 0.978f, 0.950f, 0.95f), true);
        DrawRect(frame, blue, false, 2.8f);
        DrawRect(frame.Grow(-7.0f), new Color(blue.R, blue.G, blue.B, 0.35f), false, 1.2f);

        // Header + Squad Status + Coins + Career Profile
        if (font != null)
        {
            DrawString(font, new Vector2(frame.Position.X + 36.0f, frame.Position.Y + 52.0f), "草稿作戰路線圖 — 選擇下一站節點", HorizontalAlignment.Left, -1.0f, 32, blue);

            string squadLine =
                $"小隊血量：SV-01 {_run.SquadCarriedHp[0]}/{_run.SquadMaxHp[0]}  ·  SV-02 {_run.SquadCarriedHp[1]}/{_run.SquadMaxHp[1]}    ｜    " +
                $"墨水金幣：{_run.Coins} G    ｜    牌庫：{_run.Deck.MasterDeck.Count} 張    ｜    遺物：{_run.Relics.OwnedRelics.Count} 件";
            DrawString(font, new Vector2(frame.Position.X + 36.0f, frame.Position.Y + 88.0f), squadLine, HorizontalAlignment.Left, -1.0f, 16, ink);

            SaveManager.PlayerProfileData prof = _run.Save.Profile;
            string career = $"生涯紀錄：通關 {prof.TotalVictories}/{prof.TotalRunsPlayed} 輪 · Q.E.D. {prof.TotalQedCrits} 次 · 孤島崩塌 {prof.TotalIslandsCollapsed} 次 · 最高單擊 {prof.HighestSingleHitDamage}";
            DrawString(font, new Vector2(frame.End.X - 660.0f, frame.Position.Y + 50.0f), career, HorizontalAlignment.Right, 624.0f, 13, pencil);
        }

        DrawLine(new Vector2(frame.Position.X + 28.0f, frame.Position.Y + 104.0f), new Vector2(frame.End.X - 28.0f, frame.Position.Y + 104.0f), new Color(pencil.R, pencil.G, pencil.B, 0.45f), 1.4f, true);

        // Draw connecting pen lines between adjacent columns
        for (int col = 0; col < RunManager.TotalMapColumns - 1; col++)
        {
            List<MapNodeInfo> fromNodes = _run.GetNodesInColumn(col);
            List<MapNodeInfo> toNodes = _run.GetNodesInColumn(col + 1);
            foreach (MapNodeInfo a in fromNodes)
            {
                if (!_nodeButtons.TryGetValue(a.NodeId, out Button? btnA)) continue;
                Vector2 pA = btnA.Position + new Vector2(btnA.Size.X, btnA.Size.Y * 0.5f);
                foreach (MapNodeInfo b in toNodes)
                {
                    if (!_nodeButtons.TryGetValue(b.NodeId, out Button? btnB)) continue;
                    Vector2 pB = btnB.Position + new Vector2(0.0f, btnB.Size.Y * 0.5f);
                    bool activeEdge = a.Column == _run.CurrentColumn - 1 && b.Column == _run.CurrentColumn;
                    Color lineCol = activeEdge ? red : new Color(pencil.R, pencil.G, pencil.B, 0.52f);
                    DrawLine(pA, pB, lineCol, activeEdge ? 2.6f : 1.6f, true);
                }
            }
        }

        // Draw each map node note card
        float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 4.5f);
        foreach (MapNodeInfo node in _run.MapNodes)
        {
            if (!_nodeButtons.TryGetValue(node.NodeId, out Button? btn)) continue;

            bool isCurrentChoice = node.Column == _run.CurrentColumn;
            bool isPast = node.Column < _run.CurrentColumn;
            bool hovered = isCurrentChoice && btn.IsHovered();

            Color accent = node.Kind switch
            {
                MapNodeKind.BossBattle => red,
                MapNodeKind.EliteBattle => red,
                MapNodeKind.Shop => blue,
                MapNodeKind.RestStation => new Color(0.24f, 0.54f, 0.32f, 1.0f),
                _ => ink
            };

            Rect2 rect = new Rect2(btn.Position + new Vector2(0.0f, hovered ? -5.0f : 0.0f), btn.Size);
            float fillAlpha = isCurrentChoice ? 0.96f : (isPast ? 0.50f : 0.72f);
            DrawRect(rect, new Color(0.995f, 0.986f, 0.960f, fillAlpha), true);

            Color borderCol = isCurrentChoice ? accent : pencil;
            float borderW = isCurrentChoice ? (hovered ? 3.5f : Mathf.Lerp(2.4f, 3.4f, pulse)) : 1.5f;
            DrawRect(rect, borderCol, false, borderW);

            if (isCurrentChoice)
            {
                DrawRect(rect.Grow(-5.0f), new Color(accent.R, accent.G, accent.B, 0.35f + 0.30f * pulse), false, 1.3f);
            }

            if (font == null) continue;

            string kindTag = node.Kind switch
            {
                MapNodeKind.NormalBattle => "⚔ 普通戰",
                MapNodeKind.EliteBattle => "★ 菁英戰",
                MapNodeKind.Shop => "✎ 紅筆商店",
                MapNodeKind.RestStation => "＋ 維修站",
                MapNodeKind.BossBattle => "♛ 期末考 BOSS",
                _ => ""
            };

            DrawString(font, rect.Position + new Vector2(12.0f, 26.0f), $"第 {node.Column + 1} 站 · {kindTag}", HorizontalAlignment.Left, rect.Size.X - 24.0f, 13, isPast ? pencil : accent);
            DrawString(font, rect.Position + new Vector2(12.0f, 58.0f), node.Title, HorizontalAlignment.Left, rect.Size.X - 24.0f, 20, isPast ? pencil : ink);
            DrawString(font, rect.Position + new Vector2(12.0f, 88.0f), node.Subtitle, HorizontalAlignment.Left, rect.Size.X - 24.0f, 12, pencil);

            if (node.Completed)
            {
                DrawString(font, rect.Position + new Vector2(12.0f, 112.0f), "✓ 已通過", HorizontalAlignment.Right, rect.Size.X - 24.0f, 13, red);
            }
            else if (isCurrentChoice)
            {
                DrawString(font, rect.Position + new Vector2(12.0f, 112.0f), "▶ 點擊出發", HorizontalAlignment.Right, rect.Size.X - 24.0f, 13, accent);
            }
        }
    }
}
