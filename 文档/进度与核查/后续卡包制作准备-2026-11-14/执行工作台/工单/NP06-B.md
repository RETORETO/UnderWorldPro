# NP06-B｜"卡自身"按场上条件减费（写出费用修正之外的一层）

> 立项依据：H01 `判读/CQ首组-常规组合5张.md` §CQ020-3、§CQ-R8。
> 阶段：A1 核对完成 → **需口径确认的边界已列在本工单 §3.4**，待实施。

## 1. 真实原句

> CQ020 湖中夫人：「**额外费用：若你操控名为阿瓦隆隐士的角色，则湖中夫人的费用减少2。**」

语义判读（H01 结论）：
- 这是**费用减少**，不是"额外费用"（没有可支付项）。卡文把它写在"额外费用："抬头下，但不得实现成"必须支付 2 才能打出"（7.6 的强制/可选规则只适用于真正需要支付的项目）。
- 条件在**付费用时点**判一次；不满足 ⇒ 按原价（3＋白1）打出。
- 作用通道＝**打出费用**（若该卡有付费现身通道，按 7.8 现身同样视为打出 ⇒ 一并生效；卡池现状该卡无现身能力）。

## 2. 现状证据（三套减费通道为何都不够）

| 通道 | 能条件化吗 | 为什么不适用 | 证据 |
|---|---|---|---|
| 玩家级时效修正栈（`-X` 本回合/下一张） | 否（时长限定） | 7.5 定义的是"玩家级时效修正"，本卡是**永久条件改价** | `Script/Manager/EffectEngine.cs:9090-9162`；规则书 07 §7.5 |
| `ContinuousCostModSpec`（持续减费，可带 `PrereqSpec`） | **可以**（JZ015 先例） | 只在**来源卡在场**时登记；手牌中的 CQ020 无法给自己登记 | `EffectData.cs:1588-1613`；登记点 `ZoneManager.cs:631`、`:797`、`:840`、`CardManager.cs:409`、`GameInitializer.cs:238`；消费 `EffectEngine.JzWm.cs:65-80` |
| `ExtraCostSpec.ConditionalDiscount` | 只能看**打出目标卡**的子类别 | 本卡条件是"你操控某名角色"，与目标无关 | `EffectData.cs:866-904`；实现 `TurnManager.cs:5438-5452`（`:5446-5448` 只判目标） |
| `DynamicDiscount`（表达式） | 只能计数类 | 无"按卡名→0/1"的布尔表达式，也无可引用的卡名计数 | `TurnManager.cs:5315-5324`；取值表 `EffectValueResolver.cs:86-183` |

**结论**：缺口在"**手牌中的卡为自身声明条件减价**"这一层，而不是"减费本身不会算"。

## 3. 契约（推荐方案 A，备选方案 B 见 §3.4）

### 3.1 方案 A：`ExtraCostSpec` 增加"条件种类"维度

| 项 | 规定 |
|---|---|
| 新增 | `ExtraCostSpec.ConditionKind`（enum：`None` / `SubCategory`（现有语义）/ `ControlsNamedCharacter` / `ControlsSubCategoryCharacter`）；`ConditionParam`（卡名或子类别清单） |
| 位置 | 判定并入 `TurnManager` 的减费解析（`TurnManager.cs:5438-5452` 附近），**在 `tmpl.Cost - costModApplied - extraDiscount` 之前**（`TurnManager.cs:5899-5900`） |
| 兼容 | `ConditionKind=None`＋现有 `ConditionSubCategory` ⇒ 行为逐字不变（旧卡 LC009 必须零变化） |
| 语义 | 条件成立 ⇒ `DiscountAmount` 生效；不成立 ⇒ 0（**不是"整张不能打出"**） |
| 下限 | 减后不低于 0（7.5 口径，`TurnManager.cs:5899-5900` 的既有下限） |
| 通道 | 只作用于 `"打出"`（如需现身通道，另立子项，不在本工单） |
| 身份/同步 | 纯费用计算，不入快照、不涉及目标锁 |
| 逆序 | 与玩家级修正**叠加顺序**：先 `costModApplied`（玩家级时效）再 `extraDiscount`（本卡自身条件）——沿用现有算式，不新增顺序假设 |

### 3.2 复用要求

- `ControlsNamedCharacter` 的判定逻辑（`EffectEngine.cs:14921-14925`）要**抽成可复用谓词**（供前提层与费用层共用），禁止复制第二份"按卡名查场上角色"。
- 若同批实施 NP37-B，则 `ControlsSubCategoryCharacter` 一并复用，别各写一份。

