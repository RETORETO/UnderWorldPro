# 卡面图标资源（`res://Assets/Icons/`）

> 2026-11-20 建立。**70 个图元，全部 128×128、带 alpha、无损 WebP**。
> 目录名 / 文件名只用 ASCII 小写英文与下划线；中文原名与英文名的对应关系见下表，**改名前先读 §2 的口径**。
> 2026-12-01：按高清总图替换了其中 28 枚（文件名字面量不变，仅换像素），并新增 28 枚
> （4 个 Inline、1 个 Badge、1 个 `Color/brown`、1 个 `Ability/defense`、21 个 `Cost/` 费用数字）。
> 本次只改表现，不动游戏规则。程序侧已同步：`DeckFilterIcons` 去掉 Inline 运行时二次反色、
> 补齐 4 个新组织映射、新增 `CostIcon`；`CardArtWebpTests` 接受 `brown.webp`；
> 下拉框撤销 2026-11-29 的纯文字改动，领域/颜色/组织/卡组颜色筛选恢复 30px 图标。

---

## 1. 目录结构

```
Assets/Icons/
├── Ability/                       能力图标（黑/白两套，各 3 种）
│   ├── investigation.webp                 调查（黑眼）
│   ├── strength.webp                      战斗（黑刀）
│   ├── power.webp                         势力（黑星）
│   ├── first_strike_investigation.webp    先手调查（白眼）
│   ├── first_strike_strength.webp         先手战斗（白刀）
│   ├── first_strike_power.webp            先手势力（白星）
│   └── defense.webp                       防御（黑盾 1，2026-12-01 新增）
├── Cost/                          费用数字（2026-12-01 新增，白圆）
│   ├── x.webp                             费用 X
│   └── 0.webp … 19.webp                   费用 0~19（共 21 枚）
├── Symbol/                        通用符号（非"能力图标"）
│   ├── cost.webp                          费用
│   ├── tap.webp                           横置本卡牌
│   ├── fast_action.webp                   快速行动
│   ├── first_player_marker.webp           先手标志
│   └── defense_modifier.webp              防御力修正
├── Domain/                        魔法领域（对齐 `Script.Enums.MagicDomain`）
│   ├── mind.webp  divine.webp  star.webp  death.webp  blood.webp
├── Color/                         颜色（对齐 `Script.Enums.CardColor`）：纯色盾
│   └── black.webp  gray.webp  green.webp  purple.webp  red.webp
│       white.webp  blue.webp  yellow.webp  brown.webp（中立表现用，非忠诚需求）
└── Faction/                       组织徽章／内联符号（对齐 `PlayerCardData.Organization` 中文取值）
    ├── Badge/                     徽章：卡框/信息区用，13 个派系齐全（含中立）
    └── Inline/                    文本框内联符号：卡文行内，13 个派系齐全（含中立）
```

**`Color/` 与 `Faction/` 是两套正交的键**：前者按 `CardColor` 颜色命名（忠诚在规则里按颜色计，
`ColorLoyaltyRequirement`／`GetColorLoyalty`），后者按 `Organization` 组织名命名（徽章／卡文内联）。
早期规则混用颜色与组织（一个派系绑定一个主色），已按现行口径拆开，见 §3.3。

## 2. 命名口径

| 类别 | 口径 | 依据 |
| --- | --- | --- |
| 目录名 | PascalCase（`Ability` / `Faction` / `Badge`） | 与 `Cards/Image/{PlayerCards,CouncilCards,AreaCards}`、`Assets/Backdrops` 同级同风格 |
| 能力图标 | 直接取 `PlayerCardData` 字段名小写：`Investigation` / `Strength` / `Power`，先手加 `first_strike_` 前缀 | 字段真名就是这三个（`FirstStrikeInvestigation` 等），代码里不用再建对照表 |
| 领域 | 取 `MagicDomain` 枚举值小写 | `Mind / Divine / Star / Death / Blood` 是枚举真名 |
| 颜色 | 取 `CardColor` 枚举值小写：`black / gray / green / purple / red / white / blue / yellow / brown` | 图元按**属性名**命名，与 `Domain/` 对称；同一张图既用于颜色忠诚（`ColorLoyaltyRequirement`／`GetColorLoyalty`），也用于卡面/筛选/统计条的颜色显示。8 色忠诚齐全，`brown`（中立）只作卡面/筛选的表现用图元，不产生忠诚需求 |
| 通用符号 | 取引擎/交互用语：`cost` / `tap` / `fast_action` / `first_player_marker` / `defense_modifier` | 与 `SetTapped`、`IsFirstPlayer`、`FastAction` 同一套词汇 |
| 组织徽章／内联符 | **拼音**（小写连写），仅限 `Faction/Badge` 与 `Faction/Inline` | 工程里组织名没有英文标识，只有中文 + 拼音文件名（`MSJC001_weimushouwang`、`MSJC005_guojiajigou`…）。用拼音可**逐字反查回中文**，不引入自造译名 |

