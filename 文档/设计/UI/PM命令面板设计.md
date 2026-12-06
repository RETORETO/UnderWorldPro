# PM 命令面板（PM Pad）设计

> 状态：**✅ 已落地**（2026-11-08 核查：`Script/UI/Pm/PmPad.cs` 1030 行 + `PmPadSpecs.cs`，`ArenaOl` 已接线 `F3` 开关，`PmPadTests.cs` 三组守门）｜设计稿 2026-10-31 第一版
> ※ 本文保留为**设计依据**，不再作为待办
> 对象：把现在的 `~` 文本框（`Scenes/Net/ArenaOl.tscn` 的 `CommandInput`）升级为**可视化命令面板**
> 依据：`Script/Manager/PMCommandManager.cs`（27 条命令）、`Script/UI/ArenaOl.cs`（入口与拾取能力）、`Script/UI/Layers.cs`（层级预算）

---

## 一、结论先行

| 问题 | 结论 |
| --- | --- |
| 面板做成游戏内置还是额外窗口？ | **内置浮层（同一 canvas 内的非模态窗）**，形态做成"窗口"，但**不**开真 OS 窗口 |
| 为什么不选额外窗口？ | Web 端物理上做不到（引擎强制嵌入）；桌面端要做到就得**全局**关 `embed_subwindows`，会把调查/对抗/破平/排序/选卡等**全部现有弹窗**一起变成系统窗口；且**跨窗口之后"点场上卡回填""把卡拖进面板"两个核心交互直接断掉** |
| 拥挤问题怎么解？ | 拥挤的根不是"没窗口"，是"面板必须常开"。方案是 **瞬时唤起 + 三档让位**（收起 60px 竖条 / 展开 960×760 两列停靠 / 拾取时降到 30% 不透明度并只留标题条） |
| 提效的关键是什么？ | **不是点选，是"一条命令只拼一次、可重复"**：实时命令预览 + 历史 + 预设宏 + 执行前自动 `snapmark`。只有点选而没有这四样，效率提升有限 |
| 要改 PM 命令层吗？ | **一个字都不改**。面板只是"命令拼装器"，唯一出口仍是把一行文本交给现有通道（`ArenaOl.SendPMBatch` → `DebugCommand` 意图 → 服务端 `TryExecuteCommand`） |

一句话：**面板是外壳，命令文本仍是唯一的"线"**。所有交互（点选、拖拽、按钮）最终都收敛成一行字符串 —— 这样服务端权威、日志可读、测试不用改、`PMCommandTests` 一行不碰。

---

## 二、三种形态的技术账（为什么否掉"额外窗口"）

| 维度 | A. 内置浮层（推荐） | B. Godot 原生子窗口 | C. 浏览器第二页面 + 桥 |
| --- | --- | --- | --- |
| 形态 | canvas 内可拖动 `Window`（embed=true） | 关 `embed_subwindows` 后的真 OS 窗口 | `window.open('pm.html')` + `postMessage` |
| Web 端 | ✅ 正常 | ❌ 不可能（HTML5 无多窗口，引擎强制嵌入） | ⚠️ 可行，但被弹窗拦截器拦、被浏览器节流 |
| 桌面端 | ✅ 正常 | ✅ 可以 | ✅ 可以 |
| 端内一致 | ✅ 完全一致 | ❌ 两端 UX 分叉 | ❌ 完全两套 |
| 点场上卡回填 UID | ✅ 直接命中 | ❌ 鼠标在不同原生窗口，战场命中函数拿不到 | ❌ 跨文档，需要另造"卡牌列表"视图 |
| 拖卡进面板 | ✅ 同视口拖拽 | ❌ Godot 无跨原生窗口拖拽 | ⚠️ 只能 HTML5 DnD，卡面是 canvas 拿不到 |
| 改动半径 | 新增 3~4 个文件 + `_Input` 插入一段分支 | 改项目设置 ⇒ **全部 `Window` 弹窗行为变化** | 新增网页 + `JavaScriptBridge` 双向协议 + 快照序列化 |
| 结论 | **采用** | 否 | 仅作 P3 备选（另一个产品） |

### B 被否的完整理由（不是"麻烦"，是"会连坐"）

