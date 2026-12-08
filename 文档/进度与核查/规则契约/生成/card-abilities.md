# 卡片能力索引（生成物，禁止手改）

> 由 `python 工具/规则契约.py export --run-id <id>` 从**注册后的真实对象**导出；
> 卡名与卡文以 `.tres` 为唯一事实源，本文件只记结构事实（路径／字段／动词／契约／指纹）。

- 玩家卡包：JC、XQ、XG、LC、JZ、WM、BQ、CQ、BH、TK（667 张；无能力 0 张）
- 秘社卡包：JC、LC、JZ、WM、BQ、CQ（38 张；无能力 0 张）
- 能力节点：3795 个（ability 1525／mode 133／action 1166／cardRule 304／card 667；玩家卡 3519／秘社 276）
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
| BQ | 117 | 290 | 22 | 249 | 56 |
| CQ | 39 | 110 | 11 | 94 | 36 |
| BH | 60 | 132 | 11 | 116 | 20 |
| TK | 13 | 14 | 0 | 3 | 1 |

## 契约覆盖（按适用特征推导，不代表已接线）

| 契约 | 命中能力节点 | 已接线消费者 | 实现状态 |
|---|---|---|---|
| `DECK.COUNCIL_RESTRICTION` | 47 | 7/7 | Wired |
| `CARD.INHERENT_RULES` | 0 | 18/19 | Wired |
| `CONTINUOUS.LIFECYCLE` | 1 | 9/10 | Wired |
| `PRODUCTION.REGISTRATION` | 0 | 3/3 | Wired |
| `TARGET.ELIGIBILITY` | 375 | 19/24 | Wired |
| `FILTER.CURRENT_KEYWORD` | 5 | 3/4 | Wired |
| `ACTION.COMPLETION` | 164 | 16/17 | Wired |
| `IDENTITY.SELECTED_OBJECT` | 188 | 7/7 | Wired |
| `EVENT.HISTORICAL_FACT` | 44 | 25/33 | Wired |
| `EVENT.SEALED_HOST` | 6 | 4/4 | Wired |
| `SETTLEMENT.LIFECYCLE` | 49 | 35/41 | Wired |
| `CHOICE.PROTOCOL` | 236 | 10/17 | Wired |
| `VISIBILITY.AUTHORIZATION` | 18 | 9/11 | Wired |
| `COST.SHARED_ONESHOT` | 0 | 9/9 | Wired |

