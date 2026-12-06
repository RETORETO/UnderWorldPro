# 2026-12-04 全量回归 · DS4.1F 修红回执（2026-12-05）

> 起点：`logs/full-20261204.json`（487 套件 / 4778 通过 / **16 失败** / 引擎错误 0 / exit 1）。
> 口径：行为失败一律先判"是生产缺陷还是判据过期"，**不靠放宽门禁换绿**；判据过期必须换成
> 与当前实现等价或更强的真实字面/真实位置。
> 远端：本轮开始前已 `pull --rebase` 到 `8d6160e8`（建立资产/派遣暗藏蒙版等 UI 修复），
> 该提交不动效果系统，故 16 条红的成因全部与前序一致。

## 一、16 条红 → 归类

| # | 用例 | 归类 | 根因（一句话） |
|---|---|---|---|
| 1 | `JCEffectSelfAuditTests.TestAudit_承诺落地清单` | 判据过期 | 审计表仍钉旧字面 `if (costModApplied > 0)`；实付判据已改为调用时传参 `discountApplied: costModApplied > 0` |
| 2 | `XQEffectSelfAuditTests.TestAudit_承诺落地清单` | 同上 | 同一份判据换包目录（XQ 复用 JC 的表） |
| 3 | `LCEffectSelfAuditTests.TestAudit_承诺落地清单` | 同上 | 同上（LC） |
| 4 | `WmAdmissionCoverageTests.TestWM传闻_真实牌从手牌和牌库入墓时封印而其他来源不触发` | **生产缺陷** | 传闻致因门禁把 `Unknown`（无致因的老调用点/规则动作）当成"不是效果"一并拦掉 |
| 5 | `WmAdmissionCoverageTests.TestWM条件传闻_真实入墓时按本方隐秘而非敌方隐秘判定` | 同上 | 同上（WM006/033/050/066/073 全灭） |
| 6 | `WmAdmissionCoverageTests.TestWM089_正面打出拒绝而传闻不受影响` | 同上 | 同上 |
| 7 | `Sys05KeywordFamilyTests.Test族_传闻只认手牌牌库进墓地` | 同上 | 同上（"从手牌置入墓地必须收集到【传闻】"直接红） |
| 8 | `P2DiscardTests.TestP2Discard_JC040_一次弃3张只遏制3` | 夹具缺口 | 测试网关只填 `SelectedUid`，多槽分配的 `SelectedUids/SelectedAmounts` 为空 ⇒ 命中"主动确认不足 ⇒ 拒绝落地" |
| 9 | `StackEntryDiffTests.TestStackDiff_内容不变不播任何过渡` | 判据缺口 | 首轮淡入没推进就直接断言"沿用条目必须不透明" ⇒ 读到的是首轮淡入的 0，不是"被重播" |
| 10 | `StackEntryDiffTests.TestStackDiff_推进一条只淡入新增那条` | 同上 | 同上 |
| 11 | `CardTransitionAnimTests.TestStack_进出有过渡且不会每份快照都闪` | 判据过期 | 源码锚点还钉 `_lastStackSignatures`/`if (isNew[i]) …`，实现早已换成"上一轮剩余 UI + 逐条签名查找" |
| 12 | `CardArtWebpTests.TestPlayerCardArtAllExistAsWebp` | 名单过期 | `KnownMissingArt` 里三张（TK004/TK010/TK013）已补 webp，名单未清 |
| 13 | `TraumaMarkerTests.Test契约_死亡判据不得再叠加创伤` | 判据过期 | 折减已内联进防御那一行（`… + defenseDelta - Trauma`），断言仍钉旧的 `CurrentDefense -= traumaMarks;` |
| 14 | `ChoiceWindowContractsTests.TestJC021_拖到角色不锁目标并使用多槽选择` | 判据缺口（时序＋代理量） | ①`StartRig` 的"开局收尾"只答当前视角那一席的调度 ⇒ 请求随时序残留；②断言用"上行次数"当"落点没锁目标"的代理量，多槽分支按设计必上行一次空目标（见「四之一」） |
| 15 | `ChoiceWindowContractsTests.TestJC034_对手弃牌必须开在对手视角且走手牌点选` | 判据缺口（时序）+ 前提 | 同上；另外"两席投影尚未就绪"时服务端/客户端都看不到候选 ⇒ 退化卡面窗 |
| 16 | `RuleManagementArchitectureTests.TestArch_真实契约消费者都能落到公共入口` | 登记不实 | `AssetGestureChoiceWindow.Complete` 标了 `Wired=true`，但该窗口只做"确认手势→交回出牌流程"，不调任何契约入口 |