## 3. 原名 → 现名对照

### 3.1 能力 / 符号 / 领域

| 原名 | 现名 | 备注 |
| --- | --- | --- |
| `调查能力.png` | `Ability/investigation.webp` | 黑底白色眼睛＝黑眼图标 |
| `战斗能力.png` | `Ability/strength.webp` | 黑刀（黑底白色刀） |
| `势力能力.png` | `Ability/power.webp` | 黑星（黑底白色星） |
| `先手调查能力.png` | `Ability/first_strike_investigation.webp` | 白眼（白底黑色眼睛） |
| `先手战斗能力.png` | `Ability/first_strike_strength.webp` | 白刀（白底黑色刀） |
| `先手势力能力.png` | `Ability/first_strike_power.webp` | 白星（白底黑色星） |
| `费用.png` | `Symbol/cost.webp` | 圈 1 |
| `横置本卡牌.png` | `Symbol/tap.webp` | 转向箭头 |
| `快速行动能力.png` | `Symbol/fast_action.webp` | 闪电 |
| `先手标志.png` | `Symbol/first_player_marker.webp` | 钥匙 |
| `防御力修正.png` | `Symbol/defense_modifier.webp` | 盾 +1 |
| `心灵领域.png` | `Domain/mind.webp` | 紫 |
| `神圣领域.png` | `Domain/divine.webp` | 黄 |
| `星空领域.png` | `Domain/star.webp` | 蓝 |
| `死亡领域.png` | `Domain/death.webp` | 绿 |
| `鲜血领域.png` | `Domain/blood.webp` | 红 |

### 3.2 组织徽章／内联符（`03_派系图标` / `05_文本框符号` 两家共用一套名字）

| 中文 | 文件名 | `Organization` 取值 | 主色（`CardColor`） |
| --- | --- | --- | --- |
| 中立 | `neutral` | `""`（无组织） | 0 Brown |
| 圣贤 | `shengxian` | `圣贤` | 2 White |
| 帷幕守望 | `weimushouwang` | `帷幕守望` | 1 Yellow |
| 政府 | `guojiajigou` | **`国家机构`** | 4 Gray |
| 方碑序列 | `fangbeixulie` | `方碑序列` | 7 Black |
| 梦境行者 | `mengjingxingzhe` | `梦境行者` | 5 Purple |
| 猎魔人 | `liemoren` | `猎魔人` | 3 Green |
| 王座会 | `wangzuohui` | `王座会` | 6 Blue |
| 鸣钟教派 | `mingzhongjiaopai` | `鸣钟教派` | 8 Red |
| 仙灵 | `xianling` | `仙灵` | 3 Green |
| 破茧者 | `pojianzhe` | `破茧者` | 8 Red |
| 炼金师学会 | `lianjinjixuehui` | `炼金师学会` | 0 Brown |
| 昆仑 | `kunlun` | `昆仑` | 2 White |

> ⚠ **图标原名叫"政府"，工程里叫"国家机构"**：这个派系的字段真名是 **`国家机构`**（`MSJC005_guojiajigou`、检索写法 `组织:国家机构`、规则书 §12 均如此），全库没有"政府"这个取值。故文件名取 `guojiajigou`，**不要**照着原图文件名再建一个 `zhengfu`，否则同一组织会有两个图元键。
> 色号映射依据 `文档/设计/秘社/秘社卡TRES字段修正对照.md`（按 `Colors` 主流取值统计得出，与徽章/颜色忠诚盾的实际配色逐条吻合），可用来对拍渲染是否选错色。**该表的"主色"列仅用于解释历史命名来源，不是 `Color/` 的命名依据**——后者直接按颜色本身命名。

### 3.3 颜色图元（`04_忠诚需求`）

目录 2026-11-20 由 `Faction/Loyalty/` 提升为顶层 `Color/`（中途曾短暂叫 `ColorLoyalty/`，
同日更正，理由见 §9），文件由组织名改为 `CardColor` 颜色名。
原图 8 个盾的实际配色已逐张目检＋像素采样确认（黑/灰/绿/紫/红/白/蓝/金黄），映射如下：

