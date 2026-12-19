# 《草稿戰記（Draft Warfare）》遊戲技術與架構總規格書（SPEC）

> **文件定位**：全專案單一真實來源（SSOT）之**長期工程規範、技術架構、核心物理規則與美術介面原則**。
> - 3 週原型驗證紀錄與歷史票單（W1～W3）已歸檔至 [`poc/README.md`](../poc/README.md)。
> - 各里程碑進度與完工日期請見 [`docs/ROADMAP.md`](./ROADMAP.md)。
> - 尚未實作的新構想與優化待辦請見 [`docs/TODO.md`](./TODO.md)。
> - 當前已實作的完整卡牌、載具與數值快照請見 [`overview/GAME_OVERVIEW.md`](../overview/GAME_OVERVIEW.md)。

---

## 一、技術棧定案與 Win / macOS 跨平台開發紅線

### 基礎環境定案

| 項目 | 規格定案 | 跨平台／實作備註 |
| :--- | :--- | :--- |
| **引擎版本** | Godot 4.8 Stable（.NET / Mono 版） | 原生支援 .NET 10 SDK 與 C# 13/14 |
| **語言與框架** | C# 14 / `<TargetFramework>net10.0</TargetFramework>` | 全專案統一 C#，**不混寫 GDScript**（Shader 除外） |
| **渲染器** | `GL Compatibility` | 2D 手繪與自訂 `canvas_item` Shader 在 Win 內顯與 Intel / Apple Silicon Mac 上最穩、無著色器編譯卡頓 |
| **目標解析度** | 基準 `1920 × 1080`（Stretch Mode: `canvas_items`, Aspect: `expand`） | 預設視窗 `1280 × 720`，確保 13 吋 MacBook 與一般筆電不爆框 |
| **目標平台** | Windows (`x86_64`) & macOS (`Universal: arm64 + x86_64`) | Godot 4 C# 不支援 HTML5/Web，統一採桌面雙平台與 Steam 相同架構 |
| **版本控制** | `.gitattributes` 強制 `* text=auto eol=lf` | 避免 Win (CRLF) 與 Mac (LF) 切換時 `.tscn` / `.csproj` 產生無意義 diff |

### 必須遵守的 5 條跨平台紅線

1. **嚴格區分檔名大小寫**：所有 `res://` 載入路徑與檔名一律採用 `PascalCase`（C# 腳本、場景）或 `snake_case`（貼圖、Shader、音效），禁止出現 Windows 跑得動、macOS 或 `.pck` 封裝後找不到檔的問題。
2. **禁用硬編碼路徑與 OS 專屬 API**：檔案讀寫只用 `res://` 與 `user://`（搭配 `Path.Combine` 或 `ProjectSettings.GlobalizePath`），禁用任何 Windows 專屬 NuGet、P/Invoke 或 `System.Drawing`。
3. **輸入綁定兼容 Mac 觸控板**：所有滑鼠右鍵功能（取消蓄力、取消選牌、鏡頭操作等）必須**同步綁定鍵盤替代鍵**（`Esc` 取消等），避免 MacBook 單用觸控板時卡手。
4. **確定性物理步進**：所有彈道與移動運算嚴格放在 `_PhysicsProcess(double delta)` 並鎖定 `60 Hz`（`PhysicsTicksPerSecond = 60`），確保 60Hz（Win 螢幕）與 120Hz（Mac ProMotion）彈道落點完全一致。
5. **macOS 無簽章發布防呆**：未購入 Apple Developer 帳號前，匯出開啟 `Ad-Hoc Signing` 並附解除隔離指引；正式上架前轉為 Developer ID 簽章與公證（Notarization）。

---

## 二、專案資料夾架構與核心類別契約

將資料邏輯與 Godot 節點解耦，維持模組化與可維護性：

