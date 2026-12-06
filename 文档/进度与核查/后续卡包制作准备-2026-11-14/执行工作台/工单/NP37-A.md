# NP37-A｜持续授予的落点必须能是"结附的地区"

> 立项依据：H01 判读 `判读/TK首组-基础模板7张.md` §TK002、`判读/CQ首组-常规组合5张.md` §缺口；对照 `原语优先施工总表.md:66`（NP37 条件关键词／光环／缩放与撤销）。
> 阶段：**A1 能力核对完成 → 待实施（A2）**。本工单只写契约与验收设计，未改代码。

## 1. 真实原句与消费者

| 卡号 | 原句 | 需要的语义 |
|---|---|---|
| TK002 黄昏界域 | 结附于目标地区 持续：受此结附的地区额外具有**黄昏和异界**类别。 | 持续把 `SubCategory` 授予**宿主地区实例**，离场撤销 |
| XG040 海啸 | 持续：受此结附的地区额外具有**水域**类别。 | 同上（单值） |
| JC035 / JC064 / JZ040 / JZ072 / WM074 / BQ091—BQ094 | 同句式（"受此结附的地区额外具有 X 类别"） | 同上 |

代表消费者＝**TK002**（双值）；影响面为上述全部同句式卡，**不是**只有 TK002。

## 2. 现状证据

| 环节 | 结论 | 证据 |
|---|---|---|
| 读取侧 | **已支持**实例级地区子类别 | `Script/Manager/AreaManager.cs:113-134`（`:126-129` 先认 `inst.HasSubCategory`，注释直接点名 TK002；2026-11-08 MSLC05 起） |
| 前提侧 | `PrereqKind.AreaHasSubCategory` 复用同一实现 ⇒ 授予后自动可见 | `Script/Data/Effects/EffectData.cs:1284-1292`、`EffectEngine.cs` 的 `EvaluatePrereq` |
| 写入侧 | **缺**：`GrantToHost` 只解析 `card.AttachedTo` | `Script/Manager/EffectEngine.cs:14630-14700`，`:14697-14698` `if (e?.GrantToHost != true) return card; return card?.AttachedTo;` |
| 结附落点 | 结附于地区的附属 `AttachedTo == null`、`ZoneDetailId` ＝地区 UID | `Script/Manager/ZoneManager.cs:817-846`（`:831-833`） |
| 生产执行体 | 三处 `Grant("SubCategory")` **全部**作用于卡，无一处作用于地区 | `EffectEngine.cs:4859`、`:5030`、`:12647` |
| 实例 API | `CardInstance.Grant("SubCategory", 名, n)` 与撤销分支均存在 | `Script/Game/Entities/CardInstance.cs`（`case "SubCategory"` 授予/撤销） |
| 测试侧机制可跑 | 用 `areaInst.Grant("SubCategory",…)` 可直接让查询命中 | `Script/Tests/CouncilLcBatch2Tests.cs:308`、`:175`；`JzWmRemainingATests.cs:28` |

**结论**：不是"消费者漏接"，是**落点解析缺一条分支**（`ResolveGrantTarget` 无法从"结附地区的附属"走到地区实例）。

## 3. 契约（实施要求）

| 项 | 规定 |
|---|---|
| 输入 | `EffectData.GrantToHost = true`，来源卡 `CurrentZone == AttachedZone`，`AttachedTo == null`，`ZoneDetailId` 非空 |
| 解析顺序 | ①`GrantToHost != true` ⇒ 自身；②`AttachedTo != null` ⇒ 宿主卡（**既有行为逐字不变**）；③`AttachedTo == null` 且 `ZoneDetailId` 命中地区 ⇒ `AreaManagerRef.GetAreaInstance(ZoneDetailId)`；④以上都不成立 ⇒ 返回 null（**保持"无宿主不授予 + 打警告"的 fail-closed**） |
| 默认值 | 不新增导出字段、不改 `GrantToHost` 语义；不得引入"自动猜宿主" |
| 非法值 | `ZoneDetailId` 为空／不是已注册地区 ⇒ 视为无宿主（放弃授予并留日志），**禁止**回落到"任意第一个地区" |
| 撤销 | 沿用 `ContinuousGrantRecord.TargetUid` 精确还原（`:14700` 起）；地区实例有 UID ⇒ 无需改撤销路径，**但必须验**：附属离场/被封印/地区被毁三条路径都要撤干净 |
| 授予种类 | 首期只放 `SubCategory`（本工单向导需求）；`Icon/Keyword/Attribute` 落到地区不在需求内，**不得顺手放宽**（地区无孔位语义，放开会误授） |
| 身份/同步 | 地区类别变化**不触发 `BumpVersion`**（`TargetValidity.cs:32-36` 既有口径），本工单不改；快照无需新增字段（实例 `CurrentSubCategories` 已在卡实例投影内，**实施时要核实**） |
| 失败语义 | 授予失败＝该段效果不成立并打日志；**不得** `MarkActionIneffective`（持续效果不是动作） |

## 4. 验收（A3）

