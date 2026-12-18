# Draft Warfare（《草稿戰記》）— AGENT 開發與文件歸檔規範

本文件為所有在本專案協助開發的 AI Agent（如 Antigravity / AGY）之**最高操作指引**，定義技術紅線、文件單一真實來源（SSOT）職責與新增文件的強制歸檔規則。

---

## 一、核心技術與品質紅線

詳細規格見 [`docs/SPEC.md`](./docs/SPEC.md)，開發時必須嚴格遵守：
1. **引擎與語言**：Godot 4.8 Stable（.NET / Mono）、`.NET 10` / C# 14、`GL Compatibility`、全專案純 C#（不混寫 GDScript，Shader 除外）。
2. **跨平台 5 條紅線**：
   - `res://` 路徑嚴格大小寫（腳本／場景 `PascalCase`，貼圖／Shader／音效 `snake_case`）。
   - 禁用硬編碼本機路徑與 OS 專屬 API（僅用 `res://` 與 `user://` + `ProjectSettings.GlobalizePath`）。
   - 滑鼠右鍵功能必附鍵盤替代鍵（兼容 MacBook 觸控板）；HUD `Button` 一律設 `FocusMode = FocusModeEnum.None`。
   - 所有彈道與物理嚴格置於 `_PhysicsProcess` 鎖定 `60 Hz`，`BallisticMath.Step` 由預測線／砲彈／敵軍 AI 三方共用。
   - `.gitattributes` 強制 LF 換行。
3. **視覺與介面原則**：維持「七分留白紙張美學」（`#F7F3E8` 米白底、`#1A1715` 炭黑墨線、`#1D5B9E` 鋼筆藍、`#C83228` 批改紅、`#7A7874` 2B 鉛筆灰），**禁用不透明黑底框**。
4. **C# 常見防呆**：Godot 4 C# 類名為 `Bitmap`（小寫 m）；繼承 Godot 節點的類別必加 `partial` 且類名與檔名大小寫完全一致；避免在 Node 內定義巢狀 Godot `Control` 子類。

---

## 二、文件目錄結構與強制歸檔規則（SSOT — 禁止重複堆疊）

之後任何新增的設計文件、待辦事項、Bug 回報、規格修訂或里程碑更新，**一律按下列規則歸檔**：

| 資料夾／檔案 | 單一職責（SSOT） | 歸檔與維護規則 |
| :--- | :--- | :--- |
| **`docs/SPEC.md`** | 遊戲整體技術架構、跨平台紅線、核心物理與美術規範 | **只放長期不變的工程與設計標準**。禁止放入單次原型數值表、過渡票單或未來未定案構想。 |
| **`docs/ROADMAP.md`** | 開發里程碑、票號、**施工狀態**與**實際完工日期** | 每次完成一個里程碑或重要修訂，必須補上狀態（✅/🚧/⏳）、實際完工日期、Commit 與**人話實作說明**。不重複貼 SPEC 規範。 |
| **`docs/TODO.md`** | 待辦事項總索引（Master Index） | **只放總導覽表**，具體待辦拆分存放於 `docs/todo/*.md`，新增分類檔時必須同步更新此總索引。 |
| **`docs/todo/*.md`** | 分類待辦細項（尚未實作或剛收斂的短中期項目） | 依性質嚴格歸類至以下 9 個檔案：<br>• `fixes.md`（**Fix**：Bug 修復與問題收斂）<br>• `features.md`（**Ft**：近期功能與短期排程）<br>• `characters.md`（**角色設計**：載具、敵軍、Boss、自動化兵器）<br>• `cards.md`（**卡池設計**：主砲換彈、狀態卡、支援卡、現代卡）<br>• `levels.md`（**關卡設計**：地形、吊橋、環境事件、迷霧關卡）<br>• `mechanics.md`（**遊戲機制**：核心戰鬥規則與攻防判定）<br>• `macro_design.md`（**遊戲大局**：沙盤、補給站、多戰役與 DLC）<br>• `art_and_ui.md`（**美術 / UI**：卡牌重製、戰損黑煙、手繪與字型）<br>• `general.md`（**一般待辦**：測試、簽章公證、上架準備） |
| **`drafts/*.md`** | 中長期大型企劃草案（獨立檔案） | 凡屬**完整獨立系統提案／長篇企劃（尚未排入施工）**，一律於 `drafts/` 建立獨立 `.md` 檔（禁止全部塞在同一份檔案），並於 **`drafts/README.md`** 登記索引，同時在對應的 `docs/todo/*.md` 加入摘要條目與連結。 |
| **`overview/GAME_OVERVIEW.md`** | **純「已實作」成品快照（As-Built）** | **只記錄目前程式碼裡真實存在、玩家實際能玩到的內容與數值**。凡是改動卡牌、載具、操作或核心機制，必須同步更新此檔；嚴禁混入未實作企劃。 |
| **`poc/`** | 3 週驗證原型歷史歸檔與雙平台匯出腳本 | 歷史紀錄封存區（`poc/README.md` 存放舊 PoC 票單與數值表），新開發規格不再寫入此處。 |

---

## 三、新增文件與開發提交檢核清單

每次提交變更前，Agent 應確認：
1. 若新增或修改大型系統企劃 → 獨立存入 `drafts/<topic>.md` 並更新 `drafts/README.md` 與對應 `docs/todo/*.md`。
2. 若新增或完成短中期 Fix / Ft / TODO → 寫入對應 `docs/todo/<category>.md`；若新增分類檔則同步更新 `docs/TODO.md`。
3. 若實作或調整遊戲程式碼 → 靜態檢查所有 `res://` 大小寫、`.tscn` `load_steps`、LF 換行、C# 類別命名，並同步更新 `docs/ROADMAP.md`（含完工日期）與 `overview/GAME_OVERVIEW.md`（維持 As-Built 正確）。
4. 本機若未安裝 Godot / .NET SDK，不得捏造編譯結果，須明確告知用戶僅完成靜態驗證並提醒測試機執行 `git pull && dotnet build && godot-mono --path ...`。
