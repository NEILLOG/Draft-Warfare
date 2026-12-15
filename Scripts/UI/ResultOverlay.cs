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
    private int _totalTurns;
    private int _playerHp;
    private int _playerMaxHp;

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
        _playerWon = playerWon;
        _totalTurns = totalTurns;
        _playerHp = playerHp;
        _playerMaxHp = playerMaxHp;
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

        Font? font = ThemeDB.FallbackFont;
        if (font != null)
        {
            string headline = _playerWon ? "作戰通過" : "戰車損毀";
            string subline = _playerWon
                ? "100分! Q.E.D. — 全數敵軍已清除"
                : "SV-01 已無法繼續作戰，請重新部署";

            DrawString(font, new Vector2(center.X - 300.0f, center.Y - 20.0f), headline, HorizontalAlignment.Center, 600.0f, 44, red);
            DrawString(font, new Vector2(center.X - 300.0f, center.Y + 24.0f), subline, HorizontalAlignment.Center, 600.0f, 18, ink);

            string stats = $"作戰回合：第 {_totalTurns} 回合    ｜    SV-01 剩餘血量：{_playerHp} / {_playerMaxHp}";
            DrawString(font, new Vector2(center.X - 300.0f, center.Y + 76.0f), stats, HorizontalAlignment.Center, 600.0f, 17, blue);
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
