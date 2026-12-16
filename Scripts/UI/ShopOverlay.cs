using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Red-Pen Grading Shop & Free Rest Station overlay (B2 / B3).
/// Supports buying cards, buying relics, red-pen upgrading (+) any deck card,
/// whiteout removing a deck card, and repairing squad HP — all in translucent draft-paper style.
/// </summary>
public partial class ShopOverlay : Control
{
    public event Action? StationFinished;

    [Export] public GameConfig? Config { get; set; }

    private const int RelicPrice = 95;
    private const int UpgradePrice = 50;
    private const int RemovePrice = 40;
    private const int RepairPrice = 35;

    private RunManager? _run;
    private bool _isFreeRestStation;
    private bool _restActionUsed;
    private string _statusMessage = string.Empty;

    private readonly List<CardData> _shopCards = new();
    private readonly bool[] _shopCardSold = new bool[3];
    private RelicData? _shopRelic;
    private bool _shopRelicSold;
    private int _selectedDeckIndex;

    private readonly List<Button> _buyCardButtons = new();
    private Button _buyRelicButton = null!;
    private Button _deckPrevButton = null!;
    private Button _deckNextButton = null!;
    private Button _upgradeCardButton = null!;
    private Button _removeCardButton = null!;
    private Button _repairSquadButton = null!;
    private Button _leaveButton = null!;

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

    public void OpenShop(RunManager run, bool isFreeRestStation)
    {
        _run = run;
        _isFreeRestStation = isFreeRestStation;
        _restActionUsed = false;
        _selectedDeckIndex = 0;

        _shopCards.Clear();
        Array.Clear(_shopCardSold, 0, _shopCardSold.Length);
        _shopRelic = null;
        _shopRelicSold = false;

        if (!isFreeRestStation)
        {
            _shopCards.AddRange(run.RollCardRewardChoices(3));
            _shopRelic = run.RollUnownedRelicOffer();
            _statusMessage = "歡迎來到紅筆批改商店！可自由購買新卡、遺物、強化或精簡牌組。";
        }
        else
        {
            _statusMessage = "草稿維修站：免費任選 1 項補給（全隊修補 +40 HP 或 免費紅筆強化 1 張卡）！";
        }

        RefreshButtonStates();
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
            _buyCardButtons.Add(CreateBtn($"ShopBuyCard_{i}", () => OnBuyCard(idx)));
        }

        _buyRelicButton = CreateBtn("ShopBuyRelic", OnBuyRelic);
        _deckPrevButton = CreateBtn("ShopDeckPrev", () => CycleDeckSelection(-1));
        _deckNextButton = CreateBtn("ShopDeckNext", () => CycleDeckSelection(1));
        _upgradeCardButton = CreateBtn("ShopUpgradeCard", OnUpgradeSelectedCard);
        _removeCardButton = CreateBtn("ShopRemoveCard", OnRemoveSelectedCard);
        _repairSquadButton = CreateBtn("ShopRepairSquad", OnRepairSquad);
        _leaveButton = CreateBtn("ShopLeaveButton", () =>
        {
            HideOverlay();
            StationFinished?.Invoke();
        });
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

