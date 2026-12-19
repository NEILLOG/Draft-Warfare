using System;
using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Combat;
using DraftWarfare.UI;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Coordinates Run-level UI flow & transitions outside active turn combat:
/// PrepOverlay -> Battle -> RewardOverlay -> MapOverlay -> ShopOverlay/RestStation -> ResultOverlay.
/// Extracted from BattleManager so Run progression stays decoupled from moment-to-moment combat state.
/// </summary>
public sealed class RunFlowCoordinator
{
    private readonly RunManager _run;
    private readonly AudioManager? _audioManager;
    private readonly Action<BattlePhase> _setPhase;
    private readonly Action _lockSquadAndClearPreview;
    private readonly Action _emitTurnAndCardState;
    private readonly Action<bool> _loadCurrentBattleNode;
    private readonly Action<bool, int, int, int> _emitBattleFinished;
    private readonly Action<string> _publishNotice;
    private readonly Func<(int TotalHp, int TotalMaxHp, int Sv01MaxHp, int Sv02MaxHp)> _querySquadHp;
    private readonly Action _onRestartRequested;

    private RewardOverlay? _rewardOverlay;
    private MapOverlay? _mapOverlay;
    private ShopOverlay? _shopOverlay;
    private PrepOverlay? _prepOverlay;
    private ResultOverlay? _resultOverlay;

    public RunFlowCoordinator(
        RunManager run,
        AudioManager? audioManager,
        Action<BattlePhase> setPhase,
        Action lockSquadAndClearPreview,
        Action emitTurnAndCardState,
        Action<bool> loadCurrentBattleNode,
        Action<bool, int, int, int> emitBattleFinished,
        Action<string> publishNotice,
        Func<(int TotalHp, int TotalMaxHp, int Sv01MaxHp, int Sv02MaxHp)> querySquadHp,
        Action onRestartRequested)
    {
        _run = run;
        _audioManager = audioManager;
        _setPhase = setPhase;
        _lockSquadAndClearPreview = lockSquadAndClearPreview;
        _emitTurnAndCardState = emitTurnAndCardState;
        _loadCurrentBattleNode = loadCurrentBattleNode;
        _emitBattleFinished = emitBattleFinished;
        _publishNotice = publishNotice;
        _querySquadHp = querySquadHp;
        _onRestartRequested = onRestartRequested;
    }

    public void BindOverlays(Node battleSceneRoot, GameConfig config)
    {
        _rewardOverlay = battleSceneRoot.GetNodeOrNull<RewardOverlay>("Overlay_Layer/RewardOverlay");
        if (_rewardOverlay != null)
        {
            _rewardOverlay.Config = config;
            _rewardOverlay.RewardConfirmed += OnStageRewardConfirmed;
        }

        _mapOverlay = battleSceneRoot.GetNodeOrNull<MapOverlay>("Overlay_Layer/MapOverlay");
        if (_mapOverlay != null)
        {
            _mapOverlay.Config = config;
            _mapOverlay.NodeSelected += OnMapNodeSelected;
        }

        _shopOverlay = battleSceneRoot.GetNodeOrNull<ShopOverlay>("Overlay_Layer/ShopOverlay");
        if (_shopOverlay != null)
        {
            _shopOverlay.Config = config;
            _shopOverlay.StationFinished += OnShopOrRestFinished;
        }

        _prepOverlay = battleSceneRoot.GetNodeOrNull<PrepOverlay>("Overlay_Layer/PrepOverlay");
        if (_prepOverlay != null)
        {
            _prepOverlay.Config = config;
            _prepOverlay.PrepConfirmed += OnPrepConfirmed;
        }

        _resultOverlay = battleSceneRoot.GetNodeOrNull<ResultOverlay>("Overlay_Layer/ResultOverlay");
        if (_resultOverlay != null)
        {
            _resultOverlay.Config = config;
            _resultOverlay.RestartRequested += () => _onRestartRequested();
        }
    }

    public void HideAllOverlays()
    {
        _rewardOverlay?.HideOverlay();
        _mapOverlay?.HideOverlay();
        _shopOverlay?.HideOverlay();
        _prepOverlay?.HideOverlay();
        _resultOverlay?.HideOverlay();
    }

    public void HideResultOverlay()
    {
        _resultOverlay?.HideOverlay();
    }

    public void StartNewRun()
    {
        HideAllOverlays();

        List<CardData> starterPool = _run.GetStarterPrepCardPool();
        if (_prepOverlay != null && starterPool.Count > 0)
        {
            _setPhase(BattlePhase.MapOrShop);
            _lockSquadAndClearPreview();
            _emitTurnAndCardState();
            _prepOverlay.OpenPrep(starterPool);
            return;
        }

        LaunchRunWithStarterDeck(null);
    }

