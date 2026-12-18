# 遊戲大局設計待辦（Macro Loop, Campaign & DLC）

> 返回總索引：[`docs/TODO.md`](../TODO.md)

## 戰線沙盤與整備系統（詳見 [`drafts/dynamic_frontline_map.md`](../../drafts/dynamic_frontline_map.md)）
- [ ] **半動態戰線沙盤（Dynamic Frontline Map）**：`10 ~ 14` 個手繪連線據點（我方藍圈／爭奪虛線／敵方紅線），每次行動推進 `1 天`、敵軍紅線隨天數擴張。
- [ ] **戰線自然連鎖反應**：補給線切斷封鎖補給站、拔除敵軍重砲陣地消除場外支援砲擊、廢棄兵工廠超時強化敵軍護盾、友軍殘部限時救援。
- [ ] **戰後草稿結算與戰地補給站升級**：戰後自動包紮 `+15% HP`、補給站提供大型 OK 繃（免費 `+40% HP`）、癱瘓戰車焊接救援（消耗墨水）、精密製圖打磨與立可白刪牌。

## 多戰役劇本與 DLC 架構（詳見 [`drafts/campaign_and_dlc_spec.md`](../../drafts/campaign_and_dlc_spec.md)）
- [ ] **多戰役筆記本選單（Campaign Select）**：收錄三大獨立戰役劇本（每輪 `35 ~ 45` 分鐘）與專屬破局小結局。
- [ ] **勝利斬首破局與敗北倒數機制**：推近《紅筆總指揮部》擊破魔王破局；《藍筆大本營》淪陷或總攻倒數歸零敗北。
- [ ] **跨戰役軍火庫（Meta-Progression）與 Ascension 1~10 難度階梯**。
- [ ] **模組化 DLC 資料規格**：將戰役封裝為獨立 `CampaignData`（`.tres`），免改底層程式即可擴充新戰役包。
