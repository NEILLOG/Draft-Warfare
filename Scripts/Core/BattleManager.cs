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
    BattleEnded = 3
}

/// <summary>
/// Core turn-based state machine for Draft Warfare:
/// PlayerTurn (3 AP + random wind) -> ProjectileInFlight (wait shells + falling units) ->
/// EnemyTurn (surviving enemies act sequentially) -> CheckWinLose -> next PlayerTurn.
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
    [Export] public Godot.Collections.Array<CardData> DeckCards { get; set; } = new();
    [Export] public int MaxApPerTurn { get; set; } = 3;
    [Export] public float PlayerSpawnX { get; set; } = 300.0f;
    [Export] public float TurretSpawnX { get; set; } = 1560.0f;
    [Export] public float RoverSpawnX { get; set; } = 1240.0f;
    [Export] public float DebugDigRadius { get; set; } = 45.0f;

    public BattlePhase Phase { get; private set; } = BattlePhase.PlayerTurn;
    public int TurnNumber { get; private set; }
    public int CurrentAp { get; private set; }
    public float CurrentWind { get; private set; }
    public CardEffectResolver CardResolver { get; } = new();

    public PlayerTankController PlayerTank => _playerTank;
    public IReadOnlyList<EnemyTankAI> Enemies => _enemies;
    public AudioManager? Audio => _audioManager;

    private DestructibleTerrain _terrain = null!;
    private PlayerTankController _playerTank = null!;
    private TrajectoryPreview _trajectoryPreview = null!;
    private Node2D _projectilesContainer = null!;
    private Node2D _effectsContainer = null!;
    private CameraRig? _cameraRig;
    private AudioManager? _audioManager;
    private readonly List<EnemyTankAI> _enemies = new();
    private readonly Queue<EnemyTankAI> _enemyActionQueue = new();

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

        LoadDefaultDeckIfEmpty();

        _terrain = GetNode<DestructibleTerrain>("L2_Terrain");
        _playerTank = GetNode<PlayerTankController>("L4_Entities/PlayerTank");
        _trajectoryPreview = GetNode<TrajectoryPreview>("L4_TrajectoryPreview");
        _projectilesContainer = GetNode<Node2D>("L4_Projectiles");
        _effectsContainer = GetNodeOrNull<Node2D>("L4_Effects") ?? _projectilesContainer;
        _cameraRig = GetNodeOrNull<CameraRig>("CameraRig");
        _audioManager = GetNodeOrNull<AudioManager>("AudioManager");

        _terrain.Config = Config;
        _playerTank.Config = Config;
        _trajectoryPreview.Config = Config;

        _enemies.Clear();
        Node entitiesRoot = GetNode<Node>("L4_Entities");
        foreach (Node child in entitiesRoot.GetChildren())
        {
            if (child is EnemyTankAI enemy)
            {
                EnemyTankAI capturedEnemy = enemy;
                capturedEnemy.Config = Config;
                capturedEnemy.EnemyShotFired += OnEnemyShotFired;
                capturedEnemy.EnemyActionAborted += OnEnemyActionAborted;
                capturedEnemy.FallDamageTaken += (dmg, dist) => OnTankFallDamage(capturedEnemy, dmg, dist);
                capturedEnemy.HealthChanged += (_, _, _, reason) =>
                {
                    if (reason == "ABYSS")
                    {
                        SpawnFloatingText(
                            new Vector2(capturedEnemy.GlobalPosition.X, (Config?.TerrainHeight ?? 1080) - 120.0f),
                            "✕ 墜出戰場!",
                            FloatingTextStyle.AbyssKill);
                        _cameraRig?.AddShake(12.0f, 0.28f);
                        _audioManager?.PlayExplosion(50.0f, true);
                    }
                };
                capturedEnemy.TankDestroyed += OnAnyTankDestroyed;
                _enemies.Add(capturedEnemy);
            }
        }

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

        CardResolver.InitializeDeck(DeckCards);

        BattleHud? hud = GetNodeOrNull<BattleHud>("HUD_Layer/BattleHud");
        hud?.BindBattleManager(this);

        ResultOverlay? resultOverlay = GetNodeOrNull<ResultOverlay>("Overlay_Layer/ResultOverlay");
        if (resultOverlay != null)
        {
            resultOverlay.Config = Config;
            BattleFinished += resultOverlay.ShowResult;
            BattleRestarted += resultOverlay.HideOverlay;
            resultOverlay.RestartRequested += RestartBattle;
        }

        CallDeferred(MethodName.StartFreshBattleDeferred);
    }

    public void RestartBattle()
    {
        _sessionVersion++;
        _activeProjectiles = 0;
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

        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.CancelAction();
        }

        _terrain.ResetTerrain();
        PlaceUnitsOnTerrainSurface();
        _playerTank.ResetTankState();
        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.ResetTankState();
        }

        TurnNumber = 0;
        _audioManager?.PlayPaperStamp(isHeavyStamp: false);
        EmitSignal(SignalName.BattleRestarted);
        BeginPlayerTurn();
    }

    public bool SelectOrUseCardByIndex(int index)
    {
        if (Phase != BattlePhase.PlayerTurn || _playerTank.IsCharging || _playerTank.IsDead)
        {
            return false;
        }

        if (index < 0 || index >= CardResolver.Deck.Count)
        {
            return false;
        }

        CardData card = CardResolver.Deck[index];
        int ap = CurrentAp;
        bool ok = CardResolver.TrySelectOrUseCard(card, ref ap, out string feedback, out bool executedCommand);
        CurrentAp = ap;

        if (!ok)
        {
            PublishNotice(feedback);
            return false;
        }

        if (executedCommand && card.SpecialEffect == CardSpecialEffect.Protractor)
        {
            _trajectoryPreview.ProtractorActive = true;
            _audioManager?.PlayPaperStamp(isHeavyStamp: true);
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
        PublishNotice("敵方回合開始");
        AdvanceEnemyTurnQueue();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Phase == BattlePhase.BattleEnded)
        {
            if (@event.IsActionPressed("reset_battle"))
            {
                RestartBattle();
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        // Number keys 1..4 select/activate the 4 cards (Mac trackpad friendly), M toggles mute
        if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
        {
            if (keyEvent.PhysicalKeycode == Key.M)
            {
                _audioManager?.ToggleMute();
                GetViewport().SetInputAsHandled();
                return;
            }

            int cardIdx = keyEvent.PhysicalKeycode switch
            {
                Key.Key1 => 0,
                Key.Key2 => 1,
                Key.Key3 => 2,
                Key.Key4 => 3,
                _ => -1
            };

            if (cardIdx >= 0)
            {
                SelectOrUseCardByIndex(cardIdx);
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

        // Keep F2 debug click-to-dig available for quick terrain testing during PoC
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
        if (Phase == BattlePhase.ProjectileInFlight)
        {
            if (_activeProjectiles > 0)
            {
                return;
            }

            if (_postImpactSettleTimer > 0.0f)
            {
                _postImpactSettleTimer -= (float)delta;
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
            float windScale = loaded?.WindScale ?? 1.0f;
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

    private void StartFreshBattleDeferred()
    {
        RestartBattle();
    }

    private void BeginPlayerTurn()
    {
        TurnNumber++;
        CurrentAp = MaxApPerTurn;
        CurrentWind = RollRandomWind();
        Phase = BattlePhase.PlayerTurn;

        CardResolver.ResetForNewTurn();
        _trajectoryPreview.ProtractorActive = false;
        _playerTank.ResetTurnMoveBudget();

        SyncPlayerControlsAndNotify();
        PublishNotice($"第 {TurnNumber} 回合：輪到你行動（3 AP，風速 {FormatWindText(CurrentWind)}）");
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
        if (!CardResolver.TryConsumeLoadedAmmoOnFire(ref ap, out CardData? firedCard) || firedCard == null)
        {
            PublishNotice("AP 不足，無法擊發");
            SyncPlayerControlsAndNotify();
            return;
        }

        CurrentAp = ap;
        _returnToEnemyQueueAfterFlight = false;
        EnterProjectileInFlight();

        _audioManager?.PlayCannonFire(chargeRatio);
        _cameraRig?.AddShake(5.5f, 0.14f);

        SpawnProjectile(
            muzzlePos,
            launchVelocity,
            _playerTank,
            firedCard.BaseDamage,
            firedCard.BlastRadius,
            elevationDeg,
            firedCard.WindScale,
            firedCard.GravityScale,
            protractorEligible: CardResolver.ProtractorActiveThisTurn,
            isHighArcCard: firedCard.SpecialEffect == CardSpecialEffect.HighArcDouble,
            firedByPlayer: true,
            accentColor: firedCard.AccentColor);

        PublishNotice($"擊發《{firedCard.DisplayName}》（仰角 {Mathf.RoundToInt(elevationDeg)}° / 力道 {Mathf.RoundToInt(chargeRatio * 100.0f)}%）");
    }

    private void OnEnemyShotFired(
        EnemyTankAI shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        int damage,
        float blastRadius)
    {
        if (Phase != BattlePhase.EnemyTurn || ProjectileScene == null)
        {
            return;
        }

        _returnToEnemyQueueAfterFlight = true;
        EnterProjectileInFlight();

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
        Color? accentColor)
    {
        if (ProjectileScene == null)
        {
            return;
        }

        int sessionSnapshot = _sessionVersion;
        Projectile projectile = ProjectileScene.Instantiate<Projectile>();
        _projectilesContainer.AddChild(projectile);
        _activeProjectiles++;

        projectile.Detonated += (impactPos, radius, directHit) =>
        {
            if (sessionSnapshot != _sessionVersion)
            {
                return;
            }

            bool isWhiteout = radius >= 75.0f;
            SpawnExplosionParticles(impactPos, radius, accentColor ?? Config?.CorrectionRedColor ?? Colors.Red, isWhiteout);
            _audioManager?.PlayExplosion(radius, directHit);

            float shakeStrength = isWhiteout ? 20.0f : (directHit ? 14.0f : 9.5f);
            float shakeDuration = isWhiteout ? 0.42f : 0.25f;
            _cameraRig?.AddShake(shakeStrength, shakeDuration);

            if (isWhiteout || directHit)
            {
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddZoomPunch(isWhiteout ? 0.032f : 0.018f);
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
            // Allow deferred collision rebuild + gravity to start dropping overhanging tanks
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
            accentColor);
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

        // All surviving enemies acted -> start next player turn with fresh AP & Wind
        BeginPlayerTurn();
    }

    private void OnAnyTankDestroyed(TankBase destroyed)
    {
        PublishNotice($"{destroyed.UnitName} 已損毀！");

        // If a unit dies outside projectile flight (e.g. debug dig or fall), check immediately
        if (Phase == BattlePhase.PlayerTurn)
        {
            CheckWinLose();
        }
    }

    private bool CheckWinLose()
    {
        if (Phase == BattlePhase.BattleEnded)
        {
            return true;
        }

        if (_playerTank.IsDead)
        {
            FinishBattle(playerWon: false);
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
            FinishBattle(playerWon: true);
            return true;
        }

        return false;
    }

    private void FinishBattle(bool playerWon)
    {
        Phase = BattlePhase.BattleEnded;
        _playerTank.ControlsEnabled = false;
        _playerTank.CancelCharge();
        _trajectoryPreview.ClearPreview();
        _enemyActionQueue.Clear();

        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.CancelAction();
        }

        EmitTurnStateChanged();
        EmitSignal(SignalName.CardStateChanged);
        _audioManager?.SetTreadMoving(false);
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
        EmitSignal(SignalName.BattleFinished, playerWon, TurnNumber, _playerTank.CurrentHp, _playerTank.MaxHp);
        PublishNotice(playerWon ? "作戰通過！敵軍全滅！" : "戰車損毀！作戰失敗");
    }

    private void OnTankFallDamage(TankBase tank, int damage, float fallDistancePx)
    {
        Vector2 popupPos = tank.GlobalPosition + new Vector2(0.0f, -58.0f);
        SpawnFloatingText(popupPos, $"-{damage}", FloatingTextStyle.FallDamage, $"↓ 墜落 {Mathf.RoundToInt(fallDistancePx)}px!");
        _cameraRig?.AddShake(Mathf.Clamp(damage * 0.45f, 5.0f, 14.0f), 0.20f);
        _audioManager?.PlayExplosion(25.0f, false);
        PublishNotice($"{tank.UnitName} 墜落 {Mathf.RoundToInt(fallDistancePx)}px（-{damage} HP）");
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

        _audioManager.SetTreadMoving(anyRolling && Phase != BattlePhase.BattleEnded);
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
        EmitSignal(SignalName.TurnStateChanged, TurnNumber, (int)Phase, CurrentAp, MaxApPerTurn, CurrentWind);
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

    private void PlaceUnitsOnTerrainSurface()
    {
        float playerY = _terrain.GetSurfaceY(PlayerSpawnX) - 20.0f;
        _playerTank.GlobalPosition = new Vector2(PlayerSpawnX, playerY);

        foreach (EnemyTankAI enemy in _enemies)
        {
            float spawnX = enemy.Archetype == EnemyArchetype.HeavyTurret ? TurretSpawnX : RoverSpawnX;
            float spawnY = _terrain.GetSurfaceY(spawnX) - 20.0f;
            enemy.GlobalPosition = new Vector2(spawnX, spawnY);
        }
    }

    private void LoadDefaultDeckIfEmpty()
    {
        if (DeckCards.Count > 0)
        {
            return;
        }

        string[] paths =
        {
            "res://Resources/Cards/MainCannon.tres",
            "res://Resources/Cards/WhiteoutBomb.tres",
            "res://Resources/Cards/Protractor.tres",
            "res://Resources/Cards/HighArcRedPen.tres"
        };

        foreach (string path in paths)
        {
            CardData? loaded = ResourceLoader.Load<CardData>(path);
            if (loaded != null)
            {
                DeckCards.Add(loaded);
            }
        }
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
