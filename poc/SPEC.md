# 《草稿戰記（Draft Warfare）》3 週極簡原型施作規格表（SPEC.md）

> **適用對象**：AGY 開發代理／工程實作基準文件  
> **版本**：v1.0（Godot 4.8 + .NET 10 / Windows & macOS 雙平台通用定案版）

---

## 關鍵架構前提（Web 匯出調整說明）

採用 **Godot 4.8（.NET 版）＋ .NET 10 SDK** 開發並以 **Windows 與 macOS 雙平台通用**為基準時，需注意 Godot 4 的 C# 專案目前**不支援匯出 HTML5 / Web**。

原企劃第 3 週的「Itch.io 網頁盲測」同步調整為 **Itch.io 桌面雙平台免費下載試玩（Windows x64 ＋ macOS Universal Binary）**。此決策讓 3 週原型可直接與最終 Steam 桌面版共用同一套 C# 架構，驗證通過後無須重寫。

---

## 一、技術棧與 Win / macOS 跨平台開發紅線（AGY 規範）

### 基礎環境定案

| 項目 | 規格定案 | 跨平台／實作備註 |
| :--- | :--- | :--- |
| **引擎版本** | Godot 4.8 Stable（.NET / Mono 版） | 4.8 正式版原生以 .NET 10 為最低 SDK，支援 C# 13/14 |
| **語言與框架** | C# 14 / `<TargetFramework>net10.0</TargetFramework>` | 全專案統一 C#，**不混寫 GDScript**（Shader 除外） |
| **渲染器** | `GL Compatibility` | 2D 手繪與自訂 `canvas_item` Shader 在 Win 內顯與 Intel / Apple Silicon Mac 上最穩、無著色器編譯卡頓 |
| **目標解析度** | 基準 `1920 × 1080`（Stretch Mode: `canvas_items`, Aspect: `expand`） | 測試視窗預設 `1280 × 720`，確保 13 吋 MacBook 與一般筆電不爆框 |
| **目標匯出** | Windows (`x86_64` `.exe` + `.pck`)<br>macOS (`Universal: arm64 + x86_64` `.app` / `.dmg`) | 第 1 週即先跑通一次雙平台 Export Preset，不拖到第 3 週 |
| **版本控制** | `.gitattributes` 強制 `* text=auto eol=lf` | 避免 Win (CRLF) 與 Mac (LF) 切換時 `.tscn` / `.csproj` 產生無意義 diff |

### 必須遵守的 5 條跨平台紅線

1. **嚴格區分檔名大小寫**：所有 `res://` 載入路徑與檔案名稱一律採用 `PascalCase`（C# 腳本、場景）或 `snake_case`（貼圖、Shader、音效），禁止出現 Windows 跑得動、macOS 或 `.pck` 封裝後找不到檔的問題。
2. **禁用硬編碼路徑與 OS 專屬 API**：檔案讀寫只用 `res://` 與 `user://`（搭配 `Path.Combine` 或 `ProjectSettings.GlobalizePath`），禁用任何 Windows 專屬 NuGet、P/Invoke 或 `System.Drawing`。
3. **輸入綁定兼容 Mac 觸控板**：所有滑鼠右鍵功能（取消蓄力、取消選牌、拖曳鏡頭）必須**同步綁定鍵盤替代鍵**（`Esc` 取消、空白鍵或中鍵／`WASD` 輔助），避免 MacBook 單純使用觸控板時卡手。
4. **確定性物理步進**：所有彈道與移動運算嚴格放在 `_PhysicsProcess(double delta)` 並鎖定 `60 Hz`（`PhysicsTicksPerSecond = 60`），避免 60Hz（Win 螢幕）與 120Hz（Mac ProMotion）出現彈道落點偏差。
5. **macOS 無簽章發布防呆**：若盲測階段未購入 Apple Developer 帳號，匯出時開啟 `Ad-Hoc Signing`，並在 Itch.io 頁面附上「右鍵開啟／解除隔離指令」說明。