```text
res://
├── Assets/                  # 音效 (SFX)、字型、未來正式美術貼圖
├── Resources/
│   ├── Cards/               # CardData.tres（常駐主砲與完整卡池）
│   ├── Relics/              # RelicData.tres（製圖工具遺物）
│   └── GameConfig.tres      # 全域物理、傷害、色票常數中心
├── Scenes/
│   ├── BattleScene.tscn     # 主戰場場景（L0~L4 圖層 + HUD + Overlays）
│   ├── Entities/            # PlayerTank, ScoutTank, EnemyTurret, EnemyRover, EnemyBoss, Projectile, ExplosionParticles
│   └── UI/                  # BattleHud, FloatingText, MapOverlay, ShopOverlay, RewardOverlay, ResultOverlay
├── Shaders/
│   ├── grid_paper_bg.gdshader       # L0 程序化米白方格紙底圖
│   └── watercolor_terrain.gdshader  # L2 遮罩挖洞 + 自動黑墨描邊 + 水彩暈邊 + 紙膠帶紋理
├── Scripts/
│   ├── Core/                # GameConfig, BallisticMath, BattleManager, RunFlowCoordinator, EnemyTurnCoordinator, ProjectileCombatController, RunManager, RunEconomyState, SaveManager, AudioManager
│   ├── Cards/               # CardData, ICardDefinition, DeckPile, DeckManager, CardEffectResolverCore, CardEffectResolver, RelicData, RelicManager
│   ├── Combat/              # TankBase, PlayerTankController, EnemyTankAI, Projectile, TrajectoryPreview
│   ├── Terrain/             # DestructibleTerrain, TerrainGenerator, FallingTerrainChunk
│   └── UI/                  # BattleHud, CameraRig, FontPalette, CardIconDrawer, PrepOverlay, MapOverlay, ShopOverlay, RewardOverlay, ResultOverlay
├── Tests/                   # DraftWarfare.Tests（純 C# xUnit 單元測試，已從主 .csproj 與匯出排除）
├── .github/workflows/       # ci.yml（push/PR 自動 dotnet build + dotnet test + 跨平台靜態檢核）
├── docs/                    # SPEC.md, ROADMAP.md, TODO.md, todo/*.md（專案整體規劃與規格）
├── drafts/                  # 未實作之中長期大型企劃草案（含 README.md 索引）
├── overview/                # GAME_OVERVIEW.md（純「已實作」現況盤點）
└── poc/                     # 3 週原型歷史紀錄、打包腳本與盲測文件
```

---

## 三、核心物理與戰鬥系統架構

### 1. 確定性共用彈道契約
- `BallisticMath.Step(ref Vector2 pos, ref Vector2 vel, float wind, float gravity, float windScale, float gravityScale, float dt)` 必須由 `Projectile.cs`、`TrajectoryPreview.cs` 與 `EnemyTankAI.cs` **三處共用**，保證預測虛線與真實砲彈軌跡 100% 重合。
- 所有全域物理與操作基準參數集中管理於 `Resources/GameConfig.tres`（`GameConfig.cs`），避免散落魔術數字。

### 2. 回合狀態機與操作契約
- **戰鬥狀態機（`BattleManager.cs`）**：
  `PlayerTurn` → `ProjectileInFlight`（等待所有砲彈、連鎖爆破、浮島崩塌與單位墜落結算完畢） → `EnemyTurn`（存活敵軍依序行動） → `CheckWinLose` → 回到 `PlayerTurn` 或切換至 `StageReward` / `MapOrShop` / `BattleEnded`。
- **方案 A 裝填與蓄力原則**：
  1. 點選彈藥卡進入裝填態時**不預扣 AP**，可自由無損切換彈藥或以右鍵／`Esc` 退回主砲。
  2. 按住 `Space` 或滑鼠左鍵蓄力，預測線即時依初速伸縮；蓄力達頂停頓後折返（**不自動擊發**）；蓄力中按右鍵／`Esc` 無損取消；放開離膛瞬間才扣 AP 並記錄上一次的 **2B 鉛筆刻痕**。
  3. 指令卡點擊即生效並扣除對應 AP。
- **`[完美解]`（Q.E.D.）機制**：
  啟用《半圓量角器》時解鎖資格；砲彈越過拋物線最高點（`vel.Y` 由負轉正）後，於**下墜段**命中敵軍即觸發暴擊倍率與紅筆 `Q.E.D.!` 飄字。

### 3. 可破壞水彩地形原則
- 地形採 `Image` 遮罩像素管理（`Alpha` 表實體／空氣，`Blue` 通道區分材質如水彩土地／紙膠帶），並將靜態碰撞分塊為 4 個水平 Chunk，以 `CallDeferred` 非同步重建碰撞多邊形以穩定維持 60 FPS。
- 每次挖洞後以 BFS Flood Fill 偵測與底部邊界斷連的浮空島，自動剝離生成 `FallingTerrainChunk` 物理剛體坍塌墜落。

---

## 四、美術風格與介面設計規範

### 核心色票（筆記本草稿紙美學）
- **L0 米白方格紙底色**：`#F7F3E8`（每 `50 px` 一格淡藍灰格線）
- **L2 水彩地形自動墨線**：`#1A1715`（深炭黑 `3.5 px` 8 方向自動描邊＋水彩暈邊）
- **玩家單位與輔助線**：鋼筆藍 `#1D5B9E`
- **敵方單位、危險與批改標記**：批改紅 `#C83228`
- **預測線與 2B 鉛筆刻痕**：鉛筆灰 `#7A7874`

### 七分留白紙張 HUD 原則
- 全介面**禁止使用不透明黑底框**，所有面板與彈窗皆以半透明暖白紙張、紅藍鋼筆描邊與手寫感排版呈現。
- 畫面視覺重心留給戰場與拋物線（至少七分留白）；仰角量角器、血條、上次校準數據與蓄力條皆採貼身 Diegetic UI 呈現。
- 所有可點擊 HUD 按鈕一律設定 `FocusMode = FocusModeEnum.None`，防止滑鼠點擊按鈕後搶走 `Space` 鍵蓄力輸入。
