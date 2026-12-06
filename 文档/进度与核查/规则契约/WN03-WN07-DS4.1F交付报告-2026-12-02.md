# WN03—WN07 · DS4.1F 交付报告（2026-12-02）

依据 `WM第二轮交付复核与剩余分工-2026-12-01.md`（基线 `10292939`，任务头 `4b06e2b1`，本批起点 `0a89adea`）推进 DS4.1F 负责的五条。
制作前已按约定先读《卡文落地十问》与《测试规范》，下列所有断言口径均取自这两份，不取自现有代码。

## 一、结论总表

| 工单 | 状态 | 关键产出 |
| --- | --- | --- |
| WN03 · WM084 对局重连 | **完成**（含一处共享消费者修复） | 新套件 `Wm084ReconnectTests` 2 例；`MoveToZone` 「你的资产区」落点缺陷已修 |
| WN04 · WM012 屏障到期 | 完成（上一批） | `logs/wn04-b.json` 50 通过 |
| WN05 · WM085／086 UI 与资产预检 | 完成（上一批） | `logs/wn05-d.json` 29 ＋ `logs/wn05-e.json` 30 |
| WN06 · WM040／051 断言补齐 | 完成（上一批） | `logs/wn06-d.json` 49 |
| WN07 · WM 卡文清账及门禁证据 | **结构轴完成，证据轴待合并** | WM060 台账更正；11 个新场景写入承诺；补 1 条缺失场景；导出／`check`／`admit` 复跑 |

## 二、WN03 · WM084 真对局重连

### 2.1 用例与覆盖点

新套件 `Script/Tests/Wm084ReconnectTests.cs`（注册进 `TestsRunner`），两条用例共用同一套真实装配
（`GodotWebSocketTransport` ＋ `ServerHost` ＋ `LobbyServer` ＋ `ServerMatchFactory` ＋ 两条真实 `ClientSession`），
建房 → 入座 → 交卡组 → 准备 → `StartMatch` 全走生产链路；WM084 从客户端上行**正式打出意图**，不是直调服务端。

| 场景 | 覆盖 |
| --- | --- |
| `SCN-WM084-EACH-PLAYER-RECONNECT-SEAT2` | 第一席答完后，轮到第二席作答时第二席断线 |
| `SCN-WM084-EACH-PLAYER-RECONNECT-SEAT1` | 第一席**自己**作答时断线（对照：此刻两席都没执行任何一项 ⇒ 还要证明"回滚为零"） |

四条断线不变量逐条落地：挂起不代选（`PendingCount(seat)==1`／不按取消收尾）、窗口不推进
（另一席 `PendingCount==0`）、结算上下文与原子锁保持（`HasPendingSettlement`／`CurrentSettlement` 同一实例／`IsAtomicLocked`）、
场上资源不动（角色仍在争夺区、未被替玩家横置）。重连走房间入口（同名新会话 `JoinRoom` ⇒ `ReconnectToSeat`），
断言同一 `RequestId`、候选逐项相同、重试回包只判 `stale`、整条结算收尾恰好一次。

两处口径值得记下来，都是首版红出来的：

- **"第一席／第二席"＝询问顺序，不是座位号**。`RunEachPlayerItemsAsync` 按 `ResolvePlayerSide` 顺序逐座位问，
  顺序随先手变化（本局日志 `先手玩家设置为玩家2`）⇒ 由"哪条会话先收到请求"判定。
- **堆叠断言的基准点**。结算一开始 `StackManager.Entries` 就把顶部弹出了（日志 `[Stack] 结算顶部`），
  玩家看到的"还压在堆叠里"是快照 `Stack`。所以断言改成"挂起期间 `Entries` 不再变动 ＋ 同一个 `CurrentSettlement` ＋
  仍 `HasPendingSettlement`"，这才是 R37 说的**不清栈**（不是丢弃结算）。

### 2.2 发现并修复的真实缺陷（共享消费者）

重连用例跑到"第二席那一项执行"时红了：**P2 的角色被搬进了 P1 的资产区**。
日志 `[EffectEngine] MoveToZone：称职的保镖 → 资产区（玩家1）`，与卡文「将一个**本方**角色横置并置于**本方**资产区」不符。