---

## 二、專案資料夾結構與核心類別契約

將資料邏輯與 Godot 節點解耦，便於模組化實作與單元測試：

```text
res://
├── Assets/                  # 音效 (SFX)、手繪風中英字型、美術貼圖
├── Resources/
│   ├── Cards/               # CardData.tres (主砲 + 3 張測試卡)
│   └── GameConfig.tres      # 全域物理、傷害、色票常數
├── Scenes/
│   ├── Main.tscn            # 入口與結算切換
│   ├── BattleScene.tscn     # 3 週原型主戰場 (L0~L4 圖層)
│   ├── Entities/            # PlayerTank.tscn, EnemyTurret.tscn, EnemyRover.tscn, Projectile.tscn
│   └── UI/                  # BattleHud.tscn, FloatingText.tscn, ResultOverlay.tscn
├── Shaders/
│   ├── grid_paper_bg.gdshader       # L0 程序化米白方格紙底圖
│   └── watercolor_terrain.gdshader  # L2 遮罩挖洞 + 自動黑墨描邊 + 水彩暈邊
└── Scripts/
    ├── Core/
    │   ├── GameConfig.cs            # [GlobalClass] 數值常數中心
    │   ├── BallisticMath.cs         # 純 C# 確定性彈道步進器 (零 Node 依賴)
    │   └── BattleManager.cs         # 回合狀態機與風向控制
    ├── Cards/
    │   ├── CardData.cs              # [GlobalClass] 卡牌資料結構
    │   └── CardEffectResolver.cs    # 技能與 Buff 結算
    ├── Combat/
    │   ├── TankBase.cs              # 基礎坦克 (移動、血量、墜落傷害判定)
    │   ├── PlayerTankController.cs  # 玩家操作、方案 A 蓄力、2B 鉛筆刻痕
    │   ├── EnemyTankAI.cs           # 反推試射演算法 (±10% 誤差)
    │   ├── Projectile.cs            # 砲彈飛行、頂點過峰判定、爆炸結算
    │   └── TrajectoryPreview.cs     # 幽靈步進虛線 + ▲ Vertex 繪製
    ├── Terrain/
    │   └── DestructibleTerrain.cs   # Image 遮罩挖洞 + Deferred 碰撞重建
    └── UI/
        ├── BattleHud.cs             # 頂部風向/血條、左下 AP、底部 4 鍵、結束回合
        └── CameraRig.cs             # 鏡頭微震 (Screen Shake) 與基礎縮放
```

---

## 三、3 週原型定案規格與數值常數表

### 1. 物理與操作常數（寫入 `GameConfig.cs`）

| 參數名稱 | 預設值 | 說明 |
| :--- | :--- | :--- |
| `Gravity` | `680.0f` (px/s²) | 垂直重力加速度 |
| `WindRange` | `-5.0f` ~ `+5.0f` | 每回合切換隨機風速（步進 `0.5`） |
| `WindAccelFactor` | `30.0f` | 水平風力加速度 `wind * 30.0f * windScale` |
| `MinLaunchSpeed` / `MaxLaunchSpeed` | `200.0f` / `1200.0f` | 蓄力 `0%` ~ `100%` 對應初速 |
| `ChargeDuration` | `1.2f` s | 從 `0%` 線性蓄力至 `100%` 的時間 |
| `ChargePeakHold` | `0.25f` s | 達 `100%` 時停頓時間，隨後反向降速擺盪（不自動擊發） |
| `GhostStepsDefault` / `Protractor` | `12` 步 / `38` 步 | 預設短預測線 vs.《半圓量角器》長預測線（每步間隔 `dt = 0.05f`） |
| `PlayerElevationMin` / `Max` | `20.0f°` / `70.0f°` | SV-01 原型仰角區間（相對於地面水平） |
| `HighArcThresholdDeg` | `55.0f°` | 觸發《高拋紅筆彈》雙倍傷害門檻（Export 欄位，方便試玩後調至 `65°`） |
| `FallDamageThresholdPx` | `60.0f` px | 單次懸空墜落超過 60px 扣血：`Round((dist - 60) * 0.25f)`，落出畫面底界直接歸零 |

