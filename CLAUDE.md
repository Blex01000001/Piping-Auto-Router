# Piping Auto Router

化工配管自動佈線的個人研究專案：在簡化的 3D 幾何場景中，用 A* 產生
符合基本配管規則的管線佈局初稿。定位是研究與初稿輔助，不取代真實的
3D 設計軟體、應力分析或設計審查。

**開始新工作前先讀 `docs/TODO.md`**（目前的待辦、已知問題與想法；維護規則見本檔「TODO 維護規則」）。

## 硬性規則
- 只使用自編的假資料。不得放入任何公司、客戶或真實專案資料。
- 規則數值（手輪高度、直管段倍數、最小淨距、權重等）不得寫死在程式中，
  一律放 JSON 設定檔；預設值必須標示為「範例」。
- **Engine 不得引用 UI**：不得引用 Blazor、ASP.NET、JS interop，也不得使用
  System.Drawing、System.Windows、Registry 等 Windows 專用 API。
  Engine 沒有任何 ProjectReference／PackageReference（JSON 用內建 System.Text.Json）。
- 路徑一律用 Path.Combine；程式必須能在 Linux 執行。
- 不使用 EF Core；場景與結果都是 JSON 檔。

## 專案結構與相依方向
- `src/PipingRouter.Engine`   幾何、規則、佈線（Geometry/ Scene/ Rules/ Routing/ Io/）
- `src/PipingRouter.Dashboard` Blazor Web App（Interactive Server）＋ Three.js 3D 檢視器，只參考 Engine、沒有 NuGet 套件
- `tests/PipingRouter.Tests`  xUnit，只參考 Engine

相依：Dashboard → Engine，Tests → Engine。禁止反向，禁止 Engine 參考其他專案。
ArchitectureTests 會檢查這些約束（含「Dashboard 只參考 Engine、沒有 PackageReference」）。

## 檔案地圖（先看這裡決定要讀哪個檔案）
依任務從這張表找到要讀的檔案，只讀相關檔案，不要整個 repo 掃過。表上沒有的檔案通常不需要動；新增或搬移檔案時同步更新這張表。

| 檔案／資料夾 | 用途 |
|---|---|
| `README.md` | 給人看的專案簡介：定位、功能、建置／測試／啟動 Dashboard、資料夾；細節不重複本檔（功能或啟動方式改變時同步更新） |
| `docs/TODO.md` | 目前狀態（待辦／已知問題／想法）；每次 commit 時同步更新 |
| `config/rules.example.json` | 規則數值（範例）：淨距、最小直管、維修區策略、嚴重度、元件型錄 |
| `config/routing.example.json` | 體素大小、成本權重（含逐項偏好的預設權重 `componentPlacementPerMm`）、搜尋上限與種子、失敗懲罰與模擬退火參數、元件放置偏好、是否診斷 |
| `samples/scenes/sNN_*.json` | 假場景；檔名前綴 sNN 被測試用來挑選／排除場景 |
| `samples/results/*.json` | 範例輸出（給 Dashboard 開發直接讀取，同時是 golden 檔）：`*.route.json` 單條佈線結果、`*.plan.json`／`*.plan-failing.json` 多條管線整體結果、`*.rules.json` 人工管線的規則報告 |
| `src/PipingRouter.Engine/Geometry/` | 向量、方塊、軸向圓柱、線段、膠囊體；`SegmentAabb`／`SegmentCylinder`／`SegmentSegment` 距離與相交；`ShapeDistance`（體素化用）、`ShapeOverlap`（手輪淨空用） |
| `src/PipingRouter.Engine/Scene/SceneModel.cs` | 場景模型：障礙物、維修區、管線需求（`LineRequest`，含逐項放置偏好 `SequencePreferences`）、人工管線（`PipeDef`） |
| `src/PipingRouter.Engine/Rules/RuleChecker.cs` | 精確規則檢查（干涉、淨距、維修區、彎頭間直管、自交、元件直管段、手輪、元件本體）；`RuleIds.cs` 規則 id；`RuleConfig.cs` 規則設定模型；`PolylineInfo.cs` 折線沿程參數化；`HandwheelGeometry.cs` 手輪中心／高度／淨空區、`ComponentGeometry.cs` 元件本體方塊（檢查器、佈線器、Dashboard 共用） |
| `src/PipingRouter.Engine/Routing/Voxelizer.cs`、`VoxelGrid.cs` | 保守式體素化、格子（旗標、吸附、Clone、StampCapsule） |
| `src/PipingRouter.Engine/Routing/AStarRouter.cs` | 單條管線軸向 A*（成本、啟發函數 `DistanceField`／`MinRemainingBends`、最小直管、接口方向、種子與最佳平台、同格子的失敗診斷） |
| `src/PipingRouter.Engine/Routing/LineRouter.cs` | 一條管線的完整流程（建格子 → A* → 需重新體素化的診斷）、`RouteAndCheck`、`RouteAlternatives` |
| `src/PipingRouter.Engine/Routing/RoutePlanner.cs`、`RoutePlan.cs`、`IRouteOrderStrategy.cs` | 多條管線依序佈線、整體評估（Score）、順序策略（給定／固定／窮舉） |
| `src/PipingRouter.Engine/Routing/AnnealingOrderStrategy.cs`、`DeterministicRandom.cs` | 模擬退火順序搜尋、由種子決定的亂數（splitmix64） |
| `src/PipingRouter.Engine/Routing/RouteResult.cs`、`RouteConstraints.cs`、`RoutingConfig.cs` | 佈線結果／失敗／診斷模型（含放置的元件）、規則約束（含元件型錄、`ComponentSite`）、佈線設定模型 |
| `src/PipingRouter.Engine/Routing/ComponentPlan.cs` | 元件序列換算成搜尋的格數需求（事件間距離、手輪） |
| `src/PipingRouter.Engine/Routing/StateLayout.cs`、`DirectionSet.cs`、`StateStore.cs` | 搜尋狀態編碼（含預留的元件序列維度）、方向表、狀態儲存 |
| `src/PipingRouter.Engine/Io/` | 所有 JSON 讀寫：`JsonObj`（讀，帶路徑收集錯誤）、`JsonOut`（寫，確定的格式）、各模型的 `*Json.cs` |
| `tests/PipingRouter.Tests/Rules/RuleTestKit.cs`、`Routing/RouteTestKit.cs` | 測試共用工具：範例設定、場景建構、`AssertValid`（含元件規則）、參考 Dijkstra（`ReferenceOptimum`、`ReferenceOptimumWithComponents`） |
| `tests/PipingRouter.Tests/Routing/GoldenFiles.cs` | golden 比對與 `UPDATE_GOLDEN=1` 重新產生 |
| `tests/PipingRouter.Tests/ArchitectureTests.cs` | 相依方向檢查（Engine 無參考、Tests／Dashboard 只參考 Engine、sln 含三個專案） |
| `src/PipingRouter.Dashboard/Services/DashboardService.cs` | Dashboard 與 Engine 之間的薄層：讀場景／設定、佈線（`RoutePlanner` + 順序策略 給定／窮舉／退火 + 規則報告，可取消）、檢查人工管線、開啟 `samples/results` 結果檔 |
| `src/PipingRouter.Dashboard/Services/DataCatalog.cs` | 資料夾位置（appsettings `DataRoot`，空字串時往上找 sln）與檔案清單 |
| `src/PipingRouter.Dashboard/Services/ViewModel.cs`、`ViewBuilder.cs` | 傳給 3D 檢視器的資料（camelCase）、顯示群組（`ViewGroups`）、點選資訊文字的組成 |
| `src/PipingRouter.Dashboard/Components/Pages/Home.razor` | 唯一的頁面：選檔、按鈕、結果表、規則報告表 |
| `src/PipingRouter.Dashboard/Components/Viewer.razor`、`wwwroot/js/viewer.js` | 3D 檢視器（JS interop；繪圖全在 viewer.js） |
| `src/PipingRouter.Dashboard/wwwroot/lib/three/` | Three.js r170（0.170.0，MIT）固定版本檔案，`App.razor` 的 import map 指向這裡 |

