# 目前狀態（待辦／已知問題／想法）

這份檔案記錄專案「現在」的待辦、已知問題與想法，讓新的 session 一開始就能接手；歷史請看 `git log`。
待辦標記：【直接做】使用者點名就能動手；【先討論】會改架構、輸出格式、引入新工具或方向未定，先提出分析與建議；
【使用者】需要使用者自己操作。維護規則寫在 `CLAUDE.md` 的「TODO 維護規則」。

## 待辦

1. 【使用者】在本機 Windows + Visual Studio 開啟 `PipingAutoRouter.sln` 建置並測試；目前在 VS 建置失敗、原因未明，請回報 `dotnet --list-sdks` 與「錯誤清單」內容（懷疑 `global.json` 指定 .NET 8 SDK、本機只有 9／10）。建置成功後把 `PipingRouter.Dashboard` 設為啟動專案按 ▶。另外要看 golden 比對（`GoldenFiles.cs` 已把 `\r\n` 轉成 `\n`）與 `RepoPaths` 找 repo 根目錄。
2. 【使用者】把雲端環境的安裝步驟存成 setup script：`apt-get update && apt-get install -y dotnet-sdk-8.0`（容器回收後要重裝）。這是環境設定，要在 claude.ai 的環境設定裡改，或由使用者同意 Claude 用環境工具提出變更。
3. 【先討論】失敗診斷加第五項「維修區改成只提醒」：在 `LineRouter.Route` 的診斷區塊仿照 Clearance，用 `rules with { ServiceZonePolicy = Penalize }` 重建格子重跑；只在場景有維修／操作區時列出。會改變診斷輸出（`failure.diagnosis.relaxations` 多一項），所以先問；要同步改 `CLAUDE.md` 的診斷說明與 `AStarDiagnosisTests` 的 `Ids(...)` 期望值。
4. 【先討論】規則檢查器加「同一條管線非相鄰線段」的干涉／淨距（目前 `RuleChecker.PipePairs` 只比不同管線，自交只靠 `RouteResult.Warnings` 的 SelfOverlap）：會讓既有測試裡刻意折返或階梯狀的人工管線（例如 `BendRuleTests.FoldBack180Degrees_CountsAsBend`、`Staircase_ReportsEachShortRun`）多出違規，也會改變 `s15` 的 golden；要先決定相鄰幾段以內不比、是否只報干涉不報淨距。
5. 【直接做】升級測試套件以消除 `VSTEST_ARTIFACTS_DIRECTORY` 提示：`tests/PipingRouter.Tests/PipingRouter.Tests.csproj` 的 `xunit` 2.4.2、`xunit.runner.visualstudio` 2.4.5 升到目前穩定版。注意新版 xUnit analyzers 可能多出規則，`TreatWarningsAsErrors` 會讓建置失敗，需逐條修正測試寫法。
6. 【直接做】補 `README.md`：一段專案定位（研究與初稿輔助，只用假資料）、建置與測試指令、資料夾說明（可直接引用 CLAUDE.md 的檔案地圖），不要重複 CLAUDE.md 的細節。
7. 【先討論】45 度彎頭：`DirectionSet` 新增方向集合、`BendClass` 區分 45／90 度、`RoutingConfigJson` 目前把 `"axis6+diag45"` 回報為 `NotSupported`。注意保守式體素化的保證（「相鄰自由格中心連線一定通過精確檢查」）只對軸向一步成立，斜向一步的連線會經過其他格子，需要重新證明或另外檢查。
8. 【先討論】Dashboard 的「佈線」用 `RoutePlanner`，失敗診斷沒有需要重新體素化的「障礙物淨距」放寬（例如 s12b 直接佈線看不到「放寬淨距後有解」，開結果檔才看得到）。選項：只有一條管線時改用 `LineRouter.RouteAndCheck`，或讓 `RoutePlanner` 在第一條管線失敗時補做淨距放寬。
9. 【先討論】Dashboard 佈線無法取消：Engine 沒有 `CancellationToken`（加的話要動 `IRouter`／`RoutePlanner` 介面）；s09 這類重場景會跑較久，期間按鈕停用。
10. 【先討論】Dashboard 的自動化測試：另開 `tests/PipingRouter.Dashboard.Tests`（bUnit 是新套件）測 `ViewBuilder`／`DashboardService`，或把 Playwright 截圖檢查寫成可重跑的腳本。
11. 【先討論】手輪淨空區、元件本體與其他管線：佈線時只避開障礙物（與禁止的維修區）；多條管線時互相侵入淨空區或太靠近本體只由整體計畫的規則報告（HandwheelClearance、ComponentBody）抓出。要在搜尋中避開，需要把已佈管線的折線傳給 `IRouter`（改介面）。
12. 【先討論】逐項指定放置偏好：偏好目前以元件類型為鍵，序列裡同一種元件出現兩次（例如頭尾各一個手閥）只能同一個偏好；逐項指定要改場景的 `componentSequence` 格式。
13. 【先討論】更多順序策略：遺傳演算法、MCTS，或「失敗的管線優先」之類的啟發式起點；可用 s18（與窮舉比）、s19（與退火比）評估。PlanJson 目前不記錄策略與評估次數，要記錄需改格式。

## 已知問題／限制