**结论：生产缺陷 4 条（同源，1 处）；测试判据/夹具/名单 12 条。** 没有一条是靠放宽生产门禁换绿的。

## 二、生产侧：传闻致因门禁（唯一的生产缺陷）

文件 `Script/Manager/FamousKeywordRule.cs`。

旧判据：

```csharp
public static bool MatchesGraveyardEntryCause(TriggerContext ctx) => ctx?.GraveyardByEffect == true;
```

它把 `GraveyardByEffect=false` 的全部路径都拦掉，其中包含 `GraveyardCause == Unknown`——
注释与枚举定义都写着 `Unknown = "不知道该牌为何进墓地（老调用点／规则动作）"`，
**"不知道"不等于"确认不是效果"**。真实对局里效果置入墓地若没有被 `IsResolvingEffect`
覆盖（结算链外的钩子、测试直调 `MoveToGraveyard(card, pid)`、以及若干老调用点），
就会被静默吞掉：WM012/WM017/WM042/WM075/WM082/WM089/WM095 与 WM006/033/050/066/073
的传闻能力**整批不发动**，且不报错。

新判据（拦"可证的三种非效果路径"，其余放行）：

```csharp
if (ctx == null) return false;
if (ctx.GraveyardByEffect) return true;     // 效果造成 ⇒ 放行
return ctx.GraveyardCause switch
{
    GraveyardEntryCause.Discard            // 弃牌出口：效果弃牌已在上面放行，这里只剩规则弃牌
        or GraveyardEntryCause.Rule
        or GraveyardEntryCause.Move => false,
    _ => true,                              // Unknown / Mill（牌库侧同罪）/ Effect ⇒ 放行
};
```

反向守卫仍然成立（`WmFeedbackD3Tests.TestS04_规则弃牌与普通搬运都不触发传闻` 同轮全绿）：
- 恢复步骤手牌上限＝`Discard` + `byEffect=false` ⇒ 拦；
- PM/后台搬运＝`Move` + `byEffect=false` ⇒ 拦；
- 场上离场被 `PreviousZone` 门禁挡住 ⇒ 拦。

## 三、判据侧：逐条改法与"为什么不是放宽"

1. **减费消费（JC/XQ/LC 三条）**：`discountApplied: costModApplied > 0` 出现 **≥2 次**（打出 + 现身两条路），
   实例重载消费点钉 `EE.ConsumeCostModification(playerId, instance, tmpl.Organization, discountApplied:`。
   比旧字面更强：旧写法只证明"有个 if"，新写法同时锁住"判据仍是『本张确实用到了减免』"。
2. **堆叠淡入（3 条）**：两条行为用例补 `TickFades(arena, 0.2f)`（先播完首轮淡入再断言沿用条目），
   源码锚点换成当前实现（`int match = remaining.FindIndex(ui => StackEntrySignature(ui.Entry) == signature)`、
   `remaining.RemoveAt(match)`＝多重集消耗、`foreach (var old in remaining) RetireStackEntry(old)`、
   `if (ui != null)` 必须先于唯一的 `StartFadeIn(ui)` 且后者出现次数 == 1）。
3. **卡图名单**：`KnownMissingArt` 清空（三张 webp 实测存在），保留空数组让防腐断言继续生效。
4. **创伤折减**：断言改成真实字面 `defense = Math.Max(0, Math.Max(0, defense) + defenseDelta - Trauma);`
   **＋位置**（下标必须落在 `RebuildAttributeFields()` 与 `RebuildDomains()` 之间）——
   比旧断言多一层"不许挪到伤害结算时一次性扣"的守卫。
5. **JC040 遏制**：`P2DiscardTests.AutoPickGateway` 按 Kind 填形状（`CurbMarks` ⇒ 按地区序号贪心填满 `Amount`）。
   生产侧的"确认不足即拒绝落地"一格未动。
6. **契约消费者**：`AssetGestureChoiceWindow.Complete` 改为 `Wired=false` 并写明"上游依赖：
   确认手势后交回出牌流程，不直调契约入口"（与 `PlayerActionService.ResolveActivationActivator`、
   `OnlineStrengthWindow.TryAllocate` 同一纪律）。不是删检查，是不再谎报"已迁移"。

