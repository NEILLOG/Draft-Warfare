using System.Collections.Generic;
using DraftWarfare.Cards;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Tracks persistent 3-stage Roguelike Mini-Run state (A1-04):
/// stage progression, carried player HP, MasterDeck, Relics, reward pools, and enemy encounters.
/// </summary>
public sealed class RunManager
{
    public const int TotalStages = 3;

    public readonly struct EnemySpawnSpec
    {
        public EnemySpawnSpec(string scenePath, float spawnX, int hpOverride = -1, string nameOverride = "")
        {
            ScenePath = scenePath;
            SpawnX = spawnX;
            HpOverride = hpOverride;
            NameOverride = nameOverride;
        }

        public string ScenePath { get; }
        public float SpawnX { get; }
        public int HpOverride { get; }
        public string NameOverride { get; }
    }

    public DeckManager Deck { get; } = new();
    public RelicManager Relics { get; } = new();

    public int CurrentStageIndex { get; private set; }
    public int TotalTurnsInRun { get; set; }
    public int PlayerCarriedHp { get; set; } = 100;

    public CardData? PermanentMainCannon { get; private set; }
    public IReadOnlyList<CardData> CollectibleCardPool => _collectibleCardPool;
    public IReadOnlyList<RelicData> RelicPool => _relicPool;

    private readonly List<CardData> _collectibleCardPool = new();
    private readonly List<RelicData> _relicPool = new();

    public void LoadCatalogs()
    {
        PermanentMainCannon = ResourceLoader.Load<CardData>("res://Resources/Cards/MainCannon.tres");

        _collectibleCardPool.Clear();
        string[] cardPaths =
        {
            "res://Resources/Cards/WhiteoutBomb.tres",
            "res://Resources/Cards/Protractor.tres",
            "res://Resources/Cards/HighArcRedPen.tres",
            "res://Resources/Cards/WindNeedle.tres",
            "res://Resources/Cards/SetSquareSplit.tres",
            "res://Resources/Cards/HeavyEraser.tres",
            "res://Resources/Cards/WashiTapeRepair.tres",
            "res://Resources/Cards/DraftRedraw.tres",
            "res://Resources/Cards/DoubleNotes.tres"
        };

        foreach (string path in cardPaths)
        {
            CardData? card = ResourceLoader.Load<CardData>(path);
            if (card != null)
            {
                _collectibleCardPool.Add(card);
            }
        }

        _relicPool.Clear();
        string[] relicPaths =
        {
            "res://Resources/Relics/LongSetSquare.tres",
            "res://Resources/Relics/ElectricEraser.tres",
            "res://Resources/Relics/GradingRedPen.tres",
            "res://Resources/Relics/SpareInkBottle.tres",
            "res://Resources/Relics/MetalCompass.tres"
        };

        foreach (string path in relicPaths)
        {
            RelicData? relic = ResourceLoader.Load<RelicData>(path);
            if (relic != null)
            {
                _relicPool.Add(relic);
            }
        }
    }

    public void StartNewRun(int playerMaxHp)
    {
        if (PermanentMainCannon == null || _collectibleCardPool.Count == 0)
        {
            LoadCatalogs();
        }

        CurrentStageIndex = 0;
        TotalTurnsInRun = 0;
        PlayerCarriedHp = playerMaxHp;
        Relics.Clear();

        // Starter 7-card deck offering immediate variety across high-arc, terrain destruction, and utility
        var starterDeck = new List<CardData>();
        AddStarterById(starterDeck, "whiteout_bomb", 2);
        AddStarterById(starterDeck, "protractor", 1);
        AddStarterById(starterDeck, "high_arc_red_pen", 2);
        AddStarterById(starterDeck, "wind_needle", 1);
        AddStarterById(starterDeck, "washi_tape_repair", 1);

        if (PermanentMainCannon != null)
        {
            Deck.InitializeRunDeck(PermanentMainCannon, starterDeck);
        }
    }

    public bool IsFinalStage => CurrentStageIndex >= TotalStages - 1;

    public void AdvanceToNextStage()
    {
        if (CurrentStageIndex < TotalStages - 1)
        {
            CurrentStageIndex++;
        }
    }

    public string GetStageTitle()
    {
        return CurrentStageIndex switch
        {
            0 => "第 1/3 關 · 草稿山谷遭遇戰",
            1 => "第 2/3 關 · 雙重高地防線 [菁英]",
            _ => "第 3/3 關 · 紅筆教官要塞 [BOSS]"
        };
    }

    public IReadOnlyList<EnemySpawnSpec> GetCurrentStageEnemySpecs()
    {
        return CurrentStageIndex switch
        {
            0 => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 1560.0f, 70),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1240.0f, 50)
            },
            1 => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 1620.0f, 80, "菁英重砲台"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1340.0f, 55, "前鋒小車 A"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1040.0f, 55, "前鋒小車 B")
            },
            _ => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyBoss.tscn", 1560.0f, 140, "隨堂考教官要塞"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1220.0f, 55, "教官護衛車")
            }
        };
    }

    public List<CardData> RollCardRewardChoices(int count = 3)
    {
        var poolCopy = new List<CardData>(_collectibleCardPool);
        var picked = new List<CardData>(count);

        for (int i = 0; i < count && poolCopy.Count > 0; i++)
        {
            int idx = GD.RandRange(0, poolCopy.Count - 1);
            picked.Add(poolCopy[idx]);
            poolCopy.RemoveAt(idx);
        }

        return picked;
    }

    public RelicData? RollUnownedRelicOffer()
    {
        var candidates = new List<RelicData>();
        foreach (RelicData relic in _relicPool)
        {
            if (!Relics.HasRelic(relic.RelicId))
            {
                candidates.Add(relic);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates[GD.RandRange(0, candidates.Count - 1)];
    }

    private void AddStarterById(List<CardData> target, string cardId, int copies)
    {
        CardData? found = null;
        foreach (CardData card in _collectibleCardPool)
        {
            if (card.CardId == cardId)
            {
                found = card;
                break;
            }
        }

        if (found == null)
        {
            return;
        }

        for (int i = 0; i < copies; i++)
        {
            target.Add(found);
        }
    }
}