| 原名（组织） | 现名（颜色） | `CardColor` 枚举值 | 采样主色 |
| --- | --- | --- | --- |
| `fangbeixulie` 方碑序列 | `black.webp` | `Black` (7) | 深黑蓝 `#2a2e42` |
| `guojiajigou` 国家机构 | `gray.webp` | `Gray` (4) | `#86868f` |
| `liemoren` 猎魔人 | `green.webp` | `Green` (3) | `#569964` |
| `mengjingxingzhe` 梦境行者 | `purple.webp` | `Purple` (5) | `#d457f0` |
| `mingzhongjiaopai` 鸣钟教派 | `red.webp` | `Red` (8) | `#9e1d12` |
| `shengxian` 圣贤 | `white.webp` | `White` (2) | `#dadadd` |
| `wangzuohui` 王座会 | `blue.webp` | `Blue` (6) | `#2c72a8` |
| `weimushouwang` 帷幕守望 | `yellow.webp` | `Yellow` (1) | 金黄 `#dfab43` |

**`brown.webp` 于 2026-12-01 新增**：`Brown`=0 中立，忠诚在规则中只有 8 种非中立颜色需求，
`PlayerManager.GetColorLoyalty` 按 `CardColor` 遍历时中立值恒不计；此图元**只用于卡面/筛选的中立色表现**，
不参与任何忠诚结算。领域忠诚（`DomainLoyaltyRequirement`）另走 `Domain/` 的 5 个领域图元，与本目录无关。

## 4. 为什么是 WebP（以及为什么**无损**）

**结论：用 WebP，但必须无损（`lossless=True`），不要套 `工具/卡图转WebP.py` 的有损参数。**

实测（2026-11-20 首批 42 张 128×128 RGBA，Pillow 编码；2026-12-01 新增 6 枚同规格）：

| 编码 | 合计 | 相对 PNG |
| --- | --- | --- |
| 原 PNG | 502.0 KB | — |
| **WebP 无损** | **324.9 KB** | **−35%** |
| WebP q95 + alpha100 | 171.3 KB | −69% |
| WebP q90 + alpha100 | 141.1 KB | −75% |

1. **格式层面没有额外成本**：Godot 4 原生支持 WebP，且 `Cards/Image/**` 下的卡图在 A-1 批已全量转 WebP ⇒ 图元混放 PNG 反而是异类。
2. **无损才有意义**：这批是纯色高对比线条图 + 硬 alpha 边缘，有损 WebP 会在笔画边缘产生振铃/色晕，缩小到卡面上的 16–24 px 后表现为"脏边"。卡图走有损是因为它是照片，图标不是。
3. **体积差距不值得冒险**：无损与 q90 只差 184 KB，而这一批是要进 PCK 的常驻 UI 图元 —— 省下的 0.18 MB 换不来任何收益。
4. **转换前后逐像素回验通过**（`exact=True` 保留全透明像素的 RGB）⇒ 与原 PNG 完全等价，可安全删除 PNG 源文件。
5. `工具/卡图转WebP.py` **不适用于本目录**：它的 `SUBTREES` 只扫 `PlayerCards/CouncilCards/AreaCards`，且 `im.convert("RGB")` 会**丢掉 alpha**。本目录不吃这个脚本，避免以后误跑。

## 5. 接入注意事项

1. **路径**：`res://Assets/Icons/Ability/strength.webp` 等，直接 `GD.Load<Texture2D>()` 或 `ResourceLoader.Load`。
2. **导入已落地**：2026-11-20 首批 42 个 `.import` 与 `.godot/imported/*.ctex` 已由
   `godot --headless --path . --import` 生成并实测确认；2026-12-01 新增 6 枚后须重跑同一条命令（或直接开编辑器）生成对应 `.import`/`.ctex`。改图元后同样重跑。参数基线：
   - `compress/mode=0`（Lossless）—— **不要**跟卡图一样设成 `1`（Lossy），否则前述"脏边"就回来了；
   - `mipmaps/generate=false`（UI 定尺寸绘制）；若某处会把图标缩到 1/4 以下再考虑开；
   - `process/fix_alpha_border=true`（默认值，保留即可）。
3. **不要改文件名去"对齐"中文卡名**：本目录是**图元**，一张图被 600+ 张卡共享，按卡命名会退化成 600 份拷贝。
4. 新增/替换图元时，保持"128×128、RGBA、无损 WebP、全小写英文"四条，并在本文件表格里补一行。

## 6. 已丢弃的重复文件（2026-11-20 裁定）

`Image/02_能力图标/` 下 6 张与根目录 6 张**同设计**（归一化缩放后像素差 mean 1.5–4.8/255，仅画布留白与描边粗细不同），按"有重复用上一级目录的"裁定，**保留根目录版**，`02_能力图标/` 下的副本不进入工程：

