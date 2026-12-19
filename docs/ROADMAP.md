# 《草稿戰記（Draft Warfare）》開發里程碑與施工進度（ROADMAP）

> **文件定位**：專案各階段里程碑、票號、**施工狀態**與**實際完工日期**總控表。
> - 技術棧、跨平台紅線、專案結構與美術原則請見 [`docs/SPEC.md`](./SPEC.md)（不在此重複）。
> - 3 週原型歷史票單與盲測基準請見 [`poc/README.md`](../poc/README.md)。
> - 尚未排入施工的新構想與試玩優化待辦請見 [`docs/TODO.md`](./TODO.md)。
> - 當前已實作的完整內容快照請見 [`overview/GAME_OVERVIEW.md`](../overview/GAME_OVERVIEW.md)。

---

## 里程碑總覽

| 階段 | 名稱 | 核心目標 | 施工狀態 | 完工日期 | 關鍵 Commit |
| :--- | :--- | :--- | :---: | :---: | :---: |
| **PoC** | 3 週極簡驗證原型（`W1`～`W3`） | 驗證算風高拋射擊、水彩破壞地形、3 AP 輕量卡牌與雙平台打包 | ✅ 已完成 | 2026-12-15 | `51388ed`～`f75091d` |
| **Polish #1** | 首輪試玩手感調校 | 蓄力降速、上次校準顯示、清晰量角器、彈坑爬坡越障 | ✅ 已完成 | 2026-12-15 | `8d8bacc` |
| **Alpha M1** | 3 關肉鴿牌組循環（`A1-01`～`A1-05`） | 抽棄牌循環、10 張卡池、5 件遺物、3 關連戰、Boss 與紅筆獎勵頁 | ✅ 已完成 | 2026-12-16 | `9f20b0f` |
| **Polish #2** | 二輪試玩與 UI/手感精修 | 紙膠帶不卡車修復、量角器放大懸空數據、格線移動條、風速增強、槍口火焰、橡皮擦 3 段延遲爆破 | ✅ 已完成 | 2026-12-16 | `f459489`, `5369d86` |
| **Alpha M2** | 草稿紙物理與視覺爽感升級（`A2-01`～`A2-04`） | 鏡頭追彈＋高拋拉遠、3 套地形模板、4 分塊碰撞＋BFS 孤島崩塌、卡牌手繪圖示與字型系統 | ✅ 已完成 | 2026-12-16 | `cf0e20e` |
| **Beta M3** | 小隊、經濟、地圖與雙階段 Boss（`B1`～`B4`） | 2 車編隊切換、油箱與 3 射線懸吊、16 張卡池與紅筆 `+` 強化、5 站分支地圖、商店／維修站、2 階段 Boss、本地存檔 | ✅ 已完成 | 2026-12-16 | `4beb391` |
| **Beta M4** | P0 試玩深度重構與戰術三角（`M4-01`～`M4-06`） | 雙車明確差異化（SV-01 平射衝鋒 vs SV-02 高拋迫擊）、10 格高對比蓄力條、結束回合快捷鍵、起伏基岩、紙膠帶鋪橋/掩體、開局前整備頁 | ✅ 已完成 | 2026-12-17 | `6894b9b` |
| **Beta M4.1** | 試玩收斂、墨霧煙幕彈與文件重整（`M4-07`～`M4-12`） | 移除收圈與中央空投、隱藏基岩、左右延伸場地、平滑落區＋強風回歸、《墨霧煙幕彈》、角度記憶、`drafts/`＋分類 TODO＋`AGENT.md` | ✅ 已完成 | 2026-12-19 | `8eb80f4`, `6c057d0` |
| **Refactor & CI** | 工程重構、GitHub CI 與核心單元測試（`R1`～`R3`） | 拆解 `BattleManager` 為 3 大協調器（`1,862 → 1,076` 行）、建立 `.github/workflows/ci.yml` 自動編譯＋測試、補齊彈道／牌組／卡牌／經濟 xUnit 單元測試 | ✅ 已完成 | 2026-12-19 | 見本表下方 |
| **Release** | 正式版美術替換、主砲改裝、外部支援卡與上架準備 | 正式手繪美術與牌池 UI 重製、主砲換彈、狀態／外部支援卡、現代裝甲／草稿迷霧、Apple 公證與 Steam Demo | ⏳ 待排程 | — | 見 [`TODO.md`](./TODO.md) 與 [`drafts/`](../drafts/README.md) |