## 約定
- 單位 mm，Z 向上，地面 Z = floorZ。管徑一律指外徑；淨距從保溫外表面算起。
- 圓柱 center 為底面圓心，只支援 X/Y/Z 軸向。
- 搜尋用體素格子，最終檢查用連續座標的精確公式。
- 剛好等於最小淨距算通過（以設定檔的 epsilon 處理浮點誤差）。
- 維修區／操作區：穿越為禁止（可由設定檔 zonePolicy 調整）。
- 最小直管長度：mm，只約束兩個彎頭之間（彎頭中心到中心）。
- 同一輸入必須得到相同結果；同成本平手只由 seed 決定。成本用整數（定點數）計算。
- 失敗要回傳明確的失敗結果與原因，不可丟例外或當機。
- 規則檢查嚴重度分 error / warning（可由設定檔 severities 調整）；垂直或傾斜管上的閥目前為 UnsupportedComponent（warning）。
- 規則檢查器（Rules/RuleChecker）使用連續座標與精確公式，與佈線無關，可檢查人工管線；
  每項輸出含 IsViolation／Location／Measured／Limit，並附各規則「最緊」那筆的通過紀錄。
  流向 = 折線第一點到最後一點；直管段必須是純直管（被彎頭、其他元件本體、管線端點截斷）；
  手輪淨空區不與該元件自己的管線比較。
- 體素化（Routing/Voxelizer，保守式）：格子方塊到障礙物的精確距離 < 管半徑＋保溫＋最小淨距 才標為佔用
  （剛好等於算自由）；因此「相鄰自由格中心連線」必定通過精確淨距檢查。格子原點在場景範圍最小角，
  節點取格子中心，中心在場景範圍外的格子標 OutsideBounds。格子過大回報 GridTooLarge，不丟例外。
  維修／操作區：策略 Forbid → 標為不可通過，預設膨脹管半徑（ZoneInflation.PipeRadius），
  使佈線結果與規則檢查器的 ServiceZoneIntrusion 一致；改成 None 則區域不膨脹，管半徑 > 半格時管表面可能侵入區域；
  策略 Penalize → 只標 Penalized，供成本函數使用。
- 軸向 A*（Routing/AStarRouter）：狀態 = (格子, 方向, 連續直管格數 run∈[1,N])；起點第一步必須沿起點接口方向，抵達終點必須沿終點接口方向的反向
  （Direction = 接口外向法線 = 管線離開接口時行進的方向）；禁止 180 度回頭；起點格與終點格是端點專用（不可回到起點、
  終點格只能以抵達方向進入一次）。成本是整數定點（×1000）：長度權重 × 每步毫米 + 彎頭權重 × 彎頭 + 區域懲罰 × 進入 Penalized 格。
  啟發函數 = 格數下界 × 每步成本 + 最少彎頭數下界 × 彎頭成本（可採納且一致）：格數下界是從終點對自由格 BFS 的最短格數
  （`DistanceField`，會繞過障礙物；格子數 > 1600 萬或到不了終點的格子退回曼哈頓距離）；彎頭下界 `MinRemainingBends`
  = |必要方向 ∪ {目前方向}| − 1，必要方向 = 各軸與位移同號的方向、抵達方向、以及抵達方向所在軸位移為 0 或反號時的反向（只用於 Axis6）。折線一律取格子中心（保證全為軸向、共線點合併），接口原座標與吸附誤差記錄在 RouteResult.Snap。
  最小直管長度（RouteConstraints，來自規則設定）：N = max(1, ceil(最小直管mm / 格子mm))（向上取整，保守）；
  轉彎只在 run ≥ N 時允許，只約束「兩個彎頭之間」——起點接口段（初始 run = N）與抵達終點的最後一段不受限。
  狀態數 = 格子 × 6 × N，超過 int 範圍回報 GridTooLarge。
  種子只影響「同一狀態有多個等成本前驅」以及「多個等成本終點狀態（抵達時直管格數或事件不同）」時留哪一個（備選方案成本相同）。
  seed ≠ 0 時找到終點後繼續把 f = 最佳成本的狀態全部展開（最佳平台），讓等成本前驅與終點狀態都被比較；seed = 0 找到終點就停。終點格的狀態不往外展開。(格子,方向) 狀態無法禁止自交，
  發生時以 RouteResult.Warnings 的 SelfOverlap 標示。起點與終點在格子層面不連通（`DistanceField` 的起點格為 -1）時不跑 A*，
  直接回傳 NoPathExists（expanded = 0；closestCell = 從起點對自由格洪水填充、到終點曼哈頓最近的格子，`ClosestReachable`，
  忽略方向與最小直管，所以可能比 A* 實際走得到的更近）；其餘無解（方向、最小直管造成的）仍由 A* 展開整個可達區判定。
  找不到路徑回傳 NoPath 與 Failure.Code（StartBlocked／GoalBlocked／
  StartOutOfBounds／GoalOutOfBounds／NoPathExists／SearchLimitExceeded／NotSupported／InvalidInput／GridTooLarge…）。
