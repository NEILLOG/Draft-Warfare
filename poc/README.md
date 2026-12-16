# Draft Warfare（《草稿戰記》）— 3 週極簡驗證原型（PoC）

本資料夾存放 **《草稿戰記（Draft Warfare）》** 3 週 Vertical Slice（極簡驗證原型）的開發規格與交付票單，供 **AGY** 進行開發實作。

## 核心目標
以最低開發成本，在 **3 週內** 完成 Windows 與 macOS 雙平台可執行的試玩原型，驗證以下核心手感是否成立：
1. **單人 2D 算風向高拋射擊**（方案 A 動態蓄力＋幽靈步進預測線）
2. **水彩即時破壞地形**（遮罩挖洞＋Shader 自動黑墨勾邊＋地形墜落殺）
3. **輕量卡牌與 AP 連招**（常駐主砲＋3 張核心測試卡）

## 文件索引
- [`SPEC.md`](./SPEC.md)：完整技術架構、Win/macOS 跨平台開發紅線、專案目錄與類別契約、物理與卡牌數值常數、美術佔位規格，以及第 1～3 週 AGY 交付票單（W1-01 ～ W3-04）。
- [`PLAYTEST_RELEASE.md`](./PLAYTEST_RELEASE.md)：雙平台正式版打包步驟、Itch.io 發布文案、15 秒短片分鏡與盲測問卷。
- [`docs/ROADMAP.md`](../docs/ROADMAP.md)：下一階段（Alpha M1 Mini-Run → Alpha M2 物理與視覺升級 → Beta 完整版 GDD）開發計劃。

## 技術環境
- **引擎**：Godot 4.8 Stable（.NET / Mono 版）
- **框架與語言**：.NET 10 SDK（`net10.0`） / C# 14
- **渲染器**：`GL Compatibility`
- **目標平台**：Windows (`x86_64`) & macOS (`Universal: arm64 + x86_64`)

## 第 3 週盲測驗證指標
1. **留存與重玩率**：陌生玩家是否願意主動重開第二局。
2. **核心爽點驗證**：高拋暴擊（`Q.E.D.`）、《立可白轟炸》地形墜落殺，或打牌連招哪個最有記憶點。
3. **操作摩擦點**：蓄力手感、仰角調整與畫面 HUD 資訊是否直覺順手。
