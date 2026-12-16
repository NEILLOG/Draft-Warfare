# Assets/Fonts — 手寫中英字型置放說明（A2-04）

本專案已透過 [FontPalette.cs](../../Scripts/Core/FontPalette.cs) 統一管理所有介面與飄字字型：

- 若將免費商用（SIL OFL 授權）手寫風中文字型命名為 **`handwriting_main.ttf`**（或 **`handwriting_main.otf`**）放入此資料夾，全遊戲在 Windows 與 macOS 上會**自動切換為該手寫字型**，無須修改任何程式碼。
- 若尚未放入字型檔，系統會自動退回跨平台繁體中文 `SystemFont` 清單（優先偵測本機安裝的清松手寫體／粉圓體／霞鶩文楷，其次退回 `PingFang TC` / `Microsoft JhengHei`）。

## 推薦免費商用開源手寫字型（SIL OFL）
1. **清松手寫體（ChenYuluoyan）**：極具筆記本草稿手寫感
2. **粉圓體（jf-openhuninn）**：可愛圓潤、小字號在 1280×720 視窗下極度清晰
3. **霞鶩文楷繁體（LXGW WenKai TC）**：兼具鋼筆楷書與高可讀性
