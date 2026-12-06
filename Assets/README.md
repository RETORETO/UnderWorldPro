# `Assets/` —— 共享图元与界面贴图

> 2026-11-20 建立。原本这些文件散在 `Cards/Image/` 根层（和卡图混在一起）。
> **边界只有一条**，见下；违反它的东西由 `CardArtWebpTests` 两条用例直接判红。

---

## 1. 边界

| 目录 | 放什么 | 加载方式 | 进 pck？ |
| --- | --- | --- | --- |
| `Cards/Image/{PlayerCards,CouncilCards,AreaCards}/` | **卡图**：每张卡一张，按卡号/套系归档 | `CardArtPath` 拼路径 → `CardArtStore`（Web 走 HTTP 按需拉） | ❌ Web 导出排除，落到 `art/` |
| `Assets/` | **共享图元 + 界面贴图**：与具体卡实例无关，一张图被多处/多卡复用 | 直接 `ResourceLoader.Load<Texture2D>` | ✅ 打包进 pck |

判据不是"看着像不像卡图"，而是**工具链怎么用这两棵树**：Web 导出按 `Cards/Image/{三棵子树}/*`
排除、`导出Web版.ps1` 的 5.5 步按同样三棵树复制到 `art/`。所以卡图区一旦混进背景/卡背/图标，
它们会被一起排除 ⇒ **Web 端静默缺图**（首页没背景、卡背变白，一句报错都没有）。

## 2. 目录与命名

```
Assets/
├── Backdrops/     界面与战场背景（KeepAspectCovered 等比铺满裁切，见 BackdropHelper）
│   ├── tabletop.jpg        玩家区整块底图（ArenaBackdrop.PlayerZoneImage）
│   ├── scene_01.jpg  scene_02.jpg  scene_03.jpg  scene_04.jpg
│   └── scene_06.jpg  scene_07.jpg  scene_08.jpg  scene_09.jpg
├── CardBacks/
│   ├── card_back.jpg       玩家卡/秘社卡卡背（CardUI / CouncilCardUI / DeckBuilder / GhostCard）
│   └── area_card_back.jpg  地区卡卡背（AreaCardUI / AreaSlot）
├── Piles/         窄竖条插画（90×365），牌堆侧边
│   ├── pile_saint.jpg      持十字的兜帽人（BackdropHelper.PileSaint）
│   └── pile_reaper.jpg     持镰刀的死神（BackdropHelper.PileReaper）
└── Panels/        皮革纹理
    ├── hand_strip.jpg      极扁噪点纹理 1350×100，手牌区底纹（HandLeather）
    └── side_panel.jpg      竖版皮革面板 300×900，菜单侧栏（LeatherPanel）
```

图标图元在 `Assets/Icons/`，另有自己的 README（那里的命名口径按"能力/颜色/领域/组织"分类走，
和本文件不同类，不要合并）。

`scene_05` 不存在——原文件名就是 `桌面1/2/3/4/6/7/8/9`（跳号），改名时**保留跳号**，
这样 `scene_NN` 与历史记录里的 `桌面N` 能一对一互查，不会因为重新编号而错位。

## 3. 原名 → 现名

| 原名（`Cards/Image/`） | 现名 | 用途 |
| --- | --- | --- |
| `CardBack.jpg` | `CardBacks/card_back.jpg` | 玩家/秘社卡背 |
| `AreaCardBack.jpg` | `CardBacks/area_card_back.jpg` | 地区卡背 |
| `桌面.jpg` | `Backdrops/tabletop.jpg` | 玩家区整块背景 |
| `桌面1.jpg` | `Backdrops/scene_01.jpg` | 场景图 |
| `桌面2.jpg` | `Backdrops/scene_02.jpg` | 场景图 |
| `桌面3.jpg` | `Backdrops/scene_03.jpg` | 场景图（大厅/战场取景） |
| `桌面4.jpg` | `Backdrops/scene_04.jpg` | 场景图（**首页封面**，用户指定） |
| `桌面6.jpg` | `Backdrops/scene_06.jpg` | 场景图（工业厂区/组卡器封面） |
| `桌面7.jpg` | `Backdrops/scene_07.jpg` | 场景图 |
| `桌面8.jpg` | `Backdrops/scene_08.jpg` | 场景图（房间页封面） |
| `桌面9.jpg` | `Backdrops/scene_09.jpg` | 场景图 |
| `堆叠1.jpg` | `Piles/pile_saint.jpg` | 牌堆侧边插画 |
| `堆叠2.jpg` | `Piles/pile_reaper.jpg` | 牌堆侧边插画 |
| `手牌.jpg` | `Panels/hand_strip.jpg` | 手牌区底纹 |
| `牌手信息.jpg` | `Panels/side_panel.jpg` | 菜单侧栏面板 |

## 4. 为什么不转 WebP

卡图转 WebP 是因为它**体量**顶不住（508MB → 43.9MB，且 Web 端要外置按需拉）。
这 15 张全部合计约 2.4MB（其中两张卡背各 700KB），且 `CardUI` 等 5 处代码按**文件名字面量**
加载、`CardArtWebpTests` 专门断言"`CardUI` 只能有 1 处 `.jpg`"。

换格式对收益（省不到 1.5MB）与风险（改 5 处代码 + 3 条断言 + 4 个 `.tscn` 的 ext_resource）
不成比例，故**这批保持 `.jpg` 原样**，只做搬家与改名。真要压，单独开一批，别混在结构调整里做。

## 5. 改路径的纪律

1. 这 15 个文件的 `.import` 与 4 个 `.tscn` 的 `ext_resource` 都按 **uid** 解析，搬文件时
   必须连 `.import` 一起搬、并保留其中的 `uid=`；只搬图片会把场景引用打断（Godot 退回按路径找）。
2. 改完跑一次 `godot --headless --path . --import` 重建 `.ctex` 缓存。
3. `CardArtWebpTests.TestAssetsPathsResolve` 会逐字核对 `Script/`、`Scenes/` 里每个
   `res://Assets/` 字面量是否存在——"改了一半路径"不再靠人眼看背景有没有变。
