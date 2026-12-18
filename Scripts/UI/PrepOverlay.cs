using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Curated Pre-Run Deck Preparation Overlay:
/// Presents a compact 9-card starter pool (pick 5~7 cards) so new runs feel focused while
/// keeping advanced/rare cards exciting to unlock via post-battle rewards and Red-Pen Shops.
/// </summary>
public partial class PrepOverlay : Control
{
    public event Action<List<CardData>>? PrepConfirmed;

    [Export] public GameConfig? Config { get; set; }

    private const int MinDeckSize = 5;
    private const int MaxDeckSize = 7;

    private readonly List<CardData> _catalog = new();
    private readonly HashSet<int> _selectedIndices = new();

    private readonly List<Button> _cardButtons = new();
    private readonly List<Button> _presetButtons = new();
    private Button _deployButton = null!;
    private string _statusNotice = "從基礎整備池挑選 5～7 張起始牌出擊（進階稀有卡將於戰後獎勵與紅筆商店解鎖！）";

    private static readonly string[] PresetLabels =
    {
        "預設均衡 (6張)",
        "平射衝鋒組 (6張)",
        "高拋迫擊組 (6張)"
    };

    public override void _Ready()
    {
        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        BuildFixedButtons();
        Resized += LayoutAllButtons;
    }

    public override void _Process(double delta)
    {
        if (Visible)
        {
            QueueRedraw();
        }
    }

    public void OpenPrep(IReadOnlyList<CardData> starterPool)
    {
        _catalog.Clear();
        foreach (CardData c in starterPool)
        {
            _catalog.Add(c);
        }

        RebuildCardButtons();
        ApplyPreset(0);
        LayoutAllButtons();
        Visible = true;
        QueueRedraw();
    }

    public void HideOverlay()
    {
        Visible = false;
    }

    private void BuildFixedButtons()
    {
        for (int i = 0; i < PresetLabels.Length; i++)
        {
            int pIdx = i;
            _presetButtons.Add(CreateBtn($"PrepPreset_{i}", () => ApplyPreset(pIdx)));
        }

        _deployButton = CreateBtn("PrepDeployButton", OnDeployPressed);
    }

    private void RebuildCardButtons()
    {
        foreach (Button btn in _cardButtons)
        {
            btn.QueueFree();
        }
        _cardButtons.Clear();

        for (int i = 0; i < _catalog.Count; i++)
        {
            int idx = i;
            _cardButtons.Add(CreateBtn($"PrepCard_{i}", () => ToggleCard(idx)));
        }
    }

    private Button CreateBtn(string name, Action onPressed)
    {
        var btn = new Button
        {
            Name = name,
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            Flat = true,
            Text = string.Empty
        };

        var empty = new StyleBoxEmpty();
        btn.AddThemeStyleboxOverride("normal", empty);
        btn.AddThemeStyleboxOverride("hover", empty);
        btn.AddThemeStyleboxOverride("pressed", empty);
        btn.AddThemeStyleboxOverride("disabled", empty);
        btn.AddThemeStyleboxOverride("focus", empty);

        btn.Pressed += onPressed;
        AddChild(btn);
        return btn;
    }

    private void ToggleCard(int index)
    {
        if (index < 0 || index >= _catalog.Count)
        {
            return;
        }

        if (_selectedIndices.Contains(index))
        {
            if (_selectedIndices.Count <= MinDeckSize)
            {
                _statusNotice = $"起始牌庫至少需編入 {MinDeckSize} 張卡牌！";
                return;
            }
            _selectedIndices.Remove(index);
            _statusNotice = $"已移出《{_catalog[index].DisplayName}》（目前 {_selectedIndices.Count}/{MaxDeckSize} 張）";
        }
        else
        {
            if (_selectedIndices.Count >= MaxDeckSize)
            {
                _statusNotice = $"起始牌庫最多編入 {MaxDeckSize} 張卡牌！請先取消其他卡牌。";
                return;
            }
            _selectedIndices.Add(index);
            _statusNotice = $"已編入《{_catalog[index].DisplayName}》（目前 {_selectedIndices.Count}/{MaxDeckSize} 張）";
        }

        QueueRedraw();
    }

