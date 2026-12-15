using DraftWarfare.Combat;
using DraftWarfare.Terrain;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Week 1 PoC Battlefield Sandbox Controller.
/// Wires DestructibleTerrain, PlayerTankController, TrajectoryPreview, Projectile, and a TargetDummy
/// with a minimal transparent paper-style HUD bar so W1-01 ~ W1-05 can be verified immediately.
/// </summary>
public partial class BattleSceneController : Node2D
{
    [Export] public GameConfig? Config { get; set; }
    [Export] public PackedScene? ProjectileScene { get; set; }
    [Export] public float CurrentWind { get; set; } = 1.5f;
    [Export] public float DebugDigRadius { get; set; } = 45.0f;
    [Export] public float PlayerSpawnX { get; set; } = 320.0f;
    [Export] public float TargetSpawnX { get; set; } = 1520.0f;

    private DestructibleTerrain _terrain = null!;
    private PlayerTankController _playerTank = null!;
    private TankBase _targetDummy = null!;
    private TrajectoryPreview _trajectoryPreview = null!;
    private Node2D _projectilesContainer = null!;
    private Label? _statusLabel;
    private Label? _windLabel;

    private bool _debugDigMode;
    private int _activeProjectiles;
    private string _lastEventNote = "Ready";

    public override void _Ready()
    {
        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        ProjectileScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/Entities/Projectile.tscn");

        _terrain = GetNode<DestructibleTerrain>("L2_Terrain");
        _playerTank = GetNode<PlayerTankController>("L4_Entities/PlayerTank");
        _targetDummy = GetNode<TankBase>("L4_Entities/TargetDummy");
        _trajectoryPreview = GetNode<TrajectoryPreview>("L4_TrajectoryPreview");
        _projectilesContainer = GetNode<Node2D>("L4_Projectiles");
        _statusLabel = GetNodeOrNull<Label>("HUD_Layer/PaperStatusBar/StatusLabel");
        _windLabel = GetNodeOrNull<Label>("HUD_Layer/PaperStatusBar/WindLabel");

        _terrain.Config = Config;
        _playerTank.Config = Config;
        _targetDummy.Config = Config;
        _trajectoryPreview.Config = Config;

        _playerTank.ShotFired += OnPlayerShotFired;
        _playerTank.ShotCancelled += () => _lastEventNote = "Charge cancelled (lossless)";
        _playerTank.FallDamageTaken += (dmg, dist) => _lastEventNote = $"SV-01 fell {Mathf.RoundToInt(dist)}px (-{dmg} HP)";
        _targetDummy.FallDamageTaken += (dmg, dist) => _lastEventNote = $"Target fell {Mathf.RoundToInt(dist)}px (-{dmg} HP)";
        _targetDummy.TankDestroyed += _ => _lastEventNote = "Target destroyed! Press R to reset";

        CallDeferred(MethodName.PlaceUnitsOnTerrainSurface);
        UpdateStatusLabels();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsActionPressed("reset_battle"))
        {
            ResetBattlefield();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("toggle_debug_dig"))
        {
            _debugDigMode = !_debugDigMode;
            _playerTank.MouseClickFireEnabled = !_debugDigMode;
            _playerTank.CancelCharge();
            _lastEventNote = _debugDigMode
                ? $"Debug Click-to-Dig ON (r={DebugDigRadius:0}px)"
                : "Debug Click-to-Dig OFF";
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("toggle_protractor"))
        {
            _trajectoryPreview.ProtractorActive = !_trajectoryPreview.ProtractorActive;
            _lastEventNote = _trajectoryPreview.ProtractorActive
                ? "Protractor Preview ON (38 steps + ▲ Vertex)"
                : "Default Preview (12 steps)";
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("wind_decrease") && Config != null)
        {
            CurrentWind = Mathf.Clamp(
                Mathf.Snapped(CurrentWind - Config.WindStep, Config.WindStep),
                Config.WindMin,
                Config.WindMax);
            _lastEventNote = $"Wind set to {FormatWind(CurrentWind)}";
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("wind_increase") && Config != null)
        {
            CurrentWind = Mathf.Clamp(
                Mathf.Snapped(CurrentWind + Config.WindStep, Config.WindStep),
                Config.WindMin,
                Config.WindMax);
            _lastEventNote = $"Wind set to {FormatWind(CurrentWind)}";
            GetViewport().SetInputAsHandled();
            return;
        }