    private void LayoutButtons()
    {
        Vector2 view = Size.X >= 320.0f ? Size : new Vector2(1920.0f, 1080.0f);
        Vector2 center = view * 0.5f;

        // Top row: 3 Shop Cards + 1 Relic (hidden in Rest Station mode)
        const float cardW = 228.0f;
        const float cardH = 142.0f;
        const float gap = 20.0f;
        float rowStartX = center.X - 492.0f;
        float topRowY = center.Y - 196.0f;

        for (int i = 0; i < _buyCardButtons.Count; i++)
        {
            _buyCardButtons[i].Position = new Vector2(rowStartX + i * (cardW + gap), topRowY);
            _buyCardButtons[i].Size = new Vector2(cardW, cardH);
        }

        _buyRelicButton.Position = new Vector2(rowStartX + 3 * (cardW + gap), topRowY);
        _buyRelicButton.Size = new Vector2(240.0f, cardH);

        // Middle row: Deck selector + Upgrade / Remove / Repair services
        float serviceY = _isFreeRestStation ? center.Y - 96.0f : center.Y + 12.0f;
        _deckPrevButton.Position = new Vector2(center.X - 492.0f, serviceY + 34.0f);
        _deckPrevButton.Size = new Vector2(44.0f, 52.0f);
        _deckNextButton.Position = new Vector2(center.X - 182.0f, serviceY + 34.0f);
        _deckNextButton.Size = new Vector2(44.0f, 52.0f);

        _upgradeCardButton.Position = new Vector2(center.X - 114.0f, serviceY + 18.0f);
        _upgradeCardButton.Size = new Vector2(196.0f, 84.0f);

        _removeCardButton.Position = new Vector2(center.X + 98.0f, serviceY + 18.0f);
        _removeCardButton.Size = new Vector2(182.0f, 84.0f);

        _repairSquadButton.Position = new Vector2(center.X + 296.0f, serviceY + 18.0f);
        _repairSquadButton.Size = new Vector2(196.0f, 84.0f);

        // Bottom Leave button
        _leaveButton.Position = new Vector2(center.X - 175.0f, center.Y + 226.0f);
        _leaveButton.Size = new Vector2(350.0f, 60.0f);
    }

    private void CycleDeckSelection(int delta)
    {
        if (_run == null || _run.Deck.MasterDeck.Count == 0)
        {
            return;
        }

        int count = _run.Deck.MasterDeck.Count;
        _selectedDeckIndex = (_selectedDeckIndex + delta + count) % count;
        RefreshButtonStates();
        QueueRedraw();
    }

    private void OnBuyCard(int index)
    {
        if (_run == null || _isFreeRestStation || index < 0 || index >= _shopCards.Count || _shopCardSold[index])
        {
            return;
        }

        CardData card = _shopCards[index];
        int price = Mathf.Max(30, card.ShopPrice);
        if (!_run.TrySpendCoins(price))
        {
            _statusMessage = $"金幣不足！（需要 {price} G）";
            return;
        }

        _shopCardSold[index] = true;
        _run.Deck.AddCardToMasterDeck(card);
        _statusMessage = $"已購入《{card.DisplayName}》加入牌庫！";
        RefreshButtonStates();
    }

    private void OnBuyRelic()
    {
        if (_run == null || _isFreeRestStation || _shopRelic == null || _shopRelicSold)
        {
            return;
        }

        if (!_run.TrySpendCoins(RelicPrice))
        {
            _statusMessage = $"金幣不足！（需要 {RelicPrice} G）";
            return;
        }

        _shopRelicSold = true;
        _run.Relics.AddRelic(_shopRelic);
        _statusMessage = $"已購入製圖工具遺物《{_shopRelic.DisplayName}》！";
        RefreshButtonStates();
    }

    private void OnUpgradeSelectedCard()
    {
        if (_run == null || _run.Deck.MasterDeck.Count == 0)
        {
            return;
        }

        _selectedDeckIndex = Mathf.Clamp(_selectedDeckIndex, 0, _run.Deck.MasterDeck.Count - 1);
        CardData current = _run.Deck.MasterDeck[_selectedDeckIndex];
        if (current.IsUpgraded)
        {
            _statusMessage = $"《{current.DisplayName}》已經是強化版了！請切換其他卡牌。";
            return;
        }

        if (_isFreeRestStation)
        {
            if (_restActionUsed)
            {
                _statusMessage = "本維修站免費額度已用完，請點擊下方返回路線圖！";
                return;
            }
            _restActionUsed = true;
        }
        else if (!_run.TrySpendCoins(UpgradePrice))
        {
            _statusMessage = $"金幣不足！（強化需要 {UpgradePrice} G）";
            return;
        }

        _run.Deck.UpgradeMasterCardAt(_selectedDeckIndex);
        _statusMessage = $"紅筆批改完成！《{current.DisplayName}》已強化為《{_run.Deck.MasterDeck[_selectedDeckIndex].DisplayName}》！";
        RefreshButtonStates();
    }

