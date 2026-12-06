# UBM 对照与合并评估

> **用途**：内部决策文档（不外发）。回答三个问题：两边各强在哪、要不要合并、合并以谁为基准。
>
> | 项 | 内容 |
> |---|---|
> | 评估日期 | 2026-10-21 |
> | 对照对象 | `<同级目录>\UndergroundBattle-main`（UBM，只读，未做任何修改） |
> | 本仓库 | `<工程根>` |
> | 方法 | 只读代码 + 只读文档 + 命令行统计，未运行任何一边的构建或测试 |
> | 证据等级 | **[实测]** 本次命令行统计或直接阅读代码；**[文档]** 引自项目内文档；**[估算]** 基于实测的推断，可被推翻 |

---

## 〇、结论

1. **基准**：以 **UWPro 的内容与规则语义**为基准，以 **UBM 的内核形态与验收标准**为骨架移植源。
2. **不推进**代码级双向合并（把 9134 行 `EffectEngine` + 155 个卡脚本翻成 Rust）。
3. **前置两件事**（缺任一，合并只是把债搬到更大的规模上）：
   - 抽出无 Godot 依赖的规则内核 + 一条能无人值守跑的快速测试命令；
   - 收敛「713 张模板 vs 155 个效果脚本」的缺口，或至少把它变成**构筑期拒绝**而非运行时才报错。
4. **一句话**：UBM 的代码线不建议继续扩卡，但它的**设计判据与证据方法**是两边仓库里唯一不可替代的资产，应当吸收而不是并存。

---

## 一、评估方法与本轮数据修订

本文所有数字均为 **2026-10-21 实测**。本轮统计修正了几处此前口头交流中的不准确说法，列在此处以免误引：

| 此前说法 | 实测结果 | 说明 |
|---|---|---|
| UBM 的 `Op` 枚举约 186 个变体 | **91 个变体，其中 43 个按卡命名** | 186 是 `rules.rs` 中**全部枚举**（`Timing/Event/Cost/Zone/Op…`）变体之和，不是 `Op` 单独的数量 |
| UWPro 动作原语「约 30 个」 | **`ActionVerb` 61 个成员** | 30 是《效果类型清单》里归纳的 Top30 常见动作，不是枚举成员数 |
| UWPro 卡池「约 700 张模板」 | **713 个 `.tres`** | — |
| UBM 用 `supported: false` 标记未实现卡 | **cards.json 里 `supported` 显式出现 34 次且全为 `true`，默认值也是 `true`** | 真正的 fail-closed 机制是「**未准入的卡根本不在 cards.json 里**」，见 §4.4 |

---

## 二、技术形态对照

| 维度 | UBM | UWPro |
|---|---|---|
| 规则内核 | Rust：`engine.rs` 6823 行 + `rules.rs` 4275 行 [实测] | C#：`EffectEngine.cs` 9134 行 + `TurnManager.cs` 6129 行 [实测] |
| 客户端 | React 19 + Vite + TS（`Table.tsx` 500 行、`GameApp.tsx` 48 行）[实测] | Godot 4.7 .NET（`Arena.cs` 3762、`ArenaOl.cs` 5497）[实测] |
| 服务端 | axum + SQLite：`service.rs` 807、`room.rs` 861 [实测] | Godot headless 场景 + WebSocket，进程内状态，无持久化 [文档] |
| 对局规模 | 1v1 + 4 人 2v2（`mode: "duel" \| "teams"`、`holder_team`）[实测] | 仅 1v1 |
| 持久化 | `commandId` 幂等 + `expectedVersion` + journal 事件流 [文档] | 无命令日志；有完整快照序列化 |
| 单机可玩 | 必须起服务端 + 浏览器 | **可直接同屏开局**（`Room.tscn`） |
| 多端同核 | native 与 WASM 同一份内核，逐状态转移比对 [文档] | 无；`ClientServerParityTests` 比的是合法性判定 |

---

## 三、规模实测对照

