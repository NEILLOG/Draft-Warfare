using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Combat;
using DraftWarfare.Terrain;
using DraftWarfare.UI;
using Godot;

namespace DraftWarfare.Core;

public enum BattlePhase
{
    PlayerTurn = 0,
    ProjectileInFlight = 1,
    EnemyTurn = 2,
    StageReward = 3,
    MapOrShop = 4,
    BattleEnded = 5
}

/// <summary>
/// Full M3 / Beta BattleManager:
/// - 2-tank squad switching (SV-01 Heavy Tiger + SV-02 Scout Mortar) with independent fuel & emergency refuel
/// - 16-card pool with upgrades (+), cluster 5-split, origami shield, overcharge AP, squad relay, and delayed 3-stage drill
/// - 5-column branching MapOverlay, Red-Pen ShopOverlay, Rest Station, 2-Phase Final Exam Boss, and SaveManager persistence.
/// </summary>
public partial class BattleManager : Node2D
{
    [Signal]
    public delegate void TurnStateChangedEventHandler(
        int turnNumber,
        int phase,
        int currentAp,
        int maxAp,
        float wind);

    [Signal]
    public delegate void CardStateChangedEventHandler();

    [Signal]
    public delegate void BattleNoticeEventHandler(string message);

    [Signal]
    public delegate void BattleFinishedEventHandler(
        bool playerWon,
        int totalTurns,
        int playerHp,
        int playerMaxHp);

    [Signal]
    public delegate void BattleRestartedEventHandler();

    [Export] public GameConfig? Config { get; set; }
    [Export] public PackedScene? ProjectileScene { get; set; }
    [Export] public PackedScene? ExplosionParticlesScene { get; set; }
    [Export] public PackedScene? FloatingTextScene { get; set; }
    [Export] public PackedScene? ScoutTankScene { get; set; }
    [Export] public int MaxApPerTurn { get; set; } = 3;
    [Export] public float PlayerSpawnX { get; set; } = 240.0f;
    [Export] public float ScoutSpawnX { get; set; } = 370.0f;
    [Export] public float DebugDigRadius { get; set; } = 45.0f;

    public BattlePhase Phase { get; private set; } = BattlePhase.PlayerTurn;
    public int TurnNumber { get; private set; }
    public int CurrentAp { get; private set; }
    public int CurrentMaxApThisTurn { get; private set; } = 3;
    public float CurrentWind { get; private set; }

    public RunManager Run { get; } = new();
    public DeckManager Deck => Run.Deck;
    public RelicManager Relics => Run.Relics;
    public CardEffectResolver CardResolver { get; } = new();

    public IReadOnlyList<PlayerTankController> Squad => _squad;
    public int ActiveSquadIndex { get; private set; }
    public PlayerTankController PlayerTank =>
        _squad.Count > 0 ? _squad[Mathf.Clamp(ActiveSquadIndex, 0, _squad.Count - 1)] : _primaryTank;
    public IReadOnlyList<EnemyTankAI> Enemies => _enemies;
    public AudioManager? Audio => _audioManager;

    private DestructibleTerrain _terrain = null!;
    private PlayerTankController _primaryTank = null!;
    private PlayerTankController? _scoutTank;
    private readonly List<PlayerTankController> _squad = new();
    private Node2D _entitiesRoot = null!;
    private TrajectoryPreview _trajectoryPreview = null!;
    private Node2D _projectilesContainer = null!;
    private Node2D _effectsContainer = null!;
    private CameraRig? _cameraRig;
    private AudioManager? _audioManager;
    private RewardOverlay? _rewardOverlay;
    private MapOverlay? _mapOverlay;
    private ShopOverlay? _shopOverlay;
    private PrepOverlay? _prepOverlay;
    private ResultOverlay? _resultOverlay;
    private readonly List<EnemyTankAI> _enemies = new();
    private readonly Queue<EnemyTankAI> _enemyActionQueue = new();

    // Anti-Stalemate Escalation (M4): Red-Pen Margin Shrink (Turn 5+) + Midfield Supply Crate (every 3 turns)
    public const int ShrinkStartTurn = 5;
    public bool IsRedPenShrinkActive => _redPenShrinkActive;
    private bool _redPenShrinkActive;
    private float _safeZoneMinX;
    private float _safeZoneMaxX = 1920.0f;
    private bool _hasSupplyCrate;
    private Vector2 _supplyCrateWorldPos;

    // Deferred second shot for DoubleNotes card
    private bool _hasPendingFollowUpShot;
    private float _pendingFollowUpTimer;
    private PlayerTankController? _pendingFollowUpShooter;
    private Vector2 _pendingFollowUpMuzzle;
    private Vector2 _pendingFollowUpVel;
    private float _pendingFollowUpElevation;
    private CardEffectResolver.ConsumedShotContext _pendingFollowUpContext;

    // Delayed 3-stage vertical chain blasts for Heavy Eraser
    private struct PendingDrillBlast
    {
        public float DelayRemaining;
        public Vector2 WorldPos;
        public float BlastRadius;
        public int SecondaryDamage;
        public Color AccentColor;
        public int SessionVersion;
        public int StepNumber;
    }

    private readonly List<PendingDrillBlast> _pendingDrillBlasts = new();

    private int _activeProjectiles;
    private bool _returnToEnemyQueueAfterFlight;
    private float _postImpactSettleTimer;
    private int _sessionVersion;
    private bool _debugDigMode;

    public override void _Ready()
    {
        GD.Randomize();

        Config ??= ResourceLoader.Load<GameConfig>("res://Resources/GameConfig.tres") ?? GameConfig.CreateDefault();
        ProjectileScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/Entities/Projectile.tscn");
        ExplosionParticlesScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/Entities/ExplosionParticles.tscn");
        FloatingTextScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/UI/FloatingText.tscn");
        ScoutTankScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/Entities/ScoutTank.tscn");

        _terrain = GetNode<DestructibleTerrain>("L2_Terrain");
        _entitiesRoot = GetNode<Node2D>("L4_Entities");
        _primaryTank = GetNode<PlayerTankController>("L4_Entities/PlayerTank");
        _trajectoryPreview = GetNode<TrajectoryPreview>("L4_TrajectoryPreview");
        _projectilesContainer = GetNode<Node2D>("L4_Projectiles");
        _effectsContainer = GetNodeOrNull<Node2D>("L4_Effects") ?? _projectilesContainer;
        _cameraRig = GetNodeOrNull<CameraRig>("CameraRig");
        _audioManager = GetNodeOrNull<AudioManager>("AudioManager");

        _terrain.Config = Config;
        _terrain.IslandCollapsed += OnTerrainIslandCollapsed;
        _terrain.FallingChunkShattered += OnFallingChunkShattered;
        _trajectoryPreview.Config = Config;

        // Build 2-tank squad: SV-01 Heavy Tiger + SV-02 Scout Mortar
        _squad.Clear();
        _primaryTank.Config = Config;
        WirePlayerTankSignals(_primaryTank);
        _squad.Add(_primaryTank);

        _scoutTank = GetNodeOrNull<PlayerTankController>("L4_Entities/ScoutTank");
        if (_scoutTank == null && ScoutTankScene != null)
        {
            _scoutTank = ScoutTankScene.Instantiate<PlayerTankController>();
            _scoutTank.Position = new Vector2(ScoutSpawnX, 510.0f);
            _entitiesRoot.AddChild(_scoutTank);
        }

        if (_scoutTank != null)
        {
            _scoutTank.Config = Config;
            WirePlayerTankSignals(_scoutTank);
            _squad.Add(_scoutTank);
        }

        Run.LoadCatalogs();
        CardResolver.BindDeckManager(Run.Deck);

        BattleHud? hud = GetNodeOrNull<BattleHud>("HUD_Layer/BattleHud");
        hud?.BindBattleManager(this);

        _rewardOverlay = GetNodeOrNull<RewardOverlay>("Overlay_Layer/RewardOverlay");
        if (_rewardOverlay != null)
        {
            _rewardOverlay.Config = Config;
            _rewardOverlay.RewardConfirmed += OnStageRewardConfirmed;
        }

        _mapOverlay = GetNodeOrNull<MapOverlay>("Overlay_Layer/MapOverlay");
        if (_mapOverlay != null)
        {
            _mapOverlay.Config = Config;
            _mapOverlay.NodeSelected += OnMapNodeSelected;
        }

        _shopOverlay = GetNodeOrNull<ShopOverlay>("Overlay_Layer/ShopOverlay");
        if (_shopOverlay != null)
        {
            _shopOverlay.Config = Config;
            _shopOverlay.StationFinished += OnShopOrRestFinished;
        }

        _prepOverlay = GetNodeOrNull<PrepOverlay>("Overlay_Layer/PrepOverlay");
        if (_prepOverlay != null)
        {
            _prepOverlay.Config = Config;
            _prepOverlay.PrepConfirmed += OnPrepConfirmed;
        }

        _resultOverlay = GetNodeOrNull<ResultOverlay>("Overlay_Layer/ResultOverlay");
        if (_resultOverlay != null)
        {
            _resultOverlay.Config = Config;
            BattleRestarted += _resultOverlay.HideOverlay;
            _resultOverlay.RestartRequested += RestartBattle;
        }

        CallDeferred(MethodName.StartFreshRunDeferred);
    }