| 档位 | 内容 |
|---|---|
| 原语用例（隔离） | ①地区附属 + `GrantToHost:SubCategory("黄昏")` ⇒ `AreaHasSubCategory(area,"黄昏")==true`；②离场后 `false`；③地区被毁灭/附属被封印后 `false`；④非结附于地区的常规"结附角色"宿主路径**保持不变**（回归）；⑤`AttachedTo==null` 且 `ZoneDetailId` 空 ⇒ 不授予且不崩溃 |
| 真实卡驱动 | TK002 真模板：结附→查询命中→离场→查询回落模板值（`DQ001` 之类原值不被污染） |
| 负例 | 把 `②` 分支改成"总是返回 `AttachedTo`"（即现状）⇒ 前三条必须红；把 `④` 改成"猜第一个地区"⇒ 必须红 |
| 档位选择 | 共享层改动（`EffectEngine.ResolveGrantTarget`）⇒ 按《测试规范》§十至少 `--tier=fast` + 受影响套件（`ContinuousRegistryTests`/`P3AuraFilterTests`/`JzWmLifecyclePrimitiveTests`/`LcCardBatch*`），收口跑分片，交付跑全量 |
| 人工证据 | GUI 未做 ⇒ 记"未验证"，不得写通过 |

## 5. 影响面与风险

- 改的是**共享落点解析**函数，所有 `GrantToHost=true` 的卡都会经过 ⇒ 回归面＝全部"受此结附的角色获得 X"类卡（JC019/JC093/JZ072 等）。
- 风险点：`AttachedTo==null` 也可能出现在**异常/中间态**（正在移动的附属）⇒ 必须确认 `CurrentZone==AttachedZone` 才走地区分支。
- 反向验证纪律：改完必须做"去掉修复即红"，并在工单回执里写清**摘掉哪一处**才红（`制作指南/README.md` 测试铁律）。

## 6. 回执（实施后填）

```text
实施文件：
用例与套件：
验证命令／run-id／退出码／套件-用例基数：
负例实测（哪一处摘掉⇒哪几条红）：
旧消费者回归结论：
待复验池：
放行的消费者能力：TK002-2、XG040 持续句、其它同句式卡（需逐卡核对是否同构）
```

## 7. 回执（2026-11-15 实施完成）

```text
实施文件：
  Script/Manager/EffectEngine.cs
   · ResolveGrantTarget 增"结附的地区"分支（GrantToHost && AttachedTo==null && CurrentZone==AttachedZone
     && ZoneDetailId 命中已注册地区 ⇒ 地区实例）；仍是 fail-closed：查不到地区 ⇒ 不授予 + 日志
   · 新增 DeclaresAreaHost(card)：以**数据声明**（PlayerTemplate.TargetRules 含 TargetKind.Area）作为
     "结附地区"的判据 —— 见下方"旧消费者回归"里那 16 条红的根因
   · 新增 ResolveContinuousTarget(uid, source)：写入/撤销共用落点解析（先卡实例、再地区实例、最后回落自身）
   · RevokeContinuousRecord 改走 ResolveContinuousTarget（否则地区 UID 查不到会回落到来源卡 ⇒ 类别残留）
   · UnregisterPersistent 的光环还原改为**前缀匹配**（AuraKeyByEffect 的 `UID::EffectId` 键原来撤不掉）
用例与套件：Script/Tests/TkCqFirstBatchTests.cs → TestNp37A_授予落在结附的地区（已注册进 TestsRunner）
负例实测：把地区分支改成 `if (false)` ⇒ 「【NP37-A】授予落到地区实例：黄昏」红（2026-11-15 实测，同批共摘 4 处）
旧消费者回归（重要）：
  首版只判 `AttachedTo == null` ⇒ 全量红 16 例，全是"受此结附的**角色**获得X"：
  XQ014 / XQ047 / LC025 / JZ057 / JZ076 / JC028 / JC089 等。根因＝结附角色在"已进附属子区、双向引用
  还没绑上"的中间态里也满足 AttachedTo==null，而 ZoneDetailId 恰是宿主所在地区 ⇒ 授予被发给地区。
  改为 `DeclaresAreaHost` 后全套复绿（XQCardBatchC1 8/8、LCCardBatchB 14/14、JZCardBatchD 4/4 单跑通过）。
放行的消费者能力：TK002-2（TK002 黄昏界域）、以及"结附地区 + 授予地区子类别"的同句式卡
待复验：XG040 等 8+ 张同句式卡**未逐卡核对**是否同构（是否都用了 GrantToHost + SubCategory），留给单卡阶段
边界核查（2026-11-15 补）：`DeclaresAreaHost` 以 `TargetRule.Make(TargetKind.Area)` 为判据，唯一的残留风险是
  "同一个附属的 TargetRules 同时声明 Area 与 Character"（那样结附角色时仍会被判成地区宿主）。全仓扫描
  `Cards/Effects/` 后确认**当前不存在这种双声明**（Area 37 处、Character 33 处，无文件两者并存；
  `TargetSpec{Kind=Character}` 属"效果目标"不是"结附目标"，不参与本判据）。
  ⇒ 将来若出现 Area+Character 双声明的附属，需要把判据从"模板声明"升级为"本次结附实际选中的目标种类"。
```

> 教训（已写进代码注释）：判"结附地区"不要用时序字段（AttachedTo/CurrentZone），要用**数据声明**。