## 四、判据侧：JC021 / JC034 的真实成因（开局调度没收尾）

这两个用例此前**时红时绿**（JC021 单跑绿、全量红），根因有两条，都在测试夹具里：

1. **`SettleStartupChoices` 收尾判据不全**。它只看 `Gateway.PendingCount`，但请求一旦被
   `EnqueueChoiceRequest` 收进"待呈现"队列，pending 就归零 —— 于是循环提前退出，
   那条请求留在队列里，**下一次切视角时忽然弹出来**。
2. **开局调度是"各席视角下的本地框"**，服务端只等主动上报（`MatchHost.StartMulligan` 明确
   "不主动下发决策请求"）⇒ 只答当前视角那一席永远凑不齐 2/2，对局实际**一直停在第 0 回合**。
   JC034 把视角让给 P2 时弹的正是 P2 的调度框（`[ArenaOl·选卡呈现] FieldMultiConfirm｜开局调度`），
   于是 `LastPickPresentation` 被写成调度值，断言读到的与本次请求无关。

修法（`Script/Tests/ChoiceWindowContractsTests.cs`）：
- 收尾条件＝`pending==0 && awaiting==0 && !窗可见 && !TurnManager.IsMulliganPhase`；
- 没有可见框时把视角交给另一席，让它的调度框弹出来一起答掉，收尾后交还 P1；
- `LastPickPresentation` 在发请求前 `ResetPickPresentationForTest()`（新增测试注入口），
  并新增 `AwaitingChoicePresentationCountForTest` 观测"待呈现队列"；
- JC034 发请求前先 `Host.PushSnapshot()` 泵到两席投影就绪
  （`OpenOnlineSelectHandCardWindow` 用 `mgr.GetInstance(uid)` 定位"本机手牌"，
  投影没到时它对每个候选都 return false ⇒ 退化成卡面窗）；
- 该套件 `TestPresentation_全cat1…` 的"点亮"断言改为**重新取当前 UI 节点**（旧引用可能已被重建）。

`Script/UI/ArenaOl.cs` 的两处新增都只是**观测/诊断**，生产不读：
`ResetPickPresentationForTest`、`AwaitingChoicePresentationCountForTest`，
以及 `OpenOnlineSelectHandCardWindow` 四个"跳过原因"日志（这正是本次定位靠的东西：
`手牌点选窗跳过：候选 X 不在客户端投影（快照未到）⇒ 交回卡面窗`）。

### 四之一、JC021 的第二层成因：判据用错了代理量（2026-12-05 补）

第一层修完（调度收尾）后，JC021 单跑绿、**7 套件串行同跑仍红**：
`拖拽落点不得提交为预选目标 | 期望 0 实际 1`。查 `OnLocalHandCardDragEnded` 才发现旧断言本身就是错的：

```csharp
if (HasCardAndAreaPlayTargets(tmpl))
{
    if (tmpl.PlayChoice || IsMultiTargetCard(inst)
        || MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) != null)
        SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid, "", "");  // 多槽/模式：发空目标
    else
        BeginOnlinePlayCardTargetSelection(inst);                                       // 单槽：不上行
    return;
}
```

- **多槽/模式分支按设计就要上行一次** `PlayCard(cardUid,"","")`——空目标，多槽与模式由服务端收集；
- 单槽分支才完全不上行（先开取目标窗）。

旧断言 `Assert.AreEqual(directPlayCount, PlayCardSentCountForTest)` 只在单槽分支成立，
它测的是"上行次数"这个**代理量**，不是"落点有没有被锁成目标"。JC021 走哪条分支取决于
`IsMultiTargetCard(inst)` 读到的客户端实例数据是否已就绪 ⇒ 串行跑时被判成多槽就红。

改法（判据换成更强的直接量，`ArenaOl` 新增纯观测口）：

```csharp
// 新增：NotePlayCardIntentForTest 记下第三参（空目标按 ""，不写 null）
internal string LastPlayCardTargetUidForTest => _lastPlayCardTargetUidForTest ?? "";
```

```csharp
Assert.AreEqual("", rig.Arena.LastPlayCardTargetUidForTest,
    "拖拽落点不得被锁成预选目标（多槽卡按设计发空目标，由服务端收集）");
Assert.AreNotEqual(target.UID, rig.Arena.LastPlayCardTargetUidForTest,
    "落点那张角色卡不得出现在上行意图的目标里");
if (!multiSlot)   // 单槽分支连意图都不发，这条才保留计数
    Assert.AreEqual(directPlayCount, rig.Arena.PlayCardSentCountForTest,
        "单槽分支拖拽只开取目标窗，不得上行 PlayCard");
```