| 指标 | UBM | UWPro |
|---|---:|---:|
| 卡池（生产） | 153（`cards.json`；另有 549 条**未准入**来源记录）[实测+文档] | 713 张模板 [实测] |
| 已写效果 | 153 张全部准入（每张有对应 `Op` 与 handler） | 155 个效果脚本文件（其中 JC 135 张）[实测] |
| 效果覆盖率 | — | **约 22%**（155/713）[实测] |
| 单元测试 | `#[test]` **1284 个**，分布于 85 个文件；其中 76 个专用 `*_tests.rs` [实测] | **1458 个** `Test*` 方法，166 个文件 [实测] |
| 源数据一致性测试 | `tools/cards/*-source.test.mjs`：断言卡面字段、原图 SHA-256、旧卡值不变、旧 WASM 模块字节哈希 [实测] | 台账「人工检查」列，人工回填 [文档] |
| 文档量 | `docs/` 共 422 篇 md（根目录 325 篇）[实测] | `文档/` 33 篇 + `制作指南/` 11 篇 [实测] |
| 版本身份 | `engineVersion: rust-v0.2.89-…`、`cardPoolVersion: limited-v2.81-…`，逐批固定 [实测] | 无构建身份概念 |

**关键对比**：UBM 用「卡池小 + 准入严格」换确定性；UWPro 用「模板全量 + 效果逐步补」换内容野心。两者都是合理选择，但**UBM 的缺口玩家看不见（未准入的卡不出现在牌组里），UWPro 的缺口玩家会碰到（卡在池子里但效果不生效）**。

---

## 四、五个关键架构差异

### 4.1 单一 reducer vs 多 Manager 协作

- **UBM**：`engine.rs` 的 `apply` 先 `self.clone()` 得到副本，在副本上执行，全部成功才 `*self = next`；注释明确「every rejected command is a strict no-op, including PRNG/ID counters」。失败即整体丢弃。
- **UWPro**：`TurnManager → EffectEngine → ZoneManager/CardManager/StackManager` 协作，逐步就地修改。**有单点判定但没有事务边界**：`TurnManager.cs:2738` 的 `IsTargetLost` 是「结算时唯一判定点」，解决的是「该不该结算」，不解决「结算到一半出错怎么办」。

> **差距定性**：目标丢失与费用不退这两条规则，UWPro 的结果与 UBM 等价；差别在**过程**——UBM 保证失败零副作用，UWPro 依赖各方法自律。

### 4.2 扩展点形态（决定能不能做到 713 张）

- **UBM**：`rules.rs:225-431` 的 `Op` 有 **91 个变体，43 个直接以卡号命名**（`JC044AddOneTimeToOriginalSource`、`JC035PreparedInfluence`、`BQ030AttachmentDraw`、`JC069LockTarget`…），注释反复写明「deliberately not a general…」。**这是刻意不抽象**：每张卡的安全边界清晰，但不可扩展。
- **UWPro**：`EffectAction.cs:7` 的 `ActionVerb` 是 **61 个通用动词**（Tap/Destroy/Move/Attach/Seal/Search/DealDamage/Draw…），卡文件只负责用 `EffectData` 组装（`JC021_*.cs` 是典型：填 `Timing / PlayTiming / TargetSlots / Condition / Action`）。

> **量化**：UBM 加一张卡约需 **7 处改动**（`rules.rs` 加变体 → handler → 模块文件 → `*_tests` 模块 → `lib.rs` 两行 `mod` → `cards.json` → `tools/cards/<ID>-source.test.mjs` → 一份 doc）。UWPro 加一张卡是 **1 个文件 + 1 行注册**。
>
> 91 个变体 / 153 张卡 ≈ **0.6 个变体/卡**；按同样比例推到 713 张 ≈ **420 个变体**。这是「UBM 注定只能做精选小池」的量化依据。

### 4.3 注册与模块组织

- **UBM**：`lib.rs` 222 行，其中大量是 `mod` / `#[cfg(test)] mod` 成对声明（每个模块 + 每个测试模块）。
- **UWPro**：`Cards/Effects/AllEffects.cs:14-16` 单点注册，按派系一行；`CardEffectFactory.Register` 幂等。

> 单点注册对 AI 更友好（漏改面小），UBM 的分散注册靠 source-test 的哈希断言兜住。**两者必须成对使用**，只抄结构不抄断言会更差。

### 4.4 fail-closed vs fail-open（最值得抄的一条）

- **UBM**：未准入的卡**根本不在 `cards.json` 里**（153 张全部 `supported`，默认也是 `true`）；`deck.rs:100` 在**构筑期**拒绝非 supported 卡；`catalog.rs` 的 `validate_base_world()` 对「基础世界必须十种原地区各一张」直接返回 `Err`。文档里还有明文禁令：
  > 「**不能只注册空能力，也不能用进场事件代替结附**」（`docs/CARD_ADMISSION_PREPARATION_2026-10-11.md:61`）