1. **只有项目级开关，没有逐窗口开关**：Godot 4 的 `display/window/subwindows/embed_subwindows` 是全局设置（`Window` 类没有"本窗口强制原生"的属性，截至 4.4 文档）。一旦关掉，本工程现有的全部 `Window` 节点弹窗（`TargetSelectionWindow` / `CombatWindow` / `ActivationChoiceWindow` / 触发排序窗 / 选卡窗 / `ChoicePromptPanel`…）在桌面端会**集体变成系统窗口**：焦点、`exclusive`、模态、输入法、Alt+Tab 全部换一套行为。
2. **跨原生窗口的拾取与拖拽在引擎层没有支撑**：本项目所有命中判定都基于视口坐标（`PickFieldCardAt(Vector2)`，`ArenaOl.cs:6170`）。鼠标在 A 窗口时，B 窗口收不到事件；`CardUI` 的拖拽也不可能跨窗口延续。
3. **焦点冲突会放大现有坑**：`ArenaOl` 里已经踩过"命令框抢焦点 ⇒ 空格让过 / F1·F2 切视角失效"（`ArenaInputFocusTests` 整套用例就是为它写的）。真独立窗会让"焦点在哪个窗口"变成更难判的问题。
4. **Web 是主发布目标**：真窗口方案在 Web 上等于零，等于给两套 UI 写两遍。

---

## 三、形态设计：PM Pad

### 3.1 三档让位

| 档 | 尺寸 | 触发 | 说明 |
| --- | --- | --- | --- |
| **收起** | 60×160 竖条（贴右边缘） | 默认态 / 执行完毕后 1.5s 自动收 | 只显示"PM"与上次命令的图标，**不再遮挡战场** |
| **展开** | 960×760 **两列**，右边缘停靠（可拖动到左/下） | 点竖条 / `~` / 快捷键 | 内容区三页签：`指令` / `控制台` / `历史` |
| **让位** | 展开态降到 `modulate.a = 0.30`，只保留标题条可见 | 进入拾取态或拖拽态 | 让玩家看清目标卡；退出拾取 0.4s 后恢复。**这是内置方案独有的优势**，独立窗口做不到"半透明让位" |

- 位置/尺寸/页签/不透明度写 `user://pm_pad.cfg`（Web 落 IndexedDB，可接受）。
- 主题一律走 `Script/UI/UITheme.cs`，禁止字面量（项目红线）。

### 3.2 唤起方式（不破坏现有习惯）

| 键 | 行为 | 理由 |
| --- | --- | --- |
| `` ` `` / `~` | **完全不变**：仍开关 `CommandInput` 文本框（手敲脚本用） | `ArenaInputFocusTests` 的源码契约锁死了 `_Input` 里那行 `IsCommandToggleKey` 分支；且老习惯零迁移。**P0 落地时改为"两入口并存"**（原计划让 `~` 开面板，实测没必要：文本框本身就是"控制台页签"） |
| `F3` | 展开 / 收起 PM Pad（图形面板） | 与 `~` 分工：一个敲脚本，一个点选拖拽 |
| `Esc` | 拾取态 → 退出拾取；非拾取 → 无动作（不吃键） | 与弹窗习惯一致；非拾取时不吞键，避免影响别的窗口 |
| 右键 | 拾取态 → 退出拾取（不清已填） | 防御性 |

### 3.3 面板结构

```
┌──────────────────────────────────────────────┐
│ PM Pad        [执行身份: 甲 ▾]   [×]  ── 标题条 │  ← 让位时只留这一行
├──────────────────────────────────────────────┤
│ [指令] [控制台] [历史]                        │  页签
├──────────────────────────────────────────────┤
│ ▸ 抽牌 / 移动                                 │  分组（可折叠）
│   ┌ draw ────────────────────────────────┐   │
│   │ 玩家[甲▾] 数量[ 1 ] ⊕卡号[        ]   │   │  ← 槽位行
│   │                    [执行]             │   │
│   └───────────────────────────────────────┘   │
│   ┌ move ────────────────────────────────┐   │
│   │ 卡[ ⊕ 点我选卡 ] 到[争夺区1▾] [执行]   │   │
│   └───────────────────────────────────────┘   │
│ ▸ 状态（伤害/治疗/消灭）                       │
│   ┌ kill ────────────────────────────────┐   │
│   │ 卡[ inst_37  JC015   ] ⊕  [ KILL ]    │   │
│   └───────────────────────────────────────┘   │
├──────────────────────────────────────────────┤
│ 将执行： kill card inst_37          [复制][⭐] │  ← 实时命令预览（可手改）
├──────────────────────────────────────────────┤
│ 回执： ✔ 已造成 2 点伤害 → 防御 0，移入墓地    │  ← 来自 IntentResult.Error / 日志
└──────────────────────────────────────────────┘
```

**四段铁律**：
1. `执行身份` 跟随 `_actingSeat`（默认 = 当前视角座位，`ArenaOl.cs:531`），本地双座位测试可手动切 —— 因为 `DebugCommand` 是**以某条会话的身份**上行的（`SendPMBatch` → `SendIntentAs(_actingSeat, …)`，`:4560`）。
2. 每张"指令卡"= 一条命令；卡片之间**互斥不叠加**，一次只武装一张。
3. 底部"将执行"行**永远可见、永远可手改**：这是"面板教你写命令"的通道，也是排错入口。
4. 回执区显示服务端真实错误（`IntentResult.Error`），**不自己编提示**。

---

## 四、核心机制一：槽位（Slot）与 Schema

每个命令声明为一串带类型的槽位，UI 由 schema 生成 —— **加命令只加一行 schema，不写新窗口**。

```csharp
enum PmSlotKind { Player, Card, Code, Area, Count, Step, Enum, Text }
record PmSlot(string Key, PmSlotKind Kind, string Label, bool Optional = false, string[] Values = null,
              string[] Labels = null, bool AreaAware = false, string Placeholder = null, int Row = 0);