> **工程關鍵要求**：`BallisticMath.Step(ref Vector2 pos, ref Vector2 vel, float wind, float gravity, float windScale, float gravityScale, float dt)` 必須由 `Projectile.cs`、`TrajectoryPreview.cs` 與 `EnemyTankAI.cs` **三處共用**，保證預測虛線與真實砲彈軌跡 100% 重合。

### 2. 狀態機與核心規則

- **回合流程（`BattleManager.cs`）**：
  `PlayerTurn`（重置 3 AP、刷新風速） → `ProjectileInFlight`（鎖定操作、等待所有砲彈與墜落結算完畢） → `EnemyTurn`（存活敵軍依序行動） → `CheckWinLose` → 回到 `PlayerTurn`。
- **蓄力與出牌互動（方案 A 定案）**：
  1. 點擊彈藥卡（或常駐主砲）進入 `LoadAim` 狀態，**不先扣 AP**；按下其他彈藥卡可無損切換，按右鍵／`Esc` 退回預設主砲。
  2. 待機時依 `50%` 力道繪製短預測線；按住 `Space` 或滑鼠左鍵蓄力時，預測線每幀依即時初速伸縮；蓄力中按右鍵／`Esc` 無損取消；放開按鍵離膛瞬間扣 AP，並在量角器與蓄力條上記錄上一發的 **2B 鉛筆刻痕（`_lastAngle`, `_lastPower`）**。
  3. 點擊《半圓量角器》這類指令卡**立即生效**（0 AP，原型設為每回合限用 1 次，方便反覆測試手感）。
- **`[完美解]`（Q.E.D.）判定**：
  僅在《半圓量角器》啟用並顯示 `▲ Vertex` 時具備資格；砲彈於 `_PhysicsProcess` 記錄是否已越過最高點（`vel.Y` 由負轉正），若於**下墜段**命中敵人即觸發 `1.5x` 暴擊並跳出紅筆手寫 `Q.E.D.!` / `100分!` 飄字。

### 3. 3 週原型單位與技能數值表

| 類別 | 名稱 | 數值與規格 |
| :--- | :--- | :--- |
| **玩家單位** | SV-01 矮胖虎 | `HP: 100`、左右移動速度 `140 px/s`、原型不實作油箱（每回合移動距離上限 `240 px` 或自由微調）、橫向 `CapsuleShape2D` 防卡地形 |
| **敵人 1** | 固定重砲台 | `HP: 70`、不可移動、每回合 1 發砲彈（傷 `15`、挖洞半徑 `32 px`），反推演算法加上 `±10%` 力道誤差射擊 |
| **敵人 2** | 微幅移動小車 | `HP: 50`、回合開始先隨機左右位移 `40~80 px`，再開 1 發（傷 `12`、挖洞半徑 `25 px`） |
| **常駐武器** | 車身主砲（`1 AP`） | 傷害 `20`、挖洞半徑 `35 px`、無限次使用（AP 夠即可射） |
| **測試卡 1** | 《立可白轟炸》（`2 AP`） | 傷害 `15`、挖洞半徑 `90 px`（約主砲 2.5 倍），主打挖空敵軍地基製造墜落殺 |
| **測試卡 2** | 《半圓量角器》（`0 AP`） | 本回合限用 1 次；預測線拉長至 38 步、標示紅色 `▲ Vertex`，解鎖本回合 `[完美解]`（下墜命中 `1.5x` 暴擊） |
| **測試卡 3** | 《高拋紅筆彈》（`2 AP`） | 基礎傷害 `25`、挖洞半徑 `35 px`；實際發射仰角 `≥ 55°`（或滯空 `≥ 1.6s`）時傷害翻倍為 `50` |