根因：`RunEachPlayerItemsAsync` 逐座位执行时把 `_currentSourceControllerAtTrigger` 设成**被询问者**，
这是引擎里"结算期控制者覆盖"的正式通道；但 `MoveToZone` 的落点只读 `SubjectEffectiveController(source)`（来源卡＝施放者的控制者），
完全读不到这层覆盖。同一批三项里只有第二项出错，正是因为第三项「移除**本方**势力标志」走 `Curb → EffectController`，那条路读得到覆盖。

修复：新增唯一入口 `EffectEngine.ZoneDestinationController(subject)`——结算期控制者优先，否则回落
`SubjectEffectiveController`（控制者 → 拥有者），`MoveToZone` 的资产区／计分区／混乱落点共用它。
无覆盖时与旧行为逐字相同，故不改变任何既有调用方。

### 2.3 证据

- `logs/wn03-g.json`：`Wm084ReconnectTests` 2 例全过、exit 0、无引擎错误。
- `logs/wn03-h.json`：同批 46 套件／608 通过／0 失败／0 引擎错误／exit 0（含 `WMCardBatch`、`JzWm`、`SecretDuel`、
  `ChoiceWindowContracts`、`GuiInputSmoke`、`EffectLedgerAudit` 等），用于确认落点修复无回归。

## 三、WN07 · WM 卡文清账及门禁证据

### 3.1 WM060 台账更正

`.tres` 里第三条卡文**早已补全**：`触发：每当一个其他本方罪犯进场时，抓一张牌，然后弃一张牌，遏制2。`
台账仍把它记成"数据被截断 ⇒ ⬜未开始"，效果脚本头注释也还写着"卡文在数据里被截断"——两处都是过期状态。

- `文档/进度与核查/效果台账/玩家卡-WM.md`：WM060-3 改为 🟡已接线，写清真实落地（`EnterTriggerOther`＋`EventCardRelation="本方"`
  ＋`EventCardFilter="类别:角色;子类别:罪犯"`＋`EventCardExcludeSelf`；`Draw{1}`→`Discard{1,自己,自选}`→`Curb{2,对手}`，后两步 `ThenDependent`）
  与两条实卡场景 `SCN-WM060-OTHER-CRIMINAL-ENTER`／`SCN-WM060-SELF-ENTER-EXCLUDED`。
- `Cards/Effects/PlayerCards/WM/WM060_duoqingdaliya.cs`：头注释按当前卡文重写，去掉"截断"表述。

### 3.2 能力承诺：11 个新场景

`规则/卡片验收承诺.json` 里这六张卡原本只有"接线／边界"场景，本轮把它们**行为断言**绑定进人工承诺，并补写语义声明：

| 卡 | 节点 | 新增场景 |
| --- | --- | --- |
| WM012 | `WM012_2_EnterGrantBarrier` | `SCN-WM012-ENTER-GRANT-BARRIER-UNTIL-EOT`、`SCN-WM012-BARRIER-EXPIRES-END-OF-TURN` |
| WM040 | `WM040_3_EnterRemoveExposedThenCurb` | `SCN-WM040-ENTER-REMOVE-ALL-COUNCIL-EXPOSED` |
| WM051 | `WM051_2_SealAtMostSecretPlusOne` | `SCN-WM051-SEAL-COST-AT-MOST-SECRET-PLUS-ONE` |
| WM055 | `WM055_2_SealResolvedSorcery` | `SCN-WM055-ONLY-FROM-HAND`、`…-STORAGE-ENTERED-AFTER-STACK`、`…-STORAGE-LEFT-DURING-RESPONSE`、`…-STORAGE-REENTERED-DURING-RESPONSE` |
| WM084 | `WM084_1_EachPlayerPickOneOrMore` | `SCN-WM084-EACH-PLAYER-RECONNECT-SEAT1`、`…-SEAT2` |
| WM086 | `WM086_1_PlayFromAssetIfPsychic` | `SCN-WM086-ASSET-RESOURCE-SHORT` |
| WM086 | `WM086_2_ReturnEquipmentFromGraveyard` | `SCN-WM086-SINGLE-HOST-AUTO-ATTACH` |