---

## 詳細施工紀錄

### 階段 0：PoC v0.1 ＋ 首輪手感調校（✅ 已完成｜2026-12-15）

| 票號 | 項目 | 狀態 | 完工日期 | 備註 |
| :--- | :--- | :---: | :---: | :--- |
| **W1-01 ～ W1-05** | 跨平台底座、水彩挖洞地形、坦克移動、共用彈道與墜落傷害 | ✅ 已完成 | 2026-12-15 | 細項歸檔於 [`poc/README.md`](../poc/README.md) |
| **W2-01 ～ W2-05** | 回合狀態機、4 張初始武器／卡牌、2 種反推 AI、骨架 HUD、結算頁 | ✅ 已完成 | 2026-12-15 | 同上 |
| **W3-01 ～ W3-04** | 震動／頓幀、水彩粒子、紅筆飄字、4 組 SFX、雙平台匯出腳本 | ✅ 已完成 | 2026-12-15 | 同上 |
| **P1-01** | 首輪試玩調校（蓄力 `1.2s→2.0s`、量角器紅線下墜、爬坡 `72°/16px`） | ✅ 已完成 | 2026-12-15 | `8d8bacc` |

---

### 階段 1（Alpha M1）：肉鴿牌組循環（✅ 已完成｜2026-12-16）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **A1-01** | 牌組循環引擎（抽牌堆／手牌上限 4 張／棄牌堆／洗牌）；常駐主砲獨立不佔手牌 | `DeckManager.cs`、更新 `BattleManager.cs` / `BattleHud.cs` | ✅ 已完成 | 2026-12-16 |
| **A1-02** | 卡池擴充至 10 張（高拋／挖坑／連招三條路線） | 6 份新增 `Resources/Cards/*.tres`、`CardEffectResolver.cs` | ✅ 已完成 | 2026-12-16 |
| **A1-03** | 製圖工具遺物系統（5 件遺物） | `RelicData.cs`、`RelicManager.cs`、5 份 `Resources/Relics/*.tres` | ✅ 已完成 | 2026-12-16 |
| **A1-04** | 連戰關卡管理與 Boss 單位 | `RunManager.cs`、`EnemyBoss.tscn` | ✅ 已完成 | 2026-12-16 |
| **A1-05** | 戰後紅筆批改獎勵頁（三選一加卡／遺物或回血）與牌庫檢視 | `RewardOverlay.cs`、`RewardOverlay.tscn` | ✅ 已完成 | 2026-12-16 |
| **P2-01** | 二輪試玩精修（紙膠帶平台防卡車、放大懸空量角器、格線移動條、風力強化＋風線、槍口火焰、橡皮擦 3 段延遲） | `DestructibleTerrain.cs`, `TankBase.cs`, `PlayerTankController.cs`, `BattleManager.cs` | ✅ 已完成 | 2026-12-16 |

---

### 階段 2（Alpha M2）：物理與視覺爽感升級（✅ 已完成｜2026-12-16）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **A2-01** | 鏡頭動態追蹤砲彈、高拋自動拉遠（`0.70x`）與平滑回正 | 升級 `CameraRig.cs`、擴展 `3840×2700` 方格紙 | ✅ 已完成 | 2026-12-16 |
| **A2-02** | 3 套草稿地形模板生成器 ＋ 紙膠帶雙材質 Shader | `TerrainGenerator.cs`、升級 `watercolor_terrain.gdshader` | ✅ 已完成 | 2026-12-16 |
| **A2-03** | **4 區分塊碰撞重建（Chunking）＋ BFS 孤島崩塌剛體**<br>▸ **實際做了什麼**：將原本每次爆炸都要整張地圖重算碰撞框的作法，拆成 4（現已擴為 6）個水平區塊，只重算被炸到的那塊，大爆炸也能維持 60 FPS；另外每次炸坑後會用 BFS 演算法掃描「已跟地面斷開的浮空土塊」，把它直接裁成一個會受重力掉落、砸地碎裂的實體剛體（`FallingTerrainChunk`），例如把橋炸斷時整段孤島會掉下去！ | 升級 `DestructibleTerrain.cs`、`FallingTerrainChunk.cs` | ✅ 已完成 | 2026-12-16 |
| **A2-04** | **跨平台字型回退系統、卡牌程式手繪圖示與旋轉履帶輪**<br>▸ **實際做了什麼**：① 寫了 `FontPalette.cs` 自動偵測 Win/macOS 內建手寫／中文字型並預留 `Assets/Fonts/` 正式字型掛載點（**尚未放入外部商用字型檔**）；② 寫了 `CardIconDrawer.cs` 用程式線條幫全部 17 張卡各畫了專屬小圖示；③ 讓坦克底部車輪隨移動距離動態旋轉輪輻。**註：這階段屬於「程式繪製質感升級」，正式手繪美術貼圖與牌池版面重製已列入 [`docs/todo/art_and_ui.md`](./todo/art_and_ui.md)。** | `FontPalette.cs`、`CardIconDrawer.cs`、升級 `TankBase.cs` | ✅ 已完成 | 2026-12-16 |

