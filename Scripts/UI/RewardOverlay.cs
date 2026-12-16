using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Teacher red-pen post-stage reward overlay (A1-05):
/// Pick 1 of 3 cards (or skip) + choose between 1 Drafting-Tool Relic or +30 HP tank repair.
/// Strictly uses translucent draft-paper styling (zero opaque black boxes).
/// </summary>
public partial class RewardOverlay : Control
{
    public event Action<CardData?, RelicData?, int>? RewardConfirmed;

    [Export] public GameConfig? Config { get; set; }

    private const int RepairHealAmount = 30;

    private int _clearedStageNum = 1;
    private int _totalStages = 3;
    private int _playerHp = 100;
    private int _playerMaxHp = 100;

    private readonly List<CardData> _cardChoices = new();
    private RelicData? _relicOffer;

    private int _selectedCardIndex = 0; // -1 = skip card
    private bool _chooseRelic = true;   // false = choose +30 HP repair

    private readonly List<Button> _cardButtons = new();
    private Button _skipCardButton = null!;
    private Button _relicButton = null!;
    private Button _healButton = null!;
    private Button _confirmButton = null!;

    public override void _Ready()
    {
        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        BuildButtons();
        Resized += LayoutButtons;
        LayoutButtons();
    }

    public override void _Process(double delta)
    {
        if (Visible)
        {
            QueueRedraw();
        }
    }

    public void ShowRewards(
        int clearedStageNum,
        int totalStages,
        int playerHp,
        int playerMaxHp,
        IReadOnlyList<CardData> cardChoices,
        RelicData? relicOffer)
    {
        _clearedStageNum = clearedStageNum;
        _totalStages = totalStages;
        _playerHp = playerHp;
        _playerMaxHp = playerMaxHp;

        _cardChoices.Clear();
        foreach (CardData c in cardChoices)
        {
            _cardChoices.Add(c);
        }

        _relicOffer = relicOffer;
        _selectedCardIndex = _cardChoices.Count > 0 ? 0 : -1;
        _chooseRelic = _relicOffer != null;

        _relicButton.Disabled = _relicOffer == null;
        LayoutButtons();
        Visible = true;
        QueueRedraw();
    }

    public void HideOverlay()
    {
        Visible = false;
    }

    private void BuildButtons()
    {
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            Button btn = CreateTransparentButton($"RewardCard_{i}", () =>
            {
                if (idx < _cardChoices.Count)
                {
                    _selectedCardIndex = idx;
                    QueueRedraw();
                }
            });
            _cardButtons.Add(btn);
        }

        _skipCardButton = CreateTransparentButton("SkipCardButton", () =>
        {
            _selectedCardIndex = -1;
            QueueRedraw();
        });

        _relicButton = CreateTransparentButton("RelicOptionButton", () =>
        {
            if (_relicOffer != null)
            {
                _chooseRelic = true;
                QueueRedraw();
            }
        });

        _healButton = CreateTransparentButton("HealOptionButton", () =>
        {
            _chooseRelic = false;
            QueueRedraw();
        });

