# Draft Warfare（《草稿戰記》）— 3 週極簡驗證原型（PoC）歸檔

> **狀態**：✅ 已全數完工並通過驗證（2026-12-15）。
> 本資料夾保留 **3 週 Vertical Slice（極簡驗證原型，v0.1）** 的歷史設計、原型單位／技能數值表、W1～W3 交付票單與雙平台打包腳本，作為開發溯源歸檔。
> - 遊戲整體技術與架構規格請見 [`docs/SPEC.md`](../docs/SPEC.md)。
> - 完整開發進度與里程碑請見 [`docs/ROADMAP.md`](../docs/ROADMAP.md)。
> - 當前已實作成品總覽請見 [`overview/GAME_OVERVIEW.md`](../overview/GAME_OVERVIEW.md)。

---

## 一、PoC 核心驗證目標

以最低開發成本，在 **3 週內** 完成 Windows (`x86_64`) 與 macOS (`Universal`) 雙平台可執行原型，驗證以下 3 項核心手感是否成立：
1. **單人 2D 算風向高拋射擊**（方案 A 動態蓄力＋幽靈步進預測線＋2B 鉛筆刻痕）
2. **水彩即時破壞地形**（遮罩挖洞＋Shader 自動黑墨勾邊＋地形墜落殺）
3. **輕量卡牌與 AP 連招**（常駐主砲＋3 張核心測試卡＋`Q.E.D.` 下墜暴擊）

### 第 3 週盲測驗證指標
1. **留存與重玩率**：陌生玩家是否願意主動重開第二局。
2. **核心爽點驗證**：高拋暴擊（`Q.E.D.`）、《立可白轟炸》地形墜落殺，或打牌連招哪個最有記憶點。
3. **操作摩擦點**：蓄力手感、仰角調整與畫面 HUD 資訊是否直覺順手。

---

## 二、3 週原型單位與技能數值表（歷史基線）

> 以下為 PoC v0.1 原始設計基準；後續 Alpha / Beta 已大幅擴充與調校，最新實際數值請以 [`overview/GAME_OVERVIEW.md`](../overview/GAME_OVERVIEW.md) 為準。

| 類別 | 名稱 | PoC v0.1 基準規格 |
| :--- | :--- | :--- |
| **玩家單位** | SV-01 矮胖虎 | `HP: 100`、移速 `140 px/s`、無油箱（單回合移動上限 `240 px`）、橫向 `CapsuleShape2D` 防卡地形 |
| **敵人 1** | 固定重砲台 | `HP: 70`、不可移動、每回合 1 發（傷 `15`、洞 `32 px`），反推演算法加 `±10%` 力道誤差 |
| **敵人 2** | 微幅移動小車 | `HP: 50`、回合初隨機位移 `40~80 px`，開 1 發（傷 `12`、洞 `25 px`） |
| **常駐武器** | 車身主砲（`1 AP`） | 傷 `20`、洞 `35 px`、無限次使用 |
| **測試卡 1** | 《立可白轟炸》（`2 AP`） | 傷 `15`、洞 `90 px`（約主砲 2.5 倍），主打挖空敵軍地基製造墜落殺 |
| **測試卡 2** | 《半圓量角器》（`0 AP`） | 每回合限 1 次；預測線拉長至 38 步並標示 `▲ Vertex`，解鎖本回合 `[完美解]`（下墜命中 `1.5x` 暴擊） |
| **測試卡 3** | 《高拋紅筆彈》（`2 AP`） | 基礎傷 `25`、洞 `35 px`；發射仰角 `≥ 55°`（或滯空 `≥ 1.6s`）時傷害翻倍為 `50` |

### PoC v0.1 初始物理常數快照
- `Gravity = 680.0`、`WindRange = -5.0 ~ +5.0`（步進 `0.5`）、`WindAccelFactor = 30.0`（後已調校至 `58.0`）
- `MinLaunchSpeed = 200.0` / `MaxLaunchSpeed = 1200.0`、`ChargeDuration = 1.2s`（後調校至 `2.0s`）、`ChargePeakHold = 0.25s`（後調校至 `0.35s`）
- `GhostStepsDefault = 12` / `Protractor = 38`、`PlayerElevation = 20°~70°`、`FallDamageThreshold = 60px`

---

## 三、3 週交付票單紀錄（W1-01 ～ W3-04）

### 第 1 週：跨平台底座 ＋ 開砲與挖洞物理基礎（✅ 2026-12-15 完成）