---

### 階段 3（Beta M3）：小隊作戰、經濟循環與完整架構（✅ 已完成｜2026-12-16）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **B1** | **2 車編隊切換（SV-01／SV-02）、持久油箱與緊急加油、三射線坡度貼合與阻尼懸吊**<br>▸ **「阻尼懸吊」實際做了什麼**：在 `TankBase.UpdateThreeRaySuspension()` 中，每幀從坦克底盤左、右兩側向下發射物理射線量測地面高度差，用 `Atan2` 平滑計算斜坡傾角讓車身跟著山坡傾斜（最多 `±26°`），再用彈簧阻尼物理公式（剛性 `190`、阻尼 `16`）驅動車身上下回彈——所以戰車從高處落地或開砲產生後座力時，車體會像真的有避震器一樣往下壓一下再彈回來（頭頂血條與量角器則保持水平不跟著歪斜）。 | `ScoutTank.tscn`、升級 `TankBase.cs` / `PlayerTankController.cs` / `BattleHud.cs` | ✅ 已完成 | 2026-12-16 |
| **B2** | 卡池擴充至 16 張 ＋ 紅筆批改 `+` 卡牌強化與立可白刪卡 | 6 份新增 `Resources/Cards/*.tres`、升級 `CardData.cs` / `DeckManager.cs` / `CardEffectResolver.cs` | ✅ 已完成 | 2026-12-16 |
| **B3** | 5 站分支路線地圖、紅筆商店、草稿維修站與 2 階段 Boss | `MapOverlay.cs/.tscn`、`ShopOverlay.cs/.tscn`、升級 `RunManager.cs` / `EnemyTankAI.cs` | ✅ 已完成 | 2026-12-16 |
| **B4** | 本地存檔與生涯戰績統計（`user://draft_warfare_profile.json`） | `SaveManager.cs`、整合至 `MapOverlay` / `ResultOverlay` | ✅ 已完成 | 2026-12-16 |

---

### 階段 4（Beta M4）：P0 試玩深度重構與戰術三角（✅ 已完成｜2026-12-17）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **M4-01** | 不可破壞起伏基岩層（`MaterialBedrock`＋鉛筆斜線 Shader＋Flood Fill 錨點） | `TerrainGenerator.cs`, `DestructibleTerrain.cs`, `watercolor_terrain.gdshader` | ✅ 已完成 | 2026-12-17 |
| **M4-02** | 雙車實質差異化與三角克制（SV-01 `-12°~52°` 平射衝鋒＋近距破甲 vs SV-02 `28°~84°` 高拋抗風迫擊；敵軍 AI 角色分工） | `PlayerTankController.cs`, `PlayerTank.tscn`, `ScoutTank.tscn`, `Projectile.cs`, `EnemyTankAI.cs` | ✅ 已完成 | 2026-12-17 |
| **M4-03** | 高對比 10 格刻度蓄力條（暖白紙底＋上次紅刻痕）＋高拋預計落區紅圈提示 | `PlayerTankController.cs`, `TrajectoryPreview.cs`, `GameConfig.tres` | ✅ 已完成 | 2026-12-17 |
| **M4-04** | 紙膠帶工程捲改版（平瞄鋪 210px 前方衝鋒橋／高瞄築前方掩體牆＋回血） | `DestructibleTerrain.cs`, `BattleManager.cs`, `WashiTapeRepair.tres` | ✅ 已完成 | 2026-12-17 |
| **M4-05** | 結束回合快捷鍵（`E`/`Enter`）~~＋防拖沓收圈與中央補給箱~~（收圈與中央補給箱已於 M4.1 依試玩回饋移除重評） | `BattleManager.cs`, `BattleHud.cs` | ✅ 已完成 | 2026-12-17 |
| **M4-06** | 開局前「出擊整備頁」（於 M4.1 精簡為 9 張基礎整備池挑 5～7 張） | `PrepOverlay.cs`, `PrepOverlay.tscn`, `RunManager.cs`, `BattleScene.tscn` | ✅ 已完成 | 2026-12-17 |