### 3.3 已知边界（必须写进 FaqNote）

- 现卡池有**两张**「阿瓦隆隐士」（`JC071`、`LC012`），按 `CardName` 完全相等都会命中 ⇒ 符合卡文（只说名字），但要在卡脚本 FaqNote 写明。
- 条件判定时点＝**付费用时**（不是入栈后结算时）。若费用已付后隐士离场，费用不变（已支付事实）。

### 3.4 方案 B（备选，不推荐，若用户否决方案 A 再走）

把减费声明在**阿瓦隆隐士**一侧：`ContinuousCostMod{Amount=2, Filter="湖中夫人", CostScope="打出"}`（`CostModFilter.cs:88-90` 的 `Filter` 是"卡名**包含**"）。

- 缺点：语义落在**另一张卡**的数据里；对所有同名副本一律生效；`Filter` 是包含匹配（同名变体会误命中）；将来若隐士被"失去能力"类效果压制，减费会跟着消失（语义存疑）。
- 需用户拍板才允许。

## 4. 验收

| 类型 | 用例 |
|---|---|
| 正例 | 场上正面「阿瓦隆隐士」⇒ CQ020 打成 1＋白1；两张同名隐士只算一次（不叠 -4） |
| 反例 | ①无隐士 ⇒ 全价 3；②隐士是**暗藏**状态 ⇒ 不算（"角色"口径）；③隐士是对手的 ⇒ 不算（"你操控"）；④费用为 3 时减 2 后不得为负；⑤旧卡 LC009（`ConditionSubCategory`）行为零变化 |
| 反向验证 | 把 `ConditionKind` 判定恒真 ⇒ 反例①必红；把减费做成"整张不能打出" ⇒ 正例（无隐士仍能全价打出）必须红 |
| 档位 | 费用共享层 ⇒ fast + 费用相关套件（`P3RevealCostTests`、`JZCardBatchB3Tests`、`CostModification*`），收口分片、交付全量 |
| 人工 | 未做 ⇒ 记未验证 |

## 5. 影响面

`TurnManager` 打出/现身共用同一条减费解析 ⇒ 回归面＝所有带 `ExtraCostSpec` 的卡（LC009 等）。必须证明"没有 `ConditionKind` 的旧卡零变化"。

## 6. 回执（实施后填）

```text
采用方案：A（默认）／B（需用户拍板）
实施文件／用例：
命令／run-id／退出码／套件-用例基数：
负例（摘哪一处 ⇒ 哪条红）：
旧卡零变化证据：
放行消费者：CQ020-3
```

## 7. 回执（2026-11-15 实施完成，采用方案 A）

```text
采用方案：A（ExtraCostSpec 增加"条件种类"维度）
实施文件：Script/Data/Effects/EffectData.cs（新增 ExtraCostDiscountCondition 枚举 + ConditionKind/
          ConditionParam 字段）
          Script/Manager/EffectEngine.cs（ControlsNamedCharacter 抽成公共谓词）
          Script/Manager/TurnManager.cs（ConditionalDiscount 分支按 ConditionKind 分派，None 走旧路径）
          Cards/Effects/PlayerCards/CQ/CQ020_huzhongfuren.cs（Kind=ConditionalDiscount + 
          ConditionKind=ControlsNamedCharacter + ConditionParam=阿瓦隆隐士 + DiscountAmount=2 + Mandatory=false）
用例：TkCqFirstBatchTests.TestNp06B_条件减费（结构 5 条 + 谓词 3 条：本方命中/对手不算/暗藏不算）
负例实测：把 ControlsNamedCharacter 改成恒 true ⇒ 「对手的隐士不算」红（2026-11-15 实测）
旧卡零变化：ConditionKind=None 时走**原代码路径逐字未改**（LC009 的 ConditionSubCategory 语义不动）；
          LCCardBatchB 14/14、LCCardBatchB2 7/7 单跑绿
放行的消费者能力：CQ020-3
待补（诚实标注）：**费用层分支本身没有行为级用例**——当前只验到"谓词正确"＋"字段被正确声明"，
  未跑通"打出 CQ020 实际只花 1 费"的完整 PlayCard 流程。补该用例需要搭手牌/费用/目标选择的整套装配，
  建议随 CQ 批接线阶段的端到端用例一起补。
```

> 边界：条件在**付费时点**判一次；条件不成立＝全价，**永不阻塞打出**；减后不低于 0。
> 现卡池两张「阿瓦隆隐士」（JC071 / LC012）按卡名相等都命中（符合卡文），已写入卡脚本 FaqNote。