- 路徑可能自己和自己重疊：（格子, 方向, run）狀態的 A* 無法禁止自交；起點格／終點格已設為端點專用，其餘以 `RouteResult.Warnings` 的 `SelfOverlap` 標示（成功但實體上無效）。
- 保守式體素化會多擋：縫隙比精確幾何需要的寬度窄約 1 格以內時可能被判為無解（`s12b`：縫隙 399 mm 精確上可通過）；失敗診斷會顯示「放寬障礙物淨距後有解」。
- 折線端點是格子中心，不是接口原座標；兩者最多差半格的 √3 倍（格子 100 mm 時約 87 mm），只記在 `RouteResult.Snap`。規則檢查也用格心折線。
- 最小直管格數向上取整：格子不整除最小直管時會比需要的多繞（例如格子 130、最小直管 300 → 390）。
- 失敗診斷不涵蓋「維修區禁止」造成的無解（見待辦 5），也不在 `RoutePlanner` 內做需要重新體素化的淨距放寬。
- 搜尋效能：啟發函數已用 BFS 距離場 + 彎頭下界（s03 約 32 萬狀態、s14 約 1.3 萬），格子層面不連通的無解直接判定（s09／s12 展開 0）；但格子連通、因方向或最小直管而無解時仍要展開整個可達區；seed ≠ 0 會多展開整個最佳平台；狀態數 = 格子 × 6 × N，最小直管大、格子小時會很慢或回報 `GridTooLarge`；BFS 距離場與不連通判定只在格子數 ≤ 1600 萬時使用。
- 不連通時的 `closestCell` 來自格子洪水填充（忽略方向與最小直管），可能比 A* 實際走得到的位置更接近終點。
- 規則檢查的近似與限制：穿透時的 `measured` 只是「中心線距離 − 半徑」的估計；`Collision` 的位置落在距離為 0 區段的邊緣而非最深處；`HandwheelClearance` 的量測值是侵入物件數；垂直或傾斜管上的閥只回報 `UnsupportedComponent`；手輪偏移是世界座標（只支援朝上）。
- 規則檢查器不比同一條管線的非相鄰線段（見待辦 6）。
- `RouteAndCheck`／`RoutePlanner` 都不把 `scene.Pipes`（人工管線）當障礙，也不納入報告。
- 場景的 `componentSequence` 讀檔時只檢查非空字串；型錄沒有的類型到佈線時才回報 InvalidInput。
- 元件本體是軸對齊方塊、以元件中心為中心（不含閥桿、法蘭等細節）；垂直管的本體兩個水平方向都取 max(寬, 高)；斜的人工管線上的元件不檢查本體。佈線時本體只避開障礙物與禁止的維修區，與其他管線太近由整體規則報告抓出。
- 元件佈線是保守的：元件到下一個彎頭至少要「最小直管」長（即使彎頭到元件那段已經夠長）；格數向上取整也會多要一點直管。
- 元件序列讓狀態數變成每格 6 × 直管格數上限 × (元件數 + 1) × 3（例如 5 個元件、流量計 12 格時約 1600），大場景、小格子容易 `GridTooLarge` 或變慢。
- 管線是否跑出場景範圍只看節點中心，不看管半徑。
- `RoutePlanner` 不是執行緒安全；失敗懲罰設太小時，失敗一條會比繞路便宜（有測試示範）。
- 線段對圓柱的距離是三分搜尋（誤差約 1e-12 mm）；規則報告 JSON 已四捨五入到 1e-6 mm，記憶體內的值沒有。
- `dotnet test` 約 45 秒（參考 Dijkstra 對照、「每個場景跑兩次」的確定性測試、s18 窮舉與 s19 退火佔大部分）。
- 模擬退火不保證找到最佳順序（s19 的範例預算下仍可能失敗 1 條）；每次評估都要佈完所有管線，管線多時很慢（s19 約 3～5 秒），Dashboard 期間無法取消。
- 只在 Linux 驗證過（見待辦 1）；Dashboard 只在 Linux headless Chromium（軟體 WebGL）以截圖檢查過，沒有自動化測試。
- Dashboard 的 3D 只標示違規位置；規則報告的通過紀錄只在表格裡，不在 3D 標示。
- Dashboard 的違規標記只能整層開關，不會跟著「隱藏某條管線」一起隱藏；點選資訊只顯示 3D 有畫的物件（失敗管線沒有吸附誤差可看）。

## 想法

- 接口連接選項：折線端點改接到接口原座標（容許非軸向的接口段，或用額外的軸向小段接上），規則檢查要跟著放寬軸向判斷。
- 命令列工具：讀場景與設定、輸出 `samples/results` 格式的檔案（目前只能靠測試產生）；會新增專案，屬於【先討論】。
- 偏好管架高度或區分垂直方向成本的權重（第一階段使用者決定垂直與水平同權）。
- 多條管線同時搜尋（協同 A*），取代逐條蓋章。
- 退火的溫度自動校準（依起點附近鄰居的 Score 差決定 initialTemperature），免得場景尺度不同時要手調。
- 平行評估多個佈線順序（每個執行緒一個 `RoutePlanner`）。
- 規則報告依規則／嚴重度匯出 CSV，供設計審查清單使用。
- Dashboard：場景編輯與上傳、選擇順序策略（例如 `ExhaustiveOrderStrategy`）、瀏覽同成本備選方案（`LineRouter.RouteAlternatives`）、比較兩次結果。
- 支援非軸向圓柱或一般方向的方塊（OBB）。