    private void OnRemoveSelectedCard()
    {
        if (_run == null || _isFreeRestStation || _run.Deck.MasterDeck.Count <= 3)
        {
            _statusMessage = "牌庫至少須保留 3 張卡！";
            return;
        }

        _selectedDeckIndex = Mathf.Clamp(_selectedDeckIndex, 0, _run.Deck.MasterDeck.Count - 1);
        CardData target = _run.Deck.MasterDeck[_selectedDeckIndex];

        if (!_run.TrySpendCoins(RemovePrice))
        {
            _statusMessage = $"金幣不足！（刪牌需要 {RemovePrice} G）";
            return;
        }

        _run.Deck.RemoveMasterCardAt(_selectedDeckIndex);
        _selectedDeckIndex = Mathf.Clamp(_selectedDeckIndex, 0, Mathf.Max(0, _run.Deck.MasterDeck.Count - 1));
        _statusMessage = $"已用立可白從牌庫移除《{target.DisplayName}》！";
        RefreshButtonStates();
    }

    private void OnRepairSquad()
    {
        if (_run == null)
        {
            return;
        }

        int healAmt = _isFreeRestStation ? 40 : 35;
        if (_isFreeRestStation)
        {
            if (_restActionUsed)
            {
                _statusMessage = "本維修站免費額度已用完，請點擊下方返回路線圖！";
                return;
            }
            _restActionUsed = true;
        }
        else if (!_run.TrySpendCoins(RepairPrice))
        {
            _statusMessage = $"金幣不足！（全隊修復需要 {RepairPrice} G）";
            return;
        }

        _run.HealLivingSquad(healAmt);
        _statusMessage = $"全隊存活戰車已修復 +{healAmt} HP！";
        RefreshButtonStates();
    }