其中 WM086 的两条按实际行为分派：`SINGLE-HOST-AUTO-ATTACH`（结附宿主唯一时直接结附）属于**从墓地取回装备**那一段，
不属于"从资产区打出"那一段；首版挂错节点，已按用例正文（取回装备 → 结附到唯一合法宿主）改回。

### 3.3 补一条原本只存在于承诺里的场景

`admit` 里唯一的 WM 阻断项是 `BindingMissing:SCN-WM067-BLANK-SECRET-BOX-SUPPRESSES-SHOWN-AFTER-EFFECT`：
承诺要求它，但没有任何用例声明过它（`unboundReferencedScenarios` 里躺着同一条）。

新增 `SecretDuelAfterEffectTests.TestWM067_隐秘框空白时展示牌的隐秘段后效不收集`，正反两例同批：
未横置 WM067（**双方卡牌上的隐秘能力框视作空白**）时，展示 WM061 后**不开**排序窗、本方牌库一张都没被磨；
把同一张 WM067 横置后，排序窗里恰好是 WM061 那一条、答「执行」后恰好磨一张。
只验一侧过不了——门禁写成"永远收集"或"永远不收集"，另一侧立刻红。

判别力说明：判据只数"我方牌库顶那几张探针"。对抗本身会把 WM083 送墓、也可能抓一张，直接比墓地总数会把这两件事
算进后效里（首版就红在这，期望 57 实际 58）。

证据 `logs/wn07-wm067c.json`：`SecretDuelAfterEffectTests` 13 通过／0 失败／exit 0。

### 3.4 门禁复跑

```text
python -X utf8 工具/规则契约.py export --run-id wn07-export3-20261202
python -X utf8 工具/规则契约.py check --generated
python -X utf8 工具/规则契约.py check
python -X utf8 工具/规则契约.py admit --base 10292939 --phase structure --json logs/wn07-admit2.structure.json
python -X utf8 工具/规则契约.py record-evidence --run-id wn07-wm-evidence-20261202 --report logs/wn07-wm-final2.json
python -X utf8 工具/规则契约.py verify-evidence --run wn07-wm-evidence-20261202
```

| 项 | 结果 |
| --- | --- |
| 导出 | 667 张卡／2846 节点／失败 0；校验 裁定 0／承诺 0／覆盖 0 |
| 场景绑定 | 1597 个（1615 条）／缺口队列 0 条（上一批 1596，本轮 +1 即 WM067 那条） |
| 包验收 | 已通过 1 个包（LC） |
| `check --generated` | ✅ 生成物与当前输入一致、产物完好（刷新前是"86 个输入陈旧＋8 项产物不一致"） |
| `check` | **✅ 校验通过：裁定 39 条／承诺 1004 条／能力节点 2846 个**（exit 0） |
| `admit --phase structure` | 799 项，**全部落在 JC（412）／MSJC（154）／XG（176）／CQ 等非本包卡上**；`WM` 前缀相关 0 项（上一轮 2 项即 WM067，已消除） |
| `verify-evidence` | exit 5（覆盖不全：已绑定 1615 场景，本轮 46 套件跑到 563、未跑到 1052）⇒ **不能整包背书**，须全量跑完再核 |

`admit` 退出码仍为 1：JC 按用户 2026-11-26 口径"可以跳过执行"，XG 是并行在做的另一批，均非本批范围。
**本批六张卡（WM012／040／051／055／084／086）与 WM060／WM067 在结构轴上为 0 项**——这才是本批可宣告的结论。

`verify-evidence` 的 exit 5 不是失败信号而是口径信号：这批只跑 WM 相关 46 个套件，覆盖 563/1615 场景，
按规矩**不能**用来宣告整包验收。证据已登记（`logs/rule-contracts/wn07-wm-evidence-20261202/`），
补齐全量后即可就地把覆盖补满。

### 3.5 剩余 119／120 条「已接线」的实际复核结果

用机械判据扫了一遍：把每行"测试"列里的 `XxxTests.Method` 与 `SCN-*` 与仓库真实用例名／场景 id 对表。