record PmAction(string Variant, string Label, PmSlot[] Slots);      // 一个**分支** = 面板上一行 + 一个「执行」
record PmSpec(string Cmd, string Group, string Title, PmAction[] Actions, string Help);
```

> **一个命令可以有多个分支**（`PmAction`）。分支不是"多排一行"：它们各有自己的「执行」按钮，
> 点哪行发哪条。这样 `draw` 的"抽 N 张"与"按编号找 1 张"不会因为"填了哪个就猜哪个"产生歧义。

| Kind | 控件 | 取值来源 | 产出文本 |
| --- | --- | --- | --- |
| `Player` | 下拉 甲/乙 | 1/2 | `1` |
| `Card` | 输入框 + `选卡` 按钮 | 实例 UID（**优先**）或卡号 | `inst_37` |
| `Code` | **纯输入框**（无选卡按钮） | 卡号 `JC015` | `JC015` |
| `Area` | 下拉 + `点选` 按钮 | 1..N（1-based） | `2` |
| `Count` | `LineEdit` + `[−][+]`（**禁 `SpinBox`**，Web 红线） | 正整数 | `3` |
| `Step` | 下拉 13 项 | `TurnManager.TurnPhase` 枚举名 | `EndRecover` |
| `Enum` | 下拉 | schema 内联 | `hand` / `decktop` … |
| `Text` | 输入框 | 自由文本（地区编号 `DQ001`） | `DQ012` |

> `Card` 槽产出**实例 UID** 是硬口径：`damage`/`trauma`/`heal`/`kill`/`tap`/`untap`/`flip`/`covert` 只认 UID（`PM命令说明.md` §7.2/§7.3）；而 `move`/`attach`/`seal` 也接受 UID 且**只有 UID 才能避开"同名随机挑一张"**（§7.9）。面板一律填 UID，卡号只做展示副标题。

> `Code` 与 `Card` 分开是**为了挡住一个陷阱**：`draw` / `setassetfromdeck` 的卡号槽服务端要的是编号，点场上卡填进去的是 `inst_x`，必然被拒。所以卡号槽只能是手填框，**不给选卡按钮**。

### 4.1 命令 → 控件映射（全 25 条，含代码里存在但文档未列的 `snapmark`/`snaprestore`）

「分支」列有两个名字的，就是**两行、两个「执行」按钮**；写「—」的是单分支（按钮就写"执行"）。

| 命令 | 分组 | 分支（行首标签） | 槽位 | 备注 |
| --- | --- | --- | --- | --- |
| `draw` | 抽牌 / 移动 | 抽牌 / 找牌 | Player+Count? ／ Player+Code | 找牌固定 1 张（不算抓牌，空库不判负） |
| `move` | 抽牌 / 移动 | — | **Card** ／ Enum(到)+Player? | **拖拽主入口**（见 §五）。**面板没有"搜索域玩家"下拉**：UID 检索是全局命中，服务端要的那个 token 由视角座位补。牌库顶/底是**目标本身**（`decktop`/`deckbottom`）；第二行不带按钮、缩进对齐 |
| `setassetfromdeck` | 抽牌 / 移动 | 按张数 / 按卡号 | Player+Count? ／ Player+Code | 张数留空＝1 张（服务端强制要这个 token） |
| `returnhandtodeck` | 抽牌 / 移动 | — | Player | 按原顺序放回牌库底，不洗牌 |
| `jumpto` | 阶段 | — | Step, Area? | 仅 `Combat*` 需要 Area（写成名字后缀） |
| `attach` | 附属 / 封印 | — | Card + **CardOrArea** | 【2026-11-30】合并"到卡/到地区"：点卡＝宿主、点地区卡/地区槽＝填「地区 N」并改写成 `attacharea` |
| `seal` | 附属 / 封印 | — | Card + **CardOrArea** | 同上，改写为 `sealarea`；代码里没有 `unseal`（`attacharea`/`sealarea` 两张卡已从面板移除，命令层保留） |
| `damage` | 状态 | — | Card, Count | 只对**场上卡**（手牌不吃伤害/创伤） |
| `damagearea` | 状态 | — | Area, Count | area 索引 **0-based**，面板显示"第 1 个"并自动 −1，**不把坑传给用户** |
| `trauma` | 状态 | — | Card, Count | 每个「创伤标志」使防御上限 -1（2026-11-16 起） |
| `traumaarea` | 状态 | — | Area, Count | |
| `kill` | 状态 | — | Card | 用户主诉的"输入框 + 按钮"原型 |
| `tap` / `untap` / `flip` | 状态 | — | Card | 单项按钮 |
| `reset` | 状态 | — | — | 破坏性（按钮描红） |
| `addarea` | 查看 / 场地 | — | Count? | 世界牌库空则无效 |
| `replacearea` | 查看 / 场地 | — | **Text(地区编号), Area** | 旧地区回卡组底、区内卡归位、标记清零；**卡组无该编号 ⇒ 命令无效**。两个参数**都是"数字样"但含义不同**：第一个是 `DQ001..DQ029`，第二个才是地区号 |
| `list` | 查看 / 场地 | — | — | 输出到日志，不弹窗（帮助文案贴在按钮右侧） |
| `deck` / `printdeck` | 查看 / 场地 | — | Player? | 索引 0 = 牌库顶 |
| `help` | 查看 / 场地 | — | — | 输出到日志 |
| `snapmark` / `snaprestore` | 安全 / 回滚 | — | — | **面板的安全网**（见 §七） |

**已从面板移除、但服务端命令仍在**（`~` 手敲照旧可用；面板不再给入口是因为它们在实战里用不上，
或者本来就不该由人来手工触发）：

| 命令 | 移除原因 |
| --- | --- |
| `player1draw` / `player2draw` | 早期命令，`draw <玩家>` 完全覆盖 |
| `damage hand` / `trauma hand` | 手牌不能造成伤害/创伤（规则口径） |
| `heal` / `covert` | 单卡微调，实战用不上 |
| `investigation` / `battle` / `power` | 三种"当场直接发起"的对抗，正常玩法由卡牌驱动 |
| `secretduel` / `curb`（含 `detach`） | 同上：面板不承担对抗/结附的拆卸 |

### 4.2 版面：**两列**，一行一个「执行」按钮（2026-11-13 改造）

- 面板宽 **960**（原来 480 单列），指令卡分两列；**按分组整块分配**（累计高度过半才换列）——
  按序号劈半会让两列一高一矮，按高度交替会把同一组劈到两列、两列顶部各挂一条一模一样的组标题。
- **每个分支一行，行首就是「执行」**，其后才是该分支自己的参数：

  ```
  [执行] 抽牌  玩家[玩家1▾] 数量[− 默认1 +]
  [执行] 找牌  玩家[玩家1▾] 卡号[JC015]
  ```

- 多分支的命令，按钮后跟一个金色短标签（`抽牌/找牌`、`按张数/按卡号`），
  否则两个「执行」长得一模一样，用户只能靠试。
- **唯一允许"分支内再拆视觉行"的是 `move`**：4 个控件一行装不下，第二行不带按钮、按 64px 缩进
  对齐到参数位（视觉上仍属于同一条命令）。

四条实现约束（全部踩过，别再改回去）：

| 约束 | 原因 |
| --- | --- |
| 槽位标签用**自然宽度**、**禁 `ClipText`** | 开了以后 `Label` 最小宽度变 0，在 `HBoxContainer` 里被压成一条缝（实测"玩家"/"数量"完全消失） |
| `Count` 数字框 50px、`−/+` 各 22px | 一行常要放"玩家 + 地区 + 点数"三组 |
| `LineEdit` 覆写 `minimum_character_width = 2` | 默认 4 个字符 ⇒ 76.5px；两列里一行要塞两个输入框 + 两个按钮，必然顶出卡片 |
| 下拉框套 **`FitWidth` 定宽裁剪壳**（`Control` + `ClipContents`，110px） | `OptionButton` 的最小宽度＝**最长候选文字**（`jumpto` 的 `CombatInvestigation` 要 300+px），`ClipText` 只影响绘制、不减最小宽度；不套壳会把整列顶到 512px、右列内容被裁一半 |

另：地区数为 0 时下拉给一条「无地区」占位项（值空 ⇒ 执行时报「缺地区」），比空白下拉框更不像坏掉。

有测试守着：

| 用例 | 守什么 |
| --- | --- |
| `PmPadSpecTests.TestSpec_一分支一行且分支命令必须拆开` | 单分支命令不许拆行；`draw/setassetfromdeck/attach/seal` 必须真的两个带标签的分支 |
| `PmPadContractTests.TestContract_两列且执行按钮逐行生成` | 列数＝2；按钮必须在 `foreach (action)` 里且绑 `(spec, action)`；只有第一行放按钮 |
| `PmPadViewTests.TestPad_指令卡分两列` | 两列都非空且卡片总数守恒 |
| `PmPadViewTests.TestPad_分支槽位互不干扰` | 分支槽位键必须带分支名（`draw/take/code`），同名字段不能互相覆盖 |

---

## 五、核心机制二：武装（Armed）状态机

### 5.1 为什么不能只靠"光标在输入框内"

用户的原设想是"光标在输入框里 → 点场上的卡就自动填入"。这条规则单独用**不安全**：面板是常驻的，用户很可能就是在正常打牌，此时点卡不该被面板吞掉。所以必须引入显式的**武装态**，并且武装必须有**三重可见性**：

1. 槽位描边呼吸（金）；
2. 面板顶部横幅：`正在选卡 · 点场上任意卡 · Esc 取消`；
3. 战场候选目标**金描边**（复用 `CardUI.SetTargetHighlight`，出牌拖拽已在用，`ArenaOl.cs:5335`）。

### 5.2 状态机

| 当前 | 事件 | 下一态 | 副作用 |
| --- | --- | --- | --- |
| `Idle` | 点槽位 `⊕` | `ArmedCard` / `ArmedArea` | 面板降透明度（让位）、候选描金、吞下一左键 |
| `Idle` | 点进某个 `Card` 槽的输入框 | `ArmedCard`（隐式） | 同上，允许直接手打字 |
| `Armed*` | 左键命中合法目标 | `Idle` | 回填槽位 → 卡片预览行刷新 |
| `Armed*` | 左键命中**非法**目标 | `Armed*` | 只抖动提示，不退出（避免"点空就丢"） |
| `Armed*` | `Esc` / 右键 / 点面板内空白 | `Idle` | 不清已填值 |
| `Armed*` | 左键按下并移动 > 6px | `Dragging` | 起拖（见 §六） |
| `Dragging` | 抬起 | `Idle` | 解析落点 → 回填或直接执行 |
| 任意 | 切视角（`SwitchViewSeat`） | `Idle` | 武装作废（视图变了，坐标/座位都变） |

### 5.3 拾取覆盖范围（现有函数不够，需要**新增**而非修改）

| 目标 | 现有能力 | 处置 |
| --- | --- | --- |
| 争夺区 / 附属区 / 资产区角色 | `PickFieldCardAt`（`:6170`，**刻意不含手牌**） | 直接复用 |
| 手牌 | `PickHandCardAt`（`:1614`） | 组合 |
| 秘社卡 | `_councilCardUIMap` | 组合（与 `PickLegalActivationTargetAt` 同款 ZIndex 比较法） |
| 争夺区槽位 | `_areaSlots` / `PickLegalActivationAreaAt` | 复用矩形命中 |
| 牌库 / 墓地 / 堆叠 | 容器面板命中 | P1 只做"区域级"（点区域 = 该区域第一张），精确到张放 P2 |

**做法**：新增 `PmPickAnyAt(Vector2)` 组合上述来源，**不改** `PickFieldCardAt`（它被 460+ 处调用，语义"不含手牌"是刻意的）。

### 5.4 `_Input` 插入点（顺序即安全）

`ArenaOl._Input` 现在的顺序是"摘焦点 → 面板放行 → 调度多选 → 对抗分配 → 多选 → 遏制 → 选卡窗 → 选目标 → 激活拖拽 → `~` 开关"。PM 分支必须插在**最前面**（紧跟摘焦点之后），但要满足两条硬约束：

1. `ReleaseCommandInputFocusOnClickOutside(focusMb.GlobalPosition)` 与 `@event is InputEventKey key && key.Pressed && !key.Echo && IsCommandToggleKey` 这两行的**字面量与相对顺序不能动**（`ArenaInputFocusTests.TestFocus_键盘守卫源码契约` 用 `IndexOf` 卡这两行）。
2. 武装态下**不能**让"点框外摘焦点"生效，否则躲不过"点了卡、输入框失焦、IME 断开"。做法：在 `ReleaseCommandInputFocusOnClickOutside` **函数体内**首行加 `if (PmArmed) return;` —— 调用点不动，`_commandInput.ReleaseFocus()` 字面量仍在。

---

## 六、核心机制三：拖动即 MOVE

### 6.1 不开启 `CardUI.CanDrag`

争夺区/资产区现在是 `CanDrag = false`（`:3918` / `:3969`），打开会把 30+ 张卡卷进 `ResolveHandDragDrop` 的落点解析，风险外溢。**PM 拖拽自绘**：`PmPad` 侧维护 `_dragUid` + `_dragGhost`，`_Input` 里起手、`_Process` 里跟随、抬起时解析落点。走的是同一条 `_Input` 前置分支，与内建拖拽互不干扰（武装态下内建拖拽本来就被 `AcceptEvent` 吞掉）。

### 6.2 落点语义表

| 拖到 | 产出 | 说明 |
| --- | --- | --- |
| 争夺区槽 N | `move <p> <uid> N` | 槽位高亮 + 悬浮标签"N" |
| 手牌区 | `move <p> <uid> hand` | |
| 墓地 | `move <p> <uid> grave` | |
| 牌库（默认） | `move <p> <uid> deck bottom` | |
| 牌库上沿（上 1/4） | `move <p> <uid> deck top` | 或用 `Shift` 修饰键 |
| 资产区 | `move <p> <uid> asset` | 保留状态 |
| 得分区 | `move <p> <uid> score` | |
| 面板上的**指令卡**（如 KILL） | 填该卡到该槽 | 默认**只填不执行**；按住 `Ctrl` 才"落下即执行" |

`<p>` = 源卡当前 `OwnerId`（不是视角座位）—— 因为 `move` 的第一个玩家参数同时决定"搜索域"，用 `OwnerId` 才不会跨玩家搜不到。

### 6.3 为什么要"拖放只填不执行"

破坏性命令（`kill` / `reset` / `snaprestore` / `addarea`）误触代价高，且本项目**没有命令级 undo**。所以：拖放默认只填槽，执行永远需要一次明确的按钮/`Enter`。要"滑一下就生效"的强迫症用户可以按 `Ctrl`。

### 6.4 `move` 的另一种入口：整面板"移动模式"

点 `move` 卡片的 `[进入移动模式]` → 战场进入 `ArmedCard`，此后**每次拖拽都产出一条 `move`**，连续布局不用反复点按钮（铺场场景：连拖 5 张）。退出：`Esc` 或再点一次。

---

## 七、效率的真正来源：预览 / 历史 / 宏 / 安全网

用户说"调用起来效率不高"。面板如果只做到"点选代替打字"，效率提升有限（一条命令省 3 秒）。真正提效的是这四件：

| 机制 | 做法 | 收益 |
| --- | --- | --- |
| **实时预览** | 底部永远显示"将执行的完整命令"，可手改 | 边用边学；排错时能直接看出拼错了哪个 token |
| **历史** | 最近 50 条（含来源：面板/手打），`↑` 复用、可存为宏 | 重复操作用 `↑回车` 两次按键 |
| **预设宏** | 把多条命令存成命名脚本（如"开局铺场"8 条），一键执行 | 单人复现场景从 2 分钟降到 2 秒。**这是原文本控制台有、但没人愿意用的能力**（要手写） |
| **安全网** | 执行前自动 `snapmark`（默认开，可关）；面板常驻 `[回滚]` 按钮 = `snaprestore` | 已有能力（`ExecuteSnapMark/ExecuteSnapRestore`），接上按钮即可把"手抖成本"降到 0 |

> 宏的存储：与"预设"一起进 `user://pm_pad_macros.json`（纯字符串数组，不进仓库、不参与打包），首版内置 3 个示例（开局铺场 / 全员净化 / 快速进对抗）。

