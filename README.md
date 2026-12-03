# Piping Auto Router

化工配管自動佈線的個人研究專案：在簡化的 3D 幾何場景中，用 A* 產生符合基本配管規則的管線佈局**初稿**。

- 定位是研究與初稿輔助，**不取代**真實的 3D 設計軟體、應力分析或設計審查。
- repo 內的場景與規則數值**全部是自編的假資料**；`config/` 裡的數值都標示為「範例」，不是任何規範的依據。

## 能做什麼

- **單條管線佈線**：軸向 A*，考慮障礙物淨距、維修／操作區、彎頭成本、兩彎頭間最小直管、接口方向。
- **元件序列**：沿流向依序放置逆止閥、手閥、流量計、控制閥等元件，滿足前後直管段、手輪高度與淨空、本體淨距，可設定放置偏好。
- **多條管線**：依序佈線並互相避開（含彼此的元件）；佈線順序可用場景給定、窮舉或模擬退火決定。
- **規則檢查**：用連續座標的精確公式獨立檢查結果，也能檢查手畫的人工管線。
- **失敗診斷**：找不到路徑時，逐項放寬條件重跑，指出是哪個條件擋住。
- **Dashboard**：Blazor 網頁加 Three.js 3D 檢視，可選場景、佈線（可中途取消）、看規則報告與違規位置。

## 需求

- .NET 8 SDK（`global.json` 指定 8.0.x）。
- Windows 與 Linux 皆可；Dashboard 用瀏覽器開啟。

## 建置與測試

```bash
dotnet build
```

```bash
dotnet test
```

## 啟動 Dashboard

```bash
dotnet run --project src/PipingRouter.Dashboard
```

開啟 http://localhost:5239 。在 Visual Studio 中，把 `PipingRouter.Dashboard` 設為啟動專案後按 ▶（`PipingRouter.Engine` 是類別庫，不能直接啟動）。

Dashboard 預設往上找 `PipingAutoRouter.sln` 所在的資料夾來讀 `samples/` 與 `config/`；放在別處時，在 `src/PipingRouter.Dashboard/appsettings.json` 設定 `DataRoot`。

## 資料夾

| 位置 | 內容 |
|---|---|
| `src/PipingRouter.Engine` | 幾何、規則檢查、佈線、JSON 讀寫（不依賴任何 UI 或套件） |
| `src/PipingRouter.Dashboard` | Blazor Web App 與 3D 檢視器（只參考 Engine） |
| `tests/PipingRouter.Tests` | xUnit 測試（只參考 Engine） |
| `config/` | 規則設定與佈線設定（範例值） |
| `samples/scenes/` | 假場景（`sNN_*.json`） |
| `samples/results/` | 範例輸出（同時是測試的 golden 檔，也是 Dashboard 可開啟的結果檔） |
| `docs/TODO.md` | 目前的待辦、已知問題與想法 |

更細的檔案說明、約定與設計決策寫在 `CLAUDE.md`。