### 4. 美術規格與佔位資源指示（給 AGY 直接生成）

3 週原型無須等最終美術完稿，請直接以 Shader 與程式繪製佔位圖，並嚴格對齊核心色碼：
- **L0 米白方格紙底圖**：`grid_paper_bg.gdshader` 以 `#F7F3E8` 為底，繪製每 `50 px` 一格的極淡藍灰格線。
- **L2 可破壞水彩地形**：以一張 `1920 × 1080` 固定地形遮罩（左右高地＋中央山谷）搭配程序噪聲赭石／橄欖綠漸層，在 `watercolor_terrain.gdshader` 中採樣周圍 8 方向 Alpha，自動在邊界繪製 `3.5 px` 深炭黑 `#1A1715` 墨線與內部深色水漬邊緣。
- **L4 單位與輔助線**：玩家坦克與量角器用鋼筆藍 `#1D5B9E`；敵方坦克、危險標記與暴擊字樣用批改紅 `#C83228`；預測虛線與上一發刻痕用 2B 鉛筆灰 `#7A7874`。

### 5. 骨架戰鬥 HUD 規範（七分留白紙張原則）

全介面**禁止不透明黑底框**，所有 UI 以透明紙底、藍紅手繪線條呈現：
- **頂部窄帶**：中央風向風速刻度尺＋左上單車數值血條（如 `85/100`）。
- **坦克周邊（Diegetic UI）**：砲口旁動態扇形量角器（顯示仰角與上一發 2B 鉛筆刻痕）＋蓄力時顯示力道條。
- **左下角**：3 顆鋼筆藍 AP 墨水滴（選牌待發時對應墨滴虛線閃爍）。
- **底部中央**：4 個無黑底框的草稿便條紙按鈕（1 常駐主砲＋3 張測試卡）。
- **右下角**：老師批改風格的紅筆圓章「結束回合」按鈕。

---

## 四、三週施作排程與 AGY 交付票單（Tickets）

### 第 1 週：跨平台底座 ＋「開砲與挖洞很爽」的物理基礎

| 票號 | 任務內容 | AGY 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W1-01** | Godot 4.8 (.NET 10) 專案初始化、資料夾與 `.gitattributes`、Win/Mac Export Preset | `.csproj`, `project.godot`, `export_presets.cfg`, `GameConfig.cs` | 空白場景可在 Win 與 macOS 本機編譯執行且無警告 |
| **W1-02** | L0 方格紙背景 ＋ L2 單張水彩可破壞地形（挖洞＋自動黑墨描邊＋Deferred 碰撞重建） | `grid_paper_bg.gdshader`, `watercolor_terrain.gdshader`, `DestructibleTerrain.cs` | 測試點擊畫面可即時挖出帶黑墨邊緣的圓洞，60 FPS 不掉幀且碰撞框同步更新 |
| **W1-03** | 玩家坦克移動（`CharacterBody2D` ＋ 橫向膠囊碰撞）與砲管仰角控制（`20°~70°`） | `TankBase.cs`, `PlayerTankController.cs` | `A/D` 可平滑爬過起伏地形不卡角，`W/S` 或滑鼠可調整仰角且嚴格限制在區間內 |
| **W1-04** | 共用彈道核心、方案 A 動態蓄力條、幽靈步進預測線與 2B 鉛筆刻痕 | `BallisticMath.cs`, `TrajectoryPreview.cs` | 長按 `Space`/左鍵蓄力 1.2s 達頂停頓 0.25s 後折返，預測線同步伸縮；右鍵/`Esc` 可無損取消 |
| **W1-05** | 砲彈飛行、落地挖洞、爆炸範圍傷害與地形墜落扣血 | `Projectile.cs` | 砲彈實際落點與預測虛線 100% 吻合；炸坑後懸空單位自然下墜並依高度扣血 |

### 第 2 週：回合制閉環 ＋ 3 張牌 ＋ 敵人反擊 ＋ 骨架 HUD

