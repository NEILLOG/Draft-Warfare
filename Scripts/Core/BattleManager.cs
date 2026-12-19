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
/// Slimmed-down BattleManager orchestrator:
/// Owns Godot scene wiring, 2-tank squad controls & fuel, player turn state machine,
/// and delegates Run flow (RunFlowCoordinator), enemy turns (EnemyTurnCoordinator),
/// and projectile/VFX settlement (ProjectileCombatController) cleanly.
/// Preserves 100% of BattleScene.tscn exports & public signals.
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
    public int PlayerSmokeTurnsRemaining { get; private set; }

    public RunManager Run { get; } = new();
    public DeckManager Deck => Run.Deck;
    public RelicManager Relics => Run.Relics;
    public CardEffectResolver CardResolver { get; } = new();

    public IReadOnlyList<PlayerTankController> Squad => _squad;
    public int ActiveSquadIndex { get; private set; }
    public PlayerTankController PlayerTank =>
        _squad.Count > 0 ? _squad[Mathf.Clamp(ActiveSquadIndex, 0, _squad.Count - 1)] : _primaryTank;
    public IReadOnlyList<EnemyTankAI> Enemies => _enemyCoordinator.Enemies;
    public AudioManager? Audio => _audioManager;

    private DestructibleTerrain _terrain = null!;
    private PlayerTankController _primaryTank = null!;
    private PlayerTankController? _scoutTank;
    private readonly List<PlayerTankController> _squad = new();
    private Node2D _entitiesRoot = null!;
    private TrajectoryPreview _trajectoryPreview = null!;
    private CameraRig? _cameraRig;
    private AudioManager? _audioManager;

    private RunFlowCoordinator _runFlow = null!;
    private EnemyTurnCoordinator _enemyCoordinator = null!;
    private ProjectileCombatController _combat = null!;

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
        Node2D projectilesContainer = GetNode<Node2D>("L4_Projectiles");
        Node2D effectsContainer = GetNodeOrNull<Node2D>("L4_Effects") ?? projectilesContainer;
        _cameraRig = GetNodeOrNull<CameraRig>("CameraRig");
        _audioManager = GetNodeOrNull<AudioManager>("AudioManager");

        _terrain.Config = Config;
        _trajectoryPreview.Config = Config;

        // Build 3 focused coordinators
        _combat = new ProjectileCombatController(
            projectilesContainer,
            effectsContainer,
            _terrain,
            Run,
            _cameraRig,
            _audioManager,
            () => Config,
            () => ProjectileScene,
            () => ExplosionParticlesScene,
            () => FloatingTextScene,
            () => CurrentWind,
            () => _sessionVersion,
            t => _postImpactSettleTimer = t,
            PublishNotice);

        _enemyCoordinator = new EnemyTurnCoordinator(
            () => Phase,
            CheckWinLose,
            () => CurrentWind,
            () => PlayerSmokeTurnsRemaining > 0,
            BeginPlayerTurn,
            OnEnemyShotFired,
            OnBossPhaseTwoTriggered,
            _combat.HandleTankFallDamage,
            OnAnyTankDestroyed,
            _combat.SpawnFloatingText,
            (s, d) => _cameraRig?.AddShake(s, d),
            (r, h) => _audioManager?.PlayExplosion(r, h));
        _enemyCoordinator.BindAbortContinuation(() => _enemyCoordinator.AdvanceQueue(_squad, _terrain));

        _runFlow = new RunFlowCoordinator(
            Run,
            _audioManager,
            p => Phase = p,
            LockSquadAndClearPreview,
            () =>
            {
                EmitTurnStateChanged();
                EmitSignal(SignalName.CardStateChanged);
            },
            LoadCurrentBattleNode,
            (won, turns, hp, maxHp) => EmitSignal(SignalName.BattleFinished, won, turns, hp, maxHp),
            PublishNotice,
            QuerySquadHpSummary,
            RestartBattle);

        _terrain.IslandCollapsed += _combat.HandleTerrainIslandCollapsed;
        _terrain.FallingChunkShattered += _combat.HandleFallingChunkShattered;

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

        _runFlow.BindOverlays(this, Config);
        BattleRestarted += _runFlow.HideResultOverlay;

        CallDeferred(MethodName.StartFreshRunDeferred);
    }

    public void RestartBattle() => StartNewRun();

    public void StartNewRun() => _runFlow.StartNewRun();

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
        _combat.SpawnFloatingText(PlayerTank.GlobalPosition + new Vector2(0.0f, -52.0f), "+4 格油量!", FloatingTextStyle.HighArc);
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
        LockSquadAndClearPreview();

        if (_enemyCoordinator.EnqueueLivingEnemies() == 0)
        {
            CheckWinLose();
            return;
        }

        Phase = BattlePhase.EnemyTurn;
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
        PublishNotice("敵方回合開始");
        _enemyCoordinator.AdvanceQueue(_squad, _terrain);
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
        _combat.StepPendingTimers(dt, PlayerTank, GetTree());

        if (Phase == BattlePhase.ProjectileInFlight)
        {
            if (_combat.IsCombatBusy)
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
        if (PlayerSmokeTurnsRemaining > 0)
        {
            SyncSmokeCloudOverlay();
        }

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

    private void StartFreshRunDeferred() => StartNewRun();

    private void LockSquadAndClearPreview()
    {
        foreach (PlayerTankController unit in _squad)
        {
            unit.ControlsEnabled = false;
            unit.CancelCharge();
        }
        _trajectoryPreview.ClearPreview();
        _audioManager?.SetTreadMoving(false);
    }

    private (int TotalHp, int TotalMaxHp, int Sv01MaxHp, int Sv02MaxHp) QuerySquadHpSummary()
    {
        int totalHp = 0;
        int totalMax = 0;
        foreach (PlayerTankController unit in _squad)
        {
            totalHp += unit.CurrentHp;
            totalMax += unit.MaxHp;
        }

        int sv01Max = Config?.PlayerMaxHp ?? 115;
        int sv02Max = _scoutTank?.MaxHp ?? 75;
        return (totalHp, totalMax, sv01Max, sv02Max);
    }

    private void WirePlayerTankSignals(PlayerTankController tank)
    {
        PlayerTankController captured = tank;
        captured.ShotFired += (muzzle, vel, elev, ratio, dmg, rad) =>
            OnPlayerShotFired(captured, muzzle, vel, elev, ratio);
        captured.ShotCancelled += () =>
        {
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            PublishNotice("已無損取消蓄力");
        };
        captured.CancelSelectionRequested += OnPlayerCancelSelectionRequested;
        captured.FireBlocked += PublishNotice;
        captured.FallDamageTaken += (dmg, dist) => _combat.HandleTankFallDamage(captured, dmg, dist);
        captured.HealthChanged += (_, _, _, reason) =>
        {
            if (reason == "ABYSS")
            {
                _combat.SpawnFloatingText(
                    new Vector2(captured.GlobalPosition.X, (Config?.TerrainHeight ?? 1080) - 120.0f),
                    "✕ 墜出戰場!",
                    FloatingTextStyle.AbyssKill);
                _cameraRig?.AddShake(14.0f, 0.30f);
                _audioManager?.PlayExplosion(55.0f, true);
            }
        };
        captured.TankDestroyed += OnAnyTankDestroyed;
    }

    private void LoadCurrentBattleNode(bool isFreshRun)
    {
        _sessionVersion++;
        _combat.ResetForNewEncounter();
        _returnToEnemyQueueAfterFlight = false;
        _postImpactSettleTimer = 0.0f;

        _audioManager?.SetTreadMoving(false);
        _cameraRig?.ResetCamera();

        _terrain.ResetTerrain(Run.GetCurrentTerrainVariant());
        PlayerSmokeTurnsRemaining = 0;
        SyncSmokeCloudOverlay();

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

        EnsureLivingSquadUnitSelected();
        _enemyCoordinator.ClearAndSpawnEncounter(_entitiesRoot, _terrain, Config, Run.GetCurrentNodeEnemySpecs());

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

    private void OnBossPhaseTwoTriggered(EnemyTankAI boss)
    {
        _cameraRig?.TriggerHitstop(0.05f);
        _cameraRig?.AddShake(22.0f, 0.45f);
        _cameraRig?.AddZoomPunch(0.035f);
        _audioManager?.PlayExplosion(85.0f, true);
        _combat.SpawnFloatingText(boss.GlobalPosition + new Vector2(0.0f, -72.0f), "PHASE 2 紅筆加考!", FloatingTextStyle.PerfectHighArc, "三連齊射＋狂風!");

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
        if (TurnNumber > 1 && PlayerSmokeTurnsRemaining > 0)
        {
            PlayerSmokeTurnsRemaining--;
        }
        SyncSmokeCloudOverlay();
        SyncPlayerControlsAndNotify();
        PublishNotice($"{Run.GetCurrentStageTitle()} · 第 {TurnNumber} 回合（{CurrentAp} AP，風速 {FormatWindText(CurrentWind)}）");
    }

    private void SyncSmokeCloudOverlay()
    {
        if (PlayerSmokeTurnsRemaining <= 0)
        {
            _trajectoryPreview.UpdateSmokeCloudOverlay(false);
            return;
        }

        var positions = new List<Vector2>(_squad.Count);
        foreach (PlayerTankController unit in _squad)
        {
            if (!unit.IsDead)
            {
                positions.Add(unit.GlobalPosition);
            }
        }
        _trajectoryPreview.UpdateSmokeCloudOverlay(positions.Count > 0, positions);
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
                    _combat.SpawnFloatingText(
                        active.GlobalPosition + new Vector2(active.FacingDirection * 48.0f, -56.0f),
                        healed > 0 ? $"築前掩體 +{healed}HP" : "築起前方掩體!",
                        FloatingTextStyle.HighArc,
                        "紙膠帶掩體牆!");
                }
                else
                {
                    float bridgeLen = card?.IsUpgraded == true ? 250.0f : 210.0f;
                    _terrain.AddWashiAssaultBridge(active.GlobalPosition, active.FacingDirection, forwardLengthPx: bridgeLen);
                    _combat.SpawnFloatingText(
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
                _combat.SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), $"+{shieldAmt} 護盾", FloatingTextStyle.HighArc, "折紙護盾!");
                break;

            case CardSpecialEffect.OverchargeAp:
                active.TakeDamage(8, "OVERCHARGE");
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                _combat.SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), "+AP 超載!", FloatingTextStyle.HighArc, "-8 HP");
                CheckWinLose();
                break;

            case CardSpecialEffect.SquadRelay:
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                _combat.SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -52.0f), "小隊增傷!", FloatingTextStyle.HighArc);
                break;

            case CardSpecialEffect.SmokeScreen:
                int smokeTurns = card?.IsUpgraded == true ? 3 : 2;
                PlayerSmokeTurnsRemaining = Mathf.Max(PlayerSmokeTurnsRemaining, smokeTurns);
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                SyncSmokeCloudOverlay();
                _combat.SpawnFloatingText(active.GlobalPosition + new Vector2(0.0f, -56.0f), $"☁ 墨霧掩護 {smokeTurns} 回合!", FloatingTextStyle.HighArc, "敵軍命中大降!");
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
        float chargeRatio)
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

        _combat.LaunchPlayerCardProjectile(shooter, muzzlePos, launchVelocity, elevationDeg, ctx, damageMultiplier: 1.0f);

        if (ctx.DoubleFire)
        {
            _combat.QueueDoubleFollowUpShot(shooter, muzzlePos, launchVelocity, elevationDeg, ctx);
            PublishNotice($"雙倍連射《{ctx.FiredCard.DisplayName}》！（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {chargeRatio * 10.0f:0.0}格）");
        }
        else
        {
            PublishNotice($"{shooter.UnitName} 擊發《{ctx.FiredCard.DisplayName}》（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {chargeRatio * 10.0f:0.0}格）");
        }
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

        _combat.LaunchEnemyProjectile(shooter, muzzlePos, launchVelocity, elevationDeg, damage, blastRadius);
    }

    private void EnterProjectileInFlight()
    {
        Phase = BattlePhase.ProjectileInFlight;
        LockSquadAndClearPreview();
        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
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
            _enemyCoordinator.AdvanceQueue(_squad, _terrain);
        }
        else
        {
            Phase = BattlePhase.PlayerTurn;
            EnsureLivingSquadUnitSelected();
            SyncPlayerControlsAndNotify();

            if (CurrentAp <= 0)
            {
                PublishNotice("AP 已歸零，按 [E] 或點擊右下紅章「結束回合」");
            }
        }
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
            _enemyCoordinator.CancelAllActions();
            _combat.CancelPendingTimers();
            _runFlow.FinishRun(playerWon: false);
            return true;
        }

        if (!_enemyCoordinator.HasAnyLivingEnemy())
        {
            _enemyCoordinator.CancelAllActions();
            _combat.CancelPendingTimers();
            _runFlow.HandleAllEnemiesDefeated(_squad);
            return true;
        }

        return false;
    }

    private void UpdateTreadAudioState()
    {
        if (_audioManager == null)
        {
            return;
        }

        bool anyRolling = _enemyCoordinator.HasAnyRollingEnemy();
        if (!anyRolling)
        {
            foreach (PlayerTankController unit in _squad)
            {
                if (unit.IsMovingHorizontally)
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

        return _enemyCoordinator.AreAllLivingSettled();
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
