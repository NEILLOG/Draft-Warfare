using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Combat;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Skeleton Battle HUD strictly following the 70%-whitespace draft paper principle:
/// zero opaque black boxes; transparent paper backing with pen-blue (#1D5B9E),
/// correction-red (#C83228), charcoal ink (#1A1715), and 2B pencil gray (#7A7874).
/// </summary>
public partial class BattleHud : Control
{
    private BattleManager? _battleManager;
    private GameConfig _config = GameConfig.CreateDefault();

    private readonly List<Button> _cardButtons = new();
    private Button? _endTurnButton;
    private Button? _volDownButton;
    private Button? _volUpButton;
    private Button? _muteButton;

    private float _animTime;
    private string _noticeText = "準備開戰";
    private float _noticeTimer;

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
            _noticeText = "戰場已重置";
            _noticeTimer = 2.5f;
            RefreshButtons();
        };

        BuildInteractiveButtons();
        LayoutInteractiveButtons();
        RefreshButtons();
    }

    public override void _Process(double delta)
    {
        _animTime += (float)delta;
        if (_noticeTimer > 0.0f)
        {
            _noticeTimer = Mathf.Max(0.0f, _noticeTimer - (float)delta);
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
        foreach (Button btn in _cardButtons)
        {
            btn.QueueFree();
        }
        _cardButtons.Clear();

        if (_endTurnButton != null && IsInstanceValid(_endTurnButton))
        {
            _endTurnButton.QueueFree();
            _endTurnButton = null;
        }

        FreeButtonIfValid(ref _volDownButton);
        FreeButtonIfValid(ref _volUpButton);
        FreeButtonIfValid(ref _muteButton);

        if (_battleManager == null)
        {
            return;
        }

        int cardCount = _battleManager.CardResolver.Deck.Count;
        for (int i = 0; i < cardCount; i++)
        {
            int capturedIndex = i;
            var btn = new Button
            {
                Name = $"CardButton_{i}",
                FocusMode = FocusModeEnum.None,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                Flat = true,
                Text = string.Empty
            };

            ApplyTransparentButtonStyle(btn);
            btn.Pressed += () => _battleManager?.SelectOrUseCardByIndex(capturedIndex);
            AddChild(btn);
            _cardButtons.Add(btn);
        }

        _endTurnButton = new Button
        {
            Name = "EndTurnStampButton",
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            Flat = true,
            Text = string.Empty
        };

        ApplyTransparentButtonStyle(_endTurnButton);
        _endTurnButton.Pressed += () => _battleManager?.EndPlayerTurn();
        AddChild(_endTurnButton);

        // Compact paper-style SFX volume & mute buttons
        _volDownButton = CreateTransparentHudButton("VolDownButton", () => _battleManager?.Audio?.StepMasterVolume(-0.1f));
        _volUpButton = CreateTransparentHudButton("VolUpButton", () => _battleManager?.Audio?.StepMasterVolume(0.1f));
        _muteButton = CreateTransparentHudButton("MuteButton", () => _battleManager?.Audio?.ToggleMute());
    }

    private Button CreateTransparentHudButton(string name, System.Action onPressed)
    {
        var btn = new Button
        {
            Name = name,
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            Flat = true,
            Text = string.Empty
        };
        ApplyTransparentButtonStyle(btn);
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

        int cardCount = _cardButtons.Count;
        const float cardW = 205.0f;
        const float cardH = 98.0f;
        const float gap = 18.0f;
        float totalW = cardCount * cardW + Mathf.Max(0, cardCount - 1) * gap;
        float startX = (view.X - totalW) * 0.5f;
        float baseY = view.Y - cardH - 26.0f;

        for (int i = 0; i < cardCount; i++)
        {
            _cardButtons[i].Position = new Vector2(startX + i * (cardW + gap), baseY);
            _cardButtons[i].Size = new Vector2(cardW, cardH);
        }

        if (_endTurnButton != null && IsInstanceValid(_endTurnButton))
        {
            _endTurnButton.Position = new Vector2(view.X - 188.0f, view.Y - 148.0f);
            _endTurnButton.Size = new Vector2(148.0f, 132.0f);
        }

        if (_volDownButton != null && _volUpButton != null && _muteButton != null)
        {
            const float vx = 388.0f;
            const float vy = 22.0f;
            _muteButton.Position = new Vector2(vx, vy);
            _muteButton.Size = new Vector2(88.0f, 28.0f);
            _volDownButton.Position = new Vector2(vx + 94.0f, vy);
            _volDownButton.Size = new Vector2(28.0f, 28.0f);
            _volUpButton.Position = new Vector2(vx + 126.0f, vy);
            _volUpButton.Size = new Vector2(28.0f, 28.0f);
        }
    }

    private static void ApplyTransparentButtonStyle(Button btn)
    {
        var empty = new StyleBoxEmpty();
        btn.AddThemeStyleboxOverride("normal", empty);
        btn.AddThemeStyleboxOverride("hover", empty);
        btn.AddThemeStyleboxOverride("pressed", empty);
        btn.AddThemeStyleboxOverride("disabled", empty);
        btn.AddThemeStyleboxOverride("focus", empty);
    }

    private void RefreshButtons()
    {
        if (_battleManager == null)
        {
            return;
        }

        bool isPlayerTurn = _battleManager.Phase == BattlePhase.PlayerTurn;
        IReadOnlyList<CardData> deck = _battleManager.CardResolver.Deck;

        for (int i = 0; i < _cardButtons.Count && i < deck.Count; i++)
        {
            CardData card = deck[i];
            bool canPlay = isPlayerTurn && _battleManager.CardResolver.IsCardAvailable(card, _battleManager.CurrentAp, out _);
            _cardButtons[i].Disabled = !canPlay;
        }

        if (_endTurnButton != null && IsInstanceValid(_endTurnButton))
        {
            _endTurnButton.Disabled = !isPlayerTurn;
        }

        QueueRedraw();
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

        DrawTopPlayerStatus();
        DrawTopAudioControls();
        DrawTopWindRuler(view);
        DrawTopEnemySummary(view);
        DrawNoticeRibbon(view);
        DrawBottomLeftApInkDrops(view);
        DrawBottomCenterCardNotes();
        DrawBottomRightEndTurnStamp();
    }

    private void DrawTopPlayerStatus()
    {
        if (_battleManager == null)
        {
            return;
        }

        PlayerTankController player = _battleManager.PlayerTank;
        Font? font = ThemeDB.FallbackFont;
        Color blue = _config.PenBlueColor;
        Color ink = _config.InkBlackColor;
        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        const float x = 32.0f;
        const float y = 18.0f;
        const float barW = 240.0f;
        const float barH = 14.0f;

        if (font != null)
        {
            DrawString(font, new Vector2(x, y + 18.0f), $"SV-01 矮胖虎   {player.CurrentHp}/{player.MaxHp}", HorizontalAlignment.Left, -1.0f, 18, blue);
        }

        float ratio = player.MaxHp > 0 ? Mathf.Clamp((float)player.CurrentHp / player.MaxHp, 0.0f, 1.0f) : 0.0f;
        var barRect = new Rect2(x, y + 26.0f, barW, barH);
        DrawRect(new Rect2(x, y + 26.0f, barW * ratio, barH), new Color(blue.R, blue.G, blue.B, 0.78f), true);
        DrawRect(barRect, ink, false, 2.0f);

        string phaseText = _battleManager.Phase switch
        {
            BattlePhase.PlayerTurn => "玩家回合",
            BattlePhase.ProjectileInFlight => "彈道結算中...",
            BattlePhase.EnemyTurn => "敵軍回合...",
            BattlePhase.BattleEnded => "作戰結束",
            _ => string.Empty
        };

        Color phaseColor = _battleManager.Phase == BattlePhase.EnemyTurn ? red : ink;
        if (font != null)
        {
            string subLine = $"第 {_battleManager.TurnNumber} 回合 · {phaseText}   |   可移動 {Mathf.RoundToInt(player.RemainingTurnMovePx)}px";
            DrawString(font, new Vector2(x, y + 58.0f), subLine, HorizontalAlignment.Left, -1.0f, 13, phaseColor);
        }

        DrawLine(new Vector2(x, y + 66.0f), new Vector2(x + 340.0f, y + 66.0f), new Color(pencil.R, pencil.G, pencil.B, 0.45f), 1.2f, true);

        // Last-shot calibration readout (angle & power) + live aim/charge comparison
        if (font != null)
        {
            string lastStr = player.HasLastShot
                ? $"上次發射：{Mathf.RoundToInt(player.LastShotAngleDeg)}°  /  力道 {Mathf.RoundToInt(player.LastShotPowerRatio * 100.0f)}%"
                : "上次發射：尚未開火";
            string liveStr = player.IsCharging
                ? $"目前：{Mathf.RoundToInt(player.ElevationDeg)}°  /  蓄力 {Mathf.RoundToInt(player.ChargeRatio * 100.0f)}%"
                : $"目前仰角：{Mathf.RoundToInt(player.ElevationDeg)}°";

            DrawString(font, new Vector2(x, y + 86.0f), lastStr, HorizontalAlignment.Left, -1.0f, 14, pencil);
            DrawString(font, new Vector2(x + 218.0f, y + 86.0f), liveStr, HorizontalAlignment.Left, -1.0f, 14, player.ElevationDeg >= _config.HighArcThresholdDeg ? red : blue);

            if (_battleManager.CardResolver.ProtractorActiveThisTurn && _battleManager.Phase == BattlePhase.PlayerTurn)
            {
                DrawString(font, new Vector2(x, y + 106.0f), "▲ 量角器啟用中：砲彈越過最高點（紅線下墜段）命中敵軍觸發 1.5x 暴擊！", HorizontalAlignment.Left, -1.0f, 13, red);
            }
        }
    }

    private void DrawTopAudioControls()
    {
        if (_battleManager?.Audio == null || _muteButton == null || _volDownButton == null || _volUpButton == null)
        {
            return;
        }

        AudioManager audio = _battleManager.Audio;
        Font? font = ThemeDB.FallbackFont;
        Color ink = _config.InkBlackColor;
        Color blue = _config.PenBlueColor;
        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        int pct = Mathf.RoundToInt(audio.MasterVolumeLinear * 100.0f);
        bool muted = audio.IsMuted || pct <= 0;

        DrawSketchMiniButton(_muteButton, muted ? "SFX 靜音" : $"SFX {pct}%", muted ? red : blue, ink, font);
        DrawSketchMiniButton(_volDownButton, "-", ink, pencil, font);
        DrawSketchMiniButton(_volUpButton, "+", ink, pencil, font);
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
            DrawString(font, rect.Position + new Vector2(0.0f, 19.0f), label, HorizontalAlignment.Center, rect.Size.X, 12, textColor);
        }
    }

    private void DrawTopWindRuler(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = ThemeDB.FallbackFont;
        Color blue = _config.PenBlueColor;
        Color red = _config.CorrectionRedColor;
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        float centerX = view.X * 0.5f;
        float rulerY = 48.0f;
        float halfW = 190.0f;
        float wind = _battleManager.CurrentWind;
        float maxWind = Mathf.Max(0.5f, _config.WindMax);
        float normWind = Mathf.Clamp(wind / maxWind, -1.0f, 1.0f);

        Color windCol = Mathf.Abs(wind) >= 3.5f ? red : blue;
        if (font != null)
        {
            DrawString(
                font,
                new Vector2(centerX - 160.0f, 32.0f),
                $"WIND   {BattleManager.FormatWindText(wind)}",
                HorizontalAlignment.Center,
                320.0f,
                20,
                windCol);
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
            DrawCircle(new Vector2(centerX, rulerY), 4.0f, blue);
        }
    }

    private void DrawTopEnemySummary(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = ThemeDB.FallbackFont;
        if (font == null)
        {
            return;
        }

        Color red = _config.CorrectionRedColor;
        Color pencil = _config.PencilGrayColor;

        float xRight = view.X - 32.0f;
        float y = 34.0f;

        foreach (EnemyTankAI enemy in _battleManager.Enemies)
        {
            string line = enemy.IsDead
                ? $"✕ {enemy.UnitName} 已摧毀"
                : $"{enemy.UnitName}  {enemy.CurrentHp}/{enemy.MaxHp}";
            DrawString(font, new Vector2(xRight - 280.0f, y), line, HorizontalAlignment.Right, 280.0f, 15, enemy.IsDead ? pencil : red);
            y += 22.0f;
        }

        DrawString(
            font,
            new Vector2(xRight - 420.0f, y + 6.0f),
            "[1-4] 選牌 · [A/D] 移動 · [W/S/鼠] 瞄準 · [Space/左鍵] 蓄力 · [右鍵/Esc] 取消",
            HorizontalAlignment.Right,
            420.0f,
            11,
            pencil);
    }

    private void DrawNoticeRibbon(Vector2 view)
    {
        Font? font = ThemeDB.FallbackFont;
        if (font == null || string.IsNullOrEmpty(_noticeText))
        {
            return;
        }

        float alpha = _noticeTimer > 0.0f ? Mathf.Clamp(_noticeTimer / 0.6f, 0.35f, 1.0f) : 0.72f;
        bool highlight = _noticeText.Contains("Q.E.D.") || _noticeText.Contains("漂亮") || _noticeText.Contains("AP 已歸零");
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

    private void DrawBottomLeftApInkDrops(Vector2 view)
    {
        if (_battleManager == null)
        {
            return;
        }

        int currentAp = _battleManager.CurrentAp;
        int maxAp = _battleManager.MaxApPerTurn;
        CardData? loaded = _battleManager.CardResolver.LoadedAmmoCard;
        int pendingCost = (_battleManager.Phase == BattlePhase.PlayerTurn && loaded != null && currentAp >= loaded.ApCost)
            ? loaded.ApCost
            : 0;

        Color blue = _config.PenBlueColor;
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        const float baseX = 72.0f;
        float centerY = view.Y - 86.0f;
        const float spacing = 54.0f;
        float pulse = 0.5f + 0.5f * Mathf.Sin(_animTime * 6.5f);

        for (int i = 0; i < maxAp; i++)
        {
            Vector2 center = new Vector2(baseX + i * spacing, centerY);
            bool filled = i < currentAp;
            bool willSpend = filled && i >= (currentAp - pendingCost);

            DrawInkDropShape(center, filled, willSpend, pulse, blue, ink, pencil);
        }

        Font? font = ThemeDB.FallbackFont;
        if (font != null)
        {
            string label = pendingCost > 0
                ? $"AP  {currentAp}/{maxAp}（待發 -{pendingCost}）"
                : $"AP  {currentAp}/{maxAp}";
            DrawString(font, new Vector2(baseX - 24.0f, centerY + 42.0f), label, HorizontalAlignment.Left, -1.0f, 15, blue);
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
            center + new Vector2(0.0f, -22.0f),
            center + new Vector2(11.0f, -4.0f),
            center + new Vector2(15.0f, 6.0f),
            center + new Vector2(12.0f, 15.0f),
            center + new Vector2(5.0f, 20.0f),
            center + new Vector2(-5.0f, 20.0f),
            center + new Vector2(-12.0f, 15.0f),
            center + new Vector2(-15.0f, 6.0f),
            center + new Vector2(-11.0f, -4.0f)
        };

        if (filled)
        {
            float fillAlpha = blinkingPending ? Mathf.Lerp(0.32f, 0.92f, pulse) : 0.92f;
            DrawColoredPolygon(drop, new Color(blue.R, blue.G, blue.B, fillAlpha));
            DrawCircle(center + new Vector2(-4.5f, 5.0f), 3.0f, new Color(0.97f, 0.95f, 0.91f, fillAlpha * 0.8f));
        }

        Vector2[] closed = new Vector2[drop.Length + 1];
        for (int i = 0; i < drop.Length; i++)
        {
            closed[i] = drop[i];
        }
        closed[drop.Length] = drop[0];

        DrawPolyline(closed, filled ? ink : pencil, filled ? 2.2f : 1.6f, true);

        if (blinkingPending)
        {
            Color dashCol = new Color(blue.R, blue.G, blue.B, Mathf.Lerp(0.35f, 1.0f, pulse));
            DrawDashedCircle(center + new Vector2(0.0f, 2.0f), 22.5f, 10, dashCol, 2.2f);
        }
    }

    private void DrawBottomCenterCardNotes()
    {
        if (_battleManager == null)
        {
            return;
        }

        Font? font = ThemeDB.FallbackFont;
        IReadOnlyList<CardData> deck = _battleManager.CardResolver.Deck;
        CardData? loaded = _battleManager.CardResolver.LoadedAmmoCard;
        bool isPlayerTurn = _battleManager.Phase == BattlePhase.PlayerTurn;

        Color paperFill = new Color(0.985f, 0.970f, 0.935f, 0.86f);
        Color ink = _config.InkBlackColor;
        Color pencil = _config.PencilGrayColor;

        for (int i = 0; i < _cardButtons.Count && i < deck.Count; i++)
        {
            CardData card = deck[i];
            Button btn = _cardButtons[i];

            bool isSelectedAmmo = card.Kind == CardKind.Ammo && loaded == card;
            bool isProtractorActive = card.SpecialEffect == CardSpecialEffect.Protractor && _battleManager.CardResolver.ProtractorActiveThisTurn;
            bool isAvailable = isPlayerTurn && _battleManager.CardResolver.IsCardAvailable(card, _battleManager.CurrentAp, out _);
            bool isHovered = btn.IsHovered() && isAvailable;

            float liftY = isSelectedAmmo ? -11.0f : (isHovered ? -5.0f : 0.0f);
            Rect2 rect = new Rect2(btn.Position + new Vector2(0.0f, liftY), btn.Size);

            float cardAlpha = (isAvailable || isSelectedAmmo || isProtractorActive) ? 1.0f : 0.52f;
            DrawRect(rect, new Color(paperFill.R, paperFill.G, paperFill.B, paperFill.A * cardAlpha), true);

            // Translucent masking-tape tab at top center
            var tapeRect = new Rect2(rect.Position.X + rect.Size.X * 0.5f - 22.0f, rect.Position.Y - 6.0f, 44.0f, 11.0f);
            DrawRect(tapeRect, new Color(0.84f, 0.80f, 0.70f, 0.65f * cardAlpha), true);

            Color accent = card.AccentColor;
            Color borderColor = (isSelectedAmmo || isProtractorActive) ? accent : (isAvailable ? ink : pencil);
            float borderWidth = (isSelectedAmmo || isProtractorActive) ? 3.0f : 1.8f;
            DrawRect(rect, borderColor, false, borderWidth);

            if (isSelectedAmmo || isProtractorActive)
            {
                DrawRect(rect.Grow(-4.0f), new Color(accent.R, accent.G, accent.B, 0.45f), false, 1.2f);
            }

            if (font == null)
            {
                continue;
            }

            Color titleColor = (isAvailable || isSelectedAmmo || isProtractorActive) ? accent : pencil;
            Color bodyColor = (isAvailable || isSelectedAmmo || isProtractorActive) ? ink : pencil;

            DrawString(font, rect.Position + new Vector2(10.0f, 22.0f), $"[{i + 1}] {card.ShortTag}", HorizontalAlignment.Left, -1.0f, 12, pencil);
            DrawString(font, rect.Position + new Vector2(120.0f, 22.0f), $"{card.ApCost} AP", HorizontalAlignment.Right, 75.0f, 14, titleColor);
            DrawString(font, rect.Position + new Vector2(10.0f, 49.0f), card.DisplayName, HorizontalAlignment.Left, rect.Size.X - 20.0f, 18, titleColor);

            DrawLine(
                rect.Position + new Vector2(10.0f, 58.0f),
                rect.Position + new Vector2(rect.Size.X - 10.0f, 58.0f),
                new Color(pencil.R, pencil.G, pencil.B, 0.45f),
                1.0f,
                true);

            string footer = isProtractorActive ? "✓ 本回合已啟用" :
                            isSelectedAmmo ? $"▶ {card.Description}" :
                            card.Description;
            DrawString(font, rect.Position + new Vector2(10.0f, 80.0f), footer, HorizontalAlignment.Left, rect.Size.X - 20.0f, 12, isProtractorActive ? _config.CorrectionRedColor : bodyColor);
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
        float radius = 56.0f * pulseScale;

        float washAlpha = hovered ? 0.18f : (shouldPulse ? 0.14f : 0.07f);
        DrawCircle(center, radius, new Color(stampCol.R, stampCol.G, stampCol.B, isPlayerTurn ? washAlpha : 0.03f));

        DrawArc(center, radius, 0.0f, Mathf.Tau, 40, stampCol, 3.2f, true);
        DrawArc(center, radius - 6.0f, 0.0f, Mathf.Tau, 36, new Color(stampCol.R, stampCol.G, stampCol.B, 0.72f), 1.4f, true);

        Font? font = ThemeDB.FallbackFont;
        if (font != null)
        {
            DrawString(font, center + new Vector2(-50.0f, 4.0f), "結束回合", HorizontalAlignment.Center, 100.0f, 20, stampCol);
            DrawString(font, center + new Vector2(-50.0f, 24.0f), shouldPulse ? "AP 歸零!" : "END TURN", HorizontalAlignment.Center, 100.0f, 11, stampCol);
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
