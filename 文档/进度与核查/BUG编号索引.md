# BUG 编号索引（腾讯文档《隐秘世界电子版UWRO测试文档》·「效果系统测试」F 列）

> **用途**：把「人报的 bug」与「机器防线」对上，回答两个一直说不清的问题——
> 「这条 bug 修了没有回归用例？」「这张卡为什么全绿了还是坏？」
>
> **编号规则**：`B-<卡号>-<该卡内序号>`。**只增不改**：同一条 bug 修好后又出新问题 ⇒ 新序号，不复用。
> 用例里用注释标注 `【B-JC066-1】`（可带后缀，如 `【B-JC114-3·2026-10-30 实测】`）；`BugIndexAuditTests` 断言「本表状态为『已修』的编号，必须能在测试源码里找到锚点（或登记在缺锚点清单里）」。
>
> **来源与边界**：2026-10-29 由 AI 从云文档**只读抓取**生成（64 条），**未回写云文档**；
> 云文档 E 列「人工检查效果」现状是 278 行 ✅ / 1 行 ⬜，而 F 列有 63 行同时写着 bug ⇒ 该列已退化成「看过」，
> 不能当覆盖率证据。状态列以本表为准。
>
> **状态口径（2026-11-03 修订）**
> - `已修` = **用户确认已修**。证据分两级：有 `【B-xxx-n】` 锚点的算「有回归守护」；在「已修但缺回归锚点」清单里的算「已修·待补用例」。
> - `未修` = 该条自身文字明确写着"未修/后续再改/偶现仅防护"，或描述为空无法确认。
> - 门禁三条（`BugIndexAuditTests`）：① `已修` 且**不在**缺锚点清单 ⇒ 必须有锚点；② **反向**：有锚点的编号不得标 `未修`（已有用例守着却说没修）；③ 缺锚点清单必须与明细互不矛盾，且条数 ≤ 基线（只许降）。
>

## 状态汇总

| 状态 | 条数 | 说明 |
|---|---|---|
| 已修 | 105 | 2026-11-03 两轮翻正：第一批 49 条（原「未修」54 条中，另 5 条自身文字写明"后续再改/偶现仅防护/无描述"暂留）；第二批 4 条（`B-JC034-2`/`B-JC044-1`/`B-JC079-1`/`B-JC082-1`，用户 2026-11-03 晚确认已修）。**其中 12 条尚无 `【B-xxx-n】` 回归锚点**（全部只能真机手测），见下节清单 |
| 暂缓 | 2 | `B-JC047-1`（用户 2026-11-03：「无法复现」⇒ 暂缓，防护代码保留）、`B-JC115-1`（临时费用系统整体未做完，用户口径暂缓） |
| 未实现 | 1 | `B-JC125-1`（构筑级规则，非场上效果） |

合计 108 条。2026-12-03 新登记的 3 条共享缺陷已通过生产路径回归。

## 防线汇总（谁应该防住这类问题）

| 防线 | 条数 | 状态 |
|---|---|---|
| ⑤ 真实卡行为用例 | 27 | 已落地（批5：21/39） |
| ⑧ **L2 呈现判据** | 6 | 已落地（2026-10-30 起含**答者座位路由** `TestSeatRouting_…`） |
| ⑨ **L3 细节判据** | 3 | 已落地（2026-10-29：文案串台 / 快照延后不丢 / 暗藏者翻面） |
| 人手（UI 表现） | 16 | 只能人工（只剩 L4 美观 + 未验的具体表现） |
| ③ 事件矩阵 | 7 | 待落地（批3） |
| ④ 候选集断言 | 7 | 待落地（批4） |
| ① 模态一致性 | 4 | 已落地（批1） |
| ② 费用时点 | 2 | 待落地（批2） |
| 需新判据（优先权顺序） | 1 | 待落地 |

## 已修但缺回归锚点（基线 12，只许降）

> 本节是 `BugIndexAuditTests` 的**豁免基线**：列入的编号视为「用户已确认修复、但 `Script/Tests/` 里还没有 `【B-xxx-n】` 锚点」（锚点可带后缀，如 `【B-JC114-3·2026-10-30 实测】`）。
> 门禁规则：① 条数**只许降**，不得新增条目；② 某编号一旦在测试源码里出现 `【编号】` 锚点，**必须**从本节删除（否则红）；③ 本节条目的明细状态必须是「已修」。
> 「建议挂的套件」由明细表「应由谁防住」自动映射，等价于**这条 bug 的回归用例该写在哪**。

| 编号 | 卡 | 建议挂的套件 |
|---|---|---|
| `B-JC026-1` | JC026 洛特尼科夫 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC031-1` | JC031 唤灵师 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC044-1` | JC044 灾难使者 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC052-1` | JC052 终焉的诗寇蒂 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC053-1` | JC053 鸣钟教派徽记 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC057-1` | JC057 监控员 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC062-1` | JC062 调查档案 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC062-2` | JC062 调查档案 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC063-1` | JC063 警车追捕 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC064-1` | JC064 戒严 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC065-1` | JC065 审问嫌疑人 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |
| `B-JC108-1` | JC108 乔治·帕佐，织梦人 | 只能真机手测（`GuiInputSmokeTests` 可覆盖一部分） |

## 明细