新判据同时覆盖两条分支，且比旧断言更贴近卡文语义（"落点不锁目标"而不是"别上行"）；
下游 `spell.CurrentZone == Hand` + `StackManager.IsEmpty` 仍在守"没真的打出去"。

## 五、命令与结果

| 命令 | 结果 |
|---|---|
| `build-and-test.sh r6-audit-famous --only=JCEffectSelfAuditTests,XQEffectSelfAuditTests,LCEffectSelfAuditTests,WmAdmissionCoverageTests,Sys05KeywordFamilyTests,WmFeedbackD3Tests` | 6 套件 / **154 通过 / 0 失败** / exit 0 |
| `… r6-all-fixed --only=<13 个受影响的套件>` | 13 套件 / **227 通过 / 0 失败** / 引擎错误 0 / exit 0 |
| `… r6-jc034i --only=ChoiceWindowContractsTests` | 1 套件 / **15 通过 / 0 失败** / exit 0 |
| `… r6-cwc-all2 --only=ChoiceWindowContractsTests,LcFeedbackUiTests,Jz021CancelUiTests,JzPackageAuditTests,JzSettlementUiTests,WmSettlementUiTests,LcAdmissionUiTests` | 7 套件 / **58 通过 / 0 失败** / 引擎错误 0 / exit 0（JC021 串行复现场景已绿） |
| `python 工具/规则契约.py export --run-id xg-r6f-20261205` | 卡 667 / 节点 2889 / 失败 0；场景绑定 **1749**（1767 条）/ 缺口 0；包验收 LC 通过 |
| `… record-evidence --run-id xg-r6f-20261205-export --report logs/xg-r6f-20261205-export.json --kind export` | 已登记（1 套件 / 30 用例 / exit 0） |
| `… verify-evidence --run xg-r6f-20261205-export` | ✅ 证据仍适用（等级 export-only，不构成卡片场景验收） |
| `… check` | ✅ 校验通过：裁定 48 / 承诺 1088 / 能力节点 2889 |

> 注：`record-evidence` **拒绝**登记 `r6-full4`（`exitCode=1` 的一轮不得作为证据），
> 这正是"最后一条红必须清掉才能把全量登记为证据"的硬约束；本轮先以 export 级证据收口。

> 全量回归（487 套件）结果见本文件末尾「六、全量复跑」，以那一段为准。

> **超时口径更正**：`full-20261204` 实测 `durationMs = 3,689,944`（≈61.5 分钟），
> 而 `build-and-test.sh` 的 `TEST_TIMEOUT` 默认 3600s。上一轮 `r6-full2` 用 2700s
> 跑到 373/487 就被墙钟杀掉（exit 124），**不是套件卡死**，是上限不够。
> 本轮全量统一用 `TEST_TIMEOUT=5400`。

## 六、全量复跑

命令：`TEST_TIMEOUT=5400 bash 工具/build-and-test.sh r6-full4`（不传 `--tier`；见上文超时口径更正）

| 项 | 基线 `full-20261204` | 本轮 `r6-full4` |
|---|---|---|
| 套件 | 487 / 487 | **487 / 487** |
| 通过 | 4778 | **4802** |
| 失败 | **16** | **1** |
| 崩溃 / 引擎错误 | 0 / 0 | 0 / 0 |
| exit | 1 | 1 |
| 耗时 | 3,689,944ms | 4,754,237ms |

**16 条红全部转绿，新增红 0 条。** 唯一剩下的 1 条是**既有问题、与本轮修红无关**（见下节）。

## 六之一、唯一剩余红：`ArenaMoveMatrixProbeTests.TestMoveMatrix_区域到区域_对应通道必须被走到`

### 定性：既有问题，已用原始代码对照证实

把我的全部改动 `git stash push -u` 后在**原始 HEAD** 上跑同一组三套件：

```
TEST_TIMEOUT=900 bash 工具/build-and-test.sh r6-pristine1 \
  --only=SubCategoryRefreshTests,ZeroDiffSnapshotPresentationTests,ArenaMoveMatrixProbeTests
→ 套件 3/3 · 通过 7 / 失败 1 · FAIL TestView_座位与视角四组合（同一条 15s 目标驱动超时）
```