---

### 階段 4.1（Beta M4.1）：試玩收斂、墨霧煙幕彈與文件架構重整（✅ 已完成｜2026-12-18）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **M4-07** | 移除「老師紅筆收圈」與「中央空投補給箱」；隱藏基岩外觀使底層無縫融入水彩土地 | `BattleManager.cs`, `TrajectoryPreview.cs`, `watercolor_terrain.gdshader` | ✅ 已完成 | 2026-12-18 |
| **M4-08** | 場地左右各延伸 `680 px` 景觀山丘（總寬 `3280 px`），消除高拋 Zoom Out 時兩旁斷層 | `DestructibleTerrain.cs`, `TerrainGenerator.cs` | ✅ 已完成 | 2026-12-18 |
| **M4-09** | 高拋預計落區紅圈改為平滑阻尼跟隨，並調回強風影響（`WindAccelFactor = 58.0`） | `TrajectoryPreview.cs`, `GameConfig.tres`, `PlayerTankController.cs` | ✅ 已完成 | 2026-12-18 |
| **M4-10** | 精簡開局整備池為 9 張基礎卡；新增支援卡《墨霧煙幕彈》＋敵軍 AI 煙霧失準系統＋敵軍平射／高拋分工強化 | `InkSmokeScreen.tres`, `PrepOverlay.cs`, `EnemyTankAI.cs`, `BattleManager.cs`, `RunManager.cs` | ✅ 已完成 | 2026-12-18 |
| **M4-11** | 建立 `drafts/` 獨立企劃草案區、拆分 `docs/todo/*.md` 並建總索引、新增 `AGENT.md` 歸檔規範 | `AGENT.md`, `drafts/*.md`, `docs/TODO.md`, `docs/todo/*.md` | ✅ 已完成 | 2026-12-18 |
| **M4-12** | **角度記憶（2B 鉛筆漸隱虛線）**＋歸檔卡牌設計鐵則與敵方壓力討論紀要 | `PlayerTankController.cs`, `drafts/combat_design_principles.md`, `docs/todo/*.md` | ✅ 已完成 | 2026-12-19 |

---

### 階段 4.2（Refactor & CI）：核心架構瘦身、CI 與純邏輯測試（✅ 已完成｜2026-12-19）

| 票號 | 任務內容 | 實際交付產出 | 狀態 | 完工日期 |
| :--- | :--- | :--- | :---: | :---: |
| **R1** | 建立 GitHub Actions CI（自動 `dotnet build` ＋ `dotnet test` ＋ 跨平台靜態紅線檢核）並於 `.csproj` / `export_presets.cfg` 隔離測試目錄 | `.github/workflows/ci.yml`, `DraftWarfare.csproj`, `DraftWarfare.sln`, `export_presets.cfg` | ✅ 已完成 | 2026-12-19 |
| **R2** | 零改動 `.tscn` 拆解 `BattleManager`（`1,862 → 1,076` 行）為 `RunFlowCoordinator`、`EnemyTurnCoordinator`、`ProjectileCombatController` | `Scripts/Core/RunFlowCoordinator.cs`, `EnemyTurnCoordinator.cs`, `ProjectileCombatController.cs`, `BattleManager.cs` | ✅ 已完成 | 2026-12-19 |
| **R3** | 抽出零 Godot 原生依賴之純邏輯核心（`DeckPile<T>`、`ICardDefinition`、`CardEffectResolverCore<T>`、`RunEconomyState`）並建立 xUnit 測試專案 | `Tests/DraftWarfare.Tests/*.cs`（彈道／牌組／方案 A 卡牌／經濟與墜落傷害測試） | ✅ 已完成 | 2026-12-19 |

---

### 階段 5（Release）以後：待排程項目（⏳ 待辦）

所有待辦已依領域拆分為獨立檔案，請從 [`docs/TODO.md`](./TODO.md) 總索引與 [`drafts/README.md`](../drafts/README.md) 進入檢視。
