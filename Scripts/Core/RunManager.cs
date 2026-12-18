using System.Collections.Generic;
using DraftWarfare.Cards;
using Godot;

namespace DraftWarfare.Core;

public enum MapNodeKind
{
    NormalBattle = 0,
    EliteBattle = 1,
    Shop = 2,
    RestStation = 3,
    BossBattle = 4
}

public sealed class MapNodeInfo
{
    public MapNodeInfo(
        string nodeId,
        int column,
        int lane,
        MapNodeKind kind,
        string title,
        string subtitle,
        int terrainVariant)
    {
        NodeId = nodeId;
        Column = column;
        Lane = lane;
        Kind = kind;
        Title = title;
        Subtitle = subtitle;
        TerrainVariant = terrainVariant;
    }

    public string NodeId { get; }
    public int Column { get; } // 0..4
    public int Lane { get; }   // 0 = center/top, 1 = bottom
    public MapNodeKind Kind { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public int TerrainVariant { get; }
    public bool Completed { get; set; }
}

/// <summary>
/// Tracks full M3 / Beta Run state (B1~B4):
/// - 5-column branching draft-paper map (Normal / Elite / Shop / Rest / Final Exam Boss)
/// - 2-tank squad HP persistence (SV-01 Heavy Tiger + SV-02 Scout Mortar)
/// - Draft Coin economy, 16-card catalog, 5 relics, and SaveManager profile persistence.
/// </summary>
public sealed class RunManager
{
    public const int TotalMapColumns = 5;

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
    public SaveManager Save { get; } = new();

    public int CurrentColumn { get; private set; }
    public MapNodeInfo? ActiveNode { get; private set; }
    public IReadOnlyList<MapNodeInfo> MapNodes => _mapNodes;

    public int TotalTurnsInRun { get; set; }
    public int Coins { get; private set; }
    public int[] SquadCarriedHp { get; } = { 100, 75 };
    public int[] SquadMaxHp { get; } = { 100, 75 };

    public CardData? PermanentMainCannon { get; private set; }
    public IReadOnlyList<CardData> CollectibleCardPool => _collectibleCardPool;
    public IReadOnlyList<RelicData> RelicPool => _relicPool;

    /// <summary>
    /// Curated 9-card Starter Prep Pool shown before Station 1 so players aren't overwhelmed
    /// and advanced/rare cards stay exciting as post-battle rewards & shop discoveries.
    /// </summary>
    public List<CardData> GetStarterPrepCardPool()
    {
        string[] starterIds =
        {
            "whiteout_bomb",
            "protractor",
            "high_arc_red_pen",
            "wind_needle",
            "armor_piercer",
            "washi_tape_repair",
            "paper_shield",
            "ink_smoke_screen",
            "draft_redraw"
        };

        var list = new List<CardData>();
        foreach (string id in starterIds)
        {
            foreach (CardData c in _collectibleCardPool)
            {
                if (c.CardId == id)
                {
                    list.Add(c);
                    break;
                }
            }
        }
        return list;
    }

    private readonly List<CardData> _collectibleCardPool = new();
    private readonly List<RelicData> _relicPool = new();
    private readonly List<MapNodeInfo> _mapNodes = new();