    public void RestartBattle()
    {
        StartNewRun();
    }

    public void StartNewRun()
    {
        _rewardOverlay?.HideOverlay();
        _mapOverlay?.HideOverlay();
        _shopOverlay?.HideOverlay();
        _prepOverlay?.HideOverlay();
        _resultOverlay?.HideOverlay();

        // Open Pre-Run Deck Preparation screen (M4) so player can tune starting cards before Station 1!
        if (_prepOverlay != null && Run.CollectibleCardPool.Count > 0)
        {
            Phase = BattlePhase.MapOrShop;
            foreach (PlayerTankController unit in _squad)
            {
                unit.ControlsEnabled = false;
                unit.CancelCharge();
            }
            _trajectoryPreview.ClearPreview();
            _audioManager?.SetTreadMoving(false);
            EmitTurnStateChanged();
            _prepOverlay.OpenPrep(Run.CollectibleCardPool);
            return;
        }

        LaunchRunWithStarterDeck(null);
    }

    private void OnPrepConfirmed(List<CardData> chosenStarterDeck)
    {
        LaunchRunWithStarterDeck(chosenStarterDeck);
    }

    private void LaunchRunWithStarterDeck(IReadOnlyList<CardData>? chosenStarterDeck)
    {
        int sv01Max = Config?.PlayerMaxHp ?? 115;
        int sv02Max = _scoutTank?.MaxHp ?? 75;
        Run.StartNewRun(sv01Max, sv02Max, chosenStarterDeck);

        List<MapNodeInfo> col0 = Run.GetNodesInColumn(0);
        if (col0.Count > 0)
        {
            Run.SelectNode(col0[0]);
        }

        LoadCurrentBattleNode(isFreshRun: true);
    }

    public bool SwitchActiveSquadUnit(int targetIndex)
    {
        if (Phase != BattlePhase.PlayerTurn || PlayerTank.IsCharging)
        {
            return false;
        }

        if (targetIndex < 0 || targetIndex >= _squad.Count || _squad[targetIndex].IsDead)
        {
            return false;
        }

        if (ActiveSquadIndex == targetIndex && _squad[targetIndex].IsActiveSquadUnit)
        {
            return false;
        }

        ActiveSquadIndex = targetIndex;
        for (int i = 0; i < _squad.Count; i++)
        {
            _squad[i].SetActiveSquadFocus(i == ActiveSquadIndex && !_squad[i].IsDead);
        }

        _audioManager?.PlayPaperStamp(isHeavyStamp: false);
        SyncPlayerControlsAndNotify();
        PublishNotice($"已切換操作：{PlayerTank.UnitName}");
        return true;
    }

    public void CycleActiveSquadUnit()
    {
        if (_squad.Count <= 1)
        {
            return;
        }

        for (int step = 1; step <= _squad.Count; step++)
        {
            int next = (ActiveSquadIndex + step) % _squad.Count;
            if (!_squad[next].IsDead)
            {
                SwitchActiveSquadUnit(next);
                return;
            }
        }
    }

    /// <summary>
    /// Emergency Refuel (B1): spend 1 AP to add +4.0 grid squares (+200px) fuel to the active tank.
    /// </summary>
    public bool TryEmergencyRefuel()
    {
        if (Phase != BattlePhase.PlayerTurn || PlayerTank.IsCharging || PlayerTank.IsDead)
        {
            return false;
        }

        if (CurrentAp < 1)
        {
            PublishNotice("AP 不足（緊急加油需要 1 AP）");
            return false;
        }

        if (PlayerTank.RemainingTurnMovePx >= PlayerTank.TurnMoveLimitPx - 2.0f)
        {
            PublishNotice($"{PlayerTank.UnitName} 油箱已滿！");
            return false;
        }

        CurrentAp--;
        PlayerTank.AddEmergencyFuel(200.0f);
        _audioManager?.PlayPaperStamp(isHeavyStamp: false);
        SpawnFloatingText(PlayerTank.GlobalPosition + new Vector2(0.0f, -52.0f), "+4 格油量!", FloatingTextStyle.HighArc);
        SyncPlayerControlsAndNotify();
        PublishNotice($"{PlayerTank.UnitName} 緊急加油完成（-1 AP，+4 格移動力）");
        return true;
    }

    public bool SelectOrUseCardByIndex(int slotIndex)
    {
        if (Phase != BattlePhase.PlayerTurn || PlayerTank.IsCharging || PlayerTank.IsDead)
        {
            return false;
        }

        int ap = CurrentAp;
        bool ok = CardResolver.TrySelectOrUseSlot(
            slotIndex,
            ref ap,
            out string feedback,
            out CardSpecialEffect executedEffect,
            out CardData? executedCard);
        CurrentAp = ap;

        if (!ok)
        {
            if (!string.IsNullOrEmpty(feedback))
            {
                PublishNotice(feedback);
            }
            return false;
        }

        if (executedEffect != CardSpecialEffect.None)
        {
            HandleImmediateCommandEffect(executedEffect, executedCard);
        }
        else
        {
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
        }

        SyncPlayerControlsAndNotify();
        PublishNotice(feedback);
        return true;
    }

    public void EndPlayerTurn()
    {
        if (Phase != BattlePhase.PlayerTurn || PlayerTank.IsCharging)
        {
            return;
        }

        if (CheckWinLose())
        {
            return;
        }

        Deck.DiscardHand();
        CardResolver.ResetToDefaultWeapon();

        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
        }
        _trajectoryPreview.ClearPreview();