| 丢弃 | 采用 |
| --- | --- |
| `02_能力图标/势力.png` | `势力能力.png` |
| `02_能力图标/势力_临时.png` | `先手势力能力.png` |
| `02_能力图标/战斗.png` | `战斗能力.png` |
| `02_能力图标/战斗_临时.png` | `先手战斗能力.png` |
| `02_能力图标/调查.png` | `调查能力.png` |
| `02_能力图标/调查_临时.png` | `先手调查能力.png` |

> 顺带纠正一处误读：`*_临时.png` 不是"临时占位图"，它就是**先手（白）版本**——与 `先手*能力.png` 同设计，白像素占比也吻合（如 4560 vs 4635）。

## 7. 覆盖缺口（按 `Cards/card_index.json` 全库 667 张统计）

2026-11-20 首批覆盖 9 个派系，缺 4 个取值共 25 张卡；**2026-12-01 已补齐 4 个 Inline 与炼金师学会 Badge**：

| `Organization` | 卡数 | 2026-11-20 | 2026-12-01 现状 |
| --- | --- | --- | --- |
| `仙灵` | 32 | 缺 Badge / Inline | Inline 已补，`Badge` 仍缺 |
| `破茧者` | 10 | 缺 Badge / Inline | Inline 已补，`Badge` 仍缺 |
| `炼金师学会` | 6 | 缺 Badge / Inline | **Badge / Inline 均已补** |
| `昆仑` | 2 | 缺 Badge / Inline | Inline 已补，`Badge` 仍缺 |

> 卡数以本次统计为准（首批文档记为 16/5/3/1，后随 JZ/CQ 卡包扩充）。
> `Faction/Inline/` 的 9 枚原有图标在 2026-12-01 统一由黑色反色为**白色系**，与新增 4 枚白色内联符一致；
> `Faction/Badge/` 不受影响，仍为原配色。
> 程序侧 `OrgIcon` 已不再二次反色，构筑下拉与卡文内联同为白色。

另有 `Organization` 为空的卡，落 `Faction/*/neutral.webp`。
颜色图元（`Color/`）忠诚无缺口：8 色对应全部 8 种可产生的颜色忠诚；`brown.webp` 仅作中立表现，不参与结算。

## 8. 与卡图区的边界（2026-11-20）

本目录原本建在 `Cards/Image/Icons/`，同日随"非卡图素材剥离"整体迁到 `Assets/Icons/`。
判据只有一条：**`Cards/Image` 只放卡图**——每张卡一张、按卡号归档、Web 端外置按需拉、
不进 pck；**凡是共享图元或界面贴图都归 `Assets/`**，打进 pck、代码直接 `ResourceLoader`。
详见 `Assets/README.md`。

## 9. 颜色／组织混用的纠正（2026-11-20）

早期规则把「派系」与「颜色」绑成一对一（一个组织对应一个主色），于是忠诚盾被命名为派系名，
放在 `Faction/Loyalty/`。现行规则中这是**两个正交维度**：

- `PlayerCardData.Colors`（`CardColor`，9 色）决定**颜色忠诚**需求，代码走
  `ColorLoyaltyRequirement` → `AssetLoyaltyRule` → `PlayerManager.GetColorLoyalty`；
- `PlayerCardData.MagicDomains`（`MagicDomain`，5 种）决定**领域忠诚**需求，代码走
  `DomainLoyaltyRequirement` → `GetDomainLoyalty`；
- `PlayerCardData.Organization`（组织名）只是卡片的派系归属，用于构筑检索与徽章显示，
  **不参与忠诚结算**。

因此本次把颜色图元从 `Faction/` 中剥离、提升为顶层 `Color/`，文件名改按颜色枚举值。
`Faction/{Badge,Inline}/` 保留组织名——它们确实是组织徽章，不是颜色图标。
此项为纯资源重组：这批图元此前零代码引用，改名不影响任何运行时逻辑。

### 为什么目录叫 `Color` 而不是 `ColorLoyalty`

中途曾用 `ColorLoyalty/`（想与代码字段 `ColorLoyaltyRequirement` 同源），同日更正为 `Color/`：

1. **与 `Domain/` 对称**：`Domain/` 存的是领域忠诚图元，目录叫 `Domain` 而非 `DomainLoyalty`；
   颜色图元没有理由单独带用途后缀。
2. **图元按属性名而非用途名命名**：这些是纯色盾，本质是「颜色」图标；颜色在构筑界面有详情、
   筛选、统计条等多个显示点，颜色忠诚只是其中之一。叫 `ColorLoyalty/` 会把通用图元窄化成单一用途。
3. **响应最初要求**：「这个目录和目录中的内容应当以颜色命名」——`Color/` 才是直接兑现。
   「忠诚走颜色」是**规则口径**，体现在文件名用 `CardColor` 枚举值、以及本文档的映射说明里，
   不需要再写进目录名。
