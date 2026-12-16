using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.UI;

/// <summary>
/// Teacher red-pen graded victory/defeat overlay with one-click full battle restart.
/// Strictly uses translucent draft-paper styling (no opaque black boxes).
/// </summary>
public partial class ResultOverlay : Control
{
    [Signal]
    public delegate void RestartRequestedEventHandler();

    [Export] public GameConfig? Config { get; set; }

    private Button _restartButton = null!;

    private bool _playerWon;
    private int _stageReached = 1;
    private int _totalStages = 3;
    private int _totalTurns;
    private int _playerHp;
    private int _playerMaxHp;
    private int _deckSize;
    private int _relicCount;
    private SaveManager.PlayerProfileData? _careerProfile;

    public override void _Ready()
    {
        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        _restartButton = new Button
        {
            Name = "RestartButton",
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            Flat = true,
            Text = string.Empty
        };

        var empty = new StyleBoxEmpty();
        _restartButton.AddThemeStyleboxOverride("normal", empty);
        _restartButton.AddThemeStyleboxOverride("hover", empty);
        _restartButton.AddThemeStyleboxOverride("pressed", empty);
        _restartButton.AddThemeStyleboxOverride("focus", empty);

        _restartButton.Pressed += OnRestartPressed;
        AddChild(_restartButton);

        Resized += LayoutRestartButton;
        LayoutRestartButton();
    }

    public override void _Process(double delta)
    {
        if (Visible)
        {
            QueueRedraw();
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible)
        {
            return;
        }

        if (@event is InputEventKey key && key.Pressed && !key.Echo
            && (key.PhysicalKeycode == Key.Enter || key.PhysicalKeycode == Key.KpEnter || key.PhysicalKeycode == Key.R))
        {
            OnRestartPressed();
            GetViewport().SetInputAsHandled();
        }
    }

    public void ShowResult(bool playerWon, int totalTurns, int playerHp, int playerMaxHp)
    {
        ShowRunResult(playerWon, 1, 1, totalTurns, playerHp, playerMaxHp, 0, 0);
    }

    public void ShowRunResult(
        bool playerWon,
        int stageReached,
        int totalStages,
        int totalTurns,
        int playerHp,
        int playerMaxHp,
        int deckSize,
        int relicCount,
        SaveManager.PlayerProfileData? careerProfile = null)
    {
        _playerWon = playerWon;
        _stageReached = stageReached;
        _totalStages = totalStages;
        _totalTurns = totalTurns;
        _playerHp = playerHp;
        _playerMaxHp = playerMaxHp;
        _deckSize = deckSize;
        _relicCount = relicCount;
        _careerProfile = careerProfile;
        LayoutRestartButton();
        Visible = true;
        QueueRedraw();
    }

    public void HideOverlay()
    {
        Visible = false;
    }

    private void OnRestartPressed()
    {
        HideOverlay();
        EmitSignal(SignalName.RestartRequested);
    }

    private void LayoutRestartButton()
    {
        Vector2 view = Size;
        if (view.X < 320.0f || view.Y < 240.0f)
        {
            view = new Vector2(1920.0f, 1080.0f);
        }

        Vector2 center = view * 0.5f;
        _restartButton.Size = new Vector2(280.0f, 68.0f);
        _restartButton.Position = new Vector2(center.X - 140.0f, center.Y + 110.0f);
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

        // Soft translucent warm paper veil (no dark/black backdrop)
        DrawRect(new Rect2(Vector2.Zero, view), new Color(paper.R, paper.G, paper.B, 0.78f), true);

        // Central hand-inked exam-sheet grading frame
        var cardRect = new Rect2(center.X - 320.0f, center.Y - 260.0f, 640.0f, 520.0f);
        DrawRect(cardRect, new Color(0.985f, 0.972f, 0.940f, 0.95f), true);
        DrawRect(cardRect, red, false, 3.2f);
        DrawRect(cardRect.Grow(-8.0f), new Color(red.R, red.G, red.B, 0.5f), false, 1.4f);

        // Big teacher red-pen mark: Checkmark ✓ for Victory, Cross ✕ for Defeat
        Vector2 markCenter = new Vector2(center.X, center.Y - 145.0f);
        DrawArc(markCenter, 62.0f, 0.0f, Mathf.Tau, 40, red, 4.0f, true);
        if (_playerWon)
        {
            Vector2[] check =
            {
                markCenter + new Vector2(-34.0f, 2.0f),
                markCenter + new Vector2(-8.0f, 28.0f),
                markCenter + new Vector2(40.0f, -28.0f)
            };
            DrawPolyline(check, red, 9.0f, true);
        }
        else
        {
            DrawLine(markCenter + new Vector2(-32.0f, -32.0f), markCenter + new Vector2(32.0f, 32.0f), red, 9.0f, true);
            DrawLine(markCenter + new Vector2(32.0f, -32.0f), markCenter + new Vector2(-32.0f, 32.0f), red, 9.0f, true);
        }

        Font? font = FontPalette.MainFont;
        if (font != null)
        {
            string headline = _playerWon ? "全關卡制霸" : "戰車損毀";
            string subline = _playerWon
                ? "100分! Q.E.D. — 隨堂考 Boss 與全數敵軍已清除！"
                : $"SV-01 止步於第 {_stageReached}/{_totalStages} 關，請重整牌組再戰";

            DrawString(font, new Vector2(center.X - 300.0f, center.Y - 20.0f), headline, HorizontalAlignment.Center, 600.0f, 44, red);
            DrawString(font, new Vector2(center.X - 300.0f, center.Y + 24.0f), subline, HorizontalAlignment.Center, 600.0f, 18, ink);

            string stats = $"關卡進度：{_stageReached}/{_totalStages}   ｜   總回合：{_totalTurns}   ｜   剩餘血量：{_playerHp}/{_playerMaxHp}";
            DrawString(font, new Vector2(center.X - 300.0f, center.Y + 62.0f), stats, HorizontalAlignment.Center, 600.0f, 16, blue);

            if (_deckSize > 0)
            {
                string buildStats = $"構築成果：牌庫 {_deckSize} 張   ｜   製圖遺物 {_relicCount} 件";
                DrawString(font, new Vector2(center.X - 300.0f, center.Y + 86.0f), buildStats, HorizontalAlignment.Center, 600.0f, 15, ink);
            }

            if (_careerProfile != null)
            {
                string career = $"生涯戰績：通關 {_careerProfile.TotalVictories}/{_careerProfile.TotalRunsPlayed} 輪 · Q.E.D. {_careerProfile.TotalQedCrits} 次 · 最高單擊 {_careerProfile.HighestSingleHitDamage}";
                DrawString(font, new Vector2(center.X - 300.0f, center.Y + 106.0f), career, HorizontalAlignment.Center, 600.0f, 12, Config.PencilGrayColor);
            }
        }

        // Inked "再來一局" button
        Rect2 btnRect = new Rect2(_restartButton.Position, _restartButton.Size);
        bool hovered = _restartButton.IsHovered();
        DrawRect(btnRect, new Color(blue.R, blue.G, blue.B, hovered ? 0.18f : 0.08f), true);
        DrawRect(btnRect, blue, false, hovered ? 3.2f : 2.4f);

        if (font != null)
        {
            DrawString(font, btnRect.Position + new Vector2(0.0f, 42.0f), "再來一局  (R)", HorizontalAlignment.Center, btnRect.Size.X, 24, blue);
        }
    }
}