- 失敗診斷（RoutingConfig.DiagnoseOnFailure）：NoPathExists／StartBlocked／GoalBlocked 時，把條件各自單獨放寬、重跑一次搜尋，
  結果放在 RouteFailure.Diagnosis：MinStraight（最小直管 = 0）、ArrivalDirection（不要求抵達方向，AStarRouter 內以同一個格子重跑）、
  ComponentStraightRun／Handwheel／ComponentBody（只在有元件序列時，同一個格子重跑）、
  Clearance（障礙物淨距 = 0，需重新體素化）、ServiceZones（禁止的維修／操作區改成懲罰，需重新體素化；場景沒有禁止的區域時不列）、OtherLines（只在 RoutePlanner 且前面有成功的管線時：忽略前面已佈的管線，
  有解代表被前面的管線擋住、換順序可能有解）、AllRelaxed（全部放寬，含維修區改懲罰、也不蓋其他管線，用來區分「需要多項一起調整」與
  「幾何上被阻隔」）。需要另一份格子的四項由 `LineRouter.AddRegridDiagnosis` 產生，LineRouter 與 RoutePlanner 共用，
  所以單條管線時兩者結果逐位元相同（`PlannerDiagnosisTests`）；RoutePlanner 的 Clearance 格子仍蓋著前面的管線與元件。本來就已放寬的條件不列出。Summary 只在證據充分時下結論：AllRelaxed 以 NoPathExists 失敗才說「幾何上被阻隔」，
  達到搜尋上限者標示「無法判定」。SearchLimitExceeded 不做診斷。
  注意：保守式體素化可能比精確幾何多擋（例如縫隙差 1 mm），這種假性無解會由 Clearance 放寬後有解顯示出來（s12b）。