| 票號 | 任務內容 | AGY 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W2-01** | 回合狀態機（玩家 3 AP → 砲彈結算 → 敵方回合 → 刷新隨機風向） | `BattleManager.cs` | 砲彈在空中或單位墜落中時無法重複操作；AP 歸零可手動或提示結束回合 |
| **W2-02** | 卡牌資料架構、裝填/取消狀態機、常駐主砲 ＋ 3 張測試卡（含 `[完美解]` 與高拋倍傷判定） | `CardData.cs`, `CardEffectResolver.cs`, 4 份 `.tres` | 切換彈藥不扣 AP、擊發才扣；《立可白》大挖洞、《量角器》標出 `▲ Vertex` 且下墜命中暴擊、《高拋紅筆彈》`≥ 55°` 傷害翻倍 |
| **W2-03** | 2 種木樁敵人（固定重砲台、微幅移動小車）與反推試射 AI（`±10%` 誤差） | `EnemyTankAI.cs`, `EnemyTurret.tscn`, `EnemyRover.tscn` | 敵人能依當前風速反推出合理拋物線向玩家開砲，具備真實威脅但非百發百中 |
| **W2-04** | 骨架戰鬥 HUD（透明紙底風格：頂部風向與單車數值血條、左下 3 顆 AP 藍墨滴、底部 4 個草稿按鈕、右下紅印章結束回合） | `BattleHud.cs`, `BattleHud.tscn` | 無不透明黑底框，視線留白充足；數值隨傷害、AP、風向即時更新 |
| **W2-05** | 勝負結算畫面（紅筆打勾「作戰通過」／「戰車損毀」）與一鍵重開 | `ResultOverlay.tscn` | 雙方任一方歸零即彈出結算，點擊「再來一局」完整重置地形、風向與血量，無殘留狀態 |

### 第 3 週：打擊感（Juice）、音效與 Win/Mac 雙平台盲測發布

| 票號 | 任務內容 | AGY 交付產出 | 驗收標準（DoD） |
| :--- | :--- | :--- | :--- |
| **W3-01** | 鏡頭微震（Screen Shake）、命中頓幀（Hitstop `0.04s`）、簡易爆炸水彩粒子 | `CameraRig.cs`, 粒子預製體 | 開砲、命中與大挖洞具有明顯重量感與視覺回饋 |
| **W3-02** | 紅筆手寫飄字系統（一般傷害、高拋 `漂亮!`、完美解 `100分! Q.E.D.`、墜落傷提示） | `FloatingText.cs`, `FloatingText.tscn` | 觸發特殊條件時跳出醒目紅筆放大彈跳字樣，不互相重疊遮擋 |
| **W3-03** | 導入 4 組免費基礎 SFX（開砲、爆炸、紙張翻頁／蓋章、履帶移動）與音量控制 | `AudioManager.cs`, `Assets/SFX/` | 操作與命中皆有對應音效，不破音、無延遲 |
| **W3-04** | Windows (`x64`) 與 macOS (`Universal`) 正式版打包測試、錄製 15 秒實機短片、上傳 Itch.io | 雙平台可執行壓縮檔、Itch.io 頁面與盲測問卷 | 兩平台陌生機器實測可正常啟動遊玩，開始收集「重玩率、最爽瞬間、操作摩擦點」3 項指標 |

---

## 五、3 週原型明確排除項目（Out of Scope）

以下內容已定案於完整版 GDD，**3 週 PoC 階段一律先不做**，避免範圍失控：
- 地形分塊優化（Chunking）、Flood Fill 孤島坍塌、紙膠帶動態地形生成
- 2～3 台小隊切車、獨立油箱與緊急加油系統、三射線避震動態拆件
- 24 張完整卡池、抽牌／棄牌堆循環、製圖工具遺物、紅筆批改商店
- 三大章節爬塔地圖、菁英兵種、期末大考 Boss 多部位階段戰
