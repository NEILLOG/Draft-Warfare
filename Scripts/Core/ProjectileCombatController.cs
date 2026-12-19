using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Combat;
using DraftWarfare.Terrain;
using DraftWarfare.UI;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Owns live projectile spawning, apex splits, DoubleNotes follow-up shots,
/// Heavy Eraser 3-stage delayed vertical chain blasts, explosion particles, and floating combat text.
/// Extracted from BattleManager to keep combat VFX/ballistic settlement cleanly isolated.
/// </summary>
public sealed class ProjectileCombatController
{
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

    private readonly Node2D _projectilesContainer;
    private readonly Node2D _effectsContainer;
    private readonly DestructibleTerrain _terrain;
    private readonly RunManager _run;
    private readonly CameraRig? _cameraRig;
    private readonly AudioManager? _audioManager;
    private readonly Func<GameConfig?> _getConfig;
    private readonly Func<PackedScene?> _getProjectileScene;
    private readonly Func<PackedScene?> _getExplosionScene;
    private readonly Func<PackedScene?> _getFloatingTextScene;
    private readonly Func<float> _getCurrentWind;
    private readonly Func<int> _getSessionVersion;
    private readonly Action<float> _setPostImpactSettleTimer;
    private readonly Action<string> _publishNotice;

    private readonly List<PendingDrillBlast> _pendingDrillBlasts = new();

    private int _activeProjectiles;
    private bool _hasPendingFollowUpShot;
    private float _pendingFollowUpTimer;
    private PlayerTankController? _pendingFollowUpShooter;
    private Vector2 _pendingFollowUpMuzzle;
    private Vector2 _pendingFollowUpVel;
    private float _pendingFollowUpElevation;
    private CardEffectResolver.ConsumedShotContext _pendingFollowUpContext;

    public bool IsCombatBusy =>
        _activeProjectiles > 0 || _hasPendingFollowUpShot || _pendingDrillBlasts.Count > 0 || _terrain.HasActiveFallingChunks;

    public ProjectileCombatController(
        Node2D projectilesContainer,
        Node2D effectsContainer,
        DestructibleTerrain terrain,
        RunManager run,
        CameraRig? cameraRig,
        AudioManager? audioManager,
        Func<GameConfig?> getConfig,
        Func<PackedScene?> getProjectileScene,
        Func<PackedScene?> getExplosionScene,
        Func<PackedScene?> getFloatingTextScene,
        Func<float> getCurrentWind,
        Func<int> getSessionVersion,
        Action<float> setPostImpactSettleTimer,
        Action<string> publishNotice)
    {
        _projectilesContainer = projectilesContainer;
        _effectsContainer = effectsContainer;
        _terrain = terrain;
        _run = run;
        _cameraRig = cameraRig;
        _audioManager = audioManager;
        _getConfig = getConfig;
        _getProjectileScene = getProjectileScene;
        _getExplosionScene = getExplosionScene;
        _getFloatingTextScene = getFloatingTextScene;
        _getCurrentWind = getCurrentWind;
        _getSessionVersion = getSessionVersion;
        _setPostImpactSettleTimer = setPostImpactSettleTimer;
        _publishNotice = publishNotice;
    }

    public void ResetForNewEncounter()
    {
        _activeProjectiles = 0;
        _hasPendingFollowUpShot = false;
        _pendingDrillBlasts.Clear();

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
    }

    public void CancelPendingTimers()
    {
        _hasPendingFollowUpShot = false;
        _pendingDrillBlasts.Clear();
    }

    public void QueueDoubleFollowUpShot(
        PlayerTankController shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        CardEffectResolver.ConsumedShotContext ctx)
    {
        _hasPendingFollowUpShot = true;
        _pendingFollowUpTimer = 0.22f;
        _pendingFollowUpShooter = shooter;
        _pendingFollowUpMuzzle = muzzlePos;
        _pendingFollowUpVel = launchVelocity;
        _pendingFollowUpElevation = elevationDeg;
        _pendingFollowUpContext = ctx;
    }