| 结果 | 行数 |
| --- | --- |
| 🟡 合计 | 120 |
| 测试引用**能定位到真实用例** | 94 |
| 测试引用**失效**（引用了不存在的用例／场景） | **0** |
| 只写到套件名、写 `—`、或写"卡数据字段（无代码）" | 26 |

结论：**没有假引用**；26 行缺的是"具名用例指针"，不是缺实现。是否把 94 行升级为 ✅ 仍须逐行读卡文确认语义，
本轮不做批量升级（`✅ 已核查` 是语义结论，不是"有测试"的同义词）。26 行的清单随本报告留档，供下一批收口。

### 3.6 四张秘社构筑场景：无法绑定，原因明确

`SCN-MSWM01/02/03/04-DECK-FACTION-EXEMPTION|DECK-NONBLACK-LIMIT|DECK-PURPLE-ONLY`
这四条走的是真实资源 `CouncilCardData.ValidateDeck`，用例已存在且通过，但**写不进节点承诺**：
导出器对 `CouncilCardData.Restrictions`（构筑白名单／例外／上限）**不产出任何节点**，
而承诺必须指向真实索引里的节点路径（`check` 会判"节点路径不在该卡的真实索引中"）。

要让它们进承诺轴，先得给导出器加一条卡级规则节点（形如 `Cards/DeckRestriction`，与已有
`Cards/RequiredCouncilOrganization` 同级）。但全库有 33 张秘社卡声明了 `Restrictions`，
一旦成节点，其中受管的 8 张（MSWM01／02、MSLC01–06）立刻产生"每个真实节点都要有承诺"的义务，
而 MSLC01–06 目前**没有任何构筑场景**。⇒ 这是"新增节点类型 ＋ 六张 LC 秘社补场景"的独立工作，
不在本批（WM 第二轮）范围内，也不该为绑定而虚构节点。已在包验收说明里点明。

## 四、档位与后续动作

1. **改动档位**：本批改了共享引擎（`EffectEngine.MoveToZone` 落点）、新增只读观测口
   （`NetworkInputGateway.PeekPendingRequest`）、新增一个测试套件 ⇒ 属"共享引擎/协议"档，
   **必须远程跑一轮全量**（后台 ＋ `TEST_TIMEOUT=2700`），本地分片/`--only` 绿不等于全量绿。
2. **证据轴**：`record-evidence` 已登记本轮（46 套件／609 用例／漂移 0），但 `verify-evidence` 判
   "覆盖 563/1615，不足以作为验收证据"——按分工"合并后冻结同一个工作区，远程跑全量再登记证据"。
   结构轴已刷到 `check` 全绿，全量跑完只需再 `record-evidence` ＋ `verify-evidence` 一次即可补齐覆盖。
3. **分片权重表**：`Script/Tests/suite-weights.json`（472 条）尚未收录新套件 `Wm084ReconnectTests`，
   分片时按 `DefaultWeightMs=400` 兜底；下次全量会随实测刷新，不影响正确性。
4. **移交 Codex 的两项**：① 四张秘社构筑要进承诺轴 ⇒ 需要 `Cards/DeckRestriction` 节点 ＋ MSLC01–06 构筑场景；
   ② `admit` 799 项存量阻断（JC／XG／CQ）与本批无关，按各自批次推进。

## 五、证据索引

| 文件 | 内容 |
| --- | --- |
| `logs/wn03-g.json` | WM084 重连 2 例（含落点修复后） |
| `logs/wn03-h.json` | 46 套件／608 通过（落点修复回归面） |
| `logs/wn07-wm067c.json` | WM067 隐秘框空白 × 展示后效 正反两例（13 通过） |
| `logs/wn07-wm-final2.json` | WM 全批 46 套件／**609 通过／0 失败／0 引擎错误／漂移 0**（本批证据来源） |
| `logs/rule-contracts/wn07-wm-evidence-20261202/` | 已登记证据（覆盖 563/1615，待全量补齐） |
| `logs/wn07-export3-20261202-export.json` | 结构轴导出（667 卡／2846 节点／0 失败） |
| `logs/wn07-admit2.structure.json` | 结构轴接入门禁（799 项，WM 为 0） |
| `logs/wn04-b.json`／`wn05-d.json`／`wn05-e.json`／`wn06-d.json` | WN04／05／06 前序证据 |
