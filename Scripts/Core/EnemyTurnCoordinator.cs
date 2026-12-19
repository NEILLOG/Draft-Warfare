using System;
using System.Collections.Generic;
using DraftWarfare.Combat;
using DraftWarfare.Terrain;
using DraftWarfare.UI;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Manages encounter enemy lifecycle, turn action queue, target selection, smoke disruption forwarding,
/// and Phase-2 Boss transition. Designed as the clean extension point for future enemy passives
/// (regenerating shields, immobilized status, etc.).
/// </summary>
public sealed class EnemyTurnCoordinator
{
    private readonly List<EnemyTankAI> _enemies = new();
    private readonly Queue<EnemyTankAI> _actionQueue = new();

    private readonly Func<BattlePhase> _getPhase;
    private readonly Func<bool> _checkWinLose;
    private readonly Func<float> _getCurrentWind;
    private readonly Func<bool> _isPlayerInSmoke;
    private readonly Action _beginNextPlayerTurn;
    private readonly Action<EnemyTankAI, Vector2, Vector2, float, int, float> _onEnemyShotFired;
    private readonly Action<EnemyTankAI> _onBossPhaseTwoTriggered;
    private readonly Action<TankBase, int, float> _onFallDamage;
    private readonly Action<TankBase> _onEnemyDestroyed;
    private readonly Action<Vector2, string, FloatingTextStyle, string> _spawnFloatingText;
    private readonly Action<float, float> _addCameraShake;
    private readonly Action<float, bool> _playExplosionSfx;

    public IReadOnlyList<EnemyTankAI> Enemies => _enemies;

    public EnemyTurnCoordinator(
        Func<BattlePhase> getPhase,
        Func<bool> checkWinLose,
        Func<float> getCurrentWind,
        Func<bool> isPlayerInSmoke,
        Action beginNextPlayerTurn,
        Action<EnemyTankAI, Vector2, Vector2, float, int, float> onEnemyShotFired,
        Action<EnemyTankAI> onBossPhaseTwoTriggered,
        Action<TankBase, int, float> onFallDamage,
        Action<TankBase> onEnemyDestroyed,
        Action<Vector2, string, FloatingTextStyle, string> spawnFloatingText,
        Action<float, float> addCameraShake,
        Action<float, bool> playExplosionSfx)
    {
        _getPhase = getPhase;
        _checkWinLose = checkWinLose;
        _getCurrentWind = getCurrentWind;
        _isPlayerInSmoke = isPlayerInSmoke;
        _beginNextPlayerTurn = beginNextPlayerTurn;
        _onEnemyShotFired = onEnemyShotFired;
        _onBossPhaseTwoTriggered = onBossPhaseTwoTriggered;
        _onFallDamage = onFallDamage;
        _onEnemyDestroyed = onEnemyDestroyed;
        _spawnFloatingText = spawnFloatingText;
        _addCameraShake = addCameraShake;
        _playExplosionSfx = playExplosionSfx;
    }

    public void ClearQueue()
    {
        _actionQueue.Clear();
    }

    public void CancelAllActions()
    {
        _actionQueue.Clear();
        foreach (EnemyTankAI enemy in _enemies)
        {
            enemy.CancelAction();
        }
    }

    public void ClearAndSpawnEncounter(
        Node2D entitiesRoot,
        DestructibleTerrain terrain,
        GameConfig? config,
        IReadOnlyList<RunManager.EnemySpawnSpec> specs)
    {
        _actionQueue.Clear();
        foreach (Node child in entitiesRoot.GetChildren())
        {
            if (child is EnemyTankAI existingEnemy)
            {
                existingEnemy.CancelAction();
                existingEnemy.QueueFree();
            }
        }
        _enemies.Clear();

        foreach (RunManager.EnemySpawnSpec spec in specs)
        {
            PackedScene? enemyScene = ResourceLoader.Load<PackedScene>(spec.ScenePath);
            if (enemyScene == null)
            {
                continue;
            }

            EnemyTankAI enemy = enemyScene.Instantiate<EnemyTankAI>();
            enemy.Config = config;
            if (spec.HpOverride > 0)
            {
                enemy.MaxHp = spec.HpOverride;
            }
            if (!string.IsNullOrEmpty(spec.NameOverride))
            {
                enemy.UnitName = spec.NameOverride;
            }

            float spawnY = terrain.GetSurfaceY(spec.SpawnX) - 22.0f;
            enemy.Position = new Vector2(spec.SpawnX, spawnY);
            entitiesRoot.AddChild(enemy);
            WireEnemySignals(enemy, config);
            _enemies.Add(enemy);
        }
    }