    private void RefreshButtonStates()
    {
        bool showShopGoods = !_isFreeRestStation;
        for (int i = 0; i < _buyCardButtons.Count; i++)
        {
            _buyCardButtons[i].Visible = showShopGoods && i < _shopCards.Count;
            _buyCardButtons[i].Disabled = !showShopGoods || i >= _shopCards.Count || _shopCardSold[i];
        }

        _buyRelicButton.Visible = showShopGoods;
        _buyRelicButton.Disabled = !showShopGoods || _shopRelic == null || _shopRelicSold;
        _removeCardButton.Visible = showShopGoods;
        _removeCardButton.Disabled = !showShopGoods;

        if (_isFreeRestStation)
        {
            _upgradeCardButton.Disabled = _restActionUsed;
            _repairSquadButton.Disabled = _restActionUsed;
        }
        else
        {
            _upgradeCardButton.Disabled = false;
            _repairSquadButton.Disabled = false;
        }

        QueueRedraw();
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

        DrawRect(new Rect2(Vector2.Zero, view), new Color(paper.R, paper.G, paper.B, 0.86f), true);

        var frame = new Rect2(center.X - 536.0f, center.Y - 320.0f, 1072.0f, 640.0f);
        DrawRect(frame, new Color(0.990f, 0.978f, 0.950f, 0.96f), true);
        DrawRect(frame, _isFreeRestStation ? blue : red, false, 3.0f);
        DrawRect(frame.Grow(-8.0f), new Color((_isFreeRestStation ? blue : red).R, (_isFreeRestStation ? blue : red).G, (_isFreeRestStation ? blue : red).B, 0.35f), false, 1.2f);

        if (font != null)
        {
            string title = _isFreeRestStation ? "草稿維修站 — 免費戰備整備" : "紅筆批改商店 — 牌組強化與補給";
            DrawString(font, new Vector2(frame.Position.X + 36.0f, frame.Position.Y + 48.0f), title, HorizontalAlignment.Left, -1.0f, 28, _isFreeRestStation ? blue : red);

            string stats = $"墨水金幣：{_run.Coins} G    ｜    SV-01：{_run.SquadCarriedHp[0]}/{_run.SquadMaxHp[0]}  ·  SV-02：{_run.SquadCarriedHp[1]}/{_run.SquadMaxHp[1]}    ｜    牌庫：{_run.Deck.MasterDeck.Count} 張";
            DrawString(font, new Vector2(frame.Position.X + 36.0f, frame.Position.Y + 78.0f), stats, HorizontalAlignment.Left, -1.0f, 15, ink);
            DrawString(font, new Vector2(frame.Position.X + 36.0f, frame.Position.Y + 104.0f), _statusMessage, HorizontalAlignment.Left, frame.Size.X - 72.0f, 14, red);
        }

        // Shop merchandise row
        if (!_isFreeRestStation)
        {
            for (int i = 0; i < _buyCardButtons.Count && i < _shopCards.Count; i++)
            {
                CardData card = _shopCards[i];
                Button btn = _buyCardButtons[i];
                bool sold = _shopCardSold[i];
                bool hovered = !sold && btn.IsHovered();
                Rect2 r = new Rect2(btn.Position + new Vector2(0.0f, hovered ? -4.0f : 0.0f), btn.Size);

                DrawRect(r, new Color(0.995f, 0.988f, 0.964f, sold ? 0.42f : 0.96f), true);
                DrawRect(r, sold ? pencil : (hovered ? red : ink), false, hovered ? 2.8f : 1.7f);

                if (font != null)
                {
                    DrawString(font, r.Position + new Vector2(12.0f, 24.0f), card.ShortTag, HorizontalAlignment.Left, -1.0f, 12, pencil);
                    DrawString(font, r.Position + new Vector2(126.0f, 24.0f), $"{card.ApCost} AP", HorizontalAlignment.Right, 90.0f, 14, sold ? pencil : card.AccentColor);
                    CardIconDrawer.DrawCardIcon(this, card, r.Position + new Vector2(24.0f, 50.0f), 22.0f, sold ? pencil : card.AccentColor, sold ? pencil : ink);
                    DrawString(font, r.Position + new Vector2(40.0f, 56.0f), card.DisplayName, HorizontalAlignment.Left, r.Size.X - 50.0f, 18, sold ? pencil : card.AccentColor);
                    DrawString(font, r.Position + new Vector2(12.0f, 90.0f), card.Description, HorizontalAlignment.Left, r.Size.X - 24.0f, 12, sold ? pencil : ink);
                    DrawString(font, r.Position + new Vector2(12.0f, 126.0f), sold ? "✕ 已售出" : $"購買：{Mathf.Max(30, card.ShopPrice)} G", HorizontalAlignment.Right, r.Size.X - 24.0f, 14, sold ? pencil : red);
                }
            }

            // Relic box
            Rect2 rr = new Rect2(_buyRelicButton.Position, _buyRelicButton.Size);
            bool relicSold = _shopRelic == null || _shopRelicSold;
            bool rHover = !relicSold && _buyRelicButton.IsHovered();
            DrawRect(rr, new Color(0.995f, 0.988f, 0.964f, relicSold ? 0.42f : 0.96f), true);
            DrawRect(rr, relicSold ? pencil : (rHover ? red : blue), false, rHover ? 2.8f : 2.0f);
            if (font != null)
            {
                if (_shopRelic != null)
                {
                    DrawString(font, rr.Position + new Vector2(12.0f, 26.0f), "製圖工具遺物", HorizontalAlignment.Left, -1.0f, 12, pencil);
                    DrawString(font, rr.Position + new Vector2(12.0f, 58.0f), $"{_shopRelic.IconGlyph} {_shopRelic.DisplayName}", HorizontalAlignment.Left, rr.Size.X - 24.0f, 18, relicSold ? pencil : _shopRelic.AccentColor);
                    DrawString(font, rr.Position + new Vector2(12.0f, 92.0f), _shopRelic.Description, HorizontalAlignment.Left, rr.Size.X - 24.0f, 12, relicSold ? pencil : ink);
                    DrawString(font, rr.Position + new Vector2(12.0f, 126.0f), relicSold ? "✓ 已取得" : $"購買：{RelicPrice} G", HorizontalAlignment.Right, rr.Size.X - 24.0f, 14, relicSold ? pencil : red);
                }
                else
                {
                    DrawString(font, rr.Position + new Vector2(12.0f, 76.0f), "已集滿全部遺物", HorizontalAlignment.Center, rr.Size.X - 24.0f, 15, pencil);
                }
            }
        }

        // Deck card selector box
        float selX = _deckPrevButton.Position.X + 52.0f;
        float selY = _deckPrevButton.Position.Y - 16.0f;
        var selRect = new Rect2(selX, selY, 250.0f, 84.0f);
        DrawRect(selRect, new Color(0.995f, 0.988f, 0.964f, 0.95f), true);
        DrawRect(selRect, ink, false, 1.8f);

        DrawMiniNavButton(_deckPrevButton, "◀", blue, ink, font);
        DrawMiniNavButton(_deckNextButton, "▶", blue, ink, font);

        if (font != null && _run.Deck.MasterDeck.Count > 0)
        {
            _selectedDeckIndex = Mathf.Clamp(_selectedDeckIndex, 0, _run.Deck.MasterDeck.Count - 1);
            CardData chosen = _run.Deck.MasterDeck[_selectedDeckIndex];
            DrawString(font, new Vector2(selRect.Position.X, selRect.Position.Y - 10.0f), $"挑選牌庫卡牌 ({_selectedDeckIndex + 1}/{_run.Deck.MasterDeck.Count})", HorizontalAlignment.Left, -1.0f, 13, blue);
            CardIconDrawer.DrawCardIcon(this, chosen, selRect.Position + new Vector2(24.0f, 32.0f), 22.0f, chosen.AccentColor, ink);
            DrawString(font, selRect.Position + new Vector2(42.0f, 36.0f), $"{chosen.DisplayName} ({chosen.ApCost}AP)", HorizontalAlignment.Left, selRect.Size.X - 50.0f, 16, chosen.AccentColor);
            DrawString(font, selRect.Position + new Vector2(12.0f, 66.0f), chosen.Description, HorizontalAlignment.Left, selRect.Size.X - 24.0f, 12, ink);
        }

        // Service buttons
        DrawServiceButton(_upgradeCardButton, "✎ 紅筆強化 (+)", _isFreeRestStation ? (_restActionUsed ? "已使用" : "免費 1 次") : $"{UpgradePrice} G", red, ink, pencil, font);
        if (!_isFreeRestStation)
        {
            DrawServiceButton(_removeCardButton, "⌫ 立可白刪牌", $"{RemovePrice} G", ink, ink, pencil, font);
        }
        DrawServiceButton(_repairSquadButton, "＋ 全隊修補", _isFreeRestStation ? (_restActionUsed ? "已使用" : "免費 +40 HP") : $"{RepairPrice} G (+35 HP)", blue, ink, pencil, font);

        // Leave button
        Rect2 leaveRect = new Rect2(_leaveButton.Position, _leaveButton.Size);
        bool lHover = _leaveButton.IsHovered();
        DrawRect(leaveRect, new Color(blue.R, blue.G, blue.B, lHover ? 0.20f : 0.10f), true);
        DrawRect(leaveRect, blue, false, lHover ? 3.0f : 2.2f);
        if (font != null)
        {
            DrawString(font, leaveRect.Position + new Vector2(0.0f, 38.0f), "返回路線圖，前往下一站 →", HorizontalAlignment.Center, leaveRect.Size.X, 19, blue);
        }
    }