    private void ApplyPreset(int presetIndex)
    {
        _selectedIndices.Clear();
        string[] targetIds = presetIndex switch
        {
            1 => new[] { "armor_piercer", "washi_tape_repair", "paper_shield", "ink_smoke_screen", "whiteout_bomb", "draft_redraw" },
            2 => new[] { "protractor", "high_arc_red_pen", "wind_needle", "ink_smoke_screen", "whiteout_bomb", "draft_redraw" },
            _ => new[] { "whiteout_bomb", "protractor", "high_arc_red_pen", "armor_piercer", "washi_tape_repair", "ink_smoke_screen" }
        };

        for (int i = 0; i < _catalog.Count; i++)
        {
            foreach (string id in targetIds)
            {
                if (_catalog[i].CardId == id)
                {
                    _selectedIndices.Add(i);
                    break;
                }
            }
        }

        for (int i = 0; i < _catalog.Count && _selectedIndices.Count < MinDeckSize; i++)
        {
            _selectedIndices.Add(i);
        }

        _statusNotice = $"已套用【{PresetLabels[Mathf.Clamp(presetIndex, 0, PresetLabels.Length - 1)]}】— 進階稀有卡可於過關與紅筆商店取得！";
        QueueRedraw();
    }

    private void OnDeployPressed()
    {
        var chosen = new List<CardData>();
        for (int i = 0; i < _catalog.Count; i++)
        {
            if (_selectedIndices.Contains(i))
            {
                chosen.Add(_catalog[i]);
            }
        }

        HideOverlay();
        PrepConfirmed?.Invoke(chosen);
    }

    private void LayoutAllButtons()
    {
        Vector2 view = Size.X >= 320.0f ? Size : new Vector2(1920.0f, 1080.0f);
        Vector2 center = view * 0.5f;

        const float pW = 178.0f;
        const float pH = 34.0f;
        const float pGap = 18.0f;
        float presetStartX = center.X - (PresetLabels.Length * pW + (PresetLabels.Length - 1) * pGap) * 0.5f;
        float presetY = center.Y - 224.0f;
        for (int i = 0; i < _presetButtons.Count; i++)
        {
            _presetButtons[i].Position = new Vector2(presetStartX + i * (pW + pGap), presetY);
            _presetButtons[i].Size = new Vector2(pW, pH);
        }

        // Clean 3x3 Starter Pool grid
        const int cols = 3;
        const float cardW = 300.0f;
        const float cardH = 114.0f;
        const float gapX = 22.0f;
        const float gapY = 16.0f;
        float gridW = cols * cardW + (cols - 1) * gapX;
        float startX = center.X - gridW * 0.5f;
        float startY = center.Y - 170.0f;

        for (int i = 0; i < _cardButtons.Count; i++)
        {
            int col = i % cols;
            int row = i / cols;
            _cardButtons[i].Position = new Vector2(startX + col * (cardW + gapX), startY + row * (cardH + gapY));
            _cardButtons[i].Size = new Vector2(cardW, cardH);
        }

        _deployButton.Position = new Vector2(center.X - 200.0f, center.Y + 236.0f);
        _deployButton.Size = new Vector2(400.0f, 62.0f);
    }