- 佈線結果的 JSON（Io/RouteResultJson，讀寫皆有）：欄位順序固定、數字用最短可還原格式、不含任何耗時，
  所以同一輸入兩次佈線的輸出逐位元相同；成本是 ×1000 定點整數。Dashboard 讀的就是這個格式。
  確定性測試涵蓋：每個樣本場景連跑兩次、與執行順序無關、多執行緒平行、golden 檔（samples/results/*.json）。
  有意改變輸出格式或演算法結果時，用 `UPDATE_GOLDEN=1 dotnet test --filter Golden_` 重新產生，**務必檢視 git diff 再提交**。
  `components`：依元件序列放置的元件（格式同場景人工管線的元件：id、type、alongPolyline；沒有元件時為空陣列，舊檔沒有此欄位讀成空）。
  結果可內嵌規則報告：`ruleReport`（選填；LineRouter.RouteAndCheck 或 RouteResult.WithRuleReport 產生，失敗的結果沒有）。
  只檢查這一條管線（含它的元件）對障礙物／維修區／最小直管／元件規則，不含 scene.Pipes（佈線也沒把它們當障礙）。
  規則報告 JSON（Io/RuleReportJson，讀寫皆有）完整保留每筆檢查結果的所有欄位並附 errorCount／warningCount；
  量測值、限值、位置輸出時四捨五入到 1e-6 mm（避免精確公式的 1e-12 雜訊進檔案），輸出解析後再輸出逐位元相同。
  多條管線整體結果的 JSON（Io/PlanJson）：order／failedCount／routeCost／penaltyCost／score／results（依場景順序，內嵌佈線結果）／
  ruleReport（RoutePlanner.AttachRuleReport 產生，含管對管檢查）。讀入時檢查一致性（計數、成本總和、score、order 為排列）。
- 備選方案（LineRouter.RouteAlternatives）：換種子（config 種子 + 1、+ 2…）重跑並依路徑去重；每條成本相同、都合法；
  路徑只有一種時會少於要求的條數。
- 多條管線（Routing/RoutePlanner，預留給 MCTS／遺傳演算法／模擬退火）：依「佈線順序」逐條佈線；每條管線從乾淨的基底格子
  Clone 出來，蓋上前面「成功」的管線（VoxelGrid.StampCapsule，邊距 = 兩管半徑和 + 管間最小淨距；旗標 OtherPipe）
  與它們的元件（`ComponentGeometry.ShapesOf`；本體 StampBox 邊距 = 這條管半徑 + 管間淨距、手輪淨空區 StampBox／StampCylinder 邊距 = 這條管半徑；
  旗標 OtherComponent），並把前面的管線放進這次約束的 `ComponentSite`，再交給 IRouter。兩個手輪淨空區互相重疊不算違規（共用操作空間）。PlanEvaluation.Score = 成功管線成本總和 + 失敗條數 × 失敗懲罰（設定檔 planning.failurePenalty，範例值 1,000,000，
  ×1000 定點）——懲罰要大到「少失敗」永遠優先於「少成本」，太小時失敗一條反而比繞路便宜（有測試示範）。
  順序由 IRouteOrderStrategy.Choose(lineCount, evaluate) 決定（內建：GivenOrder／FixedOrder／ExhaustiveOrder／AnnealingOrder；
  新策略只要實作這個介面，Router 與 Planner 都不用改）。Evaluate 對同一順序有快取；Results[i] 對應 scene.Lines[i]。
  Planner 不是執行緒安全的。第一條佈線的管線不受影響，後面的管線成本只會不減（只多了限制）。
  建構子可帶 `CancellationToken`：每條管線開始佈線前檢查，已取消丟 `OperationCanceledException`（順序策略跟著停）。
- 模擬退火（Routing/AnnealingOrderStrategy，參數 planning.annealing）：從給定順序出發，鄰居 = 交換兩條或把一條移到別的位置；
  變好或相同就接受、變差 Δ 以 exp(−Δ/T) 接受；T 從 initialTemperature 等比降到 finalTemperature（成本單位，比較時 ×1000）；
  呼叫 evaluate 恰好 maxEvaluations 次（含起點），回傳看過 Score 最小的順序。亂數只來自 `DeterministicRandom(planning.annealing.seed)`，
  與 search.seed 無關。s18（5 條）測試要求與窮舉同分；s19（8 條）只要求比給定順序好且可重現。
- 元件序列（LineRequest.ComponentSequence，沿流向）：佈線器把元件放在格子中心、直管段內部（放下後沿原方向前進一步，所以不在起點、
  終點或彎頭頂點）。事件（起點、彎頭、元件、終點）之間的格數需求（`ComponentPlan`，向上取整且至少 1）：起點／彎頭→元件 h+上游、
  元件→元件 h1+h2+max(下游1, 上游2)、元件→終點 h+下游、元件→彎頭 max(h+下游, 最小直管)（保守）、彎頭→彎頭 最小直管；
  h = 本體長度 / 2，上下游 = 直管段倍數 × 外徑。手輪元件只能在水平段、高度合規、淨空區不碰障礙物；
  有尺寸的元件本體（`ComponentGeometry.BodyBox`：長沿管線、寬沿另一水平軸、高沿 Z，垂直管兩個水平方向取 max(寬, 高)）
  不碰障礙物且淨距 ≥ 管到障礙物淨距、不碰禁止的維修區（`ComponentSite`）；多條管線時 Planner 以 `ComponentSite.WithPipes` 帶入前面已佈的管線，
  手輪淨空區不可被它們或它們的元件本體侵入、本體與它們及它們的元件本體保持管間淨距、本體不侵入它們的手輪淨空區（單條佈線不看其他管線）。
  放置偏好（RoutingConfig.ComponentPreferences，以類型為鍵）：nearStart = 元件放下前每走一步加 round(權重 × 格長 × 1000)，
  nearEnd = 放下後每走一步加；非負成本，啟發函數不含它，仍可採納。成本記在 `RouteCost.Placement`（JSON `metrics.cost.placement`）。
  範例值 0.01／mm 遠小於長度權重，只在等長路徑之間挑位置；沒有偏好的元件由種子在等成本位置之間挑。
  逐項偏好：場景 `componentSequence` 的每一項可寫成 `{"type", "prefer": "nearStart"|"nearEnd"|"none"}`（`LineRequest.SequencePreferences`），
  解析一律經 `PlacementPreferences.Resolve`：方向 = 場景逐項指定，否則類型預設；權重 = 類型設定的 weightPerMm，否則 `weights.componentPlacementPerMm`
  （設定檔沒寫為 0）；none 蓋掉類型預設。沒有逐項偏好的序列照舊輸出成字串陣列（舊場景檔不變）。序列裡有型錄沒有的類型或缺少型錄／場景資訊 → InvalidInput。
  狀態 = (格子, 方向, 距上一事件格數, 進度 = 已放數 × 3 + 事件種類)；沒有元件時編碼與以前完全相同。
  結果放在 `RouteResult.Components`（id = 管線 id + `-C` + 序號），`ToPipe`／規則報告會一併檢查。
  失敗診斷在有元件時多三項：ComponentStraightRun（直管段倍數當 0，只留本體長度）、Handwheel（不檢查手輪）、ComponentBody（不檢查本體）；
  Clearance 放寬也把本體淨距降為 0；AllRelaxed 包含全部。
- 規則 ComponentBody（RuleChecker.ComponentBodies）：本體對障礙物用管到障礙物淨距、對其他管線與其他管線的元件本體用管間淨距
  （本體對本體每一對只報一次：只比清單中排在後面的管線）、對禁止的維修區不可重疊；
  其他管線的元件本體侵入手輪淨空區算 HandwheelClearance 的侵入物（沒有新增規則 id，使用者決定）；
  量測值 = 間隙（重疊為 0），違規逐筆輸出、沒有違規時每條管線一筆最緊的通過紀錄；斜的線段與沒有尺寸的元件不檢查。
- 規則 SelfCollision（RuleChecker.SelfCollisions）：同一條管線不相鄰（中間至少隔一段）的兩段，間隙 = 中心線距離 − 2 × 碰撞半徑 < 0 為碰撞
  （貼合可以；同一條管線不要求淨距，使用者決定）；相鄰兩段往回折（夾角 > 90 度）也算，量測值為夾角、單位「度」。
  沒有違規且有不相鄰線段時，每條管線一筆最緊的通過紀錄。佈線器的 SelfOverlap 警告 ⇒ 必有 SelfCollision 違規（`AssertValid` 檢查）。
- 搜尋狀態編碼（Routing/StateLayout）：(格子, 方向, run, 元件序列進度 comp)；沒有元件序列時 comp 恆為 0、ComponentCount = 1。
  方向表（Routing/DirectionSet）：目前只有 Axis6；45 度日後新增方向集合並擴充 BendClass 即可，搜尋主體不用改。
- 形狀重疊（Geometry/ShapeOverlap）的語意：兩形狀各內縮 eps 後做閉集合相交，貼合不算重疊。
- Dashboard（src/PipingRouter.Dashboard）：只有一個頁面（`/`，InteractiveServer、不預先轉譯）。「佈線」= `RoutePlanner` 依選定的順序策略
  （見下方）＋ `AttachRuleReport`，在 `Task.Run` 裡執行；「檢查人工管線」= `RuleChecker.Check(scene, rules)`；
  「開啟既有結果」依檔名結尾判斷種類（`.route.json`／`.plan*.json`／`.rules.json`），場景取結果檔名第一個「.」之前 + `.json`。
  換場景或設定會清掉舊結果。佈線結果的元件（`RouteResult.Components`）與人工管線的元件用同一套顯示，屬於該佈線需求的群組。3D 只標示違規（error 紅、warning 橘），點規則報告的一列會把視角中心移到該位置。
  佈線順序可選「場景給定／窮舉（≤ 7 條）／模擬退火」；做順序搜尋時關掉失敗診斷，選定順序後再用原設定重算一次（失敗的管線才有診斷），
  並顯示實際佈線過的順序數。佈線中有「取消」按鈕（關掉分頁也會取消）；`DashboardService.RunPlan` 把取消轉成 `PlanRun.Cancelled`，
  頁面顯示「已取消（已佈線 N 種順序）」並保留佈線前的畫面，不顯示不完整的結果。Dashboard 不做任何判斷，所有數字都來自 Engine；耗時（Stopwatch）只在 Dashboard 顯示，不進 Engine 或 JSON。
  3D 物件都帶 `Groups`（顯示開關：圖層 `layer:*`、佈線需求 `line:{id}`、人工管線 `pipe:{id}`，任一群組隱藏就隱藏）與 `Info`
  （點選時顯示的文字，由 `ViewBuilder` 組好，JS 只負責顯示）。點選優先度：吸附誤差 ＞ 一般物件 ＞ 區域類（維修區、手輪淨空區）。
  手輪淨空區的位置照 `RuleChecker.Handwheel` 的定義（圓柱沿 Z、以手輪中心為高度中點；方塊以手輪中心為中心）；
  吸附誤差只畫成功的佈線結果（折線端點 = 格子中心，接口原座標來自 `RouteResult.Snap`）。換場景時顯示開關重設。

## 常見任務怎麼改
常做的修改照這裡的步驟走，不用重新調查。每項格式：任務 → 改哪些檔案／函式 → 注意事項 → 怎麼驗證。做完一種新類型的修改，若之後可能重複，就補一條進來。

- **新增假場景** → `samples/scenes/sNN_描述.json`（`isSynthetic: true`，`floorZ` 要在 bounds 內） → `SampleFilesTests` 要求零警告；`DeterminismTests`／`RouteAndCheckTests`／`SeedAndAlternativesTests` 會依檔名自動納入，很重的場景要在這些測試裡用前綴排除或改粗格子（參考 s09、s14 的處理） → 期望值先手算寫在測試註解，再跑 `dotnet test`。
- **新增規則** → `Rules/RuleIds.cs`（常數、`All`、`DefaultSeverity`）、`Rules/RuleChecker.cs`（新方法並在 `Execute` 呼叫，違規與「最緊的通過紀錄」都要輸出）、`config/rules.example.json` 的 `severities` → 剛好等於限值算通過、比較用 `_eps` → 在 `tests/PipingRouter.Tests/Rules/` 補邊界測試（剛好等於、差一點）；若改到 `s15` 的報告，重產 golden 並檢視 diff。
- **新增設定欄位** → 模型（`Rules/RuleConfig.cs` 或 `Routing/RoutingConfig.cs`）、對應的 `Io/*ConfigJson.cs` 的 `Read` 與 `Serialize`、`config/*.example.json` → 選填欄位要有預設值、數值要驗證範圍、範例值標示為範例 → 補「範例檔可讀」「來回一致」「缺省用預設」「超出範圍回報錯誤（含路徑）」的測試。
- **改佈線演算法或成本** → `Routing/AStarRouter.cs` 的 `RouteCore`；同時更新測試的 `RouteTestKit.ReferenceOptimum`（照規格獨立重寫，不要呼叫 A* 的程式） → 保持確定性（不可依賴雜湊表列舉順序、不可用時間） → `AStarOracleTests` 必須一致；改啟發函數要維持可採納且一致（`AStarHeuristicTests` 窮舉檢查一致性）；golden 若變動，用 `UPDATE_GOLDEN=1 dotnet test --filter Golden_` 重產並逐檔確認 diff 合理。
- **改輸出 JSON 格式** → 先問使用者；`Io/*Json.cs` 的 `ToObj`／`Read`（兩邊一起改）→ 新欄位用選填、`schemaVersion` 不變以相容舊檔；欄位順序固定 → 補來回一致與舊檔可讀的測試，重產 golden（`samples/results/` 也是 Dashboard 的範例輸入）。
- **新增失敗診斷的放寬項** → 同一格子可做的放在 `AStarRouter.Diagnose`；要重新體素化的放在 `LineRouter.AddRegridDiagnosis`（LineRouter 與 RoutePlanner 共用） → 名稱要能讓 `RouteDiagnosis.Summarize` 組出句子；本來就已放寬的條件不要列 → 更新 `AStarDiagnosisTests` 的 `Ids(...)` 期望值與本檔的診斷說明。
- **新增順序策略** → 實作 `IRouteOrderStrategy.Choose`（新檔放 `Routing/`） → 隨機性只能來自種子；不要修改 `RoutePlanner` 或 `IRouter` → 仿照 `RoutePlannerTests` 的自訂策略測試，並與 `ExhaustiveOrderStrategy` 比較 Score。
- **改 Dashboard 畫面** → 頁面 `Components/Pages/Home.razor`；3D 要多畫東西時：`Services/ViewModel.cs` 加欄位 → `ViewBuilder.Build` 填值 → `wwwroot/js/viewer.js` 的 `setScene` 繪製（欄位名 camelCase 要一致）→ 判斷邏輯一律放 Engine，Dashboard 只轉換與顯示 → `dotnet build`，再啟動（`dotnet run --project src/PipingRouter.Dashboard --urls http://localhost:5239`）用 Playwright（`--use-gl=swiftshader`）操作 s15、s16、開啟結果檔並截圖檢查、確認瀏覽器主控台沒有錯誤。
- **重產 golden／範例輸出** → `UPDATE_GOLDEN=1 dotnet test --filter Golden_` → golden 是被測程式自己產生的，**一定要人工檢查內容**（數值與手算一致、diff 只有預期的變化）再提交 → 不帶旗標再跑一次 `dotnet test`。

## 架構決策（不要改回去）
這些是已經討論過、刻意選擇的設計。不要因為「看起來可以更好」就改回舊做法；真的認為該推翻，先提出來討論（標【先討論】），不要直接改。每項格式：決策 — 原因 — 不要做什麼。新的架構決定在 commit 時補進來。

- 格子只用來搜尋，最終一律用連續座標的精確公式檢查 — 格子有量化誤差，結果要能被獨立驗證 — 不要用格子結果直接當成合規判斷。
- 保守式體素化（格子「方塊」到障礙物的精確距離、圓角膨脹）— 保證相鄰自由格中心連線必定通過精確淨距檢查 — 不要改成「格心取樣」或把方塊直接外擴。
- 維修區預設 Forbid 並膨脹管半徑（`ZoneInflation.PipeRadius`）— 使用者決定，佈線結果才會與規則檢查器一致 — 不要把預設改回 `None`。
- 折線一律取格子中心，接口原座標只記在 `RouteResult.Snap` — 保證全為軸向（照字面把接口原座標放進折線會產生非軸向段）— 不要把接口原座標塞進 `Polyline`。
- 最小直管長度向上取整成格數，只約束兩個彎頭之間 — 使用者確認；向上取整保證檢查器必然通過 — 不要約束起點接口段與最後一段，也不要改成四捨五入。
- 接口 `direction` = 接口外向法線（管線離開接口時行進的方向）— 起訖兩端用同一種語意 — 不要把終點的方向解讀成「抵達方向」。
- 成本用整數定點（×1000，`CostUnits.Scale`）— 平手判斷與確定性 — 不要用 double 比較或累加成本。
- 錯誤以結果回傳（`LoadResult`、`RouteFailure`），不丟例外 — 使用者要求「無解要有原因、不可當機」— 例外只用於程式員誤用（例如無效的佈線順序、窮舉策略超過上限）
  與使用者取消（`RoutePlanner` 的 `CancellationToken` → `OperationCanceledException`；取消不是無解，不混進佈線結果）。
- 取消只在 `RoutePlanner` 每條管線開始前檢查，不進 A* 迴圈、不改 `IRouter` — 使用者決定 — 不要為取消改 `IRouter` 簽名；被取消的順序不進快取。
- 種子只決定「同一狀態有多個等成本前驅時留哪一個」與「等成本終點狀態選哪個」— 這樣備選方案保證等成本；在優先佇列鍵裡加雜湊試過無效（f 值本來就不同）— 不要改回在排序鍵裡加雜湊。
- 啟發函數用 BFS 距離場 + 彎頭下界；seed ≠ 0 時展開完整個最佳平台 — 使用者決定：曼哈頓 + 彎頭下界只讓 s03 少 2%，BFS 讓 s14 從 190 萬降到 1.3 萬；
  但啟發函數越準，A* 越會沿一側直衝終點、看不到另一側的等成本前驅，種子就選不到備選（s13 測試會失敗）— 不要拿掉最佳平台展開，
  也不要只用「找到終點就停」去配合更準的啟發函數。
- 失敗診斷每項單獨放寬，另有 `AllRelaxed`；只在證據充分時下結論 — 避免誤導 — 不要在 `AllRelaxed` 達到搜尋上限時宣稱「幾何上被阻隔」。
- 多條管線：每條從乾淨的基底格子 Clone 後蓋上已成功的管線；Score 含大的失敗懲罰 — 順序評估之間不能互相污染、「少失敗」優先 — 不要直接在快取的基底格子上蓋章。
- JSON 由 `JsonObj`／`JsonOut` 手寫讀寫，不用 `JsonSerializer` 序列化模型 — 錯誤要帶路徑一次回報、輸出要逐位元確定 — 不要改成反射式序列化。
- golden 檔放在 `samples/results/`，同時是 Dashboard 的範例輸入 — 避免兩份幾乎一樣的檔案各自漂移 — 不要另外再建一個 golden 資料夾。
- 規則報告 JSON 的數值四捨五入到 1e-6 mm — 報告給人看，不讓 1e-12 的數值雜訊進檔案 — 不要在 `RuleChecker` 本身做四捨五入（判斷要用原值）。
- Three.js 以固定版本檔案放在 `wwwroot/lib/three/`、用 import map 載入 — 使用者決定：不引入 npm／LibMan 等建置工具、離線可用 — 不要改成 CDN 或 npm；升級時整批替換檔案並更新本檔版本號。
- Dashboard 第一版不寫自動化測試，改用建置 + Playwright 截圖人工檢查 — 使用者決定（Tests 只參考 Engine、不加 bUnit）— 要加測試先討論另開測試專案。
- 已佈管線經 `RouteConstraints.Site`（`ComponentSite.WithPipes`）傳給佈線器，不改 `IRouter` 介面；前面管線的元件用新旗標 `CellFlags.OtherComponent` 蓋進格子
  — 使用者決定：介面不動、失敗訊息分得出是被元件擋住 — 不要為此改 `IRouter.Route` 的簽名，也不要改用 OtherPipe 旗標。
- 順序搜尋先做模擬退火，種子獨立（planning.annealing.seed），PlanJson 不記錄策略與評估次數 — 使用者決定 — 不要共用 search.seed，也不要把策略資訊塞進 PlanJson 而不先討論。
- 搜尋狀態一律經 `StateLayout` 編碼、方向一律經 `DirectionSet` — 元件序列與 45 度只需擴充這兩處 — 不要在 `AStarRouter` 寫死方向數或狀態公式。
- 元件放置是「放下並沿原方向前進一步」的轉移，元件→彎頭用 max(h+下游, 最小直管) — 使用者決定（保守）：精確計算要多一個「距上一個彎頭」的計數，狀態數再乘十幾倍 —
  不要改成精確版本而不先討論；也不要讓元件放在彎頭頂點或端點。
- 逐項放置偏好只在場景指定方向，權重留在佈線設定 — 使用者決定：成本權重集中在佈線設定，場景只描述配置意圖 — 不要在場景加 weightPerMm。
- 元件本體一律經 `ComponentGeometry`，淨距沿用管線的兩個淨距（不另設欄位）— 使用者決定 — 不要在別處重寫本體方塊的公式。
- 手輪位置／淨空區一律經 `HandwheelGeometry` — 佈線器判斷可放與檢查器判斷合規必須一致 — 不要在別處重寫公式。
- 測試的參考解（`ReferenceOptimum`）照規格獨立實作 — 才能抓到 A* 的錯 — 不要讓它呼叫 `AStarRouter` 的程式碼。

## 設計規範
寫新程式時要遵守、但不容易從現有程式碼一眼看出的慣例。

- 確定性：Engine 內不用 `System.Random`、時間或 GUID；需要「隨機」時用由種子決定的雜湊（`AStarRouter.Tie` 的 splitmix64）或 `DeterministicRandom`。輸出的集合要有固定順序（`SortedDictionary`、`OrderBy(..., StringComparer.Ordinal)`），不要依賴 `Dictionary` 的列舉順序。
- 字串比較一律 `StringComparison.Ordinal`／`StringComparer.Ordinal`（`InvariantGlobalization` 已開啟），數字輸出一律 `CultureInfo.InvariantCulture`。
- 浮點比較：與限值比較時用設定檔的 `EpsilonMm`（剛好等於算通過）；把 mm 換成格數時用 `Math.Ceiling(x - 1e-9)` 之類的寫法擋掉浮點誤差（`0.3 / 0.1 = 3.0000000000000004`）。
- 使用者看得到的訊息、程式註解用繁體中文；識別字、檔名、commit 訊息用英文。
- 新的讀入檔案格式要：未知欄位回報 warning、錯誤帶 JSON 路徑、一次回報所有問題、沒有 error 才有 `Value`。
- 測試：期望值盡量手算並把算式寫在註解；幾何公式要有相交、不相交、剛好相切；改完重要邏輯可以做「變異檢查」（暫時改壞程式、確認測試變紅、再還原）。
- `TreatWarningsAsErrors` 開著：xUnit analyzers 會擋 `Assert.Equal(實際, 常數)` 的參數順序；做變異檢查時避免寫出「不可達程式碼」或「自己比自己」（會變成編譯錯誤而不是測試失敗）。
- 測試找 repo 內檔案一律用 `RepoPaths.Combine(...)`（從輸出目錄往上找 sln），不要用相對路徑。

## 容易踩的雷
看起來像錯誤或可以簡化，但其實是刻意的寫法，或改了會壞掉其他地方的地方。修改相關檔案前先看這節。每項格式：位置 — 現象 — 為什麼不能動／該怎麼處理。

- `Voxelizer.Mark`、`VoxelGrid.StampCapsule` 的 `< margin` — 看起來該用 `<=` — 「剛好等於淨距算通過」，改成 `<=` 會讓 `s11`（縫隙剛好在下限）變無解。
- `Voxelizer.Build` 的 `Math.Max(..., eps)` 邊距 — 看起來多餘 — 邊距為 0 時 `distance < 0` 永遠不成立，會變成什麼都不擋。
- `AStarRouter.RouteCore` 的「起點格不可再進入、終點格只能以抵達方向進入」— 看起來多餘 — 拿掉會出現穿過終點再回頭的自交路徑。
- `AStarRouter.RouteCore` 的「禁止 180 度回頭」與彈出時再檢查抵達方向 — 變異檢查顯示拿掉不影響結果（等價變異）— 是防禦性寫法，不要刪。
- `AStarRouter.RouteCore` 的 `if (seed == 0) break;` 與「終點格 continue」— 看起來可以直接 break — seed ≠ 0 要繼續展開最佳平台；
  終點格不往外展開才不會產生穿過終點的路徑。拿掉會讓 `SeedAndAlternativesTests` 失敗（變異檢查確認過）。
- `AStarRouter.RouteCore` 的「不連通直接判定」仍回傳 `NoPathExists`（不是新代碼）— 使用者決定：`RouteDiagnosis.Summarize`、Dashboard 與文件都依賴這個代碼；
  只有格子數 ≤ 1600 萬（有距離場）時才會走這條路，否則照舊展開。
- `MinRemainingBends` 的 `- 1` 與規則 (3)（抵達方向的反向）— 改大一點就不可採納（`AStarOracleTests` 會抓到），改小只是變慢；
  45 度方向集合必須重新推導，目前以 `ReferenceEquals(dset, DirectionSet.Axis6)` 擋住。
- `RouteConstraints.MinStraightCells`、`Voxelizer.Dim` 的 `- 1e-9` — 看起來像魔術數字 — 擋浮點誤差，拿掉會讓 0.3／0.1 變成 4 格。
- `RuleReportJson` 的四捨五入 — 記憶體中的 `RuleCheckResult` 沒有四捨五入 — 比較序列化前後的數值要用容差；不要把四捨五入搬進 `RuleChecker`。
- `RouteResultJson`／`PlanJson`／`RuleReportJson` 的欄位順序與明確的 `null` — 看起來可以省略 — golden 檔逐位元比對，Dashboard 也依賴固定的形狀；改了要重產 golden 並先問使用者。
- `s18`／`s19` 是用程式產生後匯出的場景（接口間隔 400 mm、z = 350、中央一台設備）— 看起來很隨機 — 測試依賴「給定順序失敗 2／5 條、最佳順序 0 條」，改了要重新確認。
- `AnnealingOrderStrategyTests` 的陷阱地形與高溫隨機漫步測試 — 看起來很刻意 — 是為了抓「不接受變差」與「回傳最後而非最佳」這兩種錯（變異檢查確認過，平順地形抓不到）。
- `s20` 的數字（A 管 z = 1050、B 管 x = 250、z = 1350）— 看起來隨意 — B 剛好穿過 A 手閥的淨空區，又剛好不受 A 的管與閥本體影響
  （格子方塊到 A 中心線 250 ≥ 200、到閥本體頂 150 = 邊距），兩個方向的手算期望值都依賴它。
- `s17` 最後一個手閥是 `{ "type": "handValve", "prefer": "nearEnd" }` — 看起來和其他項格式不一致 — 是逐項偏好的示範，測試依賴它在 4300 mm。
- `BendRuleTests.FoldBack180Degrees_CountsAsBend` 只看彎頭規則 — 那條人工管線往回折、本來就會被 SelfCollision 判碰撞 — 不要改回 `Assert.Empty(report.Violations)`。
- `samples/scenes/` 的數字（例如 `s08b` 的 Y 方向只有 4 格寬、`s11` 的縫隙剛好 400、`s13` 的塔槽軸心在 y=2050）— 看起來很隨意 — 都是為了讓測試的手算期望值成立，改了會讓多個測試失敗。
- `SampleFilesTests` — 每個場景檔必須「零警告」— 新場景的 `floorZ` 要在 bounds 的 Z 區間內、形狀不可超出 bounds。
- `DeterminismTests`、`RouteAndCheckTests`、`SeedAndAlternativesTests` 依檔名前綴排除 `s09`／`s15`、`s14` 改用 200 mm 格子 — 是為了控制測試時間 — 新增很重的場景時照同樣方式處理。
- `RoutePlanner.RouteOne` 的 `built.Grid.Clone()` — 看起來可以省掉 — 不 Clone 會把蓋章留在快取的基底格子上，污染之後的順序評估。
- `PlanEvaluation.Results[i]` 對應 `scene.Lines[i]`，不是佈線順序 — 讀 `Order` 才知道佈線順序。
- `ViewModel.cs` 的屬性名稱 — 看起來只是 C# 記錄 — JS interop 序列化成 camelCase，`viewer.js` 直接讀這些名稱；改名要兩邊一起改，否則 3D 靜默少畫東西。
- `viewer.js` 吸附誤差的 `depthTest: false` 與 `line.raycast = () => {}` — 看起來奇怪 — 格子中心就是管端、會被管子包住，所以畫在最上層；
  虛線從接口出發，若可點選會搶走接口的點選。
- `App.razor` 的 import map — 看起來可以刪 — `OrbitControls.js` 以 `import ... from 'three'` 匯入，沒有 import map 會載入失敗。
- `Home.razor` 的 `prerender: false` — 預先轉譯會讓頁面初始化跑兩次（讀檔兩次），且 JS 檢視器只能在互動模式建立。
- `DataCatalog` 只接受清單裡出現過的檔名 — 看起來繞了一圈 — 防止下拉選單送來 `../` 之類的名稱讀到資料夾外的檔案。
- `EngineAssembly.cs` 的 `InternalsVisibleTo("PipingRouter.Tests")` — 測試直接測 internal 的 `StateLayout` — 不要刪；它只是組件屬性，不違反「Engine 沒有專案參考」。

## 驗證（改完必跑，通過才算完成）
    dotnet build
    dotnet test
新增或修改幾何公式、佈線邏輯時，必須同步補測試（含相交、不相交、相切）。

## 環境備註
雲端容器需先 `apt-get update && apt-get install -y dotnet-sdk-8.0`（容器回收後要重裝）。
啟動 Dashboard：`dotnet run --project src/PipingRouter.Dashboard`（launchSettings 的 http 設定，http://localhost:5239）；
Visual Studio 把 `PipingRouter.Dashboard` 設為啟動專案後按 ▶。Engine 是類別庫，不能直接啟動。

## 範圍
- 第一階段（已完成）：幾何、場景／設定 JSON、精確規則檢查、保守式體素化、單條管線軸向 A*（彎頭成本、最小直管、失敗診斷、確定性與種子）、
  結果／規則報告／整體計畫 JSON、多條管線順序評估介面。
- 第二階段（已完成）：Dashboard（選檔、佈線與取消、順序策略、結果與規則報告、3D 檢視與點選、顯示開關）、BFS 距離場啟發函數、
  元件序列佈線（直管段、手輪、本體、放置偏好含逐項指定）、多條管線互相避開（含元件）、模擬退火順序搜尋、
  自交／元件本體／元件對元件規則、完整的失敗診斷（含維修區、已佈的其他管線）。
- 尚未實作（架構已預留）：45 度彎頭（DirectionSet）、遺傳演算法／MCTS 順序策略、Dashboard 自動化測試。具體見 `docs/TODO.md`。

## 使用者的工作習慣
- 回覆用繁體中文；commit 訊息用英文。
- 訊息常分「待處理事項」（直接改）與「待討論事項」（只分析、給建議，不改程式）。
- 改輸出格式（`Io/` 下的結果／規則報告／整體計畫 JSON 欄位，以及 `samples/results/` 的 golden）、引入建置工具或新套件、改架構前先問。
- 習慣先看規劃再動手：較大的工作先寫規劃與需要確認的設計問題，使用者同意（常回「照你的建議」）後才實作；設計問題要給出建議選項。

## Git 規則
- 在 session 指定的開發分支上開發（目前是 `claude/magical-lamport-1nahxu`）。它的 PR 合併後，新工作先從最新 `main` 重開。
- 使用者說「合併到 main」時：GitHub MCP 工具已停用，改用 `gh api` REST 建立 PR（`POST repos/{owner}/{repo}/pulls`）再 merge
  （`PUT .../pulls/{n}/merge`，帶 `sha` = 完整 40 字元 head SHA）；`gh pr` 等指令走 GraphQL，在這個環境不能用。
  合併後把開發分支快轉到最新 `main` 再推上去（只含已合併的歷史）。
- 每完成一個獨立的修改就 commit。commit 訊息第一行簡述改了什麼，需要時空一行補充原因。
- 需要了解過去的修改時，用 `git log` 查詢。

## TODO 維護規則（`docs/TODO.md`）
- 每次 commit 時一併更新：做完的刪掉、新發現的加進去、不適用的刪掉或改寫。
- 只記目前狀態，不寫完成紀錄或歷史（歷史看 `git log`）；每項一行為主，保持精簡。
- 使用者說「做待辦 N」時以這份檔案的編號為準；整理時可重新編號。

## Commit 後的回報規則
每次 commit 並 push 後，回覆必須包含以下三段，內容要和 `docs/TODO.md` 一致：
1. **已改善項目／問題**：這次 commit 完成了什麼。
2. **尚待改善項目／問題、已知問題**：還沒做完的、發現但未處理的問題、已知限制。
3. **建議改善方向或功能**：之後可以考慮的改進或新功能。