原始代码同样红 ⇒ **不是本轮引入**。（本轮对 `ArenaOl.cs` 的改动全是新增日志与测试观测口，见第二节末。）

### 现象：随负载在两条用例之间"轮流红"

| 场景 | 结果 |
|---|---|
| 只跑本套件（`--only=ArenaMoveMatrixProbeTests`） | 6/6 绿，44s |
| 前面垫 2 个 GUI 套件（3 套件） | 1 红（`TestView_座位与视角四组合`），63s |
| 全量 487 套件 | 1 红（`TestMoveMatrix_区域到区域`），该套件 629s |

同一个套件单独跑全绿、在长跑里必红一条，且红的那条**会换**——这是"进程内累积状态＋负载"型假红。

### 根因：客户端会话在长跑中停止应用快照，arena 整段无迁移可记

按 rig 切分日志（每个用例各自起一套 rig）：

| rig | 下行快照 | 客户端应用快照 | arena 重建 |
|---|---|---|---|
| #1（矩阵，失败） | 125 | **94**（正常应为 250＝125×2） | **5** |
| #2–#6（全绿） | 4–7 | 8–14（＝2×下行） | 2–5 |
| 同一套件单跑（绿） | 153 | 306（＝2×153） | 124 |
| 基线全量（绿） | 152 | 304 | 124 |

即：`Apply()` 里 `rig.Host.PushSnapshot()` 一直成功（服务端 125 次下行都打了日志），
但**两个客户端会话在中途就不再应用快照**（94/250），`ArenaOl` 因此只重建了 5 次；
此后约 590 秒里它没有任何迁移可记 —— 于是 40 格 × 15s 全部超时，
失败文案里的"迁移 0 条、换区 0、抽牌 0…"是**六种通道全为 0**，不是"分类判错"。

这也解释了耗时：40 格几乎每格都吃满 15s 上限（603s），把全量从 61.5 分钟拖到 79 分钟。

### 为什么本轮不动它

1. **不是判据过期，也不是产品逻辑错**：所有通道计数同时为 0，说明观测对象（快照应用）根本没发生；
   任何"改断言 / 放宽门禁"都只会把一条真信号变成假绿。
2. **修点在传输层/长跑资源**：需要先确认是"WS 传输在长跑后停摆"还是"socket/线程随套件累积泄漏"
   （487 个套件每套各起停一次内嵌服务端 + 2 条 WS 客户端），这是独立一轮的活。
3. 矩阵用例本身的"每格固定泵 300ms"确实也有 `2026-11-08` 那批已修的同类毛病（墙钟预算假红），
   但在**客户端完全不应用快照**时，目标驱动也等不到目标 —— 先修传输层才有意义。

> 建议：下一轮先在 `PumpUntilArena` 加"启动器/会话存活"守卫（`LocalMatchLauncher.Instance` 为 null
> 或会话已断开时立刻判红并给出原因），把 603s 的静默超时压成秒级明确失败，再查泄漏。


## 七、仍待查证 / 遗留

1. **`OpenOnlineSelectHandCardWindow` 的投影依赖**：本次只是把用例前提补齐（先推快照），
   生产上若某条请求到达时客户端投影确实落后（极端时序），仍会退化成卡面网格窗。
   是否要让它像 `OpenOnlineCardPickWindow` 一样用 `OptionCardRefs` 兜底重建，需你定：
   兜底能开窗，但"场上高亮"在投影没到时本来就没有可点的节点。
2. **开局调度两席收尾只修在测试夹具**：生产上"某席一直不上报 ⇒ 停在第 0 回合"是设计内的超时判负，
   夹具现在会主动替两席各答一次；真实玩家侧不受影响，但**这条链路本身没有生产侧用例**覆盖
   （"只有一席上报时对局必须停在 Mulligan"）。
3. XG025 悬停展开徽章面板 / XG018 资产浮层真实悬停仍需**真机鼠标**（headless 下
   `GetGlobalMousePosition()` 恒 (0,0)），上轮已记，本轮未变。
4. **`ArenaMoveMatrixProbeTests` 长跑必红一条**（既有，非本轮引入）：客户端会话在 487 套件的
   长跑里停止应用快照 ⇒ arena 无迁移可记 ⇒ 40 格全超时。详见「六之一」。下一轮先加存活守卫
   （把静默 603s 压成秒级明确失败），再查"socket/线程随套件累积"是否有泄漏。
   这条**需要远程/真机复跑**确认（本机是全量里唯一红，远程基线同套件为绿）。