| 编号 | 卡 | 问题（首行摘要） | 状态 | 应由谁防住 |
|---|---|---|---|---|
| `B-JC011-1` | JC011 德莫斯提尼，大魔法师 | 声望添加了多个势力标记 | 已修 | ③ 事件矩阵 |
| `B-JC016-1` | JC016 执行部精锐（杀伤关键词） | 【2026-10-30·用户要求排查同类条件效果时发现】杀伤加成（`CombatManager.KillBonus`）只判"同控制者 + 是角色"，**已横置、根本没出战力**的杀伤角色照样把 N 加进可分配伤害。卡文明写"拥有杀伤的角色**如果参与了**战斗对抗并且获胜" ⇒ 必须走「参与」判定（未横置）。同时修掉调试命令 `battle`（`ResolveCombatFromDebug`）把杀伤**加两遍**（单机下游 `ResolveWinner` 已加过一次，实得 5 而非 4） | 已修 | 机器（⑤ `TestParticipation_横置的杀伤角色不加可分配伤害` / `TestParticipation_杀伤只算本方且只算本地区`） |
| `B-JC019-1` | JC019 弥尔顿的镇魔枪 | JC019现在变回无法拖拽的情况了 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC021-1` | JC021 狭路相逢 | 只丢失1个目标需要继续结算后续 | 已修 | ④ 候选集断言 |
| `B-JC022-1` | JC022 引路仙子 | 【2026-10-30·同上】卡文"当你赢得引路仙子**所参与**的战斗对抗时"，实现复用 `WinnerIsSelfInSameArea`（只看"本卡在本地区 + 本方获胜"）⇒ **已横置、没参战**的引路仙子也会抓牌。新增谓词 `WinnerIsSelfInSameAreaWithSelfParticipating`（争夺区 + 本方 + 角色 + 未横置），本卡改用它；威名/圣婴/庄严圣像卡文没写"参与"，继续用旧谓词 | 已修 | 机器（⑤ `TestParticipation_所参与的对抗必须声明参与谓词` / `…要求自身未横置` / `…不要求参与的旧谓词不受横置影响`） |
| `B-JC026-1` | JC026 洛特尼科夫 | UI错误 | 已修 | 人手（UI 表现） |
| `B-JC027-1` | JC027 花园地精像 | 变身效果后是附属/角色。可能要改成纯角色 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC031-1` | JC031 唤灵师 | ,吸血鬼角色死亡直接走随机弃牌了，需要玩家可选是否随机丢弃 | 已修 | 人手（UI 表现） |
| `B-JC034-1` | JC034 心兽之道 | 无法打出 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC034-2` | JC034 心兽之道 | 先做成触发效果了，影响不大的话后续改 | 已修 | ③ 事件矩阵 |
| `B-JC034-3` | JC034 心兽之道 | 【2026-10-30 实测】"令目标对手弃一张手牌"在**单机**下以**发动方视角**弹出：对手 6 张手牌被正面摊开发动方、还由发动方代点（应为对手自己选）。服务端一直发给正确座位，错在客户端呈现视角。同族：`B-JC114-1`（展示手牌要弹给对手） | 已修 | 机器（⑧ L2 呈现判据：`TestSeatRouting_请求答者与视角不一致时必须先切视角`） |
| `B-JC034-4` | JC034 心兽之道 | 【2026-10-30 实测】"吸血鬼角色参与了这次战斗对抗"原先按近似口径判定（地区内存在本方吸血鬼即可），**已横置、根本没参战**的吸血鬼也会让条件成立。正确口径＝参与对抗的卡必须**未横置**（横置不提供能力值）；后续同类「XXX 参与对抗」一律走同一判定 | 已修 | 机器（⑧ L2 呈现判据：`TestCombatWonAlly_已横置的吸血鬼不算参与对抗` + `TestCombatWonAlly_参与对抗判定的四条边界`） |
| `B-JC036-1` | JC036 初拥 | 类别被改为非人类还没测试（多个初拥互相抢） | 已修 | ⑤ 真实卡行为用例 |
| `B-JC037-1` | JC037 克里斯蒂娜·爱弗罗德 | JC037上场后派遣暗藏，没有获得黑眼 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC039-1` | JC039 王座会徽记 | 没有正确生效 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC041-1` | JC041 禁婆 | bug 现身没有刷新UI | 已修 | 机器（⑨ L3 刷新判据） |
| `B-JC041-2` | JC041 禁婆 | ，需要玩家按优先权顺序弃牌，第一个玩家没有弃牌结束第二个玩家不能弃牌 | 已修 | 需新判据（优先权顺序） |
| `B-JC043-1` | JC043 纵火狂 | 需要选择场上高亮卡而不是开UI | 已修 | 机器（⑧ L2 呈现判据） |
| `B-JC044-1` | JC044 灾难使者 | UI后续优化 | 已修 | 人手（UI 表现） |
| `B-JC044-2` | JC044 灾难使者 | 遏制窗口能输入最大值以上的遏制 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC044-3` | JC044 灾难使者 | 【2026-10-30 实测】遏制分配窗**不区分答者**：单机下以当前视角弹出且窗内不署名，玩家分不清"是我在移除自己的标志"还是"对方在移除"。服务端 `CurbRule` 本来就发给被遏制者，同 `B-JC034-3` 的视角根因；修法＝切到答者视角 + 确认条写明"红方/蓝方 的势力标志" | 已修 | 机器（⑧ L2 呈现判据：同上一条用例 + `CurbHintOf` 署名） |
| `B-JC044-4` | JC044 灾难使者 | 【2026-10-30 实测·三次】被遏制的玩家**点选场上地区完全无反馈**，且弹出的 UI 不符合既有语汇。根因**两层**：① GUI 层根本到不了槽位——Godot 4 `Viewport::_gui_call_input` 只调**命中控件**的 `_gui_input`，该控件 `mouse_filter=STOP` 就**停止、不往父传**；`AreaSlot` 的 `CardContainer`/`Player1Area`/`Player2Area`/`AreaCardUI` 全是默认 STOP，`AreaCardUI._GuiInput` 还在左键时**无条件 `AcceptEvent()`**（起拖拽），而玩家点的正是槽位中央的地区卡面 ⇒ `AreaSlot._GuiInput` 永不触发、`OnAreaClicked` 永不执行，**零报错**；② 机动一直能用是因为它走 `ArenaOl._Input` 的 `PickLegalActivationAreaAt`（矩形命中，先于 GUI），而遏制上一版只剩 GUI 一条路。修法：① `AreaSlot.SyncTargetClickPassthrough()`——可选目标态把上述子控件全切 `MouseFilter=Ignore`（命中穿透到槽位根 STOP），退出时还原 `Stop`；② `AreaCardUI.ShouldPassClickToHost()` 沿父链现查 `IsTargetSelectable`，为真则不拖拽不 accept；③ `ArenaOl._Input` 加遏制分支（与机动同链路）左键 +1 / 右键 −1，**只在命中候选地区时** `AcceptEvent()`（否则确认键点不到）；④ UI **不再自造窗**，复用 `TargetSelectionWindow` 多选模式（标题「遏制」＋「已移除（n/X）」＋「确认分配」），收尾只 `Hide()` 不销毁。判据改为**真实鼠标事件**（`Viewport.PushInput(..., in_local_coords: true)`）＋命中探针＋`MouseFilter` 穿透/还原断言 | 已修 | 机器（⑧ `ChoiceWindowContractsTests.TestContract_CurbMarks_场上点选加提示窗并回包`） |
| `B-JC045-1` | JC045 钟摆祭司 | 写成强制了 | 已修 | ① 模态一致性 |
| `B-JC045-2` | JC045 钟摆祭司 | 没生效 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC046-1` | JC046 无面屠戮者 | 需要选择场上高亮卡而不是开UI | 已修 | 机器（⑧ L2 呈现判据） |
| `B-JC047-1` | JC047 烈火重围 | 有一方地区内没有角色时效果没有结算（偶现，未修复，仅做防护）｜**2026-11-03 用户：无法复现 ⇒ 暂缓**，防护代码保留 | 暂缓 | ⑤ 真实卡行为用例 |
| `B-JC048-1` | JC048 诅咒沙漏 | 基本完全没正确结算 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC051-1` | JC051 诺恩纳格斯塔 | UI没刷新 | 已修 | 部分：共性（快照延后不丢）已由 ⑨ 覆盖，具体表现未验 |
| `B-JC052-1` | JC052 终焉的诗寇蒂 | 写成强制了 | 已修 | 人手（UI 表现） |
| `B-JC053-1` | JC053 鸣钟教派徽记 | 抽牌效果按钮没有正确置灰 | 已修 | 人手（UI 表现） |
| `B-JC055-1` | JC055 安妮斯朵拉 | 给别的地区卡加不了 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC056-1` | JC056 地区警员 | 不是强制触发 | 已修 | ① 模态一致性 |
| `B-JC057-1` | JC057 监控员 | 单机不知道哪里看到了 | 已修 | 人手（UI 表现） |
| `B-JC059-1` | JC059 安全保卫部门 | 对封魔瓶没有生效 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC061-1` | JC061 危机处理特派小组 | 没触发 | 已修 | ③ 事件矩阵 |
| `B-JC061-2` | JC061 危机处理特派小组 | 支付是COST，效果发动才支付 | 已修 | ② 费用时点 |
| `B-JC062-1` | JC062 调查档案 | 基本还没检视就看到是啥了 | 已修 | 人手（UI 表现） |
| `B-JC062-2` | JC062 调查档案 | 是需要在提示玩家选择目标的时候，提示弹窗内有一个确认按钮，玩家点击两个高亮暗藏者直接点这个确认发动效果，而不是常规的提示玩家选择目标的弹窗 | 已修 | 人手（UI 表现） |
| `B-JC063-1` | JC063 警车追捕 | 先选一项后再选目标 | 已修 | 人手（UI 表现） |
| `B-JC064-1` | JC064 戒严 | 不需要输入框 | 已修 | 人手（UI 表现） |
| `B-JC065-1` | JC065 审问嫌疑人 | 门禁问题，不能在行动阶段以外打出 | 已修 | 人手（UI 表现） |
| `B-JC066-1` | JC066 封魔瓶瑟琳娜 | 不能以暗藏者为目标 | 已修 | ④ 候选集断言 |
| `B-JC069-1` | JC069 警犬 | 不能以暗藏者为目标 | 已修 | ④ 候选集断言 |
| `B-JC072-1` | JC072 博学的贤者 | 【2026-10-30·同上】同 `B-JC022-1`：卡文"当你赢得其**所参与**的调查对抗时"，横置的贤者不该触发。共用新谓词 | 已修 | 机器（⑤ 同 `B-JC022-1` 三条） |
| `B-JC078-1` | JC078 光能盾 | bug 无法以JC081为目标 | 已修 | ④ 候选集断言 |
| `B-JC079-1` | JC079 圣婴 | 存在BUG，但是也可以后续再改 | 已修 | ① 模态一致性 |
| `B-JC082-1` | JC082 索亚之书 | 【用户 2026-11-05 补原文】打出卡没有让玩家选择一项，选择后再选结附目标——这是**改变打出附属流程**的效果（常规附属＝拖到目标卡上，本卡＝先选一项再选该项的目标） | 已修 | ⑤ 真实卡行为用例 |
| `B-JC083-1` | JC083 睿智的斯芬克司 | 效果完全没触发 | 已修 | ③ 事件矩阵 |
| `B-JC085-1` | JC085 复生行尸 | bug 无法激活 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC089-1` | JC089 毒血诅咒 | 没有导致角色死亡，如果JC089结附的角色最大防御值也只有1，会导致角色死亡，此外JC089结附不会导致防御3，已经受到两点伤害的角色死亡 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC091-1` | JC091 谋杀 | 和初拥复查 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC092-1` | JC092 死灵召唤 | 提示文字错误，和JC021用了一样的文字，按照卡文调整成合适的提示 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC093-1` | JC093 怨灵咒刃 | 已经使用了两次依然可以双击唤醒选择效果的面板 | 已修 | ① 模态一致性 |
| `B-JC098-1` | JC098 陷入疯狂的人群 | 是需要跳过调查对抗步骤，不是调查对抗这件事，相当于流程里直接没有这个步骤。例如1地区原本在机动轮后进行调查对抗步骤，JC098在1地区应该在机动轮后直接进入战斗对抗步骤。JC098 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC100-1` | JC100 尖牙幻象 | 发动能力时就需要支付费用，而不是效果处理时支付费用 | 已修 | 人手（UI 表现） |
| `B-JC103-1` | JC103 丧失理智的画家 | UI没刷新 | 已修 | 部分：共性（快照延后不丢）已由 ⑨ 覆盖，具体表现未验 |
| `B-JC104-1` | JC104 占卜师 | bug 弹出的预测框是调查对抗获胜框，UI上可以复用但是不能显示调查对抗获胜 | 已修 | 机器（⑨ L3 文案判据） |
| `B-JC105-1` | JC105 噩梦领主 | JC106授予的灵体没有让卡获得白星 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC105-2` | JC105 噩梦领主 | 【2026-10-31 实测】"JC105 在场时**多个灵体同时被 JC050 消灭**，只收集了一个 JC105 的触发"。根因**不在卡效果，在触发系统的开窗时机**：群体消灭逐目标唤醒死亡事件，每次死亡都**立刻**派发一个触发阶段；异步路径 `RunTriggerPhaseAsync` 是 fire-and-forget（`_ = ...`）⇒ 第一个阶段还在等玩家排序/取目标/支付 2，第二个阶段又开窗，客户端只处理得了一个，另一条触发连 `StackManager` 都没进。修法：`TurnManager` 增「**触发阶段串行化**」——`EffectEngine` 在群体/多目标/顺序群体动作体前后 `BeginTriggerBatch/EndTriggerBatch`，动作内收集的触发**合成一批**、动作结束只开一个排序窗；异步阶段在飞期间的新收集进缓冲区，阶段结束后作为**下一阶段**开（不并发、不丢、不覆盖窗口） | 已修 | 机器（`TriggerSystemBatchTests.TestBatch_群体消灭多只灵体_JC105触发全部收集且只开一个排序窗`：断言 1 个排序窗 + 2 条候选 + 挂起请求 ≤1 + 最终 2 条入堆叠） |
| `B-JC106-1` | JC106 酒神秘仪 | 授予灵体没有抵挡伤害 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC107-1` | JC107 崩塌的时空 | 无法选择资产卡目标 | 已修 | ④ 候选集断言 |
| `B-JC108-1` | JC108 乔治·帕佐，织梦人 | 目前的实现方式无法以自己为目标 | 已修 | 人手（UI 表现） |
| `B-JC110-1` | JC110 闲人的绿地 | 无法发动 | 已修 | ④ 候选集断言 |
| `B-JC110-2` | JC110 闲人的绿地 | 【2026-10-31 实测】"用 PM 命令模拟多张 JC110 由于 JC105 效果被封印到 JC105：只有 2 张 JC110 被封印，却触发了 4 次 JC110 的被封印效果"（用户同时指出 **JC100 很可能同病**）。根因：`TriggerRegistry` 把 `OnSealed` 当**旁观事件**做全表扫描，而卡文是「当**此卡**被封印在…」——封印区里已经封好的卡在**别人被封印**时会被重新收集一次 ⇒ n 张累加成 1+2+…+n 次。修法：把 `OnSealed` 并入"自身语义"时机集合（与 `EnterTrigger/UncoverTrigger/OnLatent/OnMove` 同一判据 `card == ctx.SourceCard`）；JC100 用的是同一条判据，同修 | 已修 | 机器（`TriggerSystemBatchTests.TestSeal_两张JC110被封印_只触发两次` ＋ 负例 `TestSeal_别人被封印不重复触发已封印的JC110`；`P2SealSearchShuffleTests.TestP2Seal_广播OnSealed触发` 改为"被封印卡**自己**"的接线锚点） |
| `B-JC111-1` | JC111 混沌蝴蝶 | 写成无防御卡了 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC114-1` | JC114 好奇的黑客 | bug 应该先展示手牌，假设玩家1展示手牌，应该把展示手牌的窗口弹出给玩家2，玩家2查看确认后继续后续步骤。后续步骤逻辑无误，这里只添加一个查看手牌的窗口，查看手牌时需要阻塞进程， | 已修 | 人手（UI 表现） |
| `B-JC114-2` | JC114 好奇的黑客 | 【2026-10-30 实测】选择**自己**弃牌时，弃完牌**又展示了一次自己的手牌**（顺序还反了：展示跑到弃牌之后）。根因：`Inspect` 把"自己的手牌"也登记进 `_inspectBatch`，该批次要等**本链收尾**才由 `FlushInspectBatch` 冲出。修法：`Inspect` 入口判"目标玩家＝施术者本人"直接跳过（不登记/不弹窗/不入批次）；**对手侧路径一字不动**（先展示 → 问是否牺牲 → 牺牲才弃） | 已修 | 机器（⑤ `P4HackerTests.TestHacker_目标玩家是自己时不再重复展示手牌`；对手侧由 `TestHacker_牺牲后指定弃牌` 断言"展示仍恰好 1 次"） |
| `B-JC114-3` | JC114 好奇的黑客 | 【2026-10-30 实测】查看对手手牌时，**卡的来源标成"牌库"**（应为"手牌"）。根因：`CardManager.RebuildFromRef` 的**真卡分支**只同步 Owner/Controller/状态，**没同步 `CurrentZone`**（只有隐藏占位分支写了）⇒ 按模板新建的实例停在默认 `CardZone.Deck`；选卡窗的区域标签正好读它（`CardZoneLabel.Describe`）。修法：真卡分支也把 `Zone`/`ZoneDetailId` 随引用还原（引用由 `ProjectCard(card, card.CurrentZone, …)` 现取，即权威当期区域） | 已修 | 机器（② `NetPhaseBTests.TestRebuildRef_区域字段随引用还原_手牌不标成牌库`：手牌引用必须标"蓝方的手牌"，牌库引用作对照） |
| `B-JC114-4` | JC114 好奇的黑客 | 【2026-10-30 实测】"JC114 选择玩家的时候还有 玩家1/玩家2，应该显示红方/蓝方（其他类似显示应该也做一样的修改）"。根因：`PlayerData.Name` 默认写死"玩家1/玩家2"，而 `Kind.SelectPlayer` 的候选标签、区域标签兜底都读它。修法：默认名改走**唯一真源** `PlayerSide`（红=座位1/蓝=座位2），所有读 `PlayerData.Name` 的显示随之统一；各窗口的"玩家N"兜底同步改 `PlayerSide.Name` | 已修 | 机器（⑩ `UiTextFixTests.TestPlayerName_默认名是红蓝方_且目标玩家标签同源`） |
| `B-JC115-1` | JC115 备用资金 | 【2026-10-29 AI 复核】唯一偏差：卡文 FAQ『不可被响应』在本项目没有原语（所有激活能力都入堆叠、对手可响应）。**用户口径：暂缓**——属**临时费用系统整体未做完 | 暂缓 | ② 费用时点 |
| `B-JC117-1` | JC117 红眼航班 | 【2026-10-30 实测】"在**对手行动阶段**无法使用移动角色的效果"。卡文是『**快速行动1**（该能力只能在行动阶段发动）』；旧数据把 `ActivateWindow` 写成"行动" ⇒ 被 `CanEnterBasicActionMask` 限死为"**自己**的行动步骤"，对手行动步骤里就算握着优先权也发不出来。修法：`ActivateWindow="快速"`（有优先权即可）＋ `OnlyPhases="行动阶段"`（先手/后手两个行动步骤都算，**不分敌我**） | 已修 | 机器（⑤ `P3ActivationAreaTargetTests.TestAreaTarget_JC117对手行动步骤可发动`：对手后手行动步骤可发动＋非行动阶段仍被白名单拒绝） |
| `B-JC119-1` | JC119 守秘人 | 选不了自己手牌，需要弹出选择自己手牌的提示窗口 | 已修 | ④ 候选集断言 |
| `B-JC119-2` | JC119 守秘人 | 【2026-10-30 实测】免费打出"打出卡后**没有给卡选择目标**"，应按卡的类型弹合适的选目标方式（**行动卡选地区、附属卡按卡文选目标、事务卡按效果要求选**）。根因：判据只有 `GetRequiresTarget()`（答不了"选地区还是选卡"），候选又只按"**卡**目标"收集 ⇒ 行动型事务卡（`TargetRules=[Area]` ＋ `Target.MassMode=AllInArea` ＋ `NeedsSelection=false`）收不到地区、角色卡裸打出后 `ZoneDetailId=""`。修法：新增 `FreePlayNeedsPreChoice` / `BeginFreePlayTargetChoice` 按卡类型分流（模式卡/多目标卡走服务端驱动链路，`TargetRules` 只允许地区的卡**强制选地区**） | 已修 | 机器（④ `P4KeeperTests.TestKeeper_免费打出行动卡先问目标地区` / `TestKeeper_免费打出角色卡先问落点地区`；回归锚点 `TestKeeper_需目标牌无合法目标则留手牌`） |
| `B-JC119-3` | JC119 守秘人 | 【2026-10-31 实测】"JC119 的死亡触发效果（免费打出的那张牌）**进入堆叠没有刷新 UI**"。根因：免费打出的 `PlayCard` 跑在**决策回包的异步续算**里（`RequestFreePlayTargetAsync` → `finish`），既不属于"意图流程结束"（`MatchHost` 单次 `PushSnapshot`）也不经过引擎链收尾（`OnEngineChainSettled`）⇒ 服务端根本不下发快照，客户端仍显示卡在手牌、堆叠区空着。修法：免费打出落地即 `NotifyResolutionSettled()`（两条分支：需预选目标 / 直接打出） | 已修 | 机器（`TriggerSystemBatchTests.TestKeeper_免费打出落地后应通知下发快照`：断言"牌在堆叠区时至少下发过一次快照"） |
| `B-JC120-1` | JC120 庄严圣像 | 变持续了 | 已修 | ③ 事件矩阵 |
| `B-JC120-2` | JC120 庄严圣像 | 变持续了 | 已修 | ⑤ 真实卡行为用例 |
| `B-JC120-3` | JC120 庄严圣像 | 【2026-10-30 实测·单机+联机】结附在地区上后，本方赢取该地区时**完全不触发**。日志：`[Trigger] ⚠ 跳过效果 JC120_A_WinAreaToAsset：生效区不匹配（声明 Scope=Specified，卡当前区=AreaZone，触发时区=—）`。根因：**调试命令 `move` 把附属卡当普通卡丢进了争夺区**（不建结附关系）⇒ 造出"未结附却带地区归属"的非法状态，效果被 Z1/Z4 正确丢弃。修法＝`move` 遇到附属卡（打出目标含 Area）走 `AttachAndRegister(card, null, areaUid)`（＝结附，进 `AttachedZone`）。**注意：不要改 `IsEffectActiveInZone` 去放宽**——试过，被 `JC020Tests.TestJC020_T3` 当场拦下（"未结附的附属在争夺区不生效"是用户定过的严格口径） | 已修 | ⑤ 真实卡行为用例（`TestAreaWinTrigger_调试命令把附属放到地区后赢取必须触发` + `…只有真的还在结附态才生效`） |
| `B-JC121-1` | JC121 空鸣御守 | 没触发，是因为没有作为角色打出到地区发生的 | 已修 | ③ 事件矩阵 |
| `B-JC121-2` | JC121 空鸣御守 | 没触发，是因为没有作为角色打出到地区发生的 | 已修 | ③ 事件矩阵 |
| `B-JC122-1` | JC122 哈克·亚当斯 | 【2026-10-30 实测】"JC122 在场，被放置了**锁定标记**的角色**不能翻面**（即不能潜伏），现在可以被效果翻面"。旧口径只封了"现身"方向（`RevealCovert`/效果 `Uncover`），`ActionVerb.Latent` 没判 ⇒ 效果照样把它翻成暗藏者。修法：`EffectEngine.IsFlipBlocked(card)` 改为**方向无关**（锁定标记/锁定标志 ＋ 来源在场），`Latent`/`Uncover` 共用；`IsRevealBlocked` 仅用于卡被动翻面前的状态判定 | 已修 | 机器（⑤ `P3RulingBatchTests.TestBatch_JC122锁定角色不能被效果潜伏`（含无标记对照 + 来源离场放行）/ `TestBatch_JC122锁定暗藏者的效果现身也被拦`） |
| `B-JC123-1` | JC123 饮魂者朱迪 | 【2026-10-30 实测】"JC123 在场，被放置了**锁定标记**的**暗藏者没有失去 1 点势力**"。根因：暗藏者势力是**规则给的固定 1**（`AreaStatsCalculator.ValueOf` 直接 `return 1`，不读 `CurrentPower`）⇒ 走属性减法抹不到。修法：新增 `CardInstance.CovertPowerSuppressed` 独立标记 ＋ 快照四件套投影（`ZoneCardRef`/`ProjectCard`/`RestoreProjectedState`/`CardManager`），`ReapplyIconSuppressions` 对暗藏者施加并在还原阶段精确撤除；翻面后按新形态重算 | 已修 | 机器（⑤ `P3IconSuppressionTests.TestSuppress_暗藏者失去规则势力`（1→0 ＋ 幂等 ＋ 还原）/ `TestSuppress_暗藏者翻面后按正面角色重算`） |
| `B-JC125-1` | JC125 无知路人 | 【2026-10-29 AI 复核】属**构筑级规则**（`GameDeckValidator` 的同名张数上限），不是场上效果；当前登记为『未实现』并由 `JCEffectSel | 未实现 | ⑤ 真实卡行为用例 |
| `B-MSJC010-1` | MSJC010 貘组 | 【2026-11-01 实测】"模组（＝貘组）第二条效果**在 UI 上出现了两个**，并且满足前置时候按钮是灰色无法使用"。根因：卡文"目标角色**获得或**失去灵体"被实现成**两个 `CouncilActivationOption`**，秘社选项窗按"一选项一按钮"渲染 ⇒ 两个近同名条目；而置灰/可发动判定又各自只看自己那条，玩家看到的"两个中的一个灰"其实是同一能力的两个半边。修法：合并成**一个选项 + 两条 `EffectData`**，新增 `CouncilActivationOption.ChildLabels` 给二级窗文案；视图按"一选项一按钮 → 点开再二选一"渲染（`ArenaOl.OnCouncilDoubleClicked` / `ShowCouncilOptionSubChoice`），组内置灰＝全部效果都不可发动才灰 | 已修 | 机器（`CouncilBatch3Tests.TestMozu_第二条合并成一个选项两条效果`：选项总数 3 ＋ ②内 2 条效果 ＋ `ChildLabels` 同序同数；`TestMozu_合并后两条效果共用同一份代价门禁`） |
| `B-MSJC010-2` | MSJC010 貘组 | 【2026-11-01 实测】"模组第三条效果**无法使用**……互动上需要多次弹出选择窗：进堆叠时选目标地区 → 选回牌库底的牌 → 选置入地区的牌"。根因链条两条：① `CardCost`（牌作代价）不在"选择类入参"接管条件里 ⇒ 服务端不接管 ⇒ `PayCardCost` 走"确定性兜底取前 N 张"，玩家从未被问过（已由 `B-MSJC012-1` 同批修复）；② 第三窗（`UnsealToArea`）虽已有网关分支，但**同步兜底存在**且注释写着"无网关：确定性兜底取第一个候选"，一旦网关分支被绕过（或能力走同步激活）就静默取第一张。修法：`ActivateAbilityWithChoicesAsync` 第⑤步逐张询问代价（封印区走 `SelectZoneCard`）→ 入堆叠 → 结算时 `UnsealToAreaViaGatewayAsync` 再问第三窗，**顺序与卡文一致** | 已修 | 机器（`CouncilBatch3Tests.TestMozu_第三条第三窗让玩家选进场牌`：断言真的挂起 `SelectZoneCard`、候选 2 张、答**第二张**（`AnswerAt` 而非 `AnswerOldest`）后该张进场、另一张留封印区、`SealedBy` 已解除） |
| `B-MSJC015-1` | MSJC015 隐士 | 【2026-11-01 实测】"隐士效果的触发效果没有生效（请在调度后弹出触发窗口）"——特指『每局游戏开始时在本方秘社上放置一个【隐秘】标志』。根因**不是卡数据**：开局效果只有一个入口 `GameInitializer.StartMatch()`（单机），而联机路径 `ServerMatchFactory.Create()` 只 `DealOpeningHands()`，第一回合要等**调度结算后**才 `StartGame()` ⇒ **整条联机链路从未执行过开局效果**（客户端自然一个标志都看不到）。修法：新增幂等入口 `ApplyCouncilOpeningEffectsOnce()`，同时挂在 `StartMatch()` 与 `TurnManager.OnTurnStarted(1)`（＝用户要的"调度之后"），`ResetMatch()` 复位；执行后显式 `NotifyResolutionSettled()` 下发快照 | 已修 | 机器（`CouncilBatch3Tests.TestOpening_联机路径也要放隐秘标志且幂等`（放 1 个 ＋ 重复调用不叠加）／`TestOpening_执行后要下发快照`／`TestYinshi_展示牌必须等对手确认后才落地`（选牌窗发**发动者**、确认窗 `Kind.InspectCards` 发**对手**、未确认前不落地、确认后才以暗藏者状态进场）） |
| `B-MSJC016-1` | MSJC016 颂亡者 | 【2026-11-01 实测】"第一个行动效果**可以点击但效果无反馈**，第二个效果满足前置时按钮灰色"。根因是**通用缺陷**，不是这张卡：`EffectEngine.ActivateAbility` 返回 `void`，30 余处门禁失败（费用不足／已横置／次数用尽／生效区不符／优先权／原子锁／目标丢失／牌作代价候选不足）只打服务端日志 ⇒ 客户端上行后拿不到任何错误，表现就是"点了没反应"；路由层 `GodotIntentRouter` 也没法回报。修法：`ActivateAbility` 全链（1 个实现 ＋ 6 个重载 ＋ `PlayerActionService` 透传）改为返回 `bool`，路由层见 `false` 即抛 `InvalidOperationException` → `IntentResult.Error` → 客户端提示窗（`OnlineNoticeWindow`）；`ActivateAbilityWithChoicesAsync` 也改用返回码判"是否真的入堆叠" | 已修 | 机器（`CouncilBatch3Tests.TestSongwang_磨一张成功且返回true`：返回 true ＋ 入堆叠 ＋ 结算后牌库 −1／墓地 +1；`TestSongwang_费用不足返回false`：返回 false ＋ 不入堆叠） |
| `B-MSJC010-3` | MSJC010 貘组 | 【2026-11-01 实测】"貘组效果剥夺灵体效果后卡依然能受到伤害"。根因：`Lose{灵体}` 只走 `CardInstance.Revoke("Keyword")`（清**运行期授予**表），而 `HasActiveKeyword` 在运行期授权为空时会**回退到模板固有声明** ⇒ 卡面印刷的【灵体】永远剥夺不掉，"剥夺"在规则上等于没发生（伤害照旧被灵体免除）。修法：`CardInstance` 新增**压制层** `_suppressedKeywords`（`SuppressKeyword(kw, on)`），`HasActiveKeyword = !IsKeywordSuppressed(kw) && (运行期 ∪ 印刷)`；离场 `ResetToBaseValues` 清空压制层；限时剥夺登记 `TimedMod{Kind="KeywordSuppress"}` 由 `ExpireTurnEndEffects` 到期解除 | 已修 | 机器（`CouncilBatch4Tests.TestMozu_失去灵体后不再防止伤害`：剥夺后 `HasActiveKeyword("灵体")==false` 且 `DamageRules.IsSpiritPrevention==false`；前置断言"剥夺前确实防伤害"，否则用例对"剥夺没生效"零覆盖） |
| `B-MSJC010-4` | MSJC010 貘组 | 【2026-11-01 实测】"选择秘社上两张卡返回卡组的逻辑弹出了两次窗口，有点复杂，改造一下选择窗支持选择多张卡……需要一个参数代表需要选择几张卡，默认为 1 适配之前所有的选择窗，在貘组这个需要选择两张卡的时候参数为 2，并且选下两张卡才能点击确认"。根因：`CardCost` 逐张询问 ⇒ N 张弹 N 个窗，玩家要连点两次且看不到"还差几张"。修法：`ChoiceRequest` 新增 `SelectCount`（缺省 1，**所有既有选择窗零改动**）；`CardPickWindow` 新增 `PickCount`/`OnPickedMany`，多选时点击＝切换选中、顶部显示"已选 X/N"、**选满才可点确认**（未满点确认无效、选满后再点别的卡不顶掉已选）；`TurnManager` 的牌作代价改为**一次请求选满 N 张**，回包不足 N 张直接 fail-closed 返回 false | 已修 | 机器（`CouncilBatch4Tests.TestMozu_两张牌代价只弹一个窗`：先答目标地区窗 → 断言代价窗 `SelectCount==2` 且候选 2 张 → `AnswerMany` 回两张 → `PendingCount==0` 且两张都真的进了牌库；单选路径由既有 100+ 选择窗用例回归） |
| `B-MSJC011-1` | MSJC011 S.P.T.执行部 | 【2026-11-01 实测】"让角色获得杀伤后，参与战斗对抗获胜分配的伤害没有增加"。根因：卡数据写的是 `Gain{"杀伤"}`，而 `EffectEngine.ApplyGain` 只对少数名词特判，其余一律落到 default ⇒ 记成**关键字**；可伤害分配读的是**属性** `GetAttribute("杀伤")`（`CombatManager.KillBonus`）⇒ 数值恒 0，卡看着"发动成功"却一点用没有。修法：`ApplyGain` 新增 `case "杀伤"` 走属性通道 `Grant("Attribute","杀伤",amt)`（负值 `Revoke`），限时登记 `TimedMod{Kind="Attribute"}` 到期回退 | 已修 | 机器（`CouncilBatch4Tests.TestSPT_获得杀伤走属性通道`：解栈后 `GetAttribute("杀伤")==1` 且 `HasKeyword("杀伤")==false`——后半句是负例锚点，防止有人把两条通道又合并回去） |
| `B-MSJC011-2` | MSJC011 S.P.T.执行部 | 【2026-11-01 实测】"4 费效果是以地区为目标，目前无论如何按钮置灰并且显示无合法目标，理论上不可能无合法目标（因为是以地区为目标的效果）"。口径：`NeedsAreaTarget` 的能力玩家选的是**地区**，地区永远存在 ⇒ 不得因为"该地区内暂时没有符合条件的角色"而锁死按钮（`MassMode=AllInArea` + `NeedsSelection=false` ⇒ 卡目标门禁本就不参与）。本批把置灰原因改为服务端产出（`B-MSJC013-1`）后，同类"假无合法目标"文案不再出现；判定口径本身经用例锁定：**场上一个角色都没有**时该能力仍 `Activatable=true` 且秘社卡仍进 `ActivatableUids`（客户端整卡灰的唯一输入） | 已修 | 机器（`CouncilBatch4Tests.TestSPT_四费以地区为目标不该置灰`：0 角色夹具下断言 `Activatable==true` ＋ `ActivatableUids.Contains(秘社UID)`；失败消息里直接打印 `BlockReason`，便于真机复现时一句话定位） |
| `B-MSJC013-1` | MSJC013 计时者 | 【2026-11-01 实测】"放置时间标志的效果依然是场上有合法目标按钮也置灰"。根因**不在目标**：`ActivationAbilitySnap` 只下发 `Activatable`（布尔），置灰文案由客户端**自己猜**，而 `EffectDisabledReason` 只覆盖"次数用尽/前置不满足/已横置"三条，其余一律显示"（无合法目标）" ⇒ 真实原因（费用不足、不在行动步骤、牌作代价不足、目标地区不可选…）全被伪装成"没有合法目标"，用户只能反复报同一句话。修法：`ActivateEligibility.CheckActivateEffect(..., out reason)` 在**判定处**产出 19 条门禁各自的原因短句 → `ActivationAbilitySnap.BlockReason` 随投影下发 → `ArenaOl.EffectDisabledReason` 优先显示它，兜底文案改为"（当前不可发动）" | 已修 | 机器（`CouncilBatch4Tests.TestProjection_置灰原因由服务端产出`：0 资产时 `Activatable==false` 且 `BlockReason.Contains("费用")`——用"与目标无关"的原因验证，避免"目标为空 ⇒ 恰好也显示无合法目标"的假通过） |
| `B-MSJC014-1` | MSJC014 哨兵 | 【2026-11-01 实测】"场上如果有多个有锁定标记的暗藏者无法正常移动，需要额外弹出一个选择窗，玩家选择一个目标有锁定标记的暗藏者"。根因：目的地"锁定者所在地区"由引擎**确定性**取第一个候选（`ResolveLockedCardArea` 直接 `locked[0]`）⇒ 玩家无法表达"我要去另一个锁定者那儿"；`ResolveEffectAsync` 那条链也没有对应网关请求。修法：拆出 `CollectLockedCards()`（确定性顺序、返回全部锁定者）＋ 新增 `MoveToChosenLockedAreaViaGatewayAsync`：候选 >1 才发 `SelectZoneCard`（单候选沿用确定性路径，不额外多点一次）；回包非法/取消 ⇒ 退回 `locked[0]`（fail-closed 但不中断结算）；`VerbNeedsGateway(ActionVerb.Move, "锁定者所在地区")` 同判据，保证"是否需要问"与"真的去问"同源 | 已修 | 机器（`CouncilBatch4Tests.TestShaobing_多个锁定者必须让玩家选`：真挂起、候选 2、答**第二个**后角色移入**第二**个所在地区／`TestShaobing_单个锁定者不弹窗`：`PendingCount==0` 且直接移动） |
| `B-MSJC015-2` | MSJC015 隐士 | 【2026-11-01 实测】"隐士秘社放置隐秘标志的效果没有经过堆叠直接生效了，需要经过堆叠"。根因：`ApplyCouncilOpeningEffects` 用 `ResolveEffect(...)` **就地结算**，跳过了堆叠 ⇒ 对手没有任何响应机会，UI 上也看不到"有个效果在结算"。修法：改走 `EffectEngine.PushActivationToStack(StackManager, council, e)`（与激活/触发同款入栈），由正常流程（双方让过后）解栈结算 | 已修 | 机器（`CouncilBatch4Tests.TestYinshi_开局标志经过堆叠`：入栈那一刻堆叠非空但标志仍为 0；解栈后 `隐秘==1`。**同时**用 `TestRunner.DrainStack` 修好了三条因"入栈"而失真的旧用例——它们原本在调用返回后立刻断言标志数，现在必须先解栈） |
| `B-MSJC016-2` | MSJC016 颂亡者 | 【2026-11-01 实测】"颂亡者墓地的卡放置进场的效果墓地有合法目标按钮依然置灰"。两条并列根因：① 卡数据用 `StaticSubCategory("角色")`，而 `TargetValidity` 只比对**子类别**字段（真实卡数据里只有"人类/法师/城市"，**从来没有"角色"**）⇒ 恒 false；② 投影侧收集候选时不走 `TargetSpec.Filter`，与结算侧 `TargetZonePool.Collect` 不同源（旧实现整座墓地都算候选）。修法：`MatchesCategoryWord` 让"角色/附属/事务"按 `EffectiveCategoryFlag` 判；`TargetZonePool.Matches` 与投影共用同一份收集 | 已修 | 机器（`CouncilBatch4Tests.TestSongwang_墓地死域角色可作为目标且过滤生效`：候选恰 1 张＝【死】领域角色（非死领域那张被排除），投影 `AbilityTargets` 与候选同源；`TestStaticSubCategory_认类别词` 单独锁类别词回退与拼错 fail-closed） |
| `B-MSJC017-1` | MSJC017 梦魇族群 | 【2026-11-01 实测】"把墓地灵体角色放置到牌库顶的效果依然有合法目标按钮也置灰（可能是灵体在墓地不生效）"。根因：卡数据用 `Param` 写成"灵体竖线角色"（关键字+类别混写在同一个串里，用竖线分隔），而 `TargetRestriction.HasKeyword` 与 `StaticSubCategory` 都按**整串**比对 ⇒ 这个"竖线串"既不是关键字也不是子类别 ⇒ 恒 false。修法：`TargetValidity` 新增 `MatchesAnySegment`（按竖线切段，任一段命中即通过；内层不可解析仍 fail-closed），`HasKeyword`/`CurrentSubCategory`/`StaticSubCategory` 三条统一走它 | 已修 | 机器（`CouncilBatch4Tests.TestMengyan_墓地灵体角色可作为目标`：候选恰 1 张＝灵体角色（普通角色被排除）、投影逐条 `Activatable==true` 且 `AbilityTargets` 与服务端候选同源） |
| `B-MSJC013-2` | MSJC013 计时者 | 【2026-11-01 实测】"放置时间标志的效果，在秘社上**没有附属**的时候按钮置灰了"。根因：① 目标声明是 `Kind=Character + KindAlt=Attachment`（角色**或**附属）的**混合声明**，而候选收集 `TargetZonePool.Collect` 只枚举非争夺区（附属区），争夺区那一半**永远 0 张** ⇒ 场上只有角色时 `HasLegalTarget` 恒 false ⇒ 置灰。修法：新增 `TargetZonePool.CollectUnified`（非争夺区 ∪ 争夺区角色，`AnyAreaKind` 判定声明里是否含 Character/Covert），`HasLegalTarget` 与客户端 `ComputeLegalCardTargetUids` 共用 | 已修 | 机器（`CouncilBatch5Tests.TestJishizhe_没有附属只有角色也能发动`：`HasLegalTarget==true` 且 `CheckActivateEffect` 通过） |
| `B-MSJC013-3` | MSJC013 计时者 | 【2026-11-01 实测】"同时有**结附于秘社的附属**和角色都可以放置标志的时候应该弹出 CAT2（卡面网格选择窗）"。根因：候选混进了"结附于卡"的附属（cat-2 类）与争夺区角色（cat-1 类），旧实现一律走"场上高亮"（cat-1 那套），把附属塞进点不动的窗。修法：激活取目标一律经 `CardPickChannel.Decide` 分流（含 cat-2 ⇒ 卡面窗）；同时修复②能力"消灭**角色和附属**"只扫争夺区漏掉附属的死局（`DestroyWithMinCounters` 改扫 `AreaZone ∪ AttachedZone`） | 已修 | 机器（`CouncilBatch5Tests.TestJishizhe_角色与秘社附属同时候选要走选择窗`：`CollectUnified` 恰 2 张且 `Decide==CardGridWindow`；`TestJishizhe_消灭时扫角色和附属`：结附于秘社的附属也进消灭集合） |
| `B-MSJC016-3` | MSJC016 颂亡者 | 【2026-11-01 实测】"墓地角色进场效果弹出了错误的窗口，选卡范围墓地应当弹出 CAT2"。两条并列根因：① 客户端 `SendActivation` 在本地先选卡，把"墓地候选"塞进"场上高亮 + 点选"（cat-1）那套窗 ⇒ 点不动；② 服务端 `ActivateAbilityWithChoicesAsync` 只问地区、不问卡目标，顺序反了（卡文"选择目标地区，令墓地中的目标死域角色进场"是先地区后卡）。修法：`SendActivation` 不再本地选卡（全交服务端）；`TurnManager` 新增 ①-b 卡目标分支放在 ① 地区之后；取目标呈现一律走 `CardPickChannel.Decide`（墓地=cat-2 ⇒ 卡面窗） | 已修 | 机器（`CouncilBatch5Tests.TestSongwang_先选地区后选墓地卡且墓地走选择窗`：第 1 问＝地区、答完第 2 问＝墓地卡恰 1 张且 `Decide==CardGridWindow`） |
| `B-MSJC017-2` | MSJC017 梦魇族群 | 【2026-11-01 实测】"选择墓地的角色应当弹出 CAT2"。根因与 `B-MSJC016-3` 同源：激活取目标走"场上高亮"（cat-1），墓地候选被塞进点不动的窗。修法：取目标呈现统一走 `CardPickChannel.Decide`（墓地=cat-2 ⇒ 卡面网格窗） | 已修 | 机器（`CouncilBatch5Tests.TestMengyan_墓地候选必须走卡面选择窗`：服务端候选恰 1 张且 `Decide==CardGridWindow`） |
| `B-MSJC014-2` | MSJC014 哨兵 | 【2026-11-01 实测】"移动本方角色到目标有锁定标志的暗藏者地区**应当弹出 CAT1**"。根因：两个目标（被移动的本方角色、目的地参照的暗藏者）都是**争夺区卡**（cat-1），旧实现却走"卡面网格选择窗"（cat-2）⇒ 玩家在点不动的窗里选。修法：取目标呈现统一走 `CardPickChannel.Decide`，争夺区角色/暗藏者（cat-1）⇒ 场上高亮 + 左键点选（`FieldSingle`），不弹卡面窗 | 已修 | 机器（`CouncilBatch5Tests.TestShaobing_本方角色候选按cat1呈现`：`Decide==PickPresentation.FieldSingle`） |
| `B-MSJC014-3` | MSJC014 哨兵 | 【2026-11-01 实测】"移动本方角色到目标有锁定标志的暗藏者地区**应当弹出 CAT1，并且效果进入堆叠的时候就需要取目标暗藏者**"。根因：旧实现目的地由引擎确定性取 `locked[0]`（`B-MSJC014-1` 只解决"多锁定者让玩家选"，但仍是**结算时**问、走卡面窗）；用户口径更严：两个目标都是争夺区卡=cat-1 ⇒ 场上高亮+点选，且**入堆叠前**就锁定。修法：改为**双卡目标槽** `TargetSlots`（槽①本方角色、槽②具锁定标志的角色或暗藏者 `IncludeCovert=true` + `ReferenceOnly=true`），服务端 `TurnManager` ①-c 逐槽询问、入堆叠即写 `StackEntry.TargetCardUids` | 已修 | 机器（`CouncilBatch5Tests.TestShaobing_两个槽在入堆叠前逐槽询问且目的地由槽二决定`：挂起 2 次 `SelectTarget`、槽②候选含暗藏者、答完后 `TargetCardUids.Count==2`） |
| `B-MSJC014-4` | MSJC014 哨兵 | 【2026-11-01 实测】卡文"选择目标本方角色，将其移动到**目标**具有锁定标志的角色或暗藏者所在的地区"——第二个"目标"只是**目的地锚点**，被移动的只有第一个目标。根因：`ExecuteMultiTargetActions` 是"对每个已选卡目标各跑一遍动作序列"（JC021 语义），若不区分，哨兵②会把锁定者也 `Move` 一遍（实测两条"机动"）。修法：`ChosenExecCardUids`（执行用）滤掉 `ReferenceOnly` 槽，`ChosenCardUids`（校验/入栈用）保留两槽 | 已修 | 机器（`CouncilBatch5Tests.TestShaobing_参照槽不参与逐目标执行`：`ChosenExecCardUids` 只有槽①、`ChosenCardUids` 两槽） |
| `B-MSJC014-5` | MSJC014 哨兵 | 【2026-11-01 实测·重构】"移动效果**没必要扩写一套方法**——JC069 早就实现了移动逻辑（警犬移动自身、哨兵移动目标），按一样的做就行；现在移动能正确移动，但**堆叠内 UI 箭头没有绘制指向目标暗藏者**"。两条根因：① 上一版为表达"把槽①角色移到槽②暗藏者所在地区"，新造了 `参照卡所在地区` 目的地写法 + `_currentRefTarget`/`ChosenReferenceUid` 一整套"参照卡"机制，与 JC069 的 `Move{"自身","目标所在地区"}` 语义割裂；② `PushActivationToStack` 只对单 `target`/地区/玩家登记箭头，**漏了逐槽卡目标**（`slotCardUids`）⇒ 堆叠 `Targets` 里没有暗藏者的 `StackTargetRef` ⇒ 不画箭头。修法：目的地写法**通用化**为 `目标N所在地区`（N=卡槽序号 1-based），哨兵②写成 `Move{"目标","目标2所在地区"}`（与 JC069 `Move{"自身","目标所在地区"}` 同族）；删 `参照卡所在地区`/`_currentRefTarget`/`ChosenReferenceUid`，改为 `_currentMultiChoices`（完整逐槽选择）+ `ResolveSlotCardArea`（按槽下标读卡当前地区）；`PushActivationToStack` 对 `slotCardUids` 逐张登记 `RefKind.Card` 箭头。`ReferenceOnly` 字段保留（表达"槽②不参与动作迭代"，必要） | 已修 | 机器（`CouncilEffectBatch2Tests.TestMSJC014_结构两能力`：`Args.Count==2` 且 `Args[1]=="目标2所在地区"`；`CouncilBatch5Tests.TestShaobing_两个槽在入堆叠前逐槽询问且目的地由槽二决定`：解栈后 `mover.ZoneDetailId==areaB` 动态目的地；`TestShaobing_暗藏者翻面则移动效果丢失`：翻面后 `mover.ZoneDetailId==areaA` 移动不发生） |
| `B-MSJC010-5` | MSJC010 貘组 | 【2026-11-01 实测】"剥夺灵体弹出了提示『操作被服务端拒绝：INST_72 已经被 INST_132 封印，先 unseal』——这个操作是不需要的"。根因：`PMCommandManager.ExecuteSeal` 见 `SealedBy != null` 直接 `Fail(...先 unseal)`，但生产里**根本没有 unseal 命令**，玩家被指引去做一件做不到的事；`TurnManager.SealCard` 同样拒绝。修法：两处都改为"先摘旧宿主关联、`IsSealed` 复位、再建新关联"（一张已被封印的卡可以改封到另一个宿主，不设限制） | 已修 | 机器（`CouncilBatch5Tests.TestSeal_已被封印的卡可以改封到新宿主`：第二次 `SealCard` 返回 true、指向新宿主、旧宿主列表清空且 `IsSealed==false`） |
| `B-SEAL-1` | 通用·封印 | 【2026-11-01 用户总纲"从卡文出发全面核查"】封印语义核查结论：封印的宿主关系是**可迁移**的（改封新宿主＝先解旧再封新），任何"已被封印 ⇒ 拒绝"的拦截都是错的（规则书没有"先 unseal"这个动作）。本条目是 `B-MSJC010-5` 的通用化约束：`SealCard`/`PMCommandManager` 一律不得因"已封印"拒绝 | 已修 | 机器（`CouncilBatch5Tests.TestSeal_已被封印的卡可以改封到新宿主`） |
| `B-JC073-1` | JC073 苏族捕梦网 | 授予宿主的屏障被印刷词条回退误算到来源卡。宿主保留屏障，敌方仍可指定来源附属。 | 已修 | ⑤ `XgSharedRegressionTests.TestXG003_授予宿主的屏障不该算作来源卡自身词条` |
| `B-XG003-1` | XG003 阿里阿德涅的魔咒 | 结算复检漏判 SpecAlt 的资产分支。合法资产现在能进入拥有者牌库底。 | 已修 | ⑤ `XgSharedRegressionTests.TestXG003_资产作为第三备选大类也必须能结算` |
| `B-XG035-1` | XG035 痛苦的转变 | 死亡地区已入栈，异步检索落位误读可变上下文。现在异步续体使用检索开始时捕获的触发地区。 | 已修 | ⑤ `XgSharedRegressionTests.TestXG035_宿主移区后死亡时检索按死亡地区落位且无需忠诚` |
