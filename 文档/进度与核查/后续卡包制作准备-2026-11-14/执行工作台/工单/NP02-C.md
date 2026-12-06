# NP02-C｜光环筛选的"多子类别 OR"（并保证不双授）

> 立项依据：H01 `判读/CQ首组-常规组合5张.md` §CQ001-2、§CQ-R2；NP02 在总表里的口径是"多子类别／图标／地区复合筛选与取值"（`原语优先施工总表.md:31`）。
> 阶段：A1 核对完成 → 待实施。

## 1. 真实原句

> CQ001 导灵员裴恩熙：「持续：所有本方**机械和魔像**角色获得［黑刀］。」

语义：目标是"**机械角色 ∪ 魔像角色**"（并集），不是"既是机械又是魔像"。每个目标**只应获得 1 次**［黑刀］（＝战斗 +1）。

## 2. 现状证据

| 项 | 结论 | 证据 |
|---|---|---|
| 光环子类别滤镜 | **只支持单个字符串**（`HasSubCategory(值)` 精确匹配） | `Script/Data/Effects/EffectData.cs:1947`；筛选实现 `Script/Manager/EffectEngine.cs:15483-15487` |
| 图标去重 | **图标集合去重**（`_grantedIcons.Add`） | `Script/Game/Entities/CardInstance.cs:1224` |
| 属性累加 | **属性按值累加**（`_grantedAttributes[value] += amount`） | 同文件 `:1227-1232` |
| 图标→属性自动补齐 | `FoldIconAttributePairs` 给 `Icon:黑刀` 补 `Attribute:战斗 +1` | `Script/Manager/EffectEngine.cs:8736-8780` |
| 现有绕法 | 写两条光环（`机械` / `魔像` 各一条） | 会产生两份 `Attribute:战斗 +1` ⇒ 既是机械又是魔像的角色 **+2 战斗**（错） |

## 3. 契约

| 项 | 规定 |
|---|---|
| 输入 | `EffectData.AuraFilterSubCategory` 扩展为**逗号分隔清单**（如 `"机械,魔像"`）；空串＝不限（不变） |
| 兼容 | 单值（无逗号）**行为逐字不变**；现有 LC010 `"僧侣"`、JZ048 等零影响 |
| 匹配 | 拆分后**任一命中**即通过（OR）；比较仍走 `HasSubCategory`（当前有效类别，含运行期授予/形态改写，口径不变） |
| 空格/空项 | 两端去空白；空项跳过；全空 ⇒ 视为"不限"（危险）⇒ **改为 fail-closed：全空项时该滤镜判定为 false 并打日志**（防止 `" , "` 静默变成不限） |
| 非法值 | 未登记子类别名 = 永不命中（不报错，与现行为一致） |
| 去重 | 同一条光环只授一次（单一 `ContinuousGrants` 列表）⇒ 不需要额外去重机制；**不得**用"两条光环 + 去重表"实现 |
| 同步/身份 | 滤镜不涉及身份锁与版本号，不改快照 |

## 4. 验收

| 类型 | 用例 |
|---|---|
| 正例 | `AuraFilterSubCategory="机械,魔像"`：机械角色吃到、魔像角色吃到、**两者皆是**的角色只 **+1 战斗**（图标唯一 + 属性 +1） |
| 反例 | ①单值路径回归（LC010 僧侣仍工作，非僧侣不吃）；②`"机械"` 与 `"机械,魔像"` 对同时是两者的角色分别得 +1（不得 +2）；③子类别由运行期授予时能被 OR 命中（`HasSubCategory` 口径不变） |
| 反向验证 | 把逗号拆分去掉（退回单值精确比较）⇒ 正例中"魔像"目标必须红 |
| 档位 | 共享筛选层 ⇒ fast + 受影响套件（`P3AuraFilterTests`、`LcCardBatchB2Tests`、`JzWmLifecyclePrimitiveTests`），收口分片、交付全量 |
| 人工 | 未做 ⇒ 记未验证 |

## 5. 影响面

`IsAuraTargetEligible` 是**所有光环共用**的筛选函数 ⇒ 回归面＝全部 `IsAura` 卡（LC010、JC038、JC051、JC105、XQ031、WM035…）。单值卡必须零行为变化（用现有套件守）。

## 6. 回执（实施后填）

```text
实施文件／用例：
命令／run-id／退出码／套件-用例基数：
负例（摘哪一处 ⇒ 哪条红）：
单值卡零变化证据：
放行消费者：CQ001-2
```

## 7. 回执（2026-11-15 实施完成）

```text
实施文件：Script/Manager/EffectEngine.cs（AuraSubCategoryMatches ＋ UnregisterPersistent 光环还原）、
          Script/Data/Effects/EffectData.cs（AuraFilterSubCategory 文档补"逗号＝并集"）、
          Cards/Effects/PlayerCards/CQ/CQ001_daolingyuanpeienxi.cs（两条光环均 AuraKeyByEffect=true）
用例：TkCqFirstBatchTests.TestNp02C_光环子类别并集
负例实测：把拆分逻辑退回"整串精确比较" ⇒ 「机械角色获得［黑刀］」红（2026-11-15 实测）
单值卡零变化：P3AuraFilterTests 8/8、ContinuousRegistryTests 4/4、JzWmLifecyclePrimitiveTests 11/11 单跑绿
附带修复（同族缺陷，必须一起修）：
  · 同卡两条光环原先共用登记键 `source.UID` ⇒ 互相覆盖/错撤；CQ001 用 `AuraKeyByEffect=true`
    区分成 `UID::EffectId`；
  · `UnregisterPersistent` 的还原只查 `card.UID` ⇒ `AuraKeyByEffect` 的键**一条都撤不掉**（离场后
    全场仍吃加成），已改为前缀匹配。
放行的消费者能力：CQ001-2
```

> `AuraKeyByEffect` 此前只有 JzWm 一处用例用到；其"离场撤不掉"的洞本批一并堵上，建议后续为它单独补一条守门。