| 票號 | 任務內容 | 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W1-01** | Godot 4.8 (.NET 10) 專案初始化、`.gitattributes`、Win/Mac Export Preset | `.csproj`, `project.godot`, `export_presets.cfg`, `GameConfig.cs` | 空白場景可在 Win 與 macOS 本機編譯執行且無警告 |
| **W1-02** | L0 方格紙背景 ＋ L2 水彩可破壞地形（挖洞＋自動黑墨描邊＋Deferred 碰撞重建） | `grid_paper_bg.gdshader`, `watercolor_terrain.gdshader`, `DestructibleTerrain.cs` | 點擊可即時挖出帶黑墨邊緣圓洞，60 FPS 且碰撞同步更新 |
| **W1-03** | 玩家坦克移動（`CharacterBody2D`＋橫向膠囊）與砲管仰角控制 | `TankBase.cs`, `PlayerTankController.cs` | `A/D` 平滑爬坡不卡角，`W/S` 或滑鼠可調整仰角 |
| **W1-04** | 共用彈道核心、方案 A 動態蓄力、幽靈步進預測線與 2B 鉛筆刻痕 | `BallisticMath.cs`, `TrajectoryPreview.cs` | 長按蓄力達頂停頓後折返，預測線同步伸縮；右鍵/`Esc` 無損取消 |
| **W1-05** | 砲彈飛行、落地挖洞、爆炸範圍傷害與地形墜落扣血 | `Projectile.cs` | 真實落點與預測虛線 100% 吻合；懸空單位自然下墜並扣血 |

### 第 2 週：回合制閉環 ＋ 3 張牌 ＋ 敵人反擊 ＋ 骨架 HUD（✅ 2026-12-15 完成）

| 票號 | 任務內容 | 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W2-01** | 回合狀態機（玩家 3 AP → 砲彈結算 → 敵方回合 → 刷新風向） | `BattleManager.cs` | 彈道或墜落結算期間鎖定操作，回合轉換穩定 |
| **W2-02** | 卡牌架構、裝填/取消狀態機、常駐主砲＋3 張測試卡 | `CardData.cs`, `CardEffectResolver.cs`, 4 份 `.tres` | 切換彈藥不扣 AP、離膛才扣；`Q.E.D.` 與高拋倍傷正確觸發 |
| **W2-03** | 2 種木樁敵人與反推試射 AI（`±10%` 誤差） | `EnemyTankAI.cs`, `EnemyTurret.tscn`, `EnemyRover.tscn` | 敵人能依風速反推拋物線開砲，具真實威脅但非百發百中 |
| **W2-04** | 七分留白骨架戰鬥 HUD | `BattleHud.cs`, `BattleHud.tscn` | 無不透明黑底框，數值隨傷害、AP、風向即時更新 |
| **W2-05** | 紅筆批改勝負結算畫面與一鍵重開 | `ResultOverlay.cs`, `ResultOverlay.tscn` | 任一方歸零彈出結算，重開可完整重置無殘留 |

### 第 3 週：打擊感（Juice）、音效與雙平台打包（✅ 2026-12-15 完成）

| 票號 | 任務內容 | 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W3-01** | 鏡頭微震、命中頓幀（`0.04s`）、爆炸水彩粒子 | `CameraRig.cs`, `ExplosionParticles.tscn` | 開砲、命中與大挖洞具重量感與回饋 |
| **W3-02** | 防重疊紅筆手寫飄字系統 | `FloatingText.cs`, `FloatingText.tscn` | 特殊觸發跳出醒目紅筆彈跳字樣，不互相遮擋 |
| **W3-03** | 4 組基礎 SFX（開砲、爆炸、紙張蓋章、履帶）與音量控制 | `AudioManager.cs`, `Assets/SFX/` | 操作與命中皆有對應音效，不破音無延遲 |
| **W3-04** | Windows (`x64`) / macOS (`Universal`) 打包腳本與盲測文件 | `export_builds.sh`, `export_builds.ps1`, `PLAYTEST_RELEASE.md` | 雙平台可獨立打包發布與收集盲測回饋 |

---

## 四、PoC 階段當時排除項目（歷史 Out of Scope）

以下項目在 PoC 階段刻意延後，均已於後續 Alpha M1～Beta M3 陸續實作（進度詳見 [`docs/ROADMAP.md`](../docs/ROADMAP.md)）：
- 地形分塊優化（Chunking）、Flood Fill 孤島坍塌、紙膠帶動態地形修補（已於 Alpha M2 實作）
- 小隊切車、持久油箱與緊急加油、三射線懸吊避震（已於 Beta M3 實作）
- 抽牌／棄牌堆循環、製圖工具遺物、紅筆批改商店、分支路線地圖與 2 階段 Boss（已於 Alpha M1 / Beta M3 實作）

## 五、本資料夾檔案索引
- [`PLAYTEST_RELEASE.md`](./PLAYTEST_RELEASE.md)：雙平台正式版打包步驟、Itch.io 文案、15 秒短片分鏡與盲測問卷。
- [`export_builds.sh`](./export_builds.sh) / [`export_builds.ps1`](./export_builds.ps1)：macOS 與 Windows 匯出腳本。