---

## 八、视觉与层级（`Layers.cs` 预算内）

`900–999` 现在只有 `CommandInput = 900`。PM Pad 与之**互斥可见**（同一入口的不同页签），因此**共用 900 带**，仅在其上方留出内部次序：

| 新常量 | 值 | 用途 | 与相邻关系 |
| --- | --- | --- | --- |
| `PmPad` | 910 | 面板本体（含收起竖条） | > `CommandInput`(900)，不与下拉弹层冲突 |
| `PmPadBanner` | 912 | 顶部"正在选卡"横幅 | 必须压面板 |
| `PmDragGhost` | 918 | 拖拽残影 | **必须压面板**，否则拖到面板上方就"看不见手" |

- 战场候选描金**不新增层**：走 `CardUI.SetTargetHighlight(true)`（卡自身层，`:5335` 已有）。
- 面板内下拉/浮层的层号是**窗口局部命名空间**（同 `TriggerOrderDrag = 1500` 的先例），不占战场预算。
- `PanelContainer` 堆三个子控件的坑（`PanelContainer` 会吞标题）⇒ 面板骨架用 `Panel` + 绝对 offset（项目已有此结论）。

---

## 九、测试与契约（不能碰的清单）

| 契约 | 文件 | 面板必须怎么做 |
| --- | --- | --- |
| `TryExecuteCommand(cmd, out error)` 签名与 27 条 `case` | `PMCommandTests` | **不改**。面板只拼串 |
| `_Input` 里两行字面量的顺序（摘焦点 < `~` 开关键） | `ArenaInputFocusTests:147-151` | 新分支插在两者之间/之后；不动那两行 |
| `focus is LineEdit \|\| focus is TextEdit` 守卫 | `ArenaInputFocusTests:132` | 面板输入框用 `LineEdit` ⇒ 自动被让行，不用改守卫 |
| `实例 ID 必须跟随 CardTextVisibility` | `UiTextFixTests:543` | "显示实例ID"开关**直接调 `CardTextVisibility.Set()`**，不新开第二套开关 |
| `move 1 {uid} grave` 上行链路 | `LocalMatchFlowTests:499` | 面板产出的文本与手打逐字一致（同一个 `SendPMBatch`） |
| 禁 `SpinBox` / 禁 `ToLower` 等 | 项目 Web 红线 | 数量用 `LineEdit + [−][+]`；比较用 `StringComparison.Ordinal` |
| 测试挂 UI 节点 | 记忆条目 | 用 `P5LayoutMathTests.AttachForTest()` 或 `GameManager.Instance`，**不用 `tree.Root`** |