    public override void _Draw()
    {
        if (Config == null)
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

        DrawRect(new Rect2(Vector2.Zero, view), new Color(paper.R, paper.G, paper.B, 0.90f), true);

        var frame = new Rect2(center.X - 520.0f, center.Y - 348.0f, 1040.0f, 676.0f);
        DrawRect(frame, new Color(0.992f, 0.980f, 0.952f, 0.97f), true);
        DrawRect(frame, blue, false, 3.0f);
        DrawRect(frame.Grow(-8.0f), new Color(blue.R, blue.G, blue.B, 0.34f), false, 1.2f);

        if (font != null)
        {
            DrawString(font, new Vector2(frame.Position.X + 32.0f, frame.Position.Y + 46.0f), "出擊前整備 — 編組起始牌組", HorizontalAlignment.Left, -1.0f, 30, blue);
            DrawString(font, new Vector2(frame.End.X - 310.0f, frame.Position.Y + 46.0f), $"已選卡牌：{_selectedIndices.Count} / {MaxDeckSize}（最少 {MinDeckSize} 張）", HorizontalAlignment.Right, 278.0f, 18, red);

            const string squadBrief = "SV-01 矮胖虎 [-12°~52° 平射衝鋒]  ＋  SV-02 迫擊車 [28°~84° 高拋迫擊]  ｜  支援新卡《墨霧煙幕彈》已納入基礎整備池";
            DrawString(font, new Vector2(frame.Position.X + 32.0f, frame.Position.Y + 78.0f), squadBrief, HorizontalAlignment.Left, frame.Size.X - 64.0f, 13, ink);
            DrawString(font, new Vector2(frame.Position.X + 32.0f, frame.Position.Y + 102.0f), _statusNotice, HorizontalAlignment.Left, frame.Size.X - 64.0f, 13, red);
        }

        for (int i = 0; i < _presetButtons.Count; i++)
        {
            Button pb = _presetButtons[i];
            Rect2 r = new Rect2(pb.Position, pb.Size);
            bool hover = pb.IsHovered();
            DrawRect(r, new Color(blue.R, blue.G, blue.B, hover ? 0.16f : 0.06f), true);
            DrawRect(r, hover ? blue : pencil, false, hover ? 2.0f : 1.3f);
            if (font != null)
            {
                DrawString(font, r.Position + new Vector2(0.0f, 23.0f), PresetLabels[i], HorizontalAlignment.Center, r.Size.X, 14, hover ? blue : ink);
            }
        }

        for (int i = 0; i < _cardButtons.Count && i < _catalog.Count; i++)
        {
            CardData card = _catalog[i];
            Button btn = _cardButtons[i];
            bool selected = _selectedIndices.Contains(i);
            bool hover = btn.IsHovered();

            Rect2 r = new Rect2(btn.Position + new Vector2(0.0f, selected ? -3.0f : (hover ? -2.0f : 0.0f)), btn.Size);
            DrawRect(r, new Color(0.996f, 0.990f, 0.968f, selected ? 0.98f : 0.62f), true);
            DrawRect(r, selected ? red : (hover ? blue : pencil), false, selected ? 2.8f : 1.4f);
            if (selected)
            {
                DrawRect(r.Grow(-4.0f), new Color(red.R, red.G, red.B, 0.35f), false, 1.1f);
            }

            if (font != null)
            {
                DrawString(font, r.Position + new Vector2(12.0f, 22.0f), card.ShortTag, HorizontalAlignment.Left, -1.0f, 12, pencil);
                DrawString(font, r.Position + new Vector2(190.0f, 22.0f), $"{card.ApCost} AP", HorizontalAlignment.Right, 98.0f, 14, selected ? card.AccentColor : pencil);
                CardIconDrawer.DrawCardIcon(this, card, r.Position + new Vector2(24.0f, 48.0f), 22.0f, selected ? card.AccentColor : pencil, selected ? ink : pencil);
                DrawString(font, r.Position + new Vector2(42.0f, 54.0f), card.DisplayName, HorizontalAlignment.Left, r.Size.X - 54.0f, 17, selected ? card.AccentColor : pencil);
                DrawString(font, r.Position + new Vector2(12.0f, 82.0f), card.Description, HorizontalAlignment.Left, r.Size.X - 24.0f, 12, selected ? ink : pencil);
                DrawString(font, r.Position + new Vector2(12.0f, 104.0f), selected ? "✓ 已編入起始牌" : "點擊加入", HorizontalAlignment.Right, r.Size.X - 24.0f, 12, selected ? red : pencil);
            }
        }

        Rect2 depRect = new Rect2(_deployButton.Position, _deployButton.Size);
        bool depHover = _deployButton.IsHovered();
        DrawRect(depRect, new Color(blue.R, blue.G, blue.B, depHover ? 0.22f : 0.11f), true);
        DrawRect(depRect, blue, false, depHover ? 3.2f : 2.4f);
        if (font != null)
        {
            DrawString(font, depRect.Position + new Vector2(0.0f, 40.0f), $"確認起始牌（{_selectedIndices.Count} 張）並出擊第 1 站 →", HorizontalAlignment.Center, depRect.Size.X, 20, blue);
        }
    }
}