        // W1-02 click-to-dig test: active when F2 Debug Dig Mode is toggled OR Shift+LeftClick anytime
        if (@event is InputEventMouseButton mouseBtn
            && mouseBtn.ButtonIndex == MouseButton.Left
            && mouseBtn.Pressed
            && (_debugDigMode || mouseBtn.ShiftPressed))
        {
            Vector2 clickWorld = GetGlobalMousePosition();
            _terrain.CarveCircle(clickWorld, DebugDigRadius);
            _lastEventNote = $"Carved hole at ({Mathf.RoundToInt(clickWorld.X)}, {Mathf.RoundToInt(clickWorld.Y)}) r={DebugDigRadius:0}px";
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (Config == null)
        {
            return;
        }

        if (!_playerTank.IsDead && _activeProjectiles == 0)
        {
            float previewSpeed = Config.EvaluateLaunchSpeed(_playerTank.PreviewChargeRatio);
            Vector2 previewVel = BallisticMath.ComputeLaunchVelocity(
                _playerTank.ElevationDeg,
                _playerTank.FacingDirection,
                previewSpeed);

            _trajectoryPreview.UpdatePreview(
                _playerTank.GetMuzzleGlobalPosition(),
                previewVel,
                CurrentWind,
                windScale: 1.0f,
                gravityScale: 1.0f,
                terrainSolidCheck: _terrain.IsSolidAt);
        }
        else
        {
            _trajectoryPreview.ClearPreview();
        }

        UpdateStatusLabels();
    }

    private void OnPlayerShotFired(
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        float chargeRatio,
        int damage,
        float blastRadius)
    {
        if (ProjectileScene == null)
        {
            return;
        }

        Projectile projectile = ProjectileScene.Instantiate<Projectile>();
        _projectilesContainer.AddChild(projectile);

        _activeProjectiles++;
        _playerTank.ControlsEnabled = false;
        _trajectoryPreview.ClearPreview();

        projectile.Detonated += (impactPos, radius, directHit) =>
        {
            _lastEventNote = directHit
                ? $"DIRECT HIT! ({Mathf.RoundToInt(impactPos.X)}, {Mathf.RoundToInt(impactPos.Y)})"
                : $"Impact ({Mathf.RoundToInt(impactPos.X)}, {Mathf.RoundToInt(impactPos.Y)}) r={radius:0}px";
        };

        projectile.ProjectileFinished += () =>
        {
            _activeProjectiles = Mathf.Max(0, _activeProjectiles - 1);
            if (_activeProjectiles == 0 && !_playerTank.IsDead)
            {
                _playerTank.ControlsEnabled = true;
            }
        };

        projectile.Launch(
            muzzlePos,
            launchVelocity,
            CurrentWind,
            _terrain,
            _playerTank,
            damage,
            blastRadius,
            elevationDeg,
            windScale: 1.0f,
            gravityScale: 1.0f,
            protractorEligible: _trajectoryPreview.ProtractorActive,
            config: Config);
    }

    private void ResetBattlefield()
    {
        foreach (Node child in _projectilesContainer.GetChildren())
        {
            child.QueueFree();
        }

        _activeProjectiles = 0;
        _terrain.ResetTerrain();
        PlaceUnitsOnTerrainSurface();
        _playerTank.ResetTankState();
        _targetDummy.ResetTankState();
        _playerTank.ControlsEnabled = true;
        _lastEventNote = "Battlefield reset";
    }

    private void PlaceUnitsOnTerrainSurface()
    {
        float playerY = _terrain.GetSurfaceY(PlayerSpawnX) - 20.0f;
        _playerTank.GlobalPosition = new Vector2(PlayerSpawnX, playerY);

        float targetY = _terrain.GetSurfaceY(TargetSpawnX) - 20.0f;
        _targetDummy.GlobalPosition = new Vector2(TargetSpawnX, targetY);
    }

    private void UpdateStatusLabels()
    {
        if (_windLabel != null)
        {
            _windLabel.Text = $"WIND  {FormatWind(CurrentWind)}";
        }

        if (_statusLabel != null)
        {
            double fps = Engine.GetFramesPerSecond();
            string modeTag = _debugDigMode ? "[DIG MODE: LMB Carves] " : "";
            string lastShot = _playerTank.HasLastShot
                ? $"Last: {Mathf.RoundToInt(_playerTank.LastShotAngleDeg)}° / {Mathf.RoundToInt(_playerTank.LastShotPowerRatio * 100.0f)}%"
                : "Last: --";

            _statusLabel.Text =
                $"{modeTag}SV-01 HP: {_playerTank.CurrentHp}/{_playerTank.MaxHp}  |  Target HP: {_targetDummy.CurrentHp}/{_targetDummy.MaxHp}  |  {lastShot}  |  FPS: {fps:0}\n" +
                $"A/D: Move  •  W/S or Mouse: Aim (20°~70°)  •  Hold Space/LMB: Charge  •  RMB/Esc: Cancel  •  Q/E: Wind  •  Tab: Protractor  •  F2 or Shift+LMB: Dig  •  R: Reset  |  {_lastEventNote}";
        }
    }

    private static string FormatWind(float wind)
    {
        if (Mathf.IsZeroApprox(wind))
        {
            return "0.0 (CALM)";
        }

        string arrow = wind > 0.0f ? "→" : "←";
        return $"{arrow} {Mathf.Abs(wind):0.0}";
    }
}