        _enemyActionQueue.Clear();
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsDead)
            {
                _enemyActionQueue.Enqueue(enemy);
            }
        }

        if (_enemyActionQueue.Count == 0)
        {
            CheckWinLose();
            return;
        }

        Phase = BattlePhase.EnemyTurn;
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
        PublishNotice("敵方回合開始");
        AdvanceEnemyTurnQueue();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Phase == BattlePhase.StageReward || Phase == BattlePhase.MapOrShop)
        {
            return;
        }

        if (Phase == BattlePhase.BattleEnded)
        {
            if (@event.IsActionPressed("reset_battle"))
            {
                RestartBattle();
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
        {
            if (keyEvent.PhysicalKeycode == Key.M)
            {
                _audioManager?.ToggleMute();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.PhysicalKeycode == Key.Tab)
            {
                CycleActiveSquadUnit();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.PhysicalKeycode == Key.G)
            {
                TryEmergencyRefuel();
                GetViewport().SetInputAsHandled();
                return;
            }

            // Keyboard End-Turn Hotkey (E or Enter) for seamless keyboard-only play (M4)
            if ((keyEvent.PhysicalKeycode == Key.E || keyEvent.PhysicalKeycode == Key.Enter || keyEvent.PhysicalKeycode == Key.KpEnter)
                && Phase == BattlePhase.PlayerTurn
                && !PlayerTank.IsCharging)
            {
                EndPlayerTurn();
                GetViewport().SetInputAsHandled();
                return;
            }

            int slotIdx = keyEvent.PhysicalKeycode switch
            {
                Key.Key1 => 0,
                Key.Key2 => 1,
                Key.Key3 => 2,
                Key.Key4 => 3,
                Key.Key5 => 4,
                _ => -1
            };

            if (slotIdx >= 0)
            {
                SelectOrUseCardByIndex(slotIdx);
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (@event.IsActionPressed("reset_battle"))
        {
            RestartBattle();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("toggle_debug_dig"))
        {
            _debugDigMode = !_debugDigMode;
            foreach (PlayerTankController unit in _squad)
            {
                unit.MouseClickFireEnabled = !_debugDigMode;
                unit.CancelCharge();
            }
            PublishNotice(_debugDigMode ? $"[測試模式] 左鍵挖洞開啟 (r={DebugDigRadius:0}px)" : "[測試模式] 左鍵挖洞關閉");
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventMouseButton mouseBtn
            && mouseBtn.ButtonIndex == MouseButton.Left
            && mouseBtn.Pressed
            && (_debugDigMode || mouseBtn.ShiftPressed))
        {
            Vector2 clickWorld = GetGlobalMousePosition();
            _terrain.CarveCircle(clickWorld, DebugDigRadius);
            PublishNotice($"[測試挖洞] ({Mathf.RoundToInt(clickWorld.X)}, {Mathf.RoundToInt(clickWorld.Y)})");
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;

        if (_hasPendingFollowUpShot)
        {
            _pendingFollowUpTimer -= dt;
            if (_pendingFollowUpTimer <= 0.0f)
            {
                _hasPendingFollowUpShot = false;
                PlayerTankController shooter = _pendingFollowUpShooter ?? PlayerTank;
                shooter.TriggerMuzzleFlash(1.1f);
                LaunchPlayerCardProjectile(
                    shooter,
                    _pendingFollowUpMuzzle,
                    _pendingFollowUpVel,
                    _pendingFollowUpElevation,
                    _pendingFollowUpContext,
                    damageMultiplier: 0.70f);
                _audioManager?.PlayCannonFire(0.65f);
                _cameraRig?.AddShake(4.8f, 0.12f);
            }
        }

        for (int i = _pendingDrillBlasts.Count - 1; i >= 0; i--)
        {
            PendingDrillBlast blast = _pendingDrillBlasts[i];
            if (blast.SessionVersion != _sessionVersion)
            {
                _pendingDrillBlasts.RemoveAt(i);
                continue;
            }

            blast.DelayRemaining -= dt;
            if (blast.DelayRemaining <= 0.0f)
            {
                _pendingDrillBlasts.RemoveAt(i);
                ExecuteDelayedDrillBlast(blast);
            }
            else
            {
                _pendingDrillBlasts[i] = blast;
            }
        }

        if (Phase == BattlePhase.PlayerTurn && _hasSupplyCrate)
        {
            // Keep crate grounded if soil below was blasted, and let advancing squad units pick it up!
            float surfY = _terrain.GetSurfaceY(_supplyCrateWorldPos.X, Mathf.Max(0.0f, _supplyCrateWorldPos.Y - 30.0f));
            if (surfY < (Config?.KillFloorY ?? 1140.0f))
            {
                _supplyCrateWorldPos.Y = surfY - 12.0f;
            }
            else
            {
                _hasSupplyCrate = false;
            }

            if (_hasSupplyCrate)
            {
                foreach (PlayerTankController unit in _squad)
                {
                    if (!unit.IsDead && unit.GlobalPosition.DistanceTo(_supplyCrateWorldPos) <= 58.0f)
                    {
                        _hasSupplyCrate = false;
                        int healed = unit.Heal(20);
                        unit.AddEmergencyFuel(125.0f);
                        CurrentAp++;
                        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                        SpawnFloatingText(unit.GlobalPosition + new Vector2(0.0f, -58.0f), "★ 搶得中央補給!", FloatingTextStyle.PerfectHighArc, $"+1AP / +{healed}HP / +2.5格油");
                        SyncBattlefieldZoneOverlay();
                        SyncPlayerControlsAndNotify();
                        PublishNotice($"{unit.UnitName} 搶下中央空投補給箱（+1 AP、+20 HP、+2.5 格油量）！");
                        break;
                    }
                }
            }
        }

        if (Phase == BattlePhase.ProjectileInFlight)
        {
            if (_activeProjectiles > 0 || _hasPendingFollowUpShot || _pendingDrillBlasts.Count > 0 || _terrain.HasActiveFallingChunks)
            {
                return;
            }

            if (_postImpactSettleTimer > 0.0f)
            {
                _postImpactSettleTimer -= dt;
                return;
            }

            if (!AreAllLivingTanksSettled())
            {
                return;
            }

            OnProjectileAndFallSettled();
        }
    }

    public override void _Process(double delta)
    {
        if (Config == null)
        {
            return;
        }

        UpdateTreadAudioState();

        PlayerTankController active = PlayerTank;
        if (Phase == BattlePhase.PlayerTurn && !active.IsDead && active.CanFireNow)
        {
            CardData? loaded = CardResolver.LoadedAmmoCard;
            float vehicleWindScale = active.EvaluateVehicleWindScale(active.ElevationDeg);
            float windScale = CardResolver.IgnoreWindNextShot ? 0.0f : (loaded?.WindScale ?? 1.0f) * vehicleWindScale;
            float gravityScale = loaded?.GravityScale ?? 1.0f;

            float previewSpeed = active.EvaluateEffectiveLaunchSpeed(active.PreviewChargeRatio, active.ElevationDeg);
            Vector2 previewVel = BallisticMath.ComputeLaunchVelocity(
                active.ElevationDeg,
                active.FacingDirection,
                previewSpeed);

            _trajectoryPreview.ProtractorActive = CardResolver.ProtractorActiveThisTurn;
            _trajectoryPreview.UpdatePreview(
                active.GetMuzzleGlobalPosition(),
                previewVel,
                CurrentWind,
                windScale,
                gravityScale,
                _terrain.IsSolidAt,
                customDefaultSteps: active.IdlePreviewSteps,
                showHighArcSketchZone: active.IsHighArcAngle(active.ElevationDeg));
        }
        else
        {
            _trajectoryPreview.ClearPreview();
        }
    }

    private void StartFreshRunDeferred()
    {
        StartNewRun();
    }

    private void WirePlayerTankSignals(PlayerTankController tank)
    {
        PlayerTankController captured = tank;
        captured.ShotFired += (muzzle, vel, elev, ratio, dmg, rad) =>
            OnPlayerShotFired(captured, muzzle, vel, elev, ratio, dmg, rad);
        captured.ShotCancelled += () =>
        {
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            PublishNotice("已無損取消蓄力");
        };
        captured.CancelSelectionRequested += OnPlayerCancelSelectionRequested;
        captured.FireBlocked += PublishNotice;
        captured.FallDamageTaken += (dmg, dist) => OnTankFallDamage(captured, dmg, dist);
        captured.HealthChanged += (_, _, _, reason) =>
        {
            if (reason == "ABYSS")
            {
                SpawnFloatingText(
                    new Vector2(captured.GlobalPosition.X, (Config?.TerrainHeight ?? 1080) - 120.0f),
                    "✕ 墜出戰場!",
                    FloatingTextStyle.AbyssKill);
                _cameraRig?.AddShake(14.0f, 0.30f);
                _audioManager?.PlayExplosion(55.0f, true);
            }
        };
        captured.TankDestroyed += OnAnyTankDestroyed;
    }

    private void OnMapNodeSelected(MapNodeInfo node)
    {
        Run.SelectNode(node);

        if (node.Kind == MapNodeKind.Shop || node.Kind == MapNodeKind.RestStation)
        {
            Phase = BattlePhase.MapOrShop;
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            _shopOverlay?.OpenShop(Run, isFreeRestStation: node.Kind == MapNodeKind.RestStation);
            EmitTurnStateChanged();
            return;
        }

        LoadCurrentBattleNode(isFreshRun: false);
    }

    private void OnShopOrRestFinished()
    {
        Run.MarkActiveNodeCompleted();
        OpenRouteMap();
    }

    private void OpenRouteMap()
    {
        Phase = BattlePhase.MapOrShop;
        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
            unit.CancelCharge();
        }
        _trajectoryPreview.ClearPreview();
        _audioManager?.SetTreadMoving(false);
        EmitTurnStateChanged();
        _mapOverlay?.ShowMap(Run);
    }

    private void LoadCurrentBattleNode(bool isFreshRun)
    {
        _sessionVersion++;
        _activeProjectiles = 0;
        _hasPendingFollowUpShot = false;
        _pendingDrillBlasts.Clear();
        _returnToEnemyQueueAfterFlight = false;
        _postImpactSettleTimer = 0.0f;
        _enemyActionQueue.Clear();

        foreach (Node child in _projectilesContainer.GetChildren())
        {
            child.QueueFree();
        }

        if (_effectsContainer != _projectilesContainer)
        {
            foreach (Node child in _effectsContainer.GetChildren())
            {
                child.QueueFree();
            }
        }

        _audioManager?.SetTreadMoving(false);
        _cameraRig?.ResetCamera();

        foreach (Node child in _entitiesRoot.GetChildren())
        {
            if (child is EnemyTankAI existingEnemy)
            {
                existingEnemy.CancelAction();
                existingEnemy.QueueFree();
            }
        }
        _enemies.Clear();

        _terrain.ResetTerrain(Run.GetCurrentTerrainVariant());

        // Reset anti-stalemate Red-Pen Shrink & Midfield Supply Crate for fresh encounter
        _redPenShrinkActive = false;
        _safeZoneMinX = 0.0f;
        _safeZoneMaxX = Config?.TerrainWidth ?? 1920.0f;
        _hasSupplyCrate = false;
        SyncBattlefieldZoneOverlay();

        // Restore squad HP, fuel, relic modifiers, and positions
        ApplyRelicModifiersToSquad();
        float[] squadXs = { PlayerSpawnX, ScoutSpawnX };
        for (int i = 0; i < _squad.Count; i++)
        {
            PlayerTankController unit = _squad[i];
            unit.ResetTankState();
            int carriedHp = i < Run.SquadCarriedHp.Length ? Run.SquadCarriedHp[i] : unit.MaxHp;
            unit.SetCurrentHp(carriedHp);
            unit.RefillFullFuel();

            if (carriedHp <= 0)
            {
                unit.Visible = false;
                unit.SetCollisionLayerValue(2, false);
            }
            else
            {
                float sx = squadXs[Mathf.Min(i, squadXs.Length - 1)];
                float sy = _terrain.GetSurfaceY(sx) - 20.0f;
                unit.GlobalPosition = new Vector2(sx, sy);
            }
        }

        // Select first living squad unit
        ActiveSquadIndex = 0;
        for (int i = 0; i < _squad.Count; i++)
        {
            if (!_squad[i].IsDead)
            {
                ActiveSquadIndex = i;
                break;
            }
        }
        for (int i = 0; i < _squad.Count; i++)
        {
            _squad[i].SetActiveSquadFocus(i == ActiveSquadIndex);
        }

        // Spawn encounter enemies
        IReadOnlyList<RunManager.EnemySpawnSpec> specs = Run.GetCurrentNodeEnemySpecs();
        foreach (RunManager.EnemySpawnSpec spec in specs)
        {
            PackedScene? enemyScene = ResourceLoader.Load<PackedScene>(spec.ScenePath);
            if (enemyScene == null)
            {
                continue;
            }

            EnemyTankAI enemy = enemyScene.Instantiate<EnemyTankAI>();
            enemy.Config = Config;
            if (spec.HpOverride > 0)
            {
                enemy.MaxHp = spec.HpOverride;
            }
            if (!string.IsNullOrEmpty(spec.NameOverride))
            {
                enemy.UnitName = spec.NameOverride;
            }

            float spawnY = _terrain.GetSurfaceY(spec.SpawnX) - 22.0f;
            enemy.Position = new Vector2(spec.SpawnX, spawnY);
            _entitiesRoot.AddChild(enemy);
            WireEnemySignals(enemy);
            _enemies.Add(enemy);
        }

        TurnNumber = 0;
        Deck.StartBattleShuffle();
        _audioManager?.PlayPaperStamp(isHeavyStamp: false);

        if (isFreshRun)
        {
            EmitSignal(SignalName.BattleRestarted);
        }

        BeginPlayerTurn();
        PublishNotice($"{Run.GetCurrentStageTitle()} — 小隊出擊！（按 Tab 可切換 SV-01 / SV-02）");
    }

    private void WireEnemySignals(EnemyTankAI enemy)
    {
        EnemyTankAI captured = enemy;
        captured.EnemyShotFired += OnEnemyShotFired;
        captured.EnemyActionAborted += OnEnemyActionAborted;
        captured.BossPhaseTwoTriggered += OnBossPhaseTwoTriggered;
        captured.FallDamageTaken += (dmg, dist) => OnTankFallDamage(captured, dmg, dist);
        captured.HealthChanged += (_, _, _, reason) =>
        {
            if (reason == "ABYSS")
            {
                SpawnFloatingText(
                    new Vector2(captured.GlobalPosition.X, (Config?.TerrainHeight ?? 1080) - 120.0f),
                    "✕ 墜出戰場!",
                    FloatingTextStyle.AbyssKill);
                _cameraRig?.AddShake(12.0f, 0.28f);
                _audioManager?.PlayExplosion(50.0f, true);
            }
        };
        captured.TankDestroyed += OnAnyTankDestroyed;
    }

    private void OnBossPhaseTwoTriggered(EnemyTankAI boss)
    {
        _cameraRig?.TriggerHitstop(0.05f);
        _cameraRig?.AddShake(22.0f, 0.45f);
        _cameraRig?.AddZoomPunch(0.035f);
        _audioManager?.PlayExplosion(85.0f, true);
        SpawnFloatingText(boss.GlobalPosition + new Vector2(0.0f, -72.0f), "PHASE 2 紅筆加考!", FloatingTextStyle.PerfectHighArc, "三連齊射＋狂風!");

        // Shift wind dramatically to intensify Phase 2!
        if (Config != null)
        {
            float gust = GD.Randf() < 0.5f ? -2.0f : 2.0f;
            CurrentWind = Mathf.Clamp(Mathf.Snapped(CurrentWind + gust, Config.WindStep), Config.WindMin, Config.WindMax);
            EmitTurnStateChanged();
        }

        PublishNotice("警告！教官要塞進入 PHASE 2：三連齊射＋強風干擾！");
    }

    private void ApplyRelicModifiersToSquad()
    {
        if (Config == null)
        {
            return;
        }

        float baseHighArc = Relics.GetEffectiveHighArcThresholdDeg(Config);
        float bonusMove = Relics.GetEffectiveTurnMoveLimit(Config) - Config.PlayerTurnMoveLimitPx;
        float effStepUp = Relics.GetEffectiveStepUpPx(16.0f);

        foreach (PlayerTankController unit in _squad)
        {
            unit.EffectiveHighArcThresholdDeg = Mathf.Max(35.0f, baseHighArc + unit.HighArcBonusOffsetDeg);
            float baseFuel = unit.VehicleKind == PlayerVehicleKind.ScoutMortar ? 350.0f : Config.PlayerTurnMoveLimitPx;
            unit.TurnMoveLimitPx = baseFuel + bonusMove;
            unit.MaxStepUpPx = effStepUp;
        }
    }

    private void BeginPlayerTurn()
    {
        TurnNumber++;
        Run.TotalTurnsInRun++;
        CurrentMaxApThisTurn = Relics.GetTurnStartAp(MaxApPerTurn, TurnNumber);
        CurrentAp = CurrentMaxApThisTurn;
        CurrentWind = RollRandomWind();
        Phase = BattlePhase.PlayerTurn;

        CardResolver.ResetForNewTurn();
        Deck.DrawCards(DeckManager.DefaultHandDrawCount);
        _trajectoryPreview.ProtractorActive = false;

        ApplyRelicModifiersToSquad();
        foreach (PlayerTankController unit in _squad)
        {
            if (!unit.IsDead)
            {
                if (TurnNumber == 1)
                {
                    unit.RefillFullFuel();
                }
                else
                {
                    unit.ResetTurnMoveBudget();
                }
            }
        }

        EnsureLivingSquadUnitSelected();
        AdvanceAntiStalemateMechanics();
        if (CheckWinLose())
        {
            return;
        }
        SyncPlayerControlsAndNotify();
        PublishNotice($"{Run.GetCurrentStageTitle()} · 第 {TurnNumber} 回合（{CurrentAp} AP，風速 {FormatWindText(CurrentWind)}）");
    }

    private void AdvanceAntiStalemateMechanics()
    {
        float arenaW = Config?.TerrainWidth ?? 1920.0f;

        // 1. Midfield Supply Crate drops every 3 turns (Turn 3, 6, 9...) to reward advancing forward!
        if (TurnNumber % 3 == 0 && !_hasSupplyCrate)
        {
            float crateX = (float)GD.RandRange(820.0, 1100.0);
            float crateY = _terrain.GetSurfaceY(crateX) - 12.0f;
            if (crateY < (Config?.KillFloorY ?? 1140.0f) - 40.0f)
            {
                _hasSupplyCrate = true;
                _supplyCrateWorldPos = new Vector2(crateX, crateY);
                SpawnFloatingText(_supplyCrateWorldPos + new Vector2(0.0f, -40.0f), "★ 中央空投補給!", FloatingTextStyle.HighArc);
            }
        }

        // 2. Red-Pen Margin Shrink begins on Turn 5 to eliminate endless corner stalemates!
        if (TurnNumber >= ShrinkStartTurn)
        {
            _redPenShrinkActive = true;
            float margin = Mathf.Min(680.0f, 160.0f + (TurnNumber - ShrinkStartTurn) * 125.0f);
            _safeZoneMinX = margin;
            _safeZoneMaxX = Mathf.Max(arenaW * 0.5f + 220.0f, arenaW - margin);

            // Apply -15 HP Red-Pen Deduction to ANY tank (player or enemy) still camping outside safe margin!
            foreach (PlayerTankController unit in _squad)
            {
                if (!unit.IsDead && (unit.GlobalPosition.X < _safeZoneMinX || unit.GlobalPosition.X > _safeZoneMaxX))
                {
                    unit.TakeDamage(15, "SHRINK", "紅筆越界 -15!");
                    SpawnFloatingText(unit.GlobalPosition + new Vector2(0.0f, -54.0f), "-15", FloatingTextStyle.FallDamage, "紅筆收圈扣分!");
                }
            }

            foreach (EnemyTankAI enemy in _enemies)
            {
                if (!enemy.IsDead && (enemy.GlobalPosition.X < _safeZoneMinX || enemy.GlobalPosition.X > _safeZoneMaxX))
                {
                    enemy.TakeDamage(15, "SHRINK", "紅筆越界 -15!");
                    SpawnFloatingText(enemy.GlobalPosition + new Vector2(0.0f, -54.0f), "-15", FloatingTextStyle.FallDamage, "紅筆收圈扣分!");
                }
            }
        }

        SyncBattlefieldZoneOverlay();
    }

    private void SyncBattlefieldZoneOverlay()
    {
        _trajectoryPreview.UpdateBattlefieldZoneOverlay(
            _redPenShrinkActive,
            _safeZoneMinX,
            _safeZoneMaxX,
            _hasSupplyCrate,
            _supplyCrateWorldPos);
    }

    private void HandleImmediateCommandEffect(CardSpecialEffect effect, CardData? card)
    {
        PlayerTankController active = PlayerTank;
        switch (effect)
        {
            case CardSpecialEffect.Protractor:
                _trajectoryPreview.ProtractorActive = true;
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                break;

            case CardSpecialEffect.WashiTapeRepair:
                bool buildParapet = active.ElevationDeg >= 52.0f;
                int healed = active.Heal(card?.IsUpgraded == true ? 18 : 12);
                if (buildParapet)
                {
                    _terrain.AddWashiParapetWall(active.GlobalPosition, active.FacingDirection, wallHeight: card?.IsUpgraded == true ? 66.0f : 56.0f);
                    SpawnFloatingText(
                        active.GlobalPosition + new Vector2(active.FacingDirection * 48.0f, -56.0f),
                        healed > 0 ? $"築前掩體 +{healed}HP" : "築起前方掩體!",
                        FloatingTextStyle.HighArc,
                        "紙膠帶掩體牆!");
                }
                else
                {
                    float bridgeLen = card?.IsUpgraded == true ? 250.0f : 210.0f;
                    _terrain.AddWashiAssaultBridge(active.GlobalPosition, active.FacingDirection, forwardLengthPx: bridgeLen);
                    SpawnFloatingText(
                        active.GlobalPosition + new Vector2(active.FacingDirection * 56.0f, -52.0f),
                        healed > 0 ? $"前方鋪橋 +{healed}HP" : "已鋪設衝鋒橋!",
                        FloatingTextStyle.HighArc,
                        "紙膠帶衝鋒橋!");
                }
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                break;

            case CardSpecialEffect.PaperShield:
                int shieldAmt = card?.IsUpgraded == true ? 35 : 25;
                active.AddShield(shieldAmt);
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), $"+{shieldAmt} 護盾", FloatingTextStyle.HighArc, "折紙護盾!");
                break;

            case CardSpecialEffect.OverchargeAp:
                active.TakeDamage(8, "OVERCHARGE");
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), "+AP 超載!", FloatingTextStyle.HighArc, "-8 HP");
                CheckWinLose();
                break;

            case CardSpecialEffect.SquadRelay:
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), "小隊增傷!", FloatingTextStyle.HighArc);
                break;

            case CardSpecialEffect.WindNeedle:
            case CardSpecialEffect.RedrawHand:
            case CardSpecialEffect.DoubleFire:
                _audioManager?.PlayPaperStamp(isHeavyStamp: false);
                break;
        }
    }

    private void OnPlayerCancelSelectionRequested()
    {
        if (Phase != BattlePhase.PlayerTurn)
        {
            return;
        }

        if (CardResolver.ResetToDefaultWeapon())
        {
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            SyncPlayerControlsAndNotify();
            PublishNotice("已切回《車身主砲》（無損取消）");
        }
    }

    private void OnPlayerShotFired(
        PlayerTankController shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        float chargeRatio,
        int fallbackDamage,
        float fallbackBlastRadius)
    {
        if (Phase != BattlePhase.PlayerTurn || ProjectileScene == null || shooter != PlayerTank)
        {
            return;
        }

        int ap = CurrentAp;
        if (!CardResolver.TryConsumeLoadedAmmoOnFire(ref ap, out CardEffectResolver.ConsumedShotContext ctx))
        {
            PublishNotice("AP 不足，無法擊發");
            SyncPlayerControlsAndNotify();
            return;
        }

        CurrentAp = ap;
        _returnToEnemyQueueAfterFlight = false;
        EnterProjectileInFlight();

        shooter.TriggerMuzzleFlash(Mathf.Lerp(0.85f, 1.35f, chargeRatio));
        _audioManager?.PlayCannonFire(chargeRatio);
        _cameraRig?.AddShake(5.5f, 0.14f);

        LaunchPlayerCardProjectile(shooter, muzzlePos, launchVelocity, elevationDeg, ctx, damageMultiplier: 1.0f);

        if (ctx.DoubleFire)
        {
            _hasPendingFollowUpShot = true;
            _pendingFollowUpTimer = 0.22f;
            _pendingFollowUpShooter = shooter;
            _pendingFollowUpMuzzle = muzzlePos;
            _pendingFollowUpVel = launchVelocity;
            _pendingFollowUpElevation = elevationDeg;
            _pendingFollowUpContext = ctx;
            PublishNotice($"雙倍連射《{ctx.FiredCard.DisplayName}》！（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {Mathf.RoundToInt(chargeRatio * 100.0f)}%）");
        }
        else
        {
            PublishNotice($"{shooter.UnitName} 擊發《{ctx.FiredCard.DisplayName}》（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {Mathf.RoundToInt(chargeRatio * 100.0f)}%）");
        }
    }

    private void LaunchPlayerCardProjectile(
        PlayerTankController shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        CardEffectResolver.ConsumedShotContext ctx,
        float damageMultiplier)
    {
        CardData card = ctx.FiredCard;
        float totalMult = damageMultiplier * (1.0f + ctx.DamageBonusRatio);
        int effectiveDamage = Mathf.Max(1, Mathf.RoundToInt(card.BaseDamage * totalMult));
        float effectiveRadius = Relics.GetEffectiveBlastRadius(card.BlastRadius);
        float vehicleWindScale = shooter.EvaluateVehicleWindScale(elevationDeg);
        float windScale = ctx.IgnoreWind ? 0.0f : card.WindScale * vehicleWindScale;
        float? highArcDeg = shooter.EffectiveHighArcThresholdDeg;
        float? critMult = Config != null ? Relics.GetEffectiveCritMultiplier(Config) : null;

        int splitCount = card.SpecialEffect == CardSpecialEffect.ClusterSplitFive ? 5 :
                         card.SpecialEffect == CardSpecialEffect.SplitAtApex ? 3 : 0;

        bool directAssault = shooter.IsDirectFireAngle(elevationDeg);
        float highArcSplash = shooter.IsHighArcAngle(elevationDeg) ? 14.0f : 0.0f;

        SpawnProjectile(
            muzzlePos,
            launchVelocity,
            shooter,
            effectiveDamage,
            effectiveRadius,
            elevationDeg,
            windScale,
            card.GravityScale,
            protractorEligible: ctx.ProtractorEligible,
            isHighArcCard: card.SpecialEffect == CardSpecialEffect.HighArcDouble,
            firedByPlayer: true,
            accentColor: card.AccentColor,
            splitCountAtApex: splitCount,
            verticalDrill: card.SpecialEffect == CardSpecialEffect.VerticalDrill,
            highArcThresholdOverrideDeg: highArcDeg,
            critMultiplierOverride: critMult,
            startAlreadyPassedApex: false,
            directFireAssaultEligible: directAssault,
            highArcSplashBonusPx: highArcSplash);
    }

    private void OnEnemyShotFired(
        EnemyTankAI shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        int damage,
        float blastRadius)
    {
        if (Phase != BattlePhase.EnemyTurn && Phase != BattlePhase.ProjectileInFlight)
        {
            return;
        }

        _returnToEnemyQueueAfterFlight = true;
        if (Phase != BattlePhase.ProjectileInFlight)
        {
            EnterProjectileInFlight();
        }

        shooter.TriggerMuzzleFlash(1.1f);
        _audioManager?.PlayCannonFire(0.6f);
        _cameraRig?.AddShake(4.8f, 0.12f);

        SpawnProjectile(
            muzzlePos,
            launchVelocity,
            shooter,
            damage,
            blastRadius,
            elevationDeg,
            windScale: 1.0f,
            gravityScale: 1.0f,
            protractorEligible: false,
            isHighArcCard: false,
            firedByPlayer: false,
            accentColor: Config?.CorrectionRedColor);

        PublishNotice($"{shooter.UnitName} 開火！（仰角 {Mathf.RoundToInt(elevationDeg)}°）");
    }

    private void OnEnemyActionAborted(EnemyTankAI shooter)
    {
        if (Phase == BattlePhase.EnemyTurn)
        {
            AdvanceEnemyTurnQueue();
        }
    }

    private void EnterProjectileInFlight()
    {
        Phase = BattlePhase.ProjectileInFlight;
        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
            unit.CancelCharge();
        }
        _trajectoryPreview.ClearPreview();
        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
    }

    private void SpawnProjectile(
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        TankBase shooter,
        int baseDamage,
        float blastRadius,
        float elevationDeg,
        float windScale,
        float gravityScale,
        bool protractorEligible,
        bool isHighArcCard,
        bool firedByPlayer,
        Color? accentColor,
        int splitCountAtApex = 0,
        bool verticalDrill = false,
        float? highArcThresholdOverrideDeg = null,
        float? critMultiplierOverride = null,
        bool startAlreadyPassedApex = false,
        bool directFireAssaultEligible = false,
        float highArcSplashBonusPx = 0.0f)
    {
        if (ProjectileScene == null)
        {
            return;
        }

        int sessionSnapshot = _sessionVersion;
        Projectile projectile = ProjectileScene.Instantiate<Projectile>();
        _projectilesContainer.AddChild(projectile);
        _activeProjectiles++;
        _cameraRig?.TrackProjectile(projectile);

        if (splitCountAtApex >= 3)
        {
            projectile.SplitAtApexTriggered += (apexPos, apexVel, elevDeg, splitDmg, splitRadius, count) =>
            {
                if (sessionSnapshot != _sessionVersion)
                {
                    return;
                }

                _audioManager?.PlayPaperStamp(isHeavyStamp: false);
                SpawnFloatingText(apexPos + new Vector2(0.0f, -24.0f), count >= 5 ? "✦ 五連集束分裂!" : "△ 三連分裂!", FloatingTextStyle.HighArc);

                float[] xOffsets = count >= 5
                    ? new[] { -175.0f, -88.0f, 88.0f, 175.0f }
                    : new[] { -115.0f, 115.0f };

                foreach (float dvx in xOffsets)
                {
                    SpawnProjectile(
                        apexPos,
                        apexVel + new Vector2(dvx, -25.0f),
                        shooter,
                        splitDmg,
                        splitRadius,
                        elevDeg,
                        windScale,
                        gravityScale,
                        protractorEligible,
                        isHighArcCard: false,
                        firedByPlayer,
                        accentColor,
                        splitCountAtApex: 0,
                        verticalDrill: false,
                        highArcThresholdOverrideDeg,
                        critMultiplierOverride,
                        startAlreadyPassedApex: true);
                }
            };
        }

        projectile.Detonated += (impactPos, radius, directHit) =>
        {
            if (sessionSnapshot != _sessionVersion)
            {
                return;
            }

            bool isWhiteout = radius >= 75.0f;
            Color fxColor = accentColor ?? Config?.CorrectionRedColor ?? Colors.Red;
            SpawnExplosionParticles(impactPos, radius, fxColor, isWhiteout);
            _audioManager?.PlayExplosion(radius, directHit);

            float shakeStrength = isWhiteout ? 20.0f : (verticalDrill ? 13.0f : (directHit ? 14.0f : 9.5f));
            float shakeDuration = isWhiteout ? 0.42f : 0.24f;
            _cameraRig?.NotifyImpactAt(impactPos, isWhiteout ? 0.85f : 0.65f);
            _cameraRig?.AddShake(shakeStrength, shakeDuration);

            if (isWhiteout || directHit)
            {
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddZoomPunch(isWhiteout ? 0.032f : 0.018f);
            }

            if (verticalDrill)
            {
                _pendingDrillBlasts.Add(new PendingDrillBlast
                {
                    DelayRemaining = 0.17f,
                    WorldPos = impactPos + new Vector2(0.0f, radius * 0.85f),
                    BlastRadius = radius * 0.90f,
                    SecondaryDamage = Mathf.Max(4, Mathf.RoundToInt(baseDamage * 0.45f)),
                    AccentColor = fxColor,
                    SessionVersion = sessionSnapshot,
                    StepNumber = 2
                });
                _pendingDrillBlasts.Add(new PendingDrillBlast
                {
                    DelayRemaining = 0.34f,
                    WorldPos = impactPos + new Vector2(0.0f, radius * 1.65f),
                    BlastRadius = radius * 0.82f,
                    SecondaryDamage = Mathf.Max(4, Mathf.RoundToInt(baseDamage * 0.45f)),
                    AccentColor = fxColor,
                    SessionVersion = sessionSnapshot,
                    StepNumber = 3
                });
            }
        };

        projectile.HitResolved += (target, dmg, isCrit, isHighArc, callout) =>
        {
            if (sessionSnapshot != _sessionVersion)
            {
                return;
            }

            if (firedByPlayer && !target.IsPlayerTeam)
            {
                Run.Save.RecordHitDamage(dmg, isCrit);
                if (isCrit)
                {
                    Run.AddCoins(10); // +10 bonus Draft Coins on every Q.E.D. crit!
                }
            }

            Vector2 popupPos = target.GlobalPosition + new Vector2(0.0f, -54.0f);
            if (isCrit && isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectHighArc, "100分! Q.E.D. 漂亮!");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(18.0f, 0.36f);
                _cameraRig?.AddZoomPunch(0.038f);
                PublishNotice($"100分! Q.E.D. 高拋雙倍暴擊命中 {target.UnitName}（-{dmg} HP，+10 G）！");
            }
            else if (isCrit)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectSolution, "100分! Q.E.D.");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(15.0f, 0.30f);
                _cameraRig?.AddZoomPunch(0.028f);
                PublishNotice($"100分! Q.E.D. 完美解暴擊命中 {target.UnitName}（-{dmg} HP，+10 G）！");
            }
            else if (isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.HighArc, "漂亮! 高拋x2");
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddShake(14.0f, 0.28f);
                _cameraRig?.AddZoomPunch(0.024f);
                PublishNotice($"漂亮! 高拋紅筆彈雙倍命中 {target.UnitName}（-{dmg} HP）！");
            }
            else if (!string.IsNullOrEmpty(callout) && callout.StartsWith("★"))
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.HighArc, callout);
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddShake(14.0f, 0.26f);
                _cameraRig?.AddZoomPunch(0.022f);
                PublishNotice($"{callout} 近距離平射命中 {target.UnitName}（-{dmg} HP）！");
            }
            else
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.NormalDamage);
                PublishNotice($"命中 {target.UnitName}（-{dmg} HP）");
            }
        };

        projectile.ProjectileFinished += () =>
        {
            if (sessionSnapshot != _sessionVersion)
            {
                return;
            }

            _activeProjectiles = Mathf.Max(0, _activeProjectiles - 1);
            _postImpactSettleTimer = 0.38f;
        };

        projectile.Launch(
            muzzlePos,
            launchVelocity,
            CurrentWind,
            _terrain,
            shooter,
            baseDamage,
            blastRadius,
            elevationDeg,
            windScale,
            gravityScale,
            protractorEligible,
            Config,
            isHighArcCard,
            firedByPlayer,
            accentColor,
            splitCountAtApex,
            verticalDrill,
            highArcThresholdOverrideDeg,
            critMultiplierOverride,
            startAlreadyPassedApex,
            directFireAssaultEligible,
            highArcSplashBonusPx);
    }

    private void OnProjectileAndFallSettled()
    {
        if (CheckWinLose())
        {
            return;
        }

        if (_returnToEnemyQueueAfterFlight)
        {
            Phase = BattlePhase.EnemyTurn;
            EmitTurnStateChanged();
            AdvanceEnemyTurnQueue();
        }
        else
        {
            Phase = BattlePhase.PlayerTurn;
            EnsureLivingSquadUnitSelected();
            SyncPlayerControlsAndNotify();

            if (CurrentAp <= 0)
            {
                PublishNotice("AP 已歸零，請點擊右下紅章「結束回合」");
            }
        }
    }

    private void AdvanceEnemyTurnQueue()
    {
        if (CheckWinLose())
        {
            return;
        }

        while (_enemyActionQueue.Count > 0)
        {
            EnemyTankAI nextEnemy = _enemyActionQueue.Dequeue();
            if (!nextEnemy.IsDead)
            {
                TankBase? target = FindNearestLivingSquadTank(nextEnemy.GlobalPosition);
                if (target == null)
                {
                    CheckWinLose();
                    return;
                }

                nextEnemy.BeginTurnAction(target, _terrain, CurrentWind);
                return;
            }
        }

        BeginPlayerTurn();
    }

    private TankBase? FindNearestLivingSquadTank(Vector2 fromPos)
    {
        TankBase? closest = null;
        float bestDistSq = float.MaxValue;
        foreach (PlayerTankController unit in _squad)
        {
            if (unit.IsDead) continue;
            float d = fromPos.DistanceSquaredTo(unit.GlobalPosition);
            if (d < bestDistSq)
            {
                bestDistSq = d;
                closest = unit;
            }
        }
        return closest;
    }

    private void OnAnyTankDestroyed(TankBase destroyed)
    {
        if (!destroyed.IsPlayerTeam)
        {
            int bounty = destroyed is EnemyTankAI ai && ai.Archetype == EnemyArchetype.ExamBoss ? 50 : 20;
            Run.AddCoins(bounty);
            Run.Save.RecordEnemyDefeated();
            PublishNotice($"{destroyed.UnitName} 已損毀！（+{bounty} G）");
        }
        else
        {
            PublishNotice($"{destroyed.UnitName} 已損毀！");
            EnsureLivingSquadUnitSelected();
        }

        if (Phase == BattlePhase.PlayerTurn)
        {
            CheckWinLose();
        }
    }

    private bool CheckWinLose()
    {
        if (Phase == BattlePhase.BattleEnded || Phase == BattlePhase.StageReward || Phase == BattlePhase.MapOrShop)
        {
            return true;
        }

        bool anySquadAlive = false;
        foreach (PlayerTankController unit in _squad)
        {
            if (!unit.IsDead)
            {
                anySquadAlive = true;
                break;
            }
        }

        if (!anySquadAlive)
        {
            FinishRun(playerWon: false);
            return true;
        }

        bool anyEnemyAlive = false;
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsDead)
            {
                anyEnemyAlive = true;
                break;
            }
        }

        if (!anyEnemyAlive)
        {
            // Persist living squad HP and award stage clear coins
            for (int i = 0; i < _squad.Count && i < Run.SquadCarriedHp.Length; i++)
            {
                Run.SquadCarriedHp[i] = _squad[i].CurrentHp;
            }

            Run.AddCoins(Run.GetClearCoinReward());
            Run.MarkActiveNodeCompleted();

            if (!Run.IsBossNode && _rewardOverlay != null)
            {
                OpenStageRewardScreen();
            }
            else
            {
                FinishRun(playerWon: true);
            }
            return true;
        }

        return false;
    }

    private void OpenStageRewardScreen()
    {
        Phase = BattlePhase.StageReward;
        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
            unit.CancelCharge();
        }
        _trajectoryPreview.ClearPreview();
        _enemyActionQueue.Clear();
        _audioManager?.SetTreadMoving(false);
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);

        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);

        List<CardData> cardChoices = Run.RollCardRewardChoices(3);
        RelicData? relicOffer = Run.RollUnownedRelicOffer();
        _rewardOverlay?.ShowRewards(
            Run.CurrentColumn,
            RunManager.TotalMapColumns,
            Run.SquadCarriedHp[0],
            Run.SquadMaxHp[0],
            cardChoices,
            relicOffer);
    }

    private void OnStageRewardConfirmed(CardData? pickedCard, RelicData? pickedRelic, int healAmount)
    {
        if (pickedCard != null)
        {
            Run.Deck.AddCardToMasterDeck(pickedCard);
        }

        if (pickedRelic != null)
        {
            Run.Relics.AddRelic(pickedRelic);
        }

        if (healAmount > 0)
        {
            Run.HealLivingSquad(healAmount);
        }

        OpenRouteMap();
    }

    private void FinishRun(bool playerWon)
    {
        Phase = BattlePhase.BattleEnded;
        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
            unit.CancelCharge();
        }
        _trajectoryPreview.ClearPreview();
        _enemyActionQueue.Clear();
        _hasPendingFollowUpShot = false;
        _pendingDrillBlasts.Clear();

        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.CancelAction();
        }

        Run.Save.RecordRunFinished(playerWon, Run.TotalTurnsInRun);

        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
        _audioManager?.SetTreadMoving(false);
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);

        int totalSquadHp = 0;
        int totalSquadMax = 0;
        foreach (PlayerTankController unit in _squad)
        {
            totalSquadHp += unit.CurrentHp;
            totalSquadMax += unit.MaxHp;
        }

        EmitSignal(SignalName.BattleFinished, playerWon, Run.TotalTurnsInRun, totalSquadHp, totalSquadMax);

        _resultOverlay?.ShowRunResult(
            playerWon,
            Mathf.Clamp(Run.CurrentColumn, 1, RunManager.TotalMapColumns),
            RunManager.TotalMapColumns,
            Run.TotalTurnsInRun,
            totalSquadHp,
            totalSquadMax,
            Run.Deck.MasterDeck.Count,
            Run.Relics.OwnedRelics.Count,
            Run.Save.Profile);

        PublishNotice(playerWon ? "期末大考滿分通關！全站制霸！" : "小隊全滅！請重新部署再戰");
    }

    private void OnTerrainIslandCollapsed(Vector2 worldCenter, float approxRadius, int cellCount)
    {
        Run.Save.RecordIslandCollapsed();
        SpawnExplosionParticles(worldCenter, Mathf.Clamp(approxRadius * 0.7f, 22.0f, 65.0f), Config?.PencilGrayColor ?? Colors.Gray, isWhiteout: false);
        _cameraRig?.NotifyImpactAt(worldCenter, 0.75f);
        _cameraRig?.AddShake(Mathf.Clamp(approxRadius * 0.22f, 6.0f, 16.0f), 0.28f);
        _audioManager?.PlayExplosion(Mathf.Clamp(approxRadius, 30.0f, 75.0f), cellCount >= 55);
        if (cellCount >= 35)
        {
            SpawnFloatingText(worldCenter + new Vector2(0.0f, -24.0f), "↓ 孤島崩塌!", FloatingTextStyle.FallDamage);
            PublishNotice("地形支撐斷裂，整塊浮空孤島坍塌！");
        }
        _postImpactSettleTimer = 0.42f;
    }

    private void OnFallingChunkShattered(Vector2 impactPos, float approxRadius)
    {
        SpawnExplosionParticles(impactPos, Mathf.Clamp(approxRadius * 0.75f, 20.0f, 70.0f), Config?.PencilGrayColor ?? Colors.Gray, isWhiteout: false);
        _cameraRig?.AddShake(Mathf.Clamp(approxRadius * 0.18f, 5.0f, 14.0f), 0.22f);
        _audioManager?.PlayExplosion(Mathf.Clamp(approxRadius, 28.0f, 65.0f), false);
        _postImpactSettleTimer = 0.38f;
    }

    private void ExecuteDelayedDrillBlast(PendingDrillBlast blast)
    {
        _terrain.CarveCircle(blast.WorldPos, blast.BlastRadius);
        SpawnExplosionParticles(blast.WorldPos, blast.BlastRadius, blast.AccentColor, isWhiteout: false);
        _audioManager?.PlayExplosion(blast.BlastRadius + blast.StepNumber * 10.0f, blast.StepNumber == 3);
        _cameraRig?.AddShake(10.0f + blast.StepNumber * 2.0f, 0.22f);
        if (blast.StepNumber == 3)
        {
            _cameraRig?.AddZoomPunch(0.018f);
        }

        Godot.Collections.Array<Node> tankNodes = GetTree().GetNodesInGroup(TankBase.TanksGroupName);
        foreach (Node node in tankNodes)
        {
            if (node is not TankBase tank || tank.IsDead)
            {
                continue;
            }

            float dist = blast.WorldPos.DistanceTo(tank.GetHitboxCenterGlobal());
            if (dist <= blast.BlastRadius + tank.BlastHitboxRadius)
            {
                tank.TakeDamage(blast.SecondaryDamage, "DRILL");
                SpawnFloatingText(tank.GlobalPosition + new Vector2(0.0f, -50.0f), $"-{blast.SecondaryDamage}", FloatingTextStyle.NormalDamage);
            }
        }

        _postImpactSettleTimer = 0.38f;
    }

    private void OnTankFallDamage(TankBase tank, int damage, float fallDistancePx)
    {
        Vector2 popupPos = tank.GlobalPosition + new Vector2(0.0f, -58.0f);
        SpawnFloatingText(popupPos, $"-{damage}", FloatingTextStyle.FallDamage, "↓ 重摔!");
        _cameraRig?.AddShake(Mathf.Clamp(damage * 0.45f, 5.0f, 14.0f), 0.20f);
        _audioManager?.PlayExplosion(25.0f, false);
        PublishNotice($"{tank.UnitName} 高空重摔（-{damage} HP）");
    }

    private void SpawnExplosionParticles(Vector2 worldPos, float blastRadius, Color accentColor, bool isWhiteout)
    {
        if (ExplosionParticlesScene == null)
        {
            return;
        }

        ExplosionParticles burst = ExplosionParticlesScene.Instantiate<ExplosionParticles>();
        _effectsContainer.AddChild(burst);
        burst.PlayBurst(worldPos, blastRadius, accentColor, isWhiteout, Config);
    }

    private void SpawnFloatingText(Vector2 worldPos, string mainText, FloatingTextStyle style, string subBadge = "")
    {
        if (FloatingTextScene == null)
        {
            return;
        }

        FloatingText popup = FloatingTextScene.Instantiate<FloatingText>();
        _effectsContainer.AddChild(popup);
        popup.Initialize(worldPos, mainText, style, subBadge, Config);
    }

    private void UpdateTreadAudioState()
    {
        if (_audioManager == null)
        {
            return;
        }

        bool anyRolling = false;
        foreach (PlayerTankController unit in _squad)
        {
            if (unit.IsMovingHorizontally)
            {
                anyRolling = true;
                break;
            }
        }

        if (!anyRolling)
        {
            foreach (EnemyTankAI enemy in _enemies)
            {
                if (enemy.IsMovingHorizontally)
                {
                    anyRolling = true;
                    break;
                }
            }
        }

        _audioManager.SetTreadMoving(anyRolling && Phase != BattlePhase.BattleEnded && Phase != BattlePhase.StageReward && Phase != BattlePhase.MapOrShop);
    }

    private bool AreAllLivingTanksSettled()
    {
        foreach (PlayerTankController unit in _squad)
        {
            if (!unit.IsSettled)
            {
                return false;
            }
        }

        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsSettled)
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureLivingSquadUnitSelected()
    {
        if (_squad.Count == 0)
        {
            return;
        }

        if (_squad[ActiveSquadIndex].IsDead)
        {
            for (int i = 0; i < _squad.Count; i++)
            {
                if (!_squad[i].IsDead)
                {
                    ActiveSquadIndex = i;
                    break;
                }
            }
        }

        for (int i = 0; i < _squad.Count; i++)
        {
            _squad[i].SetActiveSquadFocus(i == ActiveSquadIndex && !_squad[i].IsDead);
        }
    }

    private void SyncPlayerControlsAndNotify()
    {
        bool canAct = Phase == BattlePhase.PlayerTurn && !PlayerTank.IsDead;
        bool canFire = canAct && CardResolver.CanFireLoadedAmmo(CurrentAp, out _);
        for (int i = 0; i < _squad.Count; i++)
        {
            bool isActive = i == ActiveSquadIndex && canAct;
            _squad[i].ControlsEnabled = isActive;
            _squad[i].CanFireNow = isActive && canFire;
        }
        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
    }

    private void EmitTurnStateChanged()
    {
        EmitSignal(SignalName.TurnStateChanged, TurnNumber, (int)Phase, CurrentAp, CurrentMaxApThisTurn, CurrentWind);
    }

    private void PublishNotice(string message)
    {
        EmitSignal(SignalName.BattleNotice, message);
    }

    private float RollRandomWind()
    {
        if (Config == null)
        {
            return 0.0f;
        }

        int stepCount = Mathf.RoundToInt((Config.WindMax - Config.WindMin) / Config.WindStep);
        int picked = GD.RandRange(0, stepCount);
        float value = Config.WindMin + picked * Config.WindStep;
        return Mathf.Snapped(value, Config.WindStep);
    }

    public static string FormatWindText(float wind)
    {
        if (Mathf.IsZeroApprox(wind))
        {
            return "0.0 無風";
        }

        string dir = wind > 0.0f ? "→" : "←";
        return $"{dir} {Mathf.Abs(wind):0.0}";
    }
}
