# NP37-B｜前提"控制者操控指定子类别的角色"（任意地区，可 OR）

> 立项依据：H01 `判读/CQ首组-常规组合5张.md` §CQ001-3、§CQ-R4。
> 阶段：A1 核对完成 → 待实施。

## 1. 真实原句

> CQ001 导灵员裴恩熙：「持续：**若你操控人工智能角色**，导灵员裴恩熙获得屏障。**若你操控机械或魔像角色**，导灵员裴恩熙获得机动。」

语义两个独立前提：
- P1＝控制者操控 ≥1 个「人工智能」角色（任意地区）⇒ 本卡获得**屏障**；
- P2＝控制者操控 ≥1 个「机械」**或**「魔像」角色（任意地区）⇒ 本卡获得**机动**。

注意：**不是**"本地区有其他本方某子类别"（那是既有 `AreaHasOtherFriendlySubCategory`，范围只到本地区且排除自身）。

## 2. 现状证据

| 项 | 结论 | 证据 |
|---|---|---|
| 已有相近前提 | `AreaHasOtherFriendlySubCategory`＝**本地区**＋排除自身＋本方 | `Script/Data/Effects/EffectData.cs:1330-1345`；判定 `Script/Manager/EffectEngine.cs`（`EvaluatePrereq` 内该分支） |
| 按卡名的全局前提 | `ControlsNamedCharacter`＝控制者争夺区有**指定卡名**的正面非暗藏角色 | `EffectData.cs:1347`；判定 `EffectEngine.cs:14921-14925` |
| 按子类别的全局前提 | **无** | `PrereqKind` 全集 `EffectData.cs:1249-1355` 无此条 |
| 前提重算链 | `FireMoved` 后 `ReevaluatePrereqs` 会对双方各跑一次 ⇒ 进出场自动跟随 | `ZoneManager.cs:344-375`、`EffectEngine.cs:15216-15342` |
| 屏障/机动的授予 | 两者均支持运行期授予（屏障 `TargetValidity.cs:281-289`；机动 `TriggerRegistry.cs:947-953`） | 先例 `XQ031`（授予屏障）、`JC024`（`Gain{机动}`） |

## 3. 契约

| 项 | 规定 |
|---|---|
| 新增枚举 | `PrereqKind.ControlsSubCategoryCharacter`（命名与 `ControlsNamedCharacter` 对齐） |
| 参数字段 | `Param`＝子类别清单（逗号 OR，如 `"机械,魔像"`）；`Amount` 缺省 1（≥N 个） |
| 判定范围 | 控制者 `ZoneManagerRef.GetZoneCards(CardZone.AreaZone, ControllerId)`；**正面、非暗藏、未死亡、类别含角色**；**不限地区**；**包含来源自身**（"你操控"含本卡，若本卡自身是该子类别——CQ001 自身是人类/法师/工程师，不命中，但语义必须写清楚） |
| 复用 | 集合枚举与"是否算角色"的判据**照抄** `ControlsNamedCharacter`（`EffectEngine.cs:14921-14925`），不另立口径 |
| 空值/非法 | `Param` 空 ⇒ 视为"任意角色≥N"（危险）⇒ **改为 fail-closed：Param 空时判定 false + 打日志**；未登记子类别名 ⇒ 永不命中（与 `HasSubCategory` 一致） |
| 重算触发 | 复用 `ReevaluatePrereqs`；**不需要**新增事件（角色进出场已触发） |
| 撤销 | 前提丧失时必须 `RevokeContinuousRecord` 撤销授予（既有路径，`EffectEngine.cs:15314-15323`） |
| 快照 | 前提是派生状态，**不入快照**（与既有前提一致） |

## 4. 验收

| 类型 | 用例 |
|---|---|
| 正例 | 控制者场上有人工智能角色 ⇒ 本卡获得屏障；该角色离场 ⇒ 屏障立即消失 |
| 反例 | ①对手有人工智能角色 ⇒ 不获得；②**本地区之外**的机械角色**仍**应满足 P2（证明"不限地区"）；③暗藏的机械角色**不算**（"角色"口径）；④`"机械,魔像"` 两条命中路径各测一次；⑤`Param` 为空 ⇒ 不成立（fail-closed） |
| 反向验证 | 把"不限地区"误改成"本地区" ⇒ 反例②必红；把暗藏算进去 ⇒ 反例③必红 |
| 档位 | 前提层改动（`EvaluatePrereq` + 枚举）⇒ fast + 前提/光环相关套件（`ContinuousRegistryTests`、`P3AuraFilterTests`、`JzWmLifecyclePrimitiveTests`、`LcCardBatchB2Tests`），收口分片、交付全量 |
| 人工 | 未做 ⇒ 记未验证 |

## 5. 影响面与风险

- `PrereqKind` 是**共享枚举**，加值要同步：`EvaluatePrereq` 分派、任何 `switch` 穷尽处、以及 `JCEffectSelfAuditTests`/`XQEffectSelfAuditTests` 的门禁白名单（若前提名进白名单）。
- 语义风险：`AreaHasOtherFriendlySubCategory` 与新项**容易混用**（一个本地区+排除自身，一个全局+含自身）⇒ 工单回执必须写"两者适用卡各是哪些"，避免后来人用错。
- 现无生产卡使用"前提 + 光环"组合（`IsAura`+`PrereqSpec` 组合零先例）⇒ 若 CQ001 只用"前提 + 自我授予"，不受该组合风险影响。

## 6. 回执（实施后填）

```text
实施文件／用例：
命令／run-id／退出码／套件-用例基数：
负例（摘哪一处 ⇒ 哪条红）：
与 AreaHasOtherFriendlySubCategory 的分工说明：
放行消费者：CQ001-3（屏障段、机动段）
```

## 7. 回执（2026-11-15 实施完成）

```text
实施文件：Script/Data/Effects/EffectData.cs（新增 PrereqKind.ControlsSubCategoryCharacter）
          Script/Manager/EffectEngine.cs（EvaluatePrereq 分支 + 抽出公共谓词 ControlsNamedCharacter /
          ControlsSubCategoryCharacter，供前提层与费用层共用）
用例：TkCqFirstBatchTests.TestNp37B_前提操控子类别角色（含"另一地区仍满足"与"暗藏不算"两条反例）
负例实测：把该前提判定改成恒 false ⇒ 「操控人工智能角色（不限地区）⇒ 屏障」红（2026-11-15 实测）
与 AreaHasOtherFriendlySubCategory 的分工：
  · 本项＝**控制者争夺区全域**（不限地区）＋**包含来源自身**，用于"若你操控X角色"；
  · 旧项＝**仅来源所在地区**＋**排除自身**，用于"本地区有其他本方X"。
放行的消费者能力：CQ001-3（屏障段、机动段）
已知限制（重要，未修）：`CardInstance.HasActiveKeyword` 对"模板声明过的关键词"会回落到
  `PlayerTemplate.HasInherentKeyword` 而**不看 PrereqSpec** ⇒ 条件关键词在"屏障/词条计数"等
  `HasActiveKeyword` 消费点可能恒真（LC011「位于黄昏地区才有屏障」、BH016「【隐秘】屏障」同病）。
  本批用例统一按 LC011 的既有口径判 `HasKeyword`（运行期授予）。该缺陷需单独立项审计 15+ 消费点，
  不在本批改动范围。