    private void DrawMiniNavButton(Button btn, string glyph, Color textCol, Color borderCol, Font? font)
    {
        Rect2 r = new Rect2(btn.Position, btn.Size);
        DrawRect(r, new Color(textCol.R, textCol.G, textCol.B, btn.IsHovered() ? 0.16f : 0.06f), true);
        DrawRect(r, borderCol, false, 1.5f);
        if (font != null)
        {
            DrawString(font, r.Position + new Vector2(0.0f, 34.0f), glyph, HorizontalAlignment.Center, r.Size.X, 20, textCol);
        }
    }

    private void DrawServiceButton(Button btn, string title, string sub, Color accent, Color ink, Color pencil, Font? font)
    {
        Rect2 r = new Rect2(btn.Position, btn.Size);
        bool disabled = btn.Disabled;
        bool hovered = !disabled && btn.IsHovered();
        DrawRect(r, new Color(accent.R, accent.G, accent.B, disabled ? 0.03f : (hovered ? 0.18f : 0.08f)), true);
        DrawRect(r, disabled ? pencil : accent, false, hovered ? 2.8f : 1.8f);
        if (font != null)
        {
            DrawString(font, r.Position + new Vector2(0.0f, 34.0f), title, HorizontalAlignment.Center, r.Size.X, 17, disabled ? pencil : accent);
            DrawString(font, r.Position + new Vector2(0.0f, 62.0f), sub, HorizontalAlignment.Center, r.Size.X, 13, disabled ? pencil : ink);
        }
    }
}
