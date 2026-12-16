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
    BattleEnded = 4
}

/// <summary>
/// Core turn-based state machine integrated with Alpha M1 3-Stage Roguelike Mini-Run:
/// DeckManager cycling (permanent Main Cannon + 4-card hand), 10-card pool effects,
/// RelicManager modifiers, sequential enemy AI, and post-stage RewardOverlay progression.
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
    [Export] public int MaxApPerTurn { get; set; } = 3;
    [Export] public float PlayerSpawnX { get; set; } = 300.0f;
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

    public PlayerTankController PlayerTank => _playerTank;
    public IReadOnlyList<EnemyTankAI> Enemies => _enemies;
    public AudioManager? Audio => _audioManager;

    private DestructibleTerrain _terrain = null!;
    private PlayerTankController _playerTank = null!;
    private Node2D _entitiesRoot = null!;
    private TrajectoryPreview _trajectoryPreview = null!;
    private Node2D _projectilesContainer = null!;
    private Node2D _effectsContainer = null!;
    private CameraRig? _cameraRig;
    private AudioManager? _audioManager;
    private RewardOverlay? _rewardOverlay;
    private ResultOverlay? _resultOverlay;
    private readonly List<EnemyTankAI> _enemies = new();
    private readonly Queue<EnemyTankAI> _enemyActionQueue = new();

    // Deferred second shot for DoubleNotes card (deterministic _PhysicsProcess timer)
    private bool _hasPendingFollowUpShot;
    private float _pendingFollowUpTimer;
    private Vector2 _pendingFollowUpMuzzle;
    private Vector2 _pendingFollowUpVel;
    private float _pendingFollowUpElevation;
    private CardEffectResolver.ConsumedShotContext _pendingFollowUpContext;

    // Delayed sequential vertical blasts for Heavy Eraser (BAM -> BAM -> BAM feel!)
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

        _terrain = GetNode<DestructibleTerrain>("L2_Terrain");
        _entitiesRoot = GetNode<Node2D>("L4_Entities");
        _playerTank = GetNode<PlayerTankController>("L4_Entities/PlayerTank");
        _trajectoryPreview = GetNode<TrajectoryPreview>("L4_TrajectoryPreview");
        _projectilesContainer = GetNode<Node2D>("L4_Projectiles");
        _effectsContainer = GetNodeOrNull<Node2D>("L4_Effects") ?? _projectilesContainer;
        _cameraRig = GetNodeOrNull<CameraRig>("CameraRig");
        _audioManager = GetNodeOrNull<AudioManager>("AudioManager");

        _terrain.Config = Config;
        _terrain.IslandCollapsed += OnTerrainIslandCollapsed;
        _terrain.FallingChunkShattered += OnFallingChunkShattered;
        _playerTank.Config = Config;
        _trajectoryPreview.Config = Config;

        _playerTank.ShotFired += OnPlayerShotFired;
        _playerTank.ShotCancelled += () =>
        {
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            PublishNotice("已無損取消蓄力");
        };
        _playerTank.CancelSelectionRequested += OnPlayerCancelSelectionRequested;
        _playerTank.FireBlocked += PublishNotice;
        _playerTank.FallDamageTaken += (dmg, dist) => OnTankFallDamage(_playerTank, dmg, dist);
        _playerTank.HealthChanged += (_, _, _, reason) =>
        {
            if (reason == "ABYSS")
            {
                SpawnFloatingText(
                    new Vector2(_playerTank.GlobalPosition.X, (Config?.TerrainHeight ?? 1080) - 120.0f),
                    "✕ 墜出戰場!",
                    FloatingTextStyle.AbyssKill);
                _cameraRig?.AddShake(14.0f, 0.30f);
                _audioManager?.PlayExplosion(55.0f, true);
            }
        };
        _playerTank.TankDestroyed += OnAnyTankDestroyed;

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
        int maxHp = Config?.PlayerMaxHp ?? 100;
        Run.StartNewRun(maxHp);
        _rewardOverlay?.HideOverlay();
        _resultOverlay?.HideOverlay();
        LoadCurrentStage(isFreshRun: true);
    }

    public bool SelectOrUseCardByIndex(int slotIndex)
    {
        if (Phase != BattlePhase.PlayerTurn || _playerTank.IsCharging || _playerTank.IsDead)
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
        if (Phase != BattlePhase.PlayerTurn || _playerTank.IsCharging)
        {
            return;
        }

        if (CheckWinLose())
        {
            return;
        }

        // Discard remaining hand at end of player turn (classic deckbuilder loop)
        Deck.DiscardHand();
        CardResolver.ResetToDefaultWeapon();

        _playerTank.ControlsEnabled = false;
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
        if (Phase == BattlePhase.StageReward)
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

        // Number keys 1..5 select permanent Main Cannon (1) + up to 4 hand cards (2..5); M toggles mute
        if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
        {
            if (keyEvent.PhysicalKeycode == Key.M)
            {
                _audioManager?.ToggleMute();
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
            _playerTank.MouseClickFireEnabled = !_debugDigMode;
            _playerTank.CancelCharge();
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

        // Deterministic follow-up shot timer for DoubleNotes card
        if (_hasPendingFollowUpShot)
        {
            _pendingFollowUpTimer -= dt;
            if (_pendingFollowUpTimer <= 0.0f)
            {
                _hasPendingFollowUpShot = false;
                _playerTank.TriggerMuzzleFlash(1.1f);
                LaunchPlayerCardProjectile(
                    _pendingFollowUpMuzzle,
                    _pendingFollowUpVel,
                    _pendingFollowUpElevation,
                    _pendingFollowUpContext,
                    damageMultiplier: 0.70f);
                _audioManager?.PlayCannonFire(0.65f);
                _cameraRig?.AddShake(4.8f, 0.12f);
            }
        }

        // Delayed 3-stage vertical chain blasts for Heavy Eraser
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

        if (Phase == BattlePhase.PlayerTurn && !_playerTank.IsDead && _playerTank.CanFireNow)
        {
            CardData? loaded = CardResolver.LoadedAmmoCard;
            float windScale = CardResolver.IgnoreWindNextShot ? 0.0f : (loaded?.WindScale ?? 1.0f);
            float gravityScale = loaded?.GravityScale ?? 1.0f;

            float previewSpeed = Config.EvaluateLaunchSpeed(_playerTank.PreviewChargeRatio);
            Vector2 previewVel = BallisticMath.ComputeLaunchVelocity(
                _playerTank.ElevationDeg,
                _playerTank.FacingDirection,
                previewSpeed);

            _trajectoryPreview.ProtractorActive = CardResolver.ProtractorActiveThisTurn;
            _trajectoryPreview.UpdatePreview(
                _playerTank.GetMuzzleGlobalPosition(),
                previewVel,
                CurrentWind,
                windScale,
                gravityScale,
                _terrain.IsSolidAt);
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

    private void LoadCurrentStage(bool isFreshRun)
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

        // Clear existing enemies (both scene-placed initial ones and dynamically spawned ones)
        foreach (Node child in _entitiesRoot.GetChildren())
        {
            if (child is EnemyTankAI existingEnemy)
            {
                existingEnemy.CancelAction();
                existingEnemy.QueueFree();
            }
        }
        _enemies.Clear();

        // Build stage terrain silhouette
        _terrain.ResetTerrain(Run.CurrentStageIndex);

        // Apply relic modifiers to SV-01 & restore carried HP
        ApplyRelicModifiersToPlayer();
        _playerTank.ResetTankState();
        _playerTank.SetCurrentHp(Run.PlayerCarriedHp);
        float playerY = _terrain.GetSurfaceY(PlayerSpawnX) - 20.0f;
        _playerTank.GlobalPosition = new Vector2(PlayerSpawnX, playerY);

        // Spawn stage encounter enemies
        IReadOnlyList<RunManager.EnemySpawnSpec> specs = Run.GetCurrentStageEnemySpecs();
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
        PublishNotice($"{Run.GetStageTitle()} — 開戰！");
    }

    private void WireEnemySignals(EnemyTankAI enemy)
    {
        EnemyTankAI captured = enemy;
        captured.EnemyShotFired += OnEnemyShotFired;
        captured.EnemyActionAborted += OnEnemyActionAborted;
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

    private void ApplyRelicModifiersToPlayer()
    {
        if (Config == null)
        {
            return;
        }

        _playerTank.EffectiveHighArcThresholdDeg = Relics.GetEffectiveHighArcThresholdDeg(Config);
        _playerTank.TurnMoveLimitPx = Relics.GetEffectiveTurnMoveLimit(Config);
        _playerTank.MaxStepUpPx = Relics.GetEffectiveStepUpPx(16.0f);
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

        ApplyRelicModifiersToPlayer();
        _playerTank.ResetTurnMoveBudget();

        SyncPlayerControlsAndNotify();
        PublishNotice($"{Run.GetStageTitle()} · 第 {TurnNumber} 回合（{CurrentAp} AP，風速 {FormatWindText(CurrentWind)}）");
    }

    private void HandleImmediateCommandEffect(CardSpecialEffect effect, CardData? card)
    {
        switch (effect)
        {
            case CardSpecialEffect.Protractor:
                _trajectoryPreview.ProtractorActive = true;
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                break;

            case CardSpecialEffect.WashiTapeRepair:
                float halfWidth = card != null && card.BlastRadius > 0.0f ? card.BlastRadius * 1.35f : 62.0f;
                // Place flat top strictly below SV-01 capsule bottom (+13px radius + 4px safety margin)
                // so the tank settles cleanly onto the fresh tape platform without ever clipping or jittering.
                Vector2 supportTop = _playerTank.GlobalPosition + new Vector2(0.0f, 17.0f);
                _terrain.AddFlatSupportPlatform(supportTop, halfWidth, thickness: 42.0f);
                int healed = _playerTank.Heal(14);
                _audioManager?.PlayPaperStamp(isHeavyStamp: true);
                SpawnFloatingText(
                    _playerTank.GlobalPosition + new Vector2(0.0f, -52.0f),
                    healed > 0 ? $"+{healed} HP" : "地形已修補",
                    FloatingTextStyle.NormalDamage,
                    "紙膠帶修補!");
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
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        float chargeRatio,
        int fallbackDamage,
        float fallbackBlastRadius)
    {
        if (Phase != BattlePhase.PlayerTurn || ProjectileScene == null)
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

        _playerTank.TriggerMuzzleFlash(Mathf.Lerp(0.85f, 1.35f, chargeRatio));
        _audioManager?.PlayCannonFire(chargeRatio);
        _cameraRig?.AddShake(5.5f, 0.14f);

        LaunchPlayerCardProjectile(muzzlePos, launchVelocity, elevationDeg, ctx, damageMultiplier: 1.0f);

        if (ctx.DoubleFire)
        {
            _hasPendingFollowUpShot = true;
            _pendingFollowUpTimer = 0.22f;
            _pendingFollowUpMuzzle = muzzlePos;
            _pendingFollowUpVel = launchVelocity;
            _pendingFollowUpElevation = elevationDeg;
            _pendingFollowUpContext = ctx;
            PublishNotice($"雙倍連射《{ctx.FiredCard.DisplayName}》！（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {Mathf.RoundToInt(chargeRatio * 100.0f)}%）");
        }
        else
        {
            PublishNotice($"擊發《{ctx.FiredCard.DisplayName}》（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {Mathf.RoundToInt(chargeRatio * 100.0f)}%）");
        }
    }

    private void LaunchPlayerCardProjectile(
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        CardEffectResolver.ConsumedShotContext ctx,
        float damageMultiplier)
    {
        CardData card = ctx.FiredCard;
        int effectiveDamage = Mathf.Max(1, Mathf.RoundToInt(card.BaseDamage * damageMultiplier));
        float effectiveRadius = Relics.GetEffectiveBlastRadius(card.BlastRadius);
        float windScale = ctx.IgnoreWind ? 0.0f : card.WindScale;
        float? highArcDeg = Config != null ? Relics.GetEffectiveHighArcThresholdDeg(Config) : null;
        float? critMult = Config != null ? Relics.GetEffectiveCritMultiplier(Config) : null;

        SpawnProjectile(
            muzzlePos,
            launchVelocity,
            _playerTank,
            effectiveDamage,
            effectiveRadius,
            elevationDeg,
            windScale,
            card.GravityScale,
            protractorEligible: ctx.ProtractorEligible,
            isHighArcCard: card.SpecialEffect == CardSpecialEffect.HighArcDouble,
            firedByPlayer: true,
            accentColor: card.AccentColor,
            splitAtApex: card.SpecialEffect == CardSpecialEffect.SplitAtApex,
            verticalDrill: card.SpecialEffect == CardSpecialEffect.VerticalDrill,
            highArcThresholdOverrideDeg: highArcDeg,
            critMultiplierOverride: critMult,
            startAlreadyPassedApex: false);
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
        _playerTank.ControlsEnabled = false;
        _playerTank.CancelCharge();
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
        bool splitAtApex = false,
        bool verticalDrill = false,
        float? highArcThresholdOverrideDeg = null,
        float? critMultiplierOverride = null,
        bool startAlreadyPassedApex = false)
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

        if (splitAtApex)
        {
            projectile.SplitAtApexTriggered += (apexPos, apexVel, elevDeg, splitDmg, splitRadius) =>
            {
                if (sessionSnapshot != _sessionVersion)
                {
                    return;
                }

                _audioManager?.PlayPaperStamp(isHeavyStamp: false);
                SpawnFloatingText(apexPos + new Vector2(0.0f, -24.0f), "△ 三連分裂!", FloatingTextStyle.HighArc);

                // Spawn 2 wing sub-shells spreading left & right from the apex
                float[] xOffsets = { -115.0f, 115.0f };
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
                        splitAtApex: false,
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

            // Heavy Eraser: schedule blast #2 (+0.17s) and blast #3 (+0.34s) vertically downward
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

            Vector2 popupPos = target.GlobalPosition + new Vector2(0.0f, -54.0f);
            if (isCrit && isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectHighArc, "100分! Q.E.D. 漂亮!");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(18.0f, 0.36f);
                _cameraRig?.AddZoomPunch(0.038f);
                PublishNotice($"100分! Q.E.D. 高拋雙倍暴擊命中 {target.UnitName}（-{dmg} HP）！");
            }
            else if (isCrit)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectSolution, "100分! Q.E.D.");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(15.0f, 0.30f);
                _cameraRig?.AddZoomPunch(0.028f);
                PublishNotice($"100分! Q.E.D. 完美解暴擊命中 {target.UnitName}（-{dmg} HP）！");
            }
            else if (isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.HighArc, "漂亮! 高拋x2");
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddShake(14.0f, 0.28f);
                _cameraRig?.AddZoomPunch(0.024f);
                PublishNotice($"漂亮! 高拋紅筆彈雙倍命中 {target.UnitName}（-{dmg} HP）！");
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
            splitAtApex,
            verticalDrill,
            highArcThresholdOverrideDeg,
            critMultiplierOverride,
            startAlreadyPassedApex);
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
                nextEnemy.BeginTurnAction(_playerTank, _terrain, CurrentWind);
                return;
            }
        }

        BeginPlayerTurn();
    }

    private void OnAnyTankDestroyed(TankBase destroyed)
    {
        PublishNotice($"{destroyed.UnitName} 已損毀！");

        if (Phase == BattlePhase.PlayerTurn)
        {
            CheckWinLose();
        }
    }

    private bool CheckWinLose()
    {
        if (Phase == BattlePhase.BattleEnded || Phase == BattlePhase.StageReward)
        {
            return true;
        }

        if (_playerTank.IsDead)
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
            if (!Run.IsFinalStage && _rewardOverlay != null)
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
        Run.PlayerCarriedHp = _playerTank.CurrentHp;
        _playerTank.ControlsEnabled = false;
        _playerTank.CancelCharge();
        _trajectoryPreview.ClearPreview();
        _enemyActionQueue.Clear();
        _audioManager?.SetTreadMoving(false);
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);

        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);

        List<CardData> cardChoices = Run.RollCardRewardChoices(3);
        RelicData? relicOffer = Run.RollUnownedRelicOffer();
        _rewardOverlay?.ShowRewards(
            Run.CurrentStageIndex + 1,
            RunManager.TotalStages,
            _playerTank.CurrentHp,
            _playerTank.MaxHp,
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
            Run.PlayerCarriedHp = Mathf.Min(_playerTank.MaxHp, Run.PlayerCarriedHp + healAmount);
        }

        Run.AdvanceToNextStage();
        LoadCurrentStage(isFreshRun: false);
    }

    private void FinishRun(bool playerWon)
    {
        Phase = BattlePhase.BattleEnded;
        _playerTank.ControlsEnabled = false;
        _playerTank.CancelCharge();
        _trajectoryPreview.ClearPreview();
        _enemyActionQueue.Clear();
        _hasPendingFollowUpShot = false;
        _pendingDrillBlasts.Clear();

        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.CancelAction();
        }

        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
        _audioManager?.SetTreadMoving(false);
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
        EmitSignal(SignalName.BattleFinished, playerWon, Run.TotalTurnsInRun, _playerTank.CurrentHp, _playerTank.MaxHp);

        _resultOverlay?.ShowRunResult(
            playerWon,
            Run.CurrentStageIndex + 1,
            RunManager.TotalStages,
            Run.TotalTurnsInRun,
            _playerTank.CurrentHp,
            _playerTank.MaxHp,
            Run.Deck.MasterDeck.Count,
            Run.Relics.OwnedRelics.Count);

        PublishNotice(playerWon ? "全關卡制霸！100分通關！" : $"戰車損毀！止步第 {Run.CurrentStageIndex + 1}/{RunManager.TotalStages} 關");
    }

    private void OnTerrainIslandCollapsed(Vector2 worldCenter, float approxRadius, int cellCount)
    {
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

        // Apply secondary shaft damage if any tank slipped into the drilling blast zone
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

        bool anyRolling = _playerTank.IsMovingHorizontally;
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

        _audioManager.SetTreadMoving(anyRolling && Phase != BattlePhase.BattleEnded && Phase != BattlePhase.StageReward);
    }

    private bool AreAllLivingTanksSettled()
    {
        if (!_playerTank.IsSettled)
        {
            return false;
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

    private void SyncPlayerControlsAndNotify()
    {
        bool canAct = Phase == BattlePhase.PlayerTurn && !_playerTank.IsDead;
        _playerTank.ControlsEnabled = canAct;
        _playerTank.CanFireNow = canAct && CardResolver.CanFireLoadedAmmo(CurrentAp, out _);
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