    public void HandleAllEnemiesDefeated(IReadOnlyList<PlayerTankController> squad)
    {
        for (int i = 0; i < squad.Count && i < _run.SquadCarriedHp.Length; i++)
        {
            _run.SquadCarriedHp[i] = squad[i].CurrentHp;
        }

        _run.AddCoins(_run.GetClearCoinReward());
        _run.MarkActiveNodeCompleted();

        if (!_run.IsBossNode && _rewardOverlay != null)
        {
            OpenStageRewardScreen();
        }
        else
        {
            FinishRun(playerWon: true);
        }
    }

    public void FinishRun(bool playerWon)
    {
        _setPhase(BattlePhase.BattleEnded);
        _lockSquadAndClearPreview();
        _run.Save.RecordRunFinished(playerWon, _run.TotalTurnsInRun);

        _emitTurnAndCardState();
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);

        (int totalSquadHp, int totalSquadMax, _, _) = _querySquadHp();
        _emitBattleFinished(playerWon, _run.TotalTurnsInRun, totalSquadHp, totalSquadMax);

        _resultOverlay?.ShowRunResult(
            playerWon,
            Mathf.Clamp(_run.CurrentColumn, 1, RunManager.TotalMapColumns),
            RunManager.TotalMapColumns,
            _run.TotalTurnsInRun,
            totalSquadHp,
            totalSquadMax,
            _run.Deck.MasterDeck.Count,
            _run.Relics.OwnedRelics.Count,
            _run.Save.Profile);

        _publishNotice(playerWon ? "期末大考滿分通關！全站制霸！" : "小隊全滅！請重新部署再戰");
    }

    private void OnPrepConfirmed(List<CardData> chosenStarterDeck)
    {
        LaunchRunWithStarterDeck(chosenStarterDeck);
    }

    private void LaunchRunWithStarterDeck(IReadOnlyList<CardData>? chosenStarterDeck)
    {
        (_, _, int sv01Max, int sv02Max) = _querySquadHp();
        _run.StartNewRun(sv01Max, sv02Max, chosenStarterDeck);

        List<MapNodeInfo> col0 = _run.GetNodesInColumn(0);
        if (col0.Count > 0)
        {
            _run.SelectNode(col0[0]);
        }

        _loadCurrentBattleNode(true);
    }

    private void OnMapNodeSelected(MapNodeInfo node)
    {
        _run.SelectNode(node);

        if (node.Kind == MapNodeKind.Shop || node.Kind == MapNodeKind.RestStation)
        {
            _setPhase(BattlePhase.MapOrShop);
            _audioManager?.PlayPaperStamp(isHeavyStamp: false);
            _shopOverlay?.OpenShop(_run, isFreeRestStation: node.Kind == MapNodeKind.RestStation);
            _emitTurnAndCardState();
            return;
        }

        _loadCurrentBattleNode(false);
    }

    private void OnShopOrRestFinished()
    {
        _run.MarkActiveNodeCompleted();
        OpenRouteMap();
    }

    private void OpenRouteMap()
    {
        _setPhase(BattlePhase.MapOrShop);
        _lockSquadAndClearPreview();
        _emitTurnAndCardState();
        _mapOverlay?.ShowMap(_run);
    }

    private void OpenStageRewardScreen()
    {
        _setPhase(BattlePhase.StageReward);
        _lockSquadAndClearPreview();
        _audioManager?.PlayPaperStamp(isHeavyStamp: true);
        _emitTurnAndCardState();

        List<CardData> cardChoices = _run.RollCardRewardChoices(3);
        RelicData? relicOffer = _run.RollUnownedRelicOffer();
        _rewardOverlay?.ShowRewards(
            _run.CurrentColumn,
            RunManager.TotalMapColumns,
            _run.SquadCarriedHp[0],
            _run.SquadMaxHp[0],
            cardChoices,
            relicOffer);
    }

    private void OnStageRewardConfirmed(CardData? pickedCard, RelicData? pickedRelic, int healAmount)
    {
        if (pickedCard != null)
        {
            _run.Deck.AddCardToMasterDeck(pickedCard);
        }

        if (pickedRelic != null)
        {
            _run.Relics.AddRelic(pickedRelic);
        }

        if (healAmount > 0)
        {
            _run.HealLivingSquad(healAmount);
        }

        OpenRouteMap();
    }
}
