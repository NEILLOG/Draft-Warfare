using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Combat;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Skeleton Battle HUD upgraded for Alpha M1 Mini-Run:
/// - Permanent Main Cannon ([1]) + up to 4 cycling hand cards ([2]~[5])
/// - Draw/Discard pile counters + toggleable paper Deck Viewer
/// - Owned Drafting-Tool Relics strip & Stage title
/// - Zero opaque black boxes (70%-whitespace draft paper principle).
/// </summary>
public partial class BattleHud : Control
{
    private const int MaxCardSlots = 5; // Slot 0 = Permanent Main Cannon, Slots 1..4 = Hand

    private BattleManager? _battleManager;
    private GameConfig _config = GameConfig.CreateDefault();

    private readonly List<Button> _slotButtons = new();
    private readonly List<Button> _squadButtons = new();
    private Button? _refuelButton;
    private Button? _endTurnButton;
    private Button? _volDownButton;
    private Button? _volUpButton;
    private Button? _muteButton;
    private Button? _deckToggleButton;

    private float _animTime;
    private float _windScrollOffset;
    private string _noticeText = "準備開戰";
    private float _noticeTimer;
    private bool _showDeckPanel;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Resized += LayoutInteractiveButtons;
    }

    public void BindBattleManager(BattleManager manager)
    {
        _battleManager = manager;
        _config = manager.Config ?? GameConfig.CreateDefault();

        _battleManager.TurnStateChanged += (_, _, _, _, _) => RefreshButtons();
        _battleManager.CardStateChanged += RefreshButtons;
        _battleManager.BattleNotice += OnBattleNotice;
        _battleManager.BattleRestarted += () =>
        {
            _showDeckPanel = false;
            _noticeText = "新一輪作戰開始！";
            _noticeTimer = 2.5f;
            RefreshButtons();
        };

        BuildInteractiveButtons();
        LayoutInteractiveButtons();
        RefreshButtons();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _animTime += dt;
        if (_noticeTimer > 0.0f)
        {
            _noticeTimer = Mathf.Max(0.0f, _noticeTimer - dt);
        }

        if (_battleManager != null)
        {
            bool windIgnored = _battleManager.CardResolver.IgnoreWindNextShot && _battleManager.Phase == BattlePhase.PlayerTurn;
            float effectiveWind = windIgnored ? 0.0f : _battleManager.CurrentWind;
            _windScrollOffset += effectiveWind * 52.0f * dt;
        }

        QueueRedraw();
    }

    private void OnBattleNotice(string message)
    {
        _noticeText = message;
        _noticeTimer = 3.2f;
        QueueRedraw();
    }

    private void BuildInteractiveButtons()
    {
        foreach (Button btn in _slotButtons)
        {
            btn.QueueFree();
        }
        _slotButtons.Clear();

        foreach (Button btn in _squadButtons)
        {
            btn.QueueFree();
        }
        _squadButtons.Clear();

        FreeButtonIfValid(ref _refuelButton);
        FreeButtonIfValid(ref _endTurnButton);
        FreeButtonIfValid(ref _volDownButton);
        FreeButtonIfValid(ref _volUpButton);
        FreeButtonIfValid(ref _muteButton);
        FreeButtonIfValid(ref _deckToggleButton);

        if (_battleManager == null)
        {
            return;
        }

        for (int i = 0; i < MaxCardSlots; i++)
        {
            int capturedSlot = i;
            Button btn = CreateTransparentHudButton($"CardSlotButton_{i}", () => _battleManager?.SelectOrUseCardByIndex(capturedSlot));
            _slotButtons.Add(btn);
        }

        for (int i = 0; i < _battleManager.Squad.Count; i++)
        {
            int squadIdx = i;
            _squadButtons.Add(CreateTransparentHudButton($"SquadSwitchButton_{i}", () => _battleManager?.SwitchActiveSquadUnit(squadIdx)));
        }

        _refuelButton = CreateTransparentHudButton("EmergencyRefuelButton", () => _battleManager?.TryEmergencyRefuel());
        _endTurnButton = CreateTransparentHudButton("EndTurnStampButton", () => _battleManager?.EndPlayerTurn());
        _volDownButton = CreateTransparentHudButton("VolDownButton", () => _battleManager?.Audio?.StepMasterVolume(-0.1f));
        _volUpButton = CreateTransparentHudButton("VolUpButton", () => _battleManager?.Audio?.StepMasterVolume(0.1f));
        _muteButton = CreateTransparentHudButton("MuteButton", () => _battleManager?.Audio?.ToggleMute());
        _deckToggleButton = CreateTransparentHudButton("DeckToggleButton", () =>
        {
            _showDeckPanel = !_showDeckPanel;
            QueueRedraw();
        });
    }

    private Button CreateTransparentHudButton(string name, Action onPressed)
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

    private static void FreeButtonIfValid(ref Button? btn)
    {
        if (btn != null && IsInstanceValid(btn))
        {
            btn.QueueFree();
        }
        btn = null;
    }

    private void LayoutInteractiveButtons()
    {
        Vector2 view = Size;
        if (view.X < 320.0f || view.Y < 240.0f)
        {
            view = new Vector2(1920.0f, 1080.0f);
        }

        // Bottom-center: Slot 0 (Main Cannon) + gap + Slots 1..4 (Hand)
        const float cardW = 194.0f;
        const float cardH = 98.0f;
        const float gap = 14.0f;
        const float dividerExtraGap = 18.0f;
        float totalW = MaxCardSlots * cardW + (MaxCardSlots - 1) * gap + dividerExtraGap;
        float startX = (view.X - totalW) * 0.5f + 22.0f;
        float baseY = view.Y - cardH - 24.0f;

        for (int i = 0; i < _slotButtons.Count; i++)
        {
            float extra = i >= 1 ? dividerExtraGap : 0.0f;
            _slotButtons[i].Position = new Vector2(startX + i * (cardW + gap) + extra, baseY);
            _slotButtons[i].Size = new Vector2(cardW, cardH);
        }

        if (_endTurnButton != null && IsInstanceValid(_endTurnButton))
        {
            _endTurnButton.Position = new Vector2(view.X - 182.0f, view.Y - 146.0f);
            _endTurnButton.Size = new Vector2(146.0f, 130.0f);
        }

        if (_deckToggleButton != null && IsInstanceValid(_deckToggleButton))
        {
            _deckToggleButton.Position = new Vector2(284.0f, view.Y - 98.0f);
            _deckToggleButton.Size = new Vector2(150.0f, 54.0f);
        }

        if (_volDownButton != null && _volUpButton != null && _muteButton != null)
        {
            const float vx = 446.0f;
            const float vy = 18.0f;
            _muteButton.Position = new Vector2(vx, vy);
            _muteButton.Size = new Vector2(86.0f, 26.0f);
            _volDownButton.Position = new Vector2(vx + 92.0f, vy);
            _volDownButton.Size = new Vector2(26.0f, 26.0f);
            _volUpButton.Position = new Vector2(vx + 122.0f, vy);
            _volUpButton.Size = new Vector2(26.0f, 26.0f);
        }

        for (int i = 0; i < _squadButtons.Count; i++)
        {
            _squadButtons[i].Position = new Vector2(30.0f + i * 136.0f, 62.0f);
            _squadButtons[i].Size = new Vector2(130.0f, 24.0f);
        }

        if (_refuelButton != null && IsInstanceValid(_refuelButton))
        {
            _refuelButton.Position = new Vector2(306.0f, 62.0f);
            _refuelButton.Size = new Vector2(106.0f, 24.0f);
        }
    }

    private void RefreshButtons()
    {
        if (_battleManager == null)
        {
            return;
        }

        bool isPlayerTurn = _battleManager.Phase == BattlePhase.PlayerTurn;
        IReadOnlyList<CardData> hand = _battleManager.Deck.Hand;

        for (int slot = 0; slot < _slotButtons.Count; slot++)
        {
            CardData? card = GetCardForSlot(slot, hand);
            bool visible = card != null;
            _slotButtons[slot].Visible = visible;
            _slotButtons[slot].Disabled = !visible || !isPlayerTurn ||
                !_battleManager.CardResolver.IsCardAvailable(card!, _battleManager.CurrentAp, out _);
        }

        if (_endTurnButton != null && IsInstanceValid(_endTurnButton))
        {
            _endTurnButton.Disabled = !isPlayerTurn;
        }

        for (int i = 0; i < _squadButtons.Count && i < _battleManager.Squad.Count; i++)
        {
            _squadButtons[i].Disabled = !isPlayerTurn || _battleManager.Squad[i].IsDead;
        }

        if (_refuelButton != null && IsInstanceValid(_refuelButton))
        {
            _refuelButton.Disabled = !isPlayerTurn || _battleManager.CurrentAp < 1;
        }

        QueueRedraw();
    }

    private CardData? GetCardForSlot(int slotIndex, IReadOnlyList<CardData> hand)
    {
        if (_battleManager == null)
        {
            return null;
        }

        if (slotIndex == 0)
        {
            return _battleManager.Deck.PermanentWeapon;
        }

        int handIdx = slotIndex - 1;
        return handIdx >= 0 && handIdx < hand.Count ? hand[handIdx] : null;
    }

    public override void _Draw()
    {
        if (_battleManager == null)
        {
            return;
        }

        Vector2 view = Size;
        if (view.X < 320.0f || view.Y < 240.0f)
        {
            view = new Vector2(1920.0f, 1080.0f);
        }

        DrawAmbientWindStreaks(view);
        DrawTopPlayerStatus();
        DrawTopAudioAndRelics();
        DrawTopWindRuler(view);
        DrawTopEnemySummary(view);
        DrawNoticeRibbon(view);
        DrawBottomLeftApAndDeck(view);
        DrawBottomCenterCardNotes();
        DrawBottomRightEndTurnStamp();

        if (_showDeckPanel)
        {
            DrawDeckInspectorPopup(view);
        }
    }

    private void DrawAmbientWindStreaks(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        bool windIgnored = _battleManager.CardResolver.IgnoreWindNextShot && _battleManager.Phase == BattlePhase.PlayerTurn;
        float wind = windIgnored ? 0.0f : _battleManager.CurrentWind;
        float absWind = Mathf.Abs(wind);
        if (absWind < 0.25f)
        {
            return;
        }

        float norm = Mathf.Clamp(absWind / Mathf.Max(0.5f, _config.WindMax), 0.0f, 1.0f);
        int streakCount = Mathf.Clamp(Mathf.RoundToInt(4 + norm * 10), 4, 14);
        float streakLen = Mathf.Lerp(28.0f, 92.0f, norm);
        float alpha = Mathf.Lerp(0.11f, 0.28f, norm);
        Color streakCol = absWind >= 3.5f
            ? new Color(_config.CorrectionRedColor.R, _config.CorrectionRedColor.G, _config.CorrectionRedColor.B, alpha)
            : new Color(_config.PenBlueColor.R, _config.PenBlueColor.G, _config.PenBlueColor.B, alpha);

        float spanW = view.X + 220.0f;
        for (int i = 0; i < streakCount; i++)
        {
            // Deterministic pseudo-random sky lanes (y = 95..440)
            float seedX = ((i * 389.0f) % spanW);
            float x = Mathf.PosMod(seedX + _windScrollOffset * (0.75f + (i % 3) * 0.22f), spanW) - 110.0f;
            float y = 104.0f + ((i * 73.0f) % 330.0f) + Mathf.Sin(_animTime * 2.1f + i) * 5.0f;
            float dir = wind >= 0.0f ? 1.0f : -1.0f;

            Vector2 start = new Vector2(x, y);
            Vector2 end = new Vector2(x + dir * streakLen, y);
            DrawLine(start, end, streakCol, 1.5f, true);

            // Tiny wind curl arrowhead at leading tip on strong wind
            if (absWind >= 2.5f)
            {
                DrawLine(end, end + new Vector2(-dir * 7.0f, -3.5f), streakCol, 1.3f, true);
            }
        }
    }

    private void DrawTopPlayerStatus()
    {
        if (_battleManager == null)
        {
            return;
        }

        PlayerTankController player = _battleManager.PlayerTank;
        Font? font = FontPalette.MainFont;
        Color blue = _config.PenBlueColor;
        Color ink = _config.InkBlackColor;
        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        const float x = 30.0f;
        const float y = 18.0f;

        // Clean stage + turn header (no redundant SV-01 HP bar — tank already shows HP overhead!)
        string phaseText = _battleManager.Phase switch
        {
            BattlePhase.PlayerTurn => "玩家回合",
            BattlePhase.ProjectileInFlight => "彈道結算中...",
            BattlePhase.EnemyTurn => "敵軍回合...",
            BattlePhase.StageReward => "關卡獎勵批改",
            BattlePhase.BattleEnded => "作戰結束",
            _ => string.Empty
        };

        Color phaseColor = _battleManager.Phase == BattlePhase.EnemyTurn ? red : ink;
        if (font != null)
        {
            DrawString(font, new Vector2(x, y + 18.0f), $"{_battleManager.Run.GetCurrentStageTitle()}   ·   {_battleManager.Run.Coins} G", HorizontalAlignment.Left, -1.0f, 16, blue);
            DrawString(font, new Vector2(x, y + 38.0f), $"第 {_battleManager.TurnNumber} 回合 · {phaseText}", HorizontalAlignment.Left, -1.0f, 13, phaseColor);
        }

        // Intuitive draft-paper grid fuel meter (1 cell = 50px background square!)
        float cellPx = Mathf.Max(10.0f, _config.GridCellSizePx);
        float maxCells = Mathf.Max(1.0f, player.TurnMoveLimitPx / cellPx);
        float remainCells = Mathf.Clamp(player.RemainingTurnMovePx / cellPx, 0.0f, maxCells);
        int totalSegments = Mathf.Clamp(Mathf.RoundToInt(maxCells), 1, 10);

        const float segW = 18.0f;
        const float segH = 8.0f;
        const float segGap = 3.0f;
        float meterX = x + 150.0f;
        float meterY = y + 29.0f;

        for (int i = 0; i < totalSegments; i++)
        {
            var segRect = new Rect2(meterX + i * (segW + segGap), meterY, segW, segH);
            float fillFrac = Mathf.Clamp(remainCells - i, 0.0f, 1.0f);
            if (fillFrac > 0.01f)
            {
                DrawRect(new Rect2(segRect.Position, new Vector2(segW * fillFrac, segH)), new Color(blue.R, blue.G, blue.B, 0.78f), true);
            }
            DrawRect(segRect, fillFrac > 0.01f ? ink : pencil, false, 1.2f);
        }

        if (font != null)
        {
            DrawString(font, new Vector2(meterX + totalSegments * (segW + segGap) + 6.0f, meterY + 8.0f), $"油量 {remainCells:0.0}格", HorizontalAlignment.Left, -1.0f, 11, pencil);
        }

        // Squad switch buttons ([Tab] SV-01 / SV-02) + Emergency Refuel ([G] +加油 1AP)
        for (int i = 0; i < _squadButtons.Count && i < _battleManager.Squad.Count; i++)
        {
            PlayerTankController unit = _battleManager.Squad[i];
            Button btn = _squadButtons[i];
            bool active = i == _battleManager.ActiveSquadIndex && !unit.IsDead;
            Color txtCol = unit.IsDead ? pencil : (active ? blue : ink);
            Color bdrCol = unit.IsDead ? pencil : (active ? blue : pencil);
            string tag = unit.VehicleKind == PlayerVehicleKind.HeavyTiger
                ? (active ? "▶ SV-01平射" : "SV-01平射")
                : (active ? "▶ SV-02高拋" : "SV-02高拋");
            DrawSketchMiniButton(btn, unit.IsDead ? $"✕ {tag}" : $"{tag} {unit.CurrentHp}", txtCol, bdrCol, font);
        }

        if (_refuelButton != null && IsInstanceValid(_refuelButton))
        {
            bool canRefuel = !_refuelButton.Disabled;
            DrawSketchMiniButton(_refuelButton, "[G] +加油 1AP", canRefuel ? red : pencil, canRefuel ? red : pencil, font);
        }

        // Active turn buff ribbon
        if (font != null && _battleManager.Phase == BattlePhase.PlayerTurn)
        {
            var buffs = new List<string>();
            if (_battleManager.CardResolver.ProtractorActiveThisTurn)
            {
                float critX = _battleManager.Relics.GetEffectiveCritMultiplier(_config);
                buffs.Add($"▲ 量角器（紅線下墜 {critX:0.##}x）");
            }
            if (_battleManager.CardResolver.IgnoreWindNextShot)
            {
                buffs.Add("◎ 定風針（下發無風）");
            }
            if (_battleManager.CardResolver.DoubleFireNextShot)
            {
                buffs.Add("×2 雙倍連射");
            }
            if (_battleManager.CardResolver.NextShotDamageBonusRatio > 0.01f)
            {
                buffs.Add($"↑ 小隊標定 (+{Mathf.RoundToInt(_battleManager.CardResolver.NextShotDamageBonusRatio * 100.0f)}%)");
            }
            if (_battleManager.IsRedPenShrinkActive)
            {
                buffs.Add("⚠ 紅筆收圈中 (請往中央推進!)");
            }
            else if (_battleManager.TurnNumber == BattleManager.ShrinkStartTurn - 1)
            {
                buffs.Add("⚠ 下回合啟動紅筆收圈!");
            }

            if (buffs.Count > 0)
            {
                DrawString(font, new Vector2(x, y + 88.0f), string.Join("   ", buffs), HorizontalAlignment.Left, -1.0f, 13, red);
            }
        }
    }

    private void DrawTopAudioAndRelics()
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        Color ink = _config.InkBlackColor;
        Color blue = _config.PenBlueColor;
        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        if (_battleManager.Audio != null && _muteButton != null && _volDownButton != null && _volUpButton != null)
        {
            AudioManager audio = _battleManager.Audio;
            int pct = Mathf.RoundToInt(audio.MasterVolumeLinear * 100.0f);
            bool muted = audio.IsMuted || pct <= 0;
            DrawSketchMiniButton(_muteButton, muted ? "SFX 靜音" : $"SFX {pct}%", muted ? red : blue, ink, font);
            DrawSketchMiniButton(_volDownButton, "-", ink, pencil, font);
            DrawSketchMiniButton(_volUpButton, "+", ink, pencil, font);
        }

        // Owned Drafting-Tool Relics strip right below audio buttons
        IReadOnlyList<RelicData> relics = _battleManager.Relics.OwnedRelics;
        if (font != null && relics.Count > 0)
        {
            float rx = 446.0f;
            const float ry = 50.0f;
            foreach (RelicData relic in relics)
            {
                string tag = $"{relic.IconGlyph} {relic.DisplayName}";
                float pillW = 104.0f;
                var pill = new Rect2(rx, ry, pillW, 24.0f);
                DrawRect(pill, new Color(0.99f, 0.975f, 0.94f, 0.80f), true);
                DrawRect(pill, relic.AccentColor, false, 1.4f);
                DrawString(font, pill.Position + new Vector2(0.0f, 17.0f), tag, HorizontalAlignment.Center, pillW, 11, relic.AccentColor);
                rx += pillW + 8.0f;
            }
        }
    }

    private void DrawSketchMiniButton(Button btn, string label, Color textColor, Color borderColor, Font? font)
    {
        Rect2 rect = new Rect2(btn.Position, btn.Size);
        if (btn.IsHovered())
        {
            DrawRect(rect, new Color(textColor.R, textColor.G, textColor.B, 0.12f), true);
        }
        DrawRect(rect, borderColor, false, 1.4f);

        if (font != null)
        {
            DrawString(font, rect.Position + new Vector2(0.0f, 18.0f), label, HorizontalAlignment.Center, rect.Size.X, 12, textColor);
        }
    }

    private void DrawTopWindRuler(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        Color blue = _config.PenBlueColor;
        Color red = _config.CorrectionRedColor;
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        float centerX = view.X * 0.5f;
        float rulerY = 48.0f;
        float halfW = 180.0f;
        bool windIgnored = _battleManager.CardResolver.IgnoreWindNextShot && _battleManager.Phase == BattlePhase.PlayerTurn;
        float wind = windIgnored ? 0.0f : _battleManager.CurrentWind;
        float maxWind = Mathf.Max(0.5f, _config.WindMax);
        float normWind = Mathf.Clamp(wind / maxWind, -1.0f, 1.0f);

        Color windCol = windIgnored ? pencil : (Mathf.Abs(wind) >= 3.5f ? red : blue);
        if (font != null)
        {
            string label = windIgnored
                ? "WIND  0.0（定風針生效）"
                : $"WIND   {BattleManager.FormatWindText(wind)}";
            DrawString(font, new Vector2(centerX - 180.0f, 32.0f), label, HorizontalAlignment.Center, 360.0f, 19, windCol);
        }

        DrawLine(new Vector2(centerX - halfW, rulerY), new Vector2(centerX + halfW, rulerY), ink, 2.0f, true);

        const int ticks = 20;
        for (int i = 0; i <= ticks; i++)
        {
            float t = i / (float)ticks;
            float tx = Mathf.Lerp(centerX - halfW, centerX + halfW, t);
            bool isCenter = i == 10;
            bool isMajor = i % 2 == 0;
            float tickH = isCenter ? 12.0f : (isMajor ? 8.0f : 4.5f);
            DrawLine(new Vector2(tx, rulerY - tickH * 0.5f), new Vector2(tx, rulerY + tickH * 0.5f), isCenter ? ink : pencil, isCenter ? 2.2f : 1.2f, true);
        }

        if (!Mathf.IsZeroApprox(normWind))
        {
            float tipX = centerX + normWind * halfW;
            DrawLine(new Vector2(centerX, rulerY), new Vector2(tipX, rulerY), windCol, 4.5f, true);

            float dir = normWind > 0.0f ? 1.0f : -1.0f;
            Vector2[] arrow =
            {
                new(tipX + dir * 7.0f, rulerY),
                new(tipX - dir * 5.0f, rulerY - 6.0f),
                new(tipX - dir * 5.0f, rulerY + 6.0f)
            };
            DrawColoredPolygon(arrow, windCol);
        }
        else
        {
            DrawCircle(new Vector2(centerX, rulerY), 4.0f, windCol);
        }
    }

    private void DrawTopEnemySummary(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        if (font == null)
        {
            return;
        }

        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        float xRight = view.X - 30.0f;
        float y = 32.0f;

        foreach (EnemyTankAI enemy in _battleManager.Enemies)
        {
            string line = enemy.IsDead
                ? $"✕ {enemy.UnitName} 已摧毀"
                : $"{enemy.UnitName}  {enemy.CurrentHp}/{enemy.MaxHp}";
            DrawString(font, new Vector2(xRight - 300.0f, y), line, HorizontalAlignment.Right, 300.0f, 15, enemy.IsDead ? pencil : red);
            y += 20.0f;
        }

        DrawString(
            font,
            new Vector2(xRight - 510.0f, y + 6.0f),
            "[E/Enter]結束回合 · [Tab]切車 · [G]加油 · [1]主砲 · [2-5]手牌 · [A/D]移動 · [Space/左鍵]蓄力 · [右鍵/Esc]取消",
            HorizontalAlignment.Right,
            510.0f,
            11,
            pencil);
    }

    private void DrawNoticeRibbon(Vector2 view)
    {
        Font? font = FontPalette.MainFont;
        if (font == null || string.IsNullOrEmpty(_noticeText))
        {
            return;
        }

        float alpha = _noticeTimer > 0.0f ? Mathf.Clamp(_noticeTimer / 0.6f, 0.35f, 1.0f) : 0.72f;
        bool highlight = _noticeText.Contains("Q.E.D.") || _noticeText.Contains("漂亮") || _noticeText.Contains("AP 已歸零") || _noticeText.Contains("BOSS");
        Color col = highlight ? _config.CorrectionRedColor : _config.InkBlackColor;

        DrawString(
            font,
            new Vector2(view.X * 0.5f - 420.0f, 82.0f),
            _noticeText,
            HorizontalAlignment.Center,
            840.0f,
            highlight ? 17 : 14,
            new Color(col.R, col.G, col.B, alpha));
    }

    private void DrawBottomLeftApAndDeck(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        int currentAp = _battleManager.CurrentAp;
        int maxAp = Mathf.Max(_battleManager.CurrentMaxApThisTurn, currentAp);
        CardData? loaded = _battleManager.CardResolver.LoadedAmmoCard;
        int pendingCost = (_battleManager.Phase == BattlePhase.PlayerTurn && loaded != null && currentAp >= loaded.ApCost)
            ? loaded.ApCost
            : 0;

        Color blue = _config.PenBlueColor;
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        const float baseX = 56.0f;
        float centerY = view.Y - 82.0f;
        float spacing = maxAp > 3 ? 46.0f : 52.0f;
        float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 6.5f);

        for (int i = 0; i < maxAp; i++)
        {
            Vector2 center = new Vector2(baseX + i * spacing, centerY);
            bool filled = i < currentAp;
            bool willSpend = filled && i >= (currentAp - pendingCost);
            DrawInkDropShape(center, filled, willSpend, pulse, blue, ink, pencil);
        }

        Font? font = FontPalette.MainFont;
        if (font != null)
        {
            string label = pendingCost > 0
                ? $"AP  {currentAp}/{maxAp}（待發 -{pendingCost}）"
                : $"AP  {currentAp}/{maxAp}";
            DrawString(font, new Vector2(baseX - 20.0f, centerY + 42.0f), label, HorizontalAlignment.Left, -1.0f, 14, blue);
        }

        // Clickable Draw/Discard pile badge
        if (_deckToggleButton != null && IsInstanceValid(_deckToggleButton))
        {
            Rect2 deckRect = new Rect2(_deckToggleButton.Position, _deckToggleButton.Size);
            bool hovered = _deckToggleButton.IsHovered();
            DrawRect(deckRect, new Color(0.985f, 0.972f, 0.938f, _showDeckPanel || hovered ? 0.92f : 0.78f), true);
            DrawRect(deckRect, _showDeckPanel ? blue : ink, false, _showDeckPanel ? 2.4f : 1.5f);
            if (font != null)
            {
                DrawString(font, deckRect.Position + new Vector2(0.0f, 22.0f), $"牌庫 {_battleManager.Deck.DrawPile.Count}  ｜  棄牌 {_battleManager.Deck.DiscardPile.Count}", HorizontalAlignment.Center, deckRect.Size.X, 13, ink);
                DrawString(font, deckRect.Position + new Vector2(0.0f, 42.0f), _showDeckPanel ? "▲ 收合牌庫" : "▼ 檢視牌庫", HorizontalAlignment.Center, deckRect.Size.X, 11, blue);
            }
        }
    }

    private void DrawInkDropShape(
        Vector2 center,
        bool filled,
        bool blinkingPending,
        float pulse,
        Color blue,
        Color ink,
        Color pencil)
    {
        Vector2[] drop =
        {
            center + new Vector2(0.0f, -20.0f),
            center + new Vector2(10.0f, -3.0f),
            center + new Vector2(14.0f, 6.0f),
            center + new Vector2(11.0f, 14.0f),
            center + new Vector2(4.0f, 18.0f),
            center + new Vector2(-4.0f, 18.0f),
            center + new Vector2(-11.0f, 14.0f),
            center + new Vector2(-14.0f, 6.0f),
            center + new Vector2(-10.0f, -3.0f)
        };

        if (filled)
        {
            float fillAlpha = blinkingPending ? Mathf.Lerp(0.32f, 0.92f, pulse) : 0.92f;
            DrawColoredPolygon(drop, new Color(blue.R, blue.G, blue.B, fillAlpha));
            DrawCircle(center + new Vector2(-4.0f, 4.5f), 2.8f, new Color(0.97f, 0.95f, 0.91f, fillAlpha * 0.8f));
        }

        Vector2[] closed = new Vector2[drop.Length + 1];
        for (int i = 0; i < drop.Length; i++)
        {
            closed[i] = drop[i];
        }
        closed[drop.Length] = drop[0];

        DrawPolyline(closed, filled ? ink : pencil, filled ? 2.1f : 1.5f, true);

        if (blinkingPending)
        {
            Color dashCol = new Color(blue.R, blue.G, blue.B, Mathf.Lerp(0.35f, 1.0f, pulse));
            DrawDashedCircle(center + new Vector2(0.0f, 2.0f), 20.5f, 10, dashCol, 2.1f);
        }
    }

    private void DrawBottomCenterCardNotes()
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        IReadOnlyList<CardData> hand = _battleManager.Deck.Hand;
        int loadedHandIndex = _battleManager.CardResolver.LoadedHandIndex;
        bool isPlayerTurn = _battleManager.Phase == BattlePhase.PlayerTurn;

        Color paperFill = new Color(0.985f, 0.970f, 0.935f, 0.88f);
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        // Pencil vertical divider between permanent Main Cannon [1] and cycling Hand [2..5]
        if (_slotButtons.Count >= 2)
        {
            float divX = (_slotButtons[0].Position.X + _slotButtons[0].Size.X + _slotButtons[1].Position.X) * 0.5f;
            float divY = _slotButtons[0].Position.Y;
            DrawLine(new Vector2(divX, divY + 8.0f), new Vector2(divX, divY + 90.0f), new Color(pencil.R, pencil.G, pencil.B, 0.55f), 1.6f, true);
        }

        for (int slot = 0; slot < _slotButtons.Count; slot++)
        {
            CardData? card = GetCardForSlot(slot, hand);
            Button btn = _slotButtons[slot];
            if (card == null)
            {
                // Empty hand slot outline
                if (slot >= 1)
                {
                    Rect2 emptyRect = new Rect2(btn.Position, btn.Size);
                    DrawRect(emptyRect, new Color(pencil.R, pencil.G, pencil.B, 0.25f), false, 1.2f);
                }
                continue;
            }

            bool isSelectedAmmo = (slot == 0 && loadedHandIndex == -1) || (slot >= 1 && loadedHandIndex == slot - 1);
            bool isAvailable = isPlayerTurn && _battleManager.CardResolver.IsCardAvailable(card, _battleManager.CurrentAp, out _);
            bool isHovered = btn.IsHovered() && isAvailable;

            float liftY = isSelectedAmmo ? -11.0f : (isHovered ? -5.0f : 0.0f);
            Rect2 rect = new Rect2(btn.Position + new Vector2(0.0f, liftY), btn.Size);

            float cardAlpha = (isAvailable || isSelectedAmmo) ? 1.0f : 0.52f;
            DrawRect(rect, new Color(paperFill.R, paperFill.G, paperFill.B, paperFill.A * cardAlpha), true);

            // Top masking-tape tab (blue pin for permanent Main Cannon, paper tape for hand cards)
            var tapeRect = new Rect2(rect.Position.X + rect.Size.X * 0.5f - 22.0f, rect.Position.Y - 6.0f, 44.0f, 11.0f);
            Color tapeColor = slot == 0
                ? new Color(_config.PenBlueColor.R, _config.PenBlueColor.G, _config.PenBlueColor.B, 0.55f)
                : new Color(0.84f, 0.80f, 0.70f, 0.65f * cardAlpha);
            DrawRect(tapeRect, tapeColor, true);

            Color accent = card.AccentColor;
            Color borderColor = isSelectedAmmo ? accent : (isAvailable ? ink : pencil);
            float borderWidth = isSelectedAmmo ? 3.0f : 1.8f;
            DrawRect(rect, borderColor, false, borderWidth);

            if (isSelectedAmmo)
            {
                DrawRect(rect.Grow(-4.0f), new Color(accent.R, accent.G, accent.B, 0.45f), false, 1.2f);
            }

            if (font == null)
            {
                continue;
            }

            Color titleColor = (isAvailable || isSelectedAmmo) ? accent : pencil;
            Color bodyColor = (isAvailable || isSelectedAmmo) ? ink : pencil;

            DrawString(font, rect.Position + new Vector2(10.0f, 22.0f), $"[{slot + 1}] {card.ShortTag}", HorizontalAlignment.Left, -1.0f, 11, pencil);
            DrawString(font, rect.Position + new Vector2(114.0f, 22.0f), $"{card.ApCost} AP", HorizontalAlignment.Right, 70.0f, 14, titleColor);
            CardIconDrawer.DrawCardIcon(this, card, rect.Position + new Vector2(22.0f, 44.0f), 20.0f, titleColor, ink);
            DrawString(font, rect.Position + new Vector2(36.0f, 50.0f), card.DisplayName, HorizontalAlignment.Left, rect.Size.X - 44.0f, 16, titleColor);

            DrawLine(
                rect.Position + new Vector2(10.0f, 58.0f),
                rect.Position + new Vector2(rect.Size.X - 10.0f, 58.0f),
                new Color(pencil.R, pencil.G, pencil.B, 0.45f),
                1.0f,
                true);

            string footer = isSelectedAmmo ? $"▶ {card.Description}" : card.Description;
            DrawString(font, rect.Position + new Vector2(10.0f, 80.0f), footer, HorizontalAlignment.Left, rect.Size.X - 20.0f, 11, bodyColor);
        }
    }

    private void DrawBottomRightEndTurnStamp()
    {
        if (_battleManager == null || _endTurnButton == null || !IsInstanceValid(_endTurnButton))
        {
            return;
        }

        bool isPlayerTurn = _battleManager.Phase == BattlePhase.PlayerTurn;
        bool shouldPulse = isPlayerTurn && _battleManager.CurrentAp <= 0;
        bool hovered = _endTurnButton.IsHovered() && isPlayerTurn;

        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;
        Color stampCol = isPlayerTurn ? red : pencil;

        Vector2 center = _endTurnButton.Position + _endTurnButton.Size * 0.5f;
        float pulseScale = shouldPulse ? (1.0f + 0.055f * Mathf.Sin(_animTime * 5.5f)) : (hovered ? 1.04f : 1.0f);
        float radius = 55.0f * pulseScale;

        float washAlpha = hovered ? 0.18f : (shouldPulse ? 0.14f : 0.07f);
        DrawCircle(center, radius, new Color(stampCol.R, stampCol.G, stampCol.B, isPlayerTurn ? washAlpha : 0.03f));

        DrawArc(center, radius, 0.0f, Mathf.Tau, 40, stampCol, 3.2f, true);
        DrawArc(center, radius - 6.0f, 0.0f, Mathf.Tau, 36, new Color(stampCol.R, stampCol.G, stampCol.B, 0.72f), 1.4f, true);

        Font? font = FontPalette.MainFont;
        if (font != null)
        {
            DrawString(font, center + new Vector2(-50.0f, 3.0f), "結束回合", HorizontalAlignment.Center, 100.0f, 19, stampCol);
            DrawString(font, center + new Vector2(-50.0f, 23.0f), shouldPulse ? "[E] AP歸零!" : "[E / Enter]", HorizontalAlignment.Center, 100.0f, 11, stampCol);
        }
    }

    private void DrawDeckInspectorPopup(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        if (font == null)
        {
            return;
        }

        Color blue = _config.PenBlueColor;
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        var panel = new Rect2(44.0f, view.Y - 410.0f, 420.0f, 286.0f);
        DrawRect(panel, new Color(0.99f, 0.978f, 0.948f, 0.95f), true);
        DrawRect(panel, blue, false, 2.2f);

        DrawString(font, panel.Position + new Vector2(14.0f, 26.0f), $"目前總牌庫（{_battleManager.Deck.MasterDeck.Count} 張）", HorizontalAlignment.Left, -1.0f, 16, blue);
        DrawLine(panel.Position + new Vector2(12.0f, 34.0f), panel.Position + new Vector2(panel.Size.X - 12.0f, 34.0f), new Color(pencil.R, pencil.G, pencil.B, 0.5f), 1.0f, true);

        // Left column: Draw Pile
        DrawString(font, panel.Position + new Vector2(14.0f, 54.0f), $"抽牌堆 ({_battleManager.Deck.DrawPile.Count})", HorizontalAlignment.Left, -1.0f, 13, ink);
        float ly = panel.Position.Y + 74.0f;
        foreach (CardData c in _battleManager.Deck.DrawPile)
        {
            if (ly > panel.End.Y - 12.0f) break;
            DrawString(font, new Vector2(panel.Position.X + 16.0f, ly), $"• {c.DisplayName} ({c.ApCost}AP)", HorizontalAlignment.Left, 190.0f, 12, c.AccentColor);
            ly += 19.0f;
        }

        // Right column: Discard Pile
        float rightX = panel.Position.X + 216.0f;
        DrawLine(new Vector2(rightX - 10.0f, panel.Position.Y + 42.0f), new Vector2(rightX - 10.0f, panel.End.Y - 12.0f), new Color(pencil.R, pencil.G, pencil.B, 0.4f), 1.0f, true);
        DrawString(font, new Vector2(rightX, panel.Position.Y + 54.0f), $"棄牌堆 ({_battleManager.Deck.DiscardPile.Count})", HorizontalAlignment.Left, -1.0f, 13, pencil);
        float ry = panel.Position.Y + 74.0f;
        foreach (CardData c in _battleManager.Deck.DiscardPile)
        {
            if (ry > panel.End.Y - 12.0f) break;
            DrawString(font, new Vector2(rightX + 2.0f, ry), $"• {c.DisplayName} ({c.ApCost}AP)", HorizontalAlignment.Left, 190.0f, 12, pencil);
            ry += 19.0f;
        }
    }

    private void DrawDashedCircle(Vector2 center, float radius, int dashes, Color color, float width)
    {
        float step = Mathf.Tau / dashes;
        for (int i = 0; i < dashes; i++)
        {
            float start = i * step;
            float end = start + step * 0.55f;
            DrawArc(center, radius, start, end, 4, color, width, true);
        }
    }
}