        _confirmButton = CreateTransparentButton("ConfirmRewardButton", ConfirmAndAdvance);
    }

    private Button CreateTransparentButton(string name, Action onPressed)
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

    private void LayoutButtons()
    {
        Vector2 view = Size;
        if (view.X < 320.0f || view.Y < 240.0f)
        {
            view = new Vector2(1920.0f, 1080.0f);
        }

        Vector2 center = view * 0.5f;

        // 3 card choice buttons
        const float cardW = 250.0f;
        const float cardH = 148.0f;
        const float cardGap = 24.0f;
        float totalCardsW = 3 * cardW + 2 * cardGap;
        float cardsStartX = center.X - totalCardsW * 0.5f;
        float cardsY = center.Y - 140.0f;

        for (int i = 0; i < _cardButtons.Count; i++)
        {
            _cardButtons[i].Position = new Vector2(cardsStartX + i * (cardW + cardGap), cardsY);
            _cardButtons[i].Size = new Vector2(cardW, cardH);
        }

        _skipCardButton.Position = new Vector2(center.X + totalCardsW * 0.5f - 118.0f, cardsY - 38.0f);
        _skipCardButton.Size = new Vector2(118.0f, 28.0f);

        // 2 bonus supply buttons (Relic vs Repair)
        const float supplyW = 376.0f;
        const float supplyH = 104.0f;
        const float supplyGap = 28.0f;
        float supplyStartX = center.X - (2 * supplyW + supplyGap) * 0.5f;
        float supplyY = center.Y + 62.0f;

        _relicButton.Position = new Vector2(supplyStartX, supplyY);
        _relicButton.Size = new Vector2(supplyW, supplyH);
        _healButton.Position = new Vector2(supplyStartX + supplyW + supplyGap, supplyY);
        _healButton.Size = new Vector2(supplyW, supplyH);

        // Confirm & proceed button
        _confirmButton.Position = new Vector2(center.X - 180.0f, center.Y + 206.0f);
        _confirmButton.Size = new Vector2(360.0f, 64.0f);
    }

    private void ConfirmAndAdvance()
    {
        CardData? pickedCard = (_selectedCardIndex >= 0 && _selectedCardIndex < _cardChoices.Count)
            ? _cardChoices[_selectedCardIndex]
            : null;
        RelicData? pickedRelic = _chooseRelic ? _relicOffer : null;
        int healAmount = (!_chooseRelic || _relicOffer == null) ? RepairHealAmount : 0;

        HideOverlay();
        RewardConfirmed?.Invoke(pickedCard, pickedRelic, healAmount);
    }

    public override void _Draw()
    {
        if (Config == null)
        {
            return;
        }

        Vector2 view = Size;
        if (view.X < 320.0f || view.Y < 240.0f)
        {
            view = new Vector2(1920.0f, 1080.0f);
        }

        Vector2 center = view * 0.5f;
        Color paper = Config.PaperBackgroundColor;
        Color red = Config.CorrectionRedColor;
        Color blue = Config.PenBlueColor;
        Color ink = Config.InkBlackColor;
        Color pencil = Config.PencilGrayColor;
        Font? font = FontPalette.MainFont;

        // Soft translucent warm paper veil (no black backdrop)
        DrawRect(new Rect2(Vector2.Zero, view), new Color(paper.R, paper.G, paper.B, 0.82f), true);

        // Central graded exam sheet frame
        var frame = new Rect2(center.X - 460.0f, center.Y - 320.0f, 920.0f, 628.0f);
        DrawRect(frame, new Color(0.988f, 0.976f, 0.946f, 0.96f), true);
        DrawRect(frame, red, false, 3.0f);
        DrawRect(frame.Grow(-8.0f), new Color(red.R, red.G, red.B, 0.42f), false, 1.3f);

        // Header + small teacher red checkmark stamp
        Vector2 stampCenter = new Vector2(frame.Position.X + 76.0f, frame.Position.Y + 62.0f);
        DrawArc(stampCenter, 30.0f, 0.0f, Mathf.Tau, 28, red, 2.8f, true);
        DrawPolyline(new[]
        {
            stampCenter + new Vector2(-15.0f, 1.0f),
            stampCenter + new Vector2(-3.0f, 13.0f),
            stampCenter + new Vector2(18.0f, -13.0f)
        }, red, 4.5f, true);

        if (font != null)
        {
            DrawString(font, new Vector2(frame.Position.X + 124.0f, frame.Position.Y + 56.0f), $"第 {_clearedStageNum}/{_totalStages} 關通過！老師紅筆批改獎勵", HorizontalAlignment.Left, -1.0f, 30, red);
            DrawString(font, new Vector2(frame.Position.X + 124.0f, frame.Position.Y + 84.0f), "請挑選 1 張新草稿卡加入牌庫，並選擇 1 項戰備補給後進入下一關：", HorizontalAlignment.Left, -1.0f, 15, ink);
            DrawString(font, new Vector2(_cardButtons[0].Position.X, _cardButtons[0].Position.Y - 14.0f), "一、補充草稿卡（三選一）", HorizontalAlignment.Left, -1.0f, 17, blue);
        }

        // Skip card toggle button
        Rect2 skipRect = new Rect2(_skipCardButton.Position, _skipCardButton.Size);
        bool skipSelected = _selectedCardIndex == -1;
        DrawRect(skipRect, new Color(pencil.R, pencil.G, pencil.B, skipSelected ? 0.22f : (_skipCardButton.IsHovered() ? 0.12f : 0.04f)), true);
        DrawRect(skipRect, skipSelected ? red : pencil, false, skipSelected ? 2.2f : 1.3f);
        if (font != null)
        {
            DrawString(font, skipRect.Position + new Vector2(0.0f, 19.0f), skipSelected ? "✓ 略過加卡" : "略過不加卡", HorizontalAlignment.Center, skipRect.Size.X, 13, skipSelected ? red : pencil);
        }

        // 3 card reward notes
        for (int i = 0; i < _cardButtons.Count && i < _cardChoices.Count; i++)
        {
            CardData card = _cardChoices[i];
            Button btn = _cardButtons[i];
            bool selected = _selectedCardIndex == i;
            bool hovered = btn.IsHovered();

            Rect2 rect = new Rect2(btn.Position + new Vector2(0.0f, selected ? -6.0f : (hovered ? -3.0f : 0.0f)), btn.Size);
            DrawRect(rect, new Color(0.995f, 0.988f, 0.962f, 0.96f), true);
            DrawRect(rect, selected ? red : (hovered ? blue : ink), false, selected ? 3.2f : 1.8f);
            if (selected)
            {
                DrawRect(rect.Grow(-5.0f), new Color(red.R, red.G, red.B, 0.45f), false, 1.2f);
            }

            if (font != null)
            {
                DrawString(font, rect.Position + new Vector2(14.0f, 26.0f), card.ShortTag, HorizontalAlignment.Left, -1.0f, 13, pencil);
                DrawString(font, rect.Position + new Vector2(150.0f, 26.0f), $"{card.ApCost} AP", HorizontalAlignment.Right, 86.0f, 15, card.AccentColor);
                CardIconDrawer.DrawCardIcon(this, card, rect.Position + new Vector2(28.0f, 52.0f), 26.0f, card.AccentColor, ink);
                DrawString(font, rect.Position + new Vector2(48.0f, 60.0f), card.DisplayName, HorizontalAlignment.Left, rect.Size.X - 62.0f, 22, card.AccentColor);
                DrawLine(rect.Position + new Vector2(14.0f, 72.0f), rect.Position + new Vector2(rect.Size.X - 14.0f, 72.0f), new Color(pencil.R, pencil.G, pencil.B, 0.45f), 1.0f, true);
                DrawString(font, rect.Position + new Vector2(14.0f, 102.0f), card.Description, HorizontalAlignment.Left, rect.Size.X - 28.0f, 14, ink);
                if (selected)
                {
                    DrawString(font, rect.Position + new Vector2(14.0f, 134.0f), "✓ 已選入牌庫", HorizontalAlignment.Right, rect.Size.X - 28.0f, 13, red);
                }
            }
        }

        // Section 2: Relic vs Repair
        if (font != null)
        {
            DrawString(font, new Vector2(_relicButton.Position.X, _relicButton.Position.Y - 14.0f), "二、戰備補給（二選一）", HorizontalAlignment.Left, -1.0f, 17, blue);
        }

        // Relic option box
        Rect2 relicRect = new Rect2(_relicButton.Position, _relicButton.Size);
        bool relicSel = _chooseRelic && _relicOffer != null;
        DrawRect(relicRect, new Color(0.995f, 0.988f, 0.962f, _relicOffer != null ? 0.96f : 0.45f), true);
        DrawRect(relicRect, relicSel ? red : (_relicOffer != null ? ink : pencil), false, relicSel ? 3.0f : 1.6f);
        if (font != null)
        {
            if (_relicOffer != null)
            {
                DrawString(font, relicRect.Position + new Vector2(16.0f, 32.0f), $"{_relicOffer.IconGlyph}  製圖遺物：{_relicOffer.DisplayName}", HorizontalAlignment.Left, relicRect.Size.X - 32.0f, 19, _relicOffer.AccentColor);
                DrawString(font, relicRect.Position + new Vector2(16.0f, 62.0f), _relicOffer.Description, HorizontalAlignment.Left, relicRect.Size.X - 32.0f, 14, ink);
                if (relicSel)
                {
                    DrawString(font, relicRect.Position + new Vector2(16.0f, 90.0f), "✓ 已選擇遺物", HorizontalAlignment.Right, relicRect.Size.X - 32.0f, 13, red);
                }
            }
            else
            {
                DrawString(font, relicRect.Position + new Vector2(16.0f, 56.0f), "已集滿全部製圖工具遺物", HorizontalAlignment.Center, relicRect.Size.X - 32.0f, 16, pencil);
            }
        }

        // Repair option box
        Rect2 healRect = new Rect2(_healButton.Position, _healButton.Size);
        bool healSel = !_chooseRelic || _relicOffer == null;
        int healedHp = Mathf.Min(_playerMaxHp, _playerHp + RepairHealAmount);
        DrawRect(healRect, new Color(0.995f, 0.988f, 0.962f, 0.96f), true);
        DrawRect(healRect, healSel ? red : ink, false, healSel ? 3.0f : 1.6f);
        if (font != null)
        {
            DrawString(font, healRect.Position + new Vector2(16.0f, 32.0f), $"＋ 緊急修補車體（+{RepairHealAmount} HP）", HorizontalAlignment.Left, healRect.Size.X - 32.0f, 19, blue);
            DrawString(font, healRect.Position + new Vector2(16.0f, 62.0f), $"SV-01 血量：{_playerHp} → {healedHp} / {_playerMaxHp}", HorizontalAlignment.Left, healRect.Size.X - 32.0f, 14, ink);
            if (healSel)
            {
                DrawString(font, healRect.Position + new Vector2(16.0f, 90.0f), "✓ 已選擇修補", HorizontalAlignment.Right, healRect.Size.X - 32.0f, 13, red);
            }
        }

        // Confirm button
        Rect2 confirmRect = new Rect2(_confirmButton.Position, _confirmButton.Size);
        bool confirmHover = _confirmButton.IsHovered();
        DrawRect(confirmRect, new Color(blue.R, blue.G, blue.B, confirmHover ? 0.20f : 0.10f), true);
        DrawRect(confirmRect, blue, false, confirmHover ? 3.2f : 2.4f);
        if (font != null)
        {
            string nextLabel = _clearedStageNum + 1 == _totalStages
                ? $"領取並挑戰最終 BOSS（第 {_clearedStageNum + 1}/{_totalStages} 關）→"
                : $"領取並前往第 {_clearedStageNum + 1}/{_totalStages} 關 →";
            DrawString(font, confirmRect.Position + new Vector2(0.0f, 40.0f), nextLabel, HorizontalAlignment.Center, confirmRect.Size.X, 19, blue);
        }
    }
}
