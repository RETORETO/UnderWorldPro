# NP02-D｜光环按"卡牌颜色"筛选

> 立项依据：H01 `判读/CQ首组-常规组合5张.md` §CQ017-3、§CQ-R3。
> 阶段：A1 核对完成 → 待实施。

## 1. 真实原句

> CQ017 绍朗中尉：「持续：所有本地区的**其他本方【灰】角色**获得［黑刀］和撤回。」

语义：目标＝①本方 ②位于**本卡所在地区** ③**排除自身** ④**颜色＝灰**的角色。其中 ①②③ 现有滤镜都能表达，**只有 ④ 没有通道**。

## 2. 为什么不能拿"子类别"凑

- 【灰】是**卡牌颜色**：9 种＝棕/黄/白/绿/灰/紫/蓝/黑/红（`文档/规则书/02_卡牌资料.md:47`；`Script/Enums/Enums.cs:6-10` `CardColor.Gray`）。
- 子类别（人类/士兵/机械…）与颜色是**两个独立维度**（`EffectData.cs:1942-1947` 注释明确二者"数据源不同，不能互相代替"）。
- 现有光环滤镜：阵营（`AuraRelation`）、仅本地区（`AuraLocalZoneOnly`）、子类别（`AuraFilterSubCategory`）、关键词（`AuraFilterKeyword`）、组织（`AuraFilterOrganization`）、领域（`AuraFilterDomain`/排除域）——**没有颜色**（`EffectData.cs:1880-1947`）。

## 3. 契约

| 项 | 规定 |
|---|---|
| 新增字段 | `EffectData.AuraFilterColor`（string，缺省 `""`＝不限），与既有滤镜**同时生效（AND）** |
| 取值 | **中文颜色名**（`棕/黄/白/绿/灰/紫/蓝/黑/红`），支持逗号 OR（如 `"灰,黑"`），与 NP02-C 同一拆分口径 |
| 数据源 | 读**印刷颜色** `PlayerTemplate.Colors`（多色卡**任一命中**即可）；不引入"当前颜色"概念（现无运行期改色机制） |
| 解析器 | `DeckSearchFilter.TryParseColor` 目前是 private（`Script/Manager/DeckSearchFilter.cs:261-262`）⇒ **抽成共享 helper** 供两处调用，禁止复制第二份中文名映射 |
| 非法值 | 空项跳过；**全部项都无法解析 ⇒ 该滤镜判定 false + 打日志**（fail-closed，防"写错就变成不限"） |
| 中立/棕 | 按 02 章：`中立`＝棕；本卡文只写"灰"，不扩展到"无色" |
| 与"其他"的关系 | 仍由 `AuraIncludesSelf=false`（缺省）表达，不靠颜色排除自身 |

## 4. 验收

| 类型 | 用例 |
|---|---|
| 正例 | 灰角色吃到［黑刀］+撤回；本地区外的灰本方角色**不**吃；敌方灰角色**不**吃；自身**不**吃 |
| 反例 | ①蓝角色不吃；②多色（灰+黑）角色命中；③`AuraFilterColor=""` 时滤镜不生效（回归）；④`"灰,紫"` 两者都命中 |
| 反向验证 | 把颜色判定永久返回 true ⇒ "蓝角色不吃"必红；把解析失败当"不限" ⇒ 非法值负例必红 |
| 档位 | 共享滤镜层 ⇒ fast + 受影响套件，收口分片、交付全量 |
| 人工 | 未做 ⇒ 记未验证 |

## 5. 影响面

- `IsAuraTargetEligible` 加一条 AND 条件；空值时零变化。
- 附带：`InherentKeywordRule`/其它使用颜色的地方不动；只复用解析器。
- 反向风险：颜色名映射若与卡表不一致（如"紫"vs"紫色"）会静默不命中 ⇒ 用例必须覆盖 9 种名字的解析（防拼写漂移）。

## 6. 回执（实施后填）

```text
实施文件／用例：
命令／run-id／退出码／套件-用例基数：
负例（摘哪一处 ⇒ 哪条红）：
解析器复用证据（无第二份映射）：
放行消费者：CQ017-3
```

## 7. 回执（2026-11-15 实施完成）

```text
实施文件：Script/Manager/CardColorNames.cs（**唯一**中文色名映射，新建）
          Script/Manager/DeckSearchFilter.cs（TryParseColor 改为转发，删掉重复 switch）
          Script/Data/Effects/EffectData.cs（新增 AuraFilterColor 字段）
          Script/Manager/EffectEngine.cs（IsAuraTargetEligible 增颜色 AND 条件，解析失败 fail-closed）
          Cards/Effects/PlayerCards/CQ/CQ017_shaolangzhongwei.cs（AuraFilterColor="灰" + 本地区 + 排除自身）
用例：TkCqFirstBatchTests.TestNp02D_光环按颜色筛选
负例实测：把颜色判定关掉 ⇒ 「【蓝】角色不吃（颜色筛选生效）」红（2026-11-15 实测）
解析器复用证据：全仓只有 CardColorNames.TryParse 一份映射（DeckSearchFilter 只转发）；
          DeckFilterTests 13/13 单跑绿（`派系/颜色` 语法零变化）
放行的消费者能力：CQ017-3
```

> 颜色取值：`棕/黄/白/绿/灰/紫/蓝/黑/红`（`中立`＝棕）；逗号＝并集；全部项解析失败 ⇒ 该滤镜不通过（不再退化成"不限"）。