    public int EnqueueLivingEnemies()
    {
        _actionQueue.Clear();
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsDead)
            {
                _actionQueue.Enqueue(enemy);
            }
        }
        return _actionQueue.Count;
    }

    public void AdvanceQueue(IReadOnlyList<PlayerTankController> squad, DestructibleTerrain terrain)
    {
        if (_checkWinLose())
        {
            return;
        }

        while (_actionQueue.Count > 0)
        {
            EnemyTankAI nextEnemy = _actionQueue.Dequeue();
            if (!nextEnemy.IsDead)
            {
                TankBase? target = FindNearestLivingTarget(nextEnemy.GlobalPosition, squad);
                if (target == null)
                {
                    _checkWinLose();
                    return;
                }

                nextEnemy.BeginTurnAction(target, terrain, _getCurrentWind(), targetInSmoke: _isPlayerInSmoke());
                return;
            }
        }

        _beginNextPlayerTurn();
    }

    public bool HasAnyLivingEnemy()
    {
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsDead)
            {
                return true;
            }
        }
        return false;
    }

    public bool AreAllLivingSettled()
    {
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (!enemy.IsSettled)
            {
                return false;
            }
        }
        return true;
    }

    public bool HasAnyRollingEnemy()
    {
        foreach (EnemyTankAI enemy in _enemies)
        {
            if (enemy.IsMovingHorizontally)
            {
                return true;
            }
        }
        return false;
    }

    public static TankBase? FindNearestLivingTarget(Vector2 fromPos, IReadOnlyList<PlayerTankController> squad)
    {
        TankBase? closest = null;
        float bestDistSq = float.MaxValue;
        foreach (PlayerTankController unit in squad)
        {
            if (unit.IsDead)
            {
                continue;
            }

            float d = fromPos.DistanceSquaredTo(unit.GlobalPosition);
            if (d < bestDistSq)
            {
                bestDistSq = d;
                closest = unit;
            }
        }
        return closest;
    }

    private void WireEnemySignals(EnemyTankAI enemy, GameConfig? config)
    {
        EnemyTankAI captured = enemy;
        captured.EnemyShotFired += (s, m, v, e, d, r) => _onEnemyShotFired(s, m, v, e, d, r);
        captured.EnemyActionAborted += _ =>
        {
            if (_getPhase() == BattlePhase.EnemyTurn)
            {
                // Re-enter queue advancement via callback when an enemy aborts mid-action
                _onEnemyAbortedAdvance?.Invoke();
            }
        };
        captured.BossPhaseTwoTriggered += b => _onBossPhaseTwoTriggered(b);
        captured.FallDamageTaken += (dmg, dist) => _onFallDamage(captured, dmg, dist);
        captured.HealthChanged += (_, _, _, reason) =>
        {
            if (reason == "ABYSS")
            {
                _spawnFloatingText(
                    new Vector2(captured.GlobalPosition.X, (config?.TerrainHeight ?? 1080) - 120.0f),
                    "✕ 墜出戰場!",
                    FloatingTextStyle.AbyssKill,
                    string.Empty);
                _addCameraShake(12.0f, 0.28f);
                _playExplosionSfx(50.0f, true);
            }
        };
        captured.TankDestroyed += t => _onEnemyDestroyed(t);
    }

    private Action? _onEnemyAbortedAdvance;

    public void BindAbortContinuation(Action continueEnemyQueue)
    {
        _onEnemyAbortedAdvance = continueEnemyQueue;
    }
}