- **UWPro**：713 张模板全部可进牌组，效果缺失的动作（`GenerateToken / Investigate / Strength / Power`）在**运行时** `PrintErr` 后继续，`Win/Lose` 仍为 TODO。

> 这是两边对玩家可见度差异最大的地方，也是**最容易用低成本改写的一条**。

### 4.5 客户端

- **UBM**：Web 端可用，交互测试多（`web/src` 下大量 vitest），但视觉与层级缺少统一约定文档。
- **UWPro**：`Arena.cs` + `ArenaOl.cs` 近 9000 行，拖拽、高亮、多目标窗、悬浮浮层、换区平滑移动都已落地，且有 `制作指南/UI层级规范.md`、`Script/UI/Layers.cs` 作为唯一约定源。

---

## 五、可移植性实测（决定「UWPro 语义能否脱离 Godot」）

| 检查项 | 结果 | 含义 |
|---|---|---|
| `EffectEngine.cs` 中 `GD.*` 调用 | **439 处，全部是日志**（`GD.Print` 371、`GD.PrintErr` 61、`GD.PushWarning` 7）[实测] | 规则层**不操作任何 Godot 节点** |
| `Script/Data` 中 `Godot.Collections.*` | **20 处，集中在 5 个文件**（`EffectData.cs`、`TargetRule.cs`、`PlayerCardData.cs`、`CouncilCardData.cs`、`CouncilActivationOption.cs`）[实测] | 换成 BCL 集合是**机械替换**，不是重写 |

> **结论**：UWPro 的规则层距离「纯 .NET 类库」只差一次机械替换。这消解了「以 UWPro 为基准就不能上服务端/浏览器」的反对意见。

---

## 六、三条路的工作量

> 工时均为 **[估算]**，口径：1 人 + AI 辅助，按当前两边的代码形态推算，不含美术与卡面录入。

### 6.1 双轨继续

| 项目 | 剩余工作 |
|---|---|
| UWPro | 补 558 张效果（713−155）；自建联机持久化、重连、多座位 |
| UBM | 补 588 张（每张 7 处改动）；51 项机制矩阵中的未实现项（核心区/遭遇/危机/转生/永恒等） |

**风险**：同一机制维护两份；两套测试与文档；AI 上下文成本翻倍；两边对同一张卡的裁定可能永久分叉。

### 6.2 单向吸收（推荐）

| 阶段 | 内容 | 估时 |
|---|---|---|
| 0 | 抽内核：替换 5 个文件的 `Godot.Collections`、日志接口化、建控制台测试宿主 | 1–2 周 |
| 1 | 单一 `apply(action)` + **未实现即构筑期拒绝**（结算原子性靠既有 D16 目标丢失规则，不靠快照回滚，见 `设计/联机/快照与回滚.md`） | 1–2 周 |
| 2 | 服务端三件套（`commandId` 幂等 / `version` 拒载 / journal 四表）、5 秒响应窗 + AutoPass、四座位/团队 | 3–6 周 |
| 3（持续） | 卡池 155 → 713，一卡一 test 自动生成 | 与玩法开发并行 |
| 4（可选） | 若必须浏览器端，把已是「53 原语 + 数据驱动」的内核翻 Rust | 此时工作量可控 |

**关键点**：阶段 0–2 是 **UWPro 想要上线公网就必须做的事**，UBM 只是把设计说明书提前写好了；合并省下的是试错，不是代码。

### 6.3 代码级双向合并（不推进）

| 代价 | 说明 |
|---|---|
| 语义重写 | 9134 行 `EffectEngine` + 155 个卡脚本翻 Rust，每张卡都带着台账里 111 条修复积累的洞察，重写等于重新踩坑 |
| 工时 | **[估算]** ≥ 6 个月，且不含 UI 重做 |
| 形态风险 | 若沿用 UBM 的 91 变体模式，推到 713 张 ≈ 420 个变体，仍会撞墙 |
| 收益 | 换回一套本来 6–10 周就能重建的基础设施 |

> **不划算**：用 6 个月 + 语义损失，换取可重建的基建。

---

## 七、差分测试预言机（建议的协作方案）

若希望 UBM 的代码继续产生价值，最合适的位置不是「第二个产品」，而是「第二个实现」。