**新增测试（建议 3 个套件）**：
1. `PmPadSpecTests`：25 条命令的 schema 全覆盖、产出的命令文本能被 `PMCommandManager` 成功解析（**闭环**：拼串 → `TryExecuteCommand` → `ok`）。
2. `PmPadArmTests`：武装态吞左键、`Esc` 退出、切座位作废、非法目标不退出。
3. `PmPadContractTests`：源码契约（`_Input` 顺序、`PmArmed` 早退、层级常量取自 `Layers`）。

---

## 十、分批施工（不改命令层，只加外壳）

| 批 | 内容 | 产出 | 验收 |
| --- | --- | --- | --- |
| **P0** | 面板骨架 + schema + 25 条指令卡 + 实时预览 + 执行 + 回执 + 收起/停靠/持久化 | 所有命令能"填表单"发出 | 面板发的每条命令与服务端日志逐字一致；`PMCommandTests` 全绿不动 |
| **P1** | 武装态（`ArmedCard`/`ArmedArea`）+ `PmPickAnyAt` + 三重可见性 + 让位 | 点选回填 | `kill`：点 `⊕` → 点场上卡 → 点 KILL → 3 次点击完成（今天要打 20 字） |
| **P2** | 自绘拖拽 + 落点表 + 移动模式 + 历史 + 宏 + `snapmark` 自动保护 | 拖拽即 MOVE | 铺场 5 张全拖拽完成，**0 次手打**；误操作可一键回滚 |
| **P3**（可选） | 独立窗实验（仅桌面 + `--single-window` 对照）或 C 方案浏览器第二页 | — | 只在确认 P0–P2 不够用时启动 |

