# 一般待辦與發行準備（General & Release）

> 返回總索引：[`docs/TODO.md`](../TODO.md)

## 測試與品質驗證
- [x] **GitHub Actions CI 與核心純邏輯 xUnit 測試**（2026-12-19）：建立 `.github/workflows/ci.yml` 自動編譯 `DraftWarfare.csproj`、執行 `DraftWarfare.Tests` 並驗證跨平台靜態紅線。
- [ ] **Windows (`x86_64`) ＋ macOS (`Universal`) 雙平台實機壓測與手感微調**：確認 60Hz 彈道一致性、觸控板快捷鍵體驗與無紅字錯誤。
- [ ] **小規模外部盲測與問卷收斂**：依 [`poc/PLAYTEST_RELEASE.md`](../../poc/PLAYTEST_RELEASE.md) 收集留存率、最爽瞬間與操作摩擦點。

## 正式發布與上架準備
- [ ] **Apple Developer 正式簽章與公證（Notarization）**：取代目前 Ad-Hoc Signing。
- [ ] **Steam 商店頁、Next Fest Demo 與雲端存檔／成就整合**。
