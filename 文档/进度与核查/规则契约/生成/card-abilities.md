# 卡片能力索引（生成物，禁止手改）

> 由 `python 工具/规则契约.py export --run-id <id>` 从**注册后的真实对象**导出；
> 卡名与卡文以 `.tres` 为唯一事实源，本文件只记结构事实（路径／字段／动词／契约／指纹）。

- 玩家卡包：JC、XQ、XG、LC、JZ、WM、BQ、CQ、BH、TK（667 张；无能力 0 张）
- 秘社卡包：JC、LC、JZ、WM、BQ、CQ（38 张；无能力 0 张）
- 能力节点：3300 个（ability 1305／mode 103／action 953／cardRule 272／card 667；玩家卡 3032／秘社 268）
- 印刷费用范围：0–19
- 导出失败：0

## 包统计

| 包 | 资源数 | 能力节点 | 模式 | 动作 | 卡级规则 |
|---|---|---|---|---|---|
| JC | 135 | 240 | 4 | 168 | 38 |
| XQ | 52 | 86 | 4 | 67 | 17 |
| XG | 48 | 119 | 6 | 72 | 16 |
| LC | 30 | 57 | 2 | 44 | 15 |
| JZ | 77 | 152 | 2 | 104 | 21 |
| WM | 100 | 243 | 10 | 166 | 34 |
| BQ | 117 | 131 | 0 | 100 | 32 |
| CQ | 39 | 110 | 11 | 94 | 36 |
| BH | 60 | 77 | 4 | 55 | 14 |
| TK | 13 | 11 | 0 | 2 | 1 |

## 契约覆盖（按适用特征推导，不代表已接线）

| 契约 | 命中能力节点 | 已接线消费者 | 实现状态 |
|---|---|---|---|
| `DECK.COUNCIL_RESTRICTION` | 35 | 7/7 | Wired |
| `CARD.INHERENT_RULES` | 0 | 18/19 | Wired |
| `CONTINUOUS.LIFECYCLE` | 0 | 9/10 | Wired |
| `PRODUCTION.REGISTRATION` | 0 | 3/3 | Wired |
| `TARGET.ELIGIBILITY` | 333 | 19/24 | Wired |
| `FILTER.CURRENT_KEYWORD` | 5 | 3/4 | Wired |
| `ACTION.COMPLETION` | 135 | 15/16 | Wired |
| `IDENTITY.SELECTED_OBJECT` | 154 | 7/7 | Wired |
| `EVENT.HISTORICAL_FACT` | 36 | 24/32 | Wired |
| `EVENT.SEALED_HOST` | 6 | 4/4 | Wired |
| `SETTLEMENT.LIFECYCLE` | 35 | 35/41 | Wired |
| `CHOICE.PROTOCOL` | 215 | 9/16 | Wired |
| `VISIBILITY.AUTHORIZATION` | 17 | 9/11 | Wired |
| `COST.SHARED_ONESHOT` | 0 | 9/9 | Wired |

## 转变面资源（同号另一面，不作独立卡）

改面走 `CardTemplateLookup.ResolveAlternateForm`，不经卡索引；这些文件**不**计入卡数与能力节点。

- `ZHBH005_jihuaxunidaoshi.tres（res://Cards/Data/PlayerCards/BH/ZHBH005_jihuaxunidaoshi.tres）`