工作量粗估（相对量）：P0 ≈ 4，P1 ≈ 3，P2 ≈ 4，P3 ≈ 6。**P0+P1 就解决了"效率不高"的 80%**，P2 才是"手感"。

---

## 十一、明确不做

1. **不做真 OS 独立窗为默认形态**（理由见 §二）。
2. **不新增/不修改任何 PM 命令**，包括"顺手补 `unseal`"——那是 `PMCommandManager` 的独立议题，不夹带。
3. **不做命令级 undo**（用 `snapmark`/`snaprestore` 代替）。
4. **不做权限/身份校验**：PM 是开发者工具，`DebugCommand` 现状无权限分级，面板保持一致（不要在 UI 层假装有权限）。
5. **不在 Web 端做浏览器第二页**，除非 P3 立项。

---

## 十二、落地记录（P0 + P1 已实施，2026-10-31）

### 12.1 文件清单

| 文件 | 角色 |
| --- | --- |
| `Script/UI/Pm/PmPadSpecs.cs` | schema（25 张指令卡）+ **唯一的命令拼装器**（纯逻辑、零 Godot 依赖） |
| `Script/UI/Pm/PmPad.cs` | 面板视图：三档形态 / 页签 / 槽位控件 / 实时预览 / 回执 / 历史 / 位置持久化 |
| `Script/UI/ArenaOl.cs` | 接入：`CreatePmPad` / `TogglePmPad(F3)` / `OnPmExecute` / 拾取状态机 / `PmPickCardUidAt` / `PickPmAreaAt` |
| `Script/UI/Layers.cs` | `PmPad=910` / `PmPadBanner=912` / `PmDragGhost=918(预留)` |
| `Script/Tests/PmPadTests.cs` | 4 套件 28 用例（schema 对齐 / token 形状 / 面板状态机 / 源码契约 / 意图链路） |