    public void StepPendingTimers(float dt, PlayerTankController fallbackShooter, SceneTree tree)
    {
        if (_hasPendingFollowUpShot)
        {
            _pendingFollowUpTimer -= dt;
            if (_pendingFollowUpTimer <= 0.0f)
            {
                _hasPendingFollowUpShot = false;
                PlayerTankController shooter = _pendingFollowUpShooter ?? fallbackShooter;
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

        int curSession = _getSessionVersion();
        for (int i = _pendingDrillBlasts.Count - 1; i >= 0; i--)
        {
            PendingDrillBlast blast = _pendingDrillBlasts[i];
            if (blast.SessionVersion != curSession)
            {
                _pendingDrillBlasts.RemoveAt(i);
                continue;
            }

            blast.DelayRemaining -= dt;
            if (blast.DelayRemaining <= 0.0f)
            {
                _pendingDrillBlasts.RemoveAt(i);
                ExecuteDelayedDrillBlast(blast, tree);
            }
            else
            {
                _pendingDrillBlasts[i] = blast;
            }
        }
    }

    public void LaunchPlayerCardProjectile(
        PlayerTankController shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        CardEffectResolver.ConsumedShotContext ctx,
        float damageMultiplier)
    {
        GameConfig? config = _getConfig();
        CardData card = ctx.FiredCard;
        float totalMult = damageMultiplier * (1.0f + ctx.DamageBonusRatio);
        int effectiveDamage = Mathf.Max(1, Mathf.RoundToInt(card.BaseDamage * totalMult));
        float effectiveRadius = _run.Relics.GetEffectiveBlastRadius(card.BlastRadius);
        float vehicleWindScale = shooter.EvaluateVehicleWindScale(elevationDeg);
        float windScale = ctx.IgnoreWind ? 0.0f : card.WindScale * vehicleWindScale;
        float? highArcDeg = shooter.EffectiveHighArcThresholdDeg;
        float? critMult = config != null ? _run.Relics.GetEffectiveCritMultiplier(config) : null;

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

    public void LaunchEnemyProjectile(
        EnemyTankAI shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        int damage,
        float blastRadius)
    {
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
            accentColor: _getConfig()?.CorrectionRedColor);

        _publishNotice($"{shooter.UnitName} 開火！（仰角 {Mathf.RoundToInt(elevationDeg)}°）");
    }

    public void HandleTerrainIslandCollapsed(Vector2 worldCenter, float approxRadius, int cellCount)
    {
        GameConfig? config = _getConfig();
        _run.Save.RecordIslandCollapsed();
        SpawnExplosionParticles(worldCenter, Mathf.Clamp(approxRadius * 0.7f, 22.0f, 65.0f), config?.PencilGrayColor ?? Colors.Gray, isWhiteout: false);
        _cameraRig?.NotifyImpactAt(worldCenter, 0.75f);
        _cameraRig?.AddShake(Mathf.Clamp(approxRadius * 0.22f, 6.0f, 16.0f), 0.28f);
        _audioManager?.PlayExplosion(Mathf.Clamp(approxRadius, 30.0f, 75.0f), cellCount >= 55);
        if (cellCount >= 35)
        {
            SpawnFloatingText(worldCenter + new Vector2(0.0f, -24.0f), "↓ 孤島崩塌!", FloatingTextStyle.FallDamage);
            _publishNotice("地形支撐斷裂，整塊浮空孤島坍塌！");
        }
        _setPostImpactSettleTimer(0.42f);
    }

    public void HandleFallingChunkShattered(Vector2 impactPos, float approxRadius)
    {
        GameConfig? config = _getConfig();
        SpawnExplosionParticles(impactPos, Mathf.Clamp(approxRadius * 0.75f, 20.0f, 70.0f), config?.PencilGrayColor ?? Colors.Gray, isWhiteout: false);
        _cameraRig?.AddShake(Mathf.Clamp(approxRadius * 0.18f, 5.0f, 14.0f), 0.22f);
        _audioManager?.PlayExplosion(Mathf.Clamp(approxRadius, 28.0f, 65.0f), false);
        _setPostImpactSettleTimer(0.38f);
    }

    public void HandleTankFallDamage(TankBase tank, int damage, float fallDistancePx)
    {
        Vector2 popupPos = tank.GlobalPosition + new Vector2(0.0f, -58.0f);
        SpawnFloatingText(popupPos, $"-{damage}", FloatingTextStyle.FallDamage, "↓ 重摔!");
        _cameraRig?.AddShake(Mathf.Clamp(damage * 0.45f, 5.0f, 14.0f), 0.20f);
        _audioManager?.PlayExplosion(25.0f, false);
        _publishNotice($"{tank.UnitName} 高空重摔（-{damage} HP）");
    }

    public void SpawnExplosionParticles(Vector2 worldPos, float blastRadius, Color accentColor, bool isWhiteout)
    {
        PackedScene? scene = _getExplosionScene();
        if (scene == null)
        {
            return;
        }

        ExplosionParticles burst = scene.Instantiate<ExplosionParticles>();
        _effectsContainer.AddChild(burst);
        burst.PlayBurst(worldPos, blastRadius, accentColor, isWhiteout, _getConfig());
    }

    public void SpawnFloatingText(Vector2 worldPos, string mainText, FloatingTextStyle style, string subBadge = "")
    {
        PackedScene? scene = _getFloatingTextScene();
        if (scene == null)
        {
            return;
        }

        FloatingText popup = scene.Instantiate<FloatingText>();
        _effectsContainer.AddChild(popup);
        popup.Initialize(worldPos, mainText, style, subBadge, _getConfig());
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
        PackedScene? projScene = _getProjectileScene();
        if (projScene == null)
        {
            return;
        }

        GameConfig? config = _getConfig();
        int sessionSnapshot = _getSessionVersion();
        Projectile projectile = projScene.Instantiate<Projectile>();
        _projectilesContainer.AddChild(projectile);
        _activeProjectiles++;
        _cameraRig?.TrackProjectile(projectile);

        if (splitCountAtApex >= 3)
        {
            projectile.SplitAtApexTriggered += (apexPos, apexVel, elevDeg, splitDmg, splitRadius, count) =>
            {
                if (sessionSnapshot != _getSessionVersion())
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
                        startAlreadyPassedApex: true,
                        directFireAssaultEligible: false,
                        highArcSplashBonusPx: highArcSplashBonusPx);
                }
            };
        }

        projectile.Detonated += (impactPos, radius, directHit) =>
        {
            if (sessionSnapshot != _getSessionVersion())
            {
                return;
            }

            bool isWhiteout = radius >= 75.0f;
            Color fxColor = accentColor ?? config?.CorrectionRedColor ?? Colors.Red;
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
            if (sessionSnapshot != _getSessionVersion())
            {
                return;
            }

            if (firedByPlayer && !target.IsPlayerTeam)
            {
                _run.Save.RecordHitDamage(dmg, isCrit);
                if (isCrit)
                {
                    _run.AddCoins(10);
                }
            }

            Vector2 popupPos = target.GlobalPosition + new Vector2(0.0f, -54.0f);
            if (isCrit && isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectHighArc, "100分! Q.E.D. 漂亮!");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(18.0f, 0.36f);
                _cameraRig?.AddZoomPunch(0.038f);
                _publishNotice($"100分! Q.E.D. 高拋雙倍暴擊命中 {target.UnitName}（-{dmg} HP，+10 G）！");
            }
            else if (isCrit)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.PerfectSolution, "100分! Q.E.D.");
                _cameraRig?.TriggerHitstop(0.045f);
                _cameraRig?.AddShake(15.0f, 0.30f);
                _cameraRig?.AddZoomPunch(0.028f);
                _publishNotice($"100分! Q.E.D. 完美解暴擊命中 {target.UnitName}（-{dmg} HP，+10 G）！");
            }
            else if (isHighArc)
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.HighArc, "漂亮! 高拋x2");
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddShake(14.0f, 0.28f);
                _cameraRig?.AddZoomPunch(0.024f);
                _publishNotice($"漂亮! 高拋紅筆彈雙倍命中 {target.UnitName}（-{dmg} HP）！");
            }
            else if (!string.IsNullOrEmpty(callout) && callout.StartsWith("★"))
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.HighArc, callout);
                _cameraRig?.TriggerHitstop(0.04f);
                _cameraRig?.AddShake(14.0f, 0.26f);
                _cameraRig?.AddZoomPunch(0.022f);
                _publishNotice($"{callout} 近距離平射命中 {target.UnitName}（-{dmg} HP）！");
            }
            else
            {
                SpawnFloatingText(popupPos, $"-{dmg}", FloatingTextStyle.NormalDamage);
                _publishNotice($"命中 {target.UnitName}（-{dmg} HP）");
            }
        };

        projectile.ProjectileFinished += () =>
        {
            if (sessionSnapshot != _getSessionVersion())
            {
                return;
            }

            _activeProjectiles = Mathf.Max(0, _activeProjectiles - 1);
            _setPostImpactSettleTimer(0.38f);
        };

        projectile.Launch(
            muzzlePos,
            launchVelocity,
            _getCurrentWind(),
            _terrain,
            shooter,
            baseDamage,
            blastRadius,
            elevationDeg,
            windScale,
            gravityScale,
            protractorEligible,
            config,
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

    private void ExecuteDelayedDrillBlast(PendingDrillBlast blast, SceneTree tree)
    {
        _terrain.CarveCircle(blast.WorldPos, blast.BlastRadius);
        SpawnExplosionParticles(blast.WorldPos, blast.BlastRadius, blast.AccentColor, isWhiteout: false);
        _audioManager?.PlayExplosion(blast.BlastRadius + blast.StepNumber * 10.0f, blast.StepNumber == 3);
        _cameraRig?.AddShake(10.0f + blast.StepNumber * 2.0f, 0.22f);
        if (blast.StepNumber == 3)
        {
            _cameraRig?.AddZoomPunch(0.018f);
        }

        Godot.Collections.Array<Node> tankNodes = tree.GetNodesInGroup(TankBase.TanksGroupName);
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

        _setPostImpactSettleTimer(0.38f);
    }
}
