# 综合规则维护索引

[公开版](http://120.76.248.92/rules/) · [正文](综合规则.md) · [原版对照](原版对照.md) · [离线网页](index.html)

初版核对 2026-12-15 工作区，基线为 90ef0bae，包含当时未提交的实现。依据为项目现行明确裁定、卡牌资料、结算代码与测试用例。未重跑整个游戏测试套件。项目旧分章稿和非官方玩家稿不能单独作为判断原版差异的证据。

2026-12-16 修订补充 §505、§604–605 和 §1003.4–5。依据《卡文落地十问》§7.3、§10.1–10.3 和 R06、R58、R60、R71、R166。D03 移入等效说明，保留编号。地区牌自身能力见 TurnManager.CollectAndDispatchAreaWinTriggers，另一时点见 AreaManager.StartAreaWin。定向测试记录见 logs/rules-resolution-1216.json。

## 更新网页

修改两份 Markdown 后在本目录运行 `python 生成网页.py`。二级标题按「章号 空格 标题」，每条独占一行，格式为「条号 空格 短标题 全角空格 正文」。条号是公开链接的一部分，应保留。生成器检查重复编号及站内引用。只有 index.html 用于公开部署，路径为 /srv/uwpro-web/rules/index.html。游戏首页另行维护。若以后整站替换静态目录，记得保留 rules 子目录。

## 查证入口

以下文件均相对于工程根目录。项目 R 编号见 [裁定记录](../../规则/裁定记录.json)，依 supersedes 剔除已被覆盖的结论。例：R50 取代 R49，R93 取代 R84，R101 取代 R16，R184 取代 R25、R97、R182。单卡裁定仅在记录限定范围使用。

| 对照 | 项目依据 | 核查重点 |
|---|---|---|
| D01、C07 | Script/Manager/PlayerManager.cs，Script/Tests/P5VictoryAndUniqueTests.cs | 分数判定与 ResolveDrawFailures 两种同分结果 |
| D02 | Script/Manager/EffectEngine.cs，TurnManager.SecretDuelReturn.cs，Script/Tests/BqTacticalEffectsTests.cs | SecretDuelReturnShownToBottom、BQ007 保留原展示牌、R50 |
| D03、C04 | Script/Manager/AreaManager.cs | TryStartAreaWin、StartAreaWin、ResolveAreaWon、任务完成事件 |
| D04 | Script/Net/Godot/GameDeckValidator.cs，Script/IO/DeckListLoader.cs | 初始秘社缺省补入 |
| D05 | Script/Manager/AreaStatsCalculator.cs | R186 已修正，暗藏者基础势力 1，先手不加白星 |
| D06 | Script/Manager/DamageRules.cs | R186 已修正，IsSpiritPrevention 排除双方暗藏者 |
| D07 | Script/Manager/AreaManager.cs，Script/Tests/BhThirdBatchTests.cs | TestMSBQ02_只累计本方真实赢取任务_可放弃第三次并于第四次取胜_换局清空 |
| D08 | Script/Manager/TurnManager.CoreArea.cs，Script/Tests/BqCoreAreaTests.cs | TryQuoteCoreRest、R53 |
| D09 | Script/Manager/TurnManager.cs，Script/Tests/P5FlowOptimizationTests.cs | ResetPriorityWindow 清除让过记录，标准行动检查当前步骤、空堆叠与行动权 |
| D10 | Script/Manager/TriggerRegistry.cs、EffectEngine.cs、TurnManager.cs | R187 暗藏者的场上身份、进场与死亡、费用及通缉令公开卡名池 |
| C01–C03 | Script/Manager/TurnManager.cs | ApplyMulligan、DrawCardsForPlayer、DeployCovert、DoRecover。联机调度按用户明确要求采用原版表述 |
| C05、C08 | Script/Manager/CombatManager.cs，TurnManager.cs，Script/Tests/P3KeywordsTests.cs | EmitPowerCombatEndedIfPower 与 IsLastPowerContestOfArea 优先于 RenownRule 旧注释 |
| C06 | Script/Manager/EffectEngine.cs，ZoneManager.cs | IsPaidRevealBlocked 同样调用 IsCoreRunawayPlayBlocked |
| C09 | Script/Manager/CombatManager.cs，Cards/Data/PlayerCards/XG/XG044_jielei.tres | IsLegalStrengthTarget、R45、街垒自身承伤许可 |

其余专题可从 Script/Manager 中的 TargetValidity、ZoneManager、TriggerRegistry、SecretDuelRule、CouncilMarks、SecretPlanRule、GuardAllocationRule 和 TraumaAllocationRule 查起。原版依据来自用户提供的基础手册、玩家指南、勘误 V1.1 及适用扩展说明，逐项页码见对照。