### 12.2 与设计稿的差异（都是落地时的实测修正）

| 设计稿 | 实际 | 原因 |
| --- | --- | --- |
| `~` 升级为"开面板" | `~` 保持文本框，面板走 `F3` | 文本框本身等价控制台页签；两入口并存成本为零，还能少改一处被测试锁死的分支 |
| 面板三页签（指令/控制台/历史） | 两页签（指令/历史） | 控制台＝`~` 那个框 |
| 拖拽即 MOVE | **未做（P2）** | 自绘拖拽 + 落点表 + 残影是独立一批；P0/P1 已经解决"要打 20 个字"的痛点 |
| `attach/seal` 带可选玩家参数 | **不带玩家参数** | 代码为准：`PMCommandManager.cs` 第 1334 行注释明确回退过；`PM命令说明.md` §4.5 已过期 |

### 12.3 实测踩到的三个 UI 坑（有长期价值）

1. **`Panel` 不会被子节点撑高**：指令卡一开始全部叠在同一个 y 上（截图里文字糊成一片）。
   → 指令卡容器必须用 `PanelContainer`（只塞一个 `VBoxContainer` 时安全；记忆里"塞三个子控件标题被吞"是另一种情况）。
2. **HBox 里的按钮会跟着行宽被拉长**：数量行的 `−` / `+` 变成两条大灰条。
   → 数量这一组要整体塞进 `SizeFlagsHorizontal = ShrinkBegin` 的内层 `HBoxContainer`。
3. **44px 竖条放不下"Esc 取消"**：右侧被裁掉半截。
   → 竖条加宽到 60px、文案压到"选卡中 / Esc"，详细说明交给顶部横幅。

### 12.4 验收证据

| 项 | 结果 |
| --- | --- |
| 编译 | `dotnet build` 0 警告 0 错误 |
| 新套件 | 4 套件 / **28 用例全绿**（含"面板 → DebugCommand 意图"链路 + 身份跟随视角座位） |
| 全量回归 | **200 套件 / 1782 用例 / 0 失败**（`>>> 全部逻辑正确性测试通过`，耗时约 204s） |
| 真机渲染 | 真窗口截图确认：指令卡逐行排列、槽位行对齐、让位时只剩竖条 + 顶部横幅 |
| 未覆盖 | 真实对局里点选回填（需人工手测）；拖拽（P2 才做） |

### 12.5 下一步（P2 建议顺序）

1. 自绘拖拽 + 落点表（`CardUI.CanDrag` **不要**开，走 `_Input` 前置分支）；
2. 历史 / 预设宏（`user://pm_pad_macros.json`）；
3. 危险命令执行前自动 `snapmark`（已有命令，接个开关即可）。