**定义**：把同一串命令（`Play / Pass / Resolve`）喂给两个内核，比对**权威状态**（不是 UI、不是日志）是否逐字段一致；不一致就输出「分歧报告」。

**三个前提（缺一则假阳性泛滥）**：
1. **命令语义对齐**：UWPro 的 `PlayCard / ActivateAbility` 要能映射到 UBM 的 `Action`（含费用确认、目标槽、可选触发接受/拒绝）。
2. **确定性**：固定 `seed`、固定洗牌、ID 计数规范化。
3. **状态规范化**：字段顺序、可选字段缺省、时间戳、日志先做一层规范化投影。

**输出形态**：不是「测试失败」，而是待裁定清单——

```
分歧 #14  首个分歧点：step 3 / Resolve JC035
命令流：Play JC035 → Resolve → Pass → Resolve JC041
  UWPro：目标 BQ030 未进墓地，抽牌 2
  UBM  ：目标 BQ030 已进墓地，抽牌 2
候选解释：目标丢失判定时机
裁定依据：卡面 P7 / 规则书 P12
```

| 能抓 | 抓不到 |
|---|---|
| 时序差异（触发顺序、伤害分波、费用扣除点） | UWPro 有、UBM 无的 560 张（覆盖不到） |
| 目标丢失 / 引用语义差异 | **两边都错**的共同盲区（需卡面当第三方裁判） |
| 同一条规则不同路径导致的状态漂移 | UI / 交互手感 |
| 存档恢复、重放后的状态不等 | — |

**成本**：先只做 20 张核心卡（JC001–JC021 + 2 张事务卡），**[估算]** 一周内可见第一批分歧；前提仍是阶段 0。

---

## 八、不确定项与待确认前提

以下内容**不是事实判断**，必须先确认再决定投入：

1. **产品目标未确认**：目标是「155 张做到能上线（浏览器 + 公网多人）」，还是「713 张全量（桌面单机为主）」？
   - 前者：UBM 的路线可能更正确，UWPro 反而需要砍卡池。
   - 后者：本文结论成立。
   - **这个答案会反转 §6 的推荐。**
2. **UBM 侧投入意愿未知**：转成「冻结池 + 差分预言机」需要对方认可，本文档不构成对外提案。
3. **工时估算方法**：本文的周数按「1 人 + AI 辅助」推算，未考虑美术、卡面录入、规则裁定等待时间；若并行资源不足，实际会显著拉长。
4. **UBM 的规则理解并非全对**：其文档自带 U01–U14 未裁定疑点。Rust 保证的是「已实现的规则一定按同一方式发生」，不保证「规则理解正确」。因此**不能把 UBM 当权威裁判**，只能当「第二意见」。

---

## 九、复现命令（便于复核本文数字）

```bash
# 行数
wc -l rust-game/src/{engine,rules,model,catalog,room,service,lib}.rs

# Op 变体数（225 行起，431 行止）
awk 'NR>=226 && NR<=430 && /^    [A-Z][A-Za-z0-9_]*/ {n++} END {print n}' rust-game/src/rules.rs
awk 'NR>=226 && NR<=430' rust-game/src/rules.rs | grep -cE '^    (JC|JZ|XQ|BQ|WM|LC|BH|CQ|XG|TK|MSJC)[0-9]'

# 卡池与版本
python -c "import json;d=json.load(open('rust-game/data/cards.json',encoding='utf-8'));\
print(len(d['cards']), d['engineVersion'], d['cardPoolVersion'])"

# 测试规模
grep -rc '#\[test\]' rust-game/src --include=*.rs | awk -F: '{s+=$2} END {print s}'
```

```bash
# UWPro 侧
grep -o 'GD\.[A-Za-z]*' Script/Manager/EffectEngine.cs | wc -l
grep -oh 'Godot\.Collections\.[A-Za-z]*' Script/Data/**/*.cs Script/Data/*.cs | wc -l
awk '/public enum ActionVerb/,/^    }/' Script/Data/Effects/EffectAction.cs | grep -cE '^        [A-Z][A-Za-z0-9]*,'
find Cards -name '*.tres' | wc -l
grep -rh 'public void Test' Script/Tests/*.cs | wc -l
```

---

## 十、变更记录

| 日期 | 变更 |
|---|---|
| 2026-10-21 | 初版。基于两边代码与文档只读检查；修正「`Op` 186 变体」「动作原语 30 个」「`supported:false` 标记」三处早期口误。 |