    public void LoadCatalogs()
    {
        Save.Load();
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
            "res://Resources/Cards/DoubleNotes.tres",
            "res://Resources/Cards/ArmorPiercer.tres",
            "res://Resources/Cards/ClusterInk.tres",
            "res://Resources/Cards/PaperShield.tres",
            "res://Resources/Cards/OverchargeInk.tres",
            "res://Resources/Cards/SquadRelay.tres",
            "res://Resources/Cards/GravityAnchor.tres",
            "res://Resources/Cards/InkSmokeScreen.tres"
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

    public void StartNewRun(int sv01MaxHp = 115, int sv02MaxHp = 75, IReadOnlyList<CardData>? customStarterDeck = null)
    {
        if (PermanentMainCannon == null || _collectibleCardPool.Count == 0)
        {
            LoadCatalogs();
        }

        CurrentColumn = 0;
        ActiveNode = null;
        TotalTurnsInRun = 0;
        Coins = 35;

        SquadMaxHp[0] = sv01MaxHp;
        SquadMaxHp[1] = sv02MaxHp;
        SquadCarriedHp[0] = sv01MaxHp;
        SquadCarriedHp[1] = sv02MaxHp;

        Relics.Clear();
        BuildBranchingMap();

        List<CardData> starterDeck;
        if (customStarterDeck != null && customStarterDeck.Count > 0)
        {
            starterDeck = new List<CardData>(customStarterDeck);
        }
        else
        {
            // Default balanced 8-card squad deck
            starterDeck = new List<CardData>();
            AddStarterById(starterDeck, "whiteout_bomb", 1);
            AddStarterById(starterDeck, "protractor", 1);
            AddStarterById(starterDeck, "high_arc_red_pen", 1);
            AddStarterById(starterDeck, "armor_piercer", 1);
            AddStarterById(starterDeck, "washi_tape_repair", 2);
            AddStarterById(starterDeck, "paper_shield", 1);
            AddStarterById(starterDeck, "squad_relay", 1);
        }

        if (PermanentMainCannon != null)
        {
            Deck.InitializeRunDeck(PermanentMainCannon, starterDeck);
        }

        Save.RecordRunStarted();
    }

    public void AddCoins(int amount)
    {
        if (amount > 0)
        {
            Coins += amount;
        }
    }

    public bool TrySpendCoins(int amount)
    {
        if (amount <= 0)
        {
            return true;
        }

        if (Coins < amount)
        {
            return false;
        }

        Coins -= amount;
        return true;
    }

    public void HealLivingSquad(int amount)
    {
        for (int i = 0; i < SquadCarriedHp.Length; i++)
        {
            if (SquadCarriedHp[i] > 0)
            {
                SquadCarriedHp[i] = Mathf.Min(SquadMaxHp[i], SquadCarriedHp[i] + amount);
            }
        }
    }

    public void SelectNode(MapNodeInfo node)
    {
        ActiveNode = node;
        CurrentColumn = node.Column;
    }

    public void MarkActiveNodeCompleted()
    {
        if (ActiveNode != null)
        {
            ActiveNode.Completed = true;
            CurrentColumn = Mathf.Min(TotalMapColumns, ActiveNode.Column + 1);
        }
    }

    public bool IsBossNode => ActiveNode != null && ActiveNode.Kind == MapNodeKind.BossBattle;

    public List<MapNodeInfo> GetNodesInColumn(int col)
    {
        var list = new List<MapNodeInfo>();
        foreach (MapNodeInfo n in _mapNodes)
        {
            if (n.Column == col)
            {
                list.Add(n);
            }
        }
        return list;
    }

    public string GetCurrentStageTitle()
    {
        if (ActiveNode == null)
        {
            return "第 1/5 站 · 草稿山谷遭遇戰";
        }

        return $"第 {ActiveNode.Column + 1}/{TotalMapColumns} 站 · {ActiveNode.Title}";
    }

    public int GetCurrentTerrainVariant()
    {
        return ActiveNode?.TerrainVariant ?? 0;
    }

    public int GetClearCoinReward()
    {
        return ActiveNode?.Kind switch
        {
            MapNodeKind.EliteBattle => 55,
            MapNodeKind.BossBattle => 90,
            _ => 35
        };
    }

    public IReadOnlyList<EnemySpawnSpec> GetCurrentNodeEnemySpecs()
    {
        if (ActiveNode == null || ActiveNode.Column == 0)
        {
            return new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 1560.0f, 70),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1240.0f, 50)
            };
        }

        return ActiveNode.Kind switch
        {
            MapNodeKind.EliteBattle => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 1620.0f, 90, "菁英重砲台"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1320.0f, 60, "前鋒小車 A"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1020.0f, 60, "前鋒小車 B")
            },
            MapNodeKind.BossBattle => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyBoss.tscn", 1580.0f, 180, "期末大考教官要塞"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1210.0f, 65, "教官護衛車")
            },
            _ => new[]
            {
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 1540.0f, 80, "守備重砲台"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyRover.tscn", 1220.0f, 55, "巡邏小車"),
                new EnemySpawnSpec("res://Scenes/Entities/EnemyTurret.tscn", 980.0f, 65, "中路碉堡")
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

    private void BuildBranchingMap()
    {
        _mapNodes.Clear();
        _mapNodes.Add(new MapNodeInfo("c0", 0, 0, MapNodeKind.NormalBattle, "草稿山谷遭遇戰", "普通戰｜+35金幣+加卡", 0));

        _mapNodes.Add(new MapNodeInfo("c1_top", 1, 0, MapNodeKind.EliteBattle, "雙塔吊橋防線", "菁英戰｜高金幣+必得遺物", 1));
        _mapNodes.Add(new MapNodeInfo("c1_bot", 1, 1, MapNodeKind.Shop, "紅筆批改商店", "買卡／強化+／刪牌／修車", 0));

        _mapNodes.Add(new MapNodeInfo("c2_top", 2, 0, MapNodeKind.NormalBattle, "階梯山脊突襲", "普通戰｜+35金幣+加卡", 2));
        _mapNodes.Add(new MapNodeInfo("c2_bot", 2, 1, MapNodeKind.RestStation, "草稿維修站", "免費全隊+40HP 或 免費強化1張卡", 0));

        _mapNodes.Add(new MapNodeInfo("c3_top", 3, 0, MapNodeKind.Shop, "考前批改商店", "Boss前最後補強／強化／遺物", 0));
        _mapNodes.Add(new MapNodeInfo("c3_bot", 3, 1, MapNodeKind.EliteBattle, "懸崖重砲菁英", "菁英戰｜高風險高報酬", 1));

        _mapNodes.Add(new MapNodeInfo("c4_boss", 4, 0, MapNodeKind.BossBattle, "期末大考教官要塞", "最終雙階段 BOSS 戰！", 2));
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
