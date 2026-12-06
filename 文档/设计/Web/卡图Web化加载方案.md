# 卡图体积优化方案（Web 首屏体积前置工作）

> **2026-11-04 按实测重写。** 上一版把 W1 描述成"转 WebP + 改加载代码"，经代码核查与 20 张真机重导实测，
> **W1 可以零代码完成**：只改 `.import` 导入参数，不转文件格式、不改任何 `.cs`、不涉及扩展名解耦。
> 本文档用「⚠️修正」标记与旧结论的差异。
>
> **状态：W1 已于 2026-11-04 全量落地并完成回归**（779 张卡面，真实 ctex 429.26 MB → 34.91 MB）。
> 见 §2.2 / §7。可复现脚本：`工具/Web/卡图压缩W1.py`。

---

## 一、现状量化（2026-11-04 实测，旧数据已过时）

| 项目 | 实测值 | 说明 |
|---|---|---|
| 卡图源文件 | 794 张 `.jpg`，磁盘约 **517 MB** | 旧文档写 654 MB（已过时） |
| 单张 jpg 最大 | **1.45 MB**（BH002） | 旧文档写 6.4 MB（BQ064 现仅 1.25 MB） |
| 其中"卡图"（PlayerCards / CouncilCards / AreaCards） | **779 张** | |
| 导入产物 `.ctex` 合计 | **约 424 MB** | |
| **2000px 级超大图** | **92 张，ctex 合计 186.7 MB（占 44%）** | 体积大头 |
| 单张 ctex 最大 | **约 4 MB**（`JC074` 2070×2820、`XQ001` 1808×2576） | 无损 + 超高分辨率 |
| 对外 Web 包（旧导出记录） | pck ≈ 259 MB（卡图 ≈ 249 MB）+ wasm ≈ 54 MB，首屏 ≈ 313 MB | 仅供参考 |

**根因**：所有卡图的 `.import` 都是 `compress/mode=0`（**无损**）——约 1.4 MB 的 jpg 被导入成约 450 KB 的 ctex；而 92 张 2000px 级大图更是导入成约 4 MB 的 ctex。卡牌在 1920×1080 下实际显示尺寸 ≤ 约 500 px，高清无损毫无必要。

---

## 二、推荐方案：W1 = 只改 `.import` 参数（零代码）

### 2.1 为什么可行

Godot 4 的 2D 有损模式（`compress/mode=1`）底层即 WebP 编码，等价于"把卡图转成 WebP 再打包"，但**源文件仍是 `.jpg`**，因此：

- 不改任何 `.cs`（`CardArtPath` / `CardUI.ResolveCardImagePath` 都不用动）；
- 不涉及扩展名解耦（源仍是 `.jpg`，`ResolveCardImagePath` 照常命中）；
- git 只改 779 个**小文本** `.import` 文件，而不是 517 MB 二进制换血；
- 与"平滑移动"那条线**零文件交集**，可任意并行。

参数（只改这三个字段）：

```ini
compress/mode=1            # 0=无损 → 1=有损（Godot 2D 有损底层即 WebP）
compress/lossy_quality=0.78
process/size_limit=512     # 长边 ≤ 512（⚠️ 只对卡图，见 2.4）
```

改完让 Godot 重导（`--headless --import`）即生效。

### 2.2 实测数据（20 张抽样 → 779 张全量落地）

**抽样（20 张代表性卡，真实 Godot 重导）**

| 指标 | 结果 |
|---|---|
| 19 张卡 ctex（真实） | **13.23 MB → 0.72 MB（5.4%）** |
| 单张 PSNR（Pillow 模拟 512+q78） | 平均 **31.9 dB**（>30 可接受） |

**全量落地（2026-11-04，779 张卡面，真实重导 779 steps / 61 秒）**

| 范围 | 张数 | 改前 ctex | 改后 ctex | 比例 |
|---|---|---|---|---|
| PlayerCards | 733 | 414.57 MB | **28.09 MB** | 6.8% |
| CouncilCards | 17 | 3.00 MB | **0.53 MB** | 17.7% |
| AreaCards | 29 | 6.38 MB | **0.98 MB** | 15.4% |
| **卡面小计** | **779** | **423.95 MB** | **29.60 MB** | **7.0%** |
| UI 根目录（不动） | 15 | 4.90 MB | 4.90 MB | — |
| **全部 ctex** | 794 | **429.26 MB** | **34.91 MB** | **8.1%** |

- 全量结果比抽样外推（33 MB）略差但同量级，**落在原目标 30–40 MB 内**；
- ctex 文件数保持 811 未变 → Godot 重导复用了原 ctex 文件名，**没有产生孤儿文件**；
- 典型单卡（真实 ctex 前后）：

| 卡 | 原 jpg | 原 ctex | 新 ctex | 比例 |
|---|---|---|---|---|
| BH002（454×634 典型） | 1488 K | 467.4 K | 56.3 K | 12.1% |
| JC074（2070×2820 超大） | 1400 K | 4093.6 K | 36.2 K | **0.9%** |
| XQ001（1808×2576 超大） | 1356 K | 4088.8 K | 40.8 K | **1.0%** |
| DQ001（558×401 地区卡） | 30 K | 176.1 K | 28.7 K | 16.3% |

> 收益主要来自 92 张 2000px 级超大图（原 ctex 合计 186.7 MB，占 44%），`size_limit=512` 把单张 4 MB 砍到 ~40 KB。

**画质验收（真实 ctex 导 PNG，同尺寸并排）**

- 典型卡（BH002）丶地区卡（DQ001）：规则小字与标题清晰，**看不出差异**；
- 最坏情况（JC074，2070×2820 → 375×512，降 5.5 倍）：正文规则清晰，**仅底部斜体风味文字略软**；在游戏内 ≤500px 显示尺寸下不可辨；
- 无色带、无块状伪影、无色彩偏移。

> 若日后觉得风味文字偏软，可把 `size_limit` 提到 640（体积约按面积 ×1.56，全量约 46 MB），
> 只需重跑一次 `工具/Web/卡图压缩W1.py` 改参数并重导，无代码改动。

### 2.3 实测 pck 变化

⚠️ **2026-11-04 二次更正**：下面这张表最初是用
`--export-pack "Windows Desktop"` 量的。**桌面预设与 Web 预设的 pck 不可比** ——
Web 包的 `.godot/mono/publish/browser-wasm` 会额外打进 64 MB .NET 发布产物
（其中 26 个 `.a` 静态库 25.6 MB），所以：

| 口径 | pck 体积 |
|---|---|
| 桌面预设 `--export-pack`（W1 后） | 49.62 MB |
| **Web 预设实际导出（W1 后）** | **109.8 MB** |

首屏的真实数字见 `Web导出环境状态与下一步.md` §6。W1 本身的收益（卡图 ctex 429→34.91 MB）
不受影响，受影响的是对"pck 总量"的理解。

| 指标 | 改前（历史记录） | 改后 | 变化 |
|---|---|---|---|
| 卡图 ctex（`.godot/imported`） | 429.26 MB | **34.91 MB** | **−92%** |
| pck 总量（Web 预设） | ≈ 259 MB | **109.8 MB** | −58% |
| Web 首屏（+ wasm Brotli） | ≈ 313 MB | **≈ 66 MB** | **−79%** |

- pck 含 34.9 MB 卡图 ctex + 64 MB .NET 发布产物 + 字体/场景/脚本；
- **剩余大头已经不是卡图，而是 .NET 发布产物**（64 MB，占 58%），见 §6.2 的后续项；
  1. 压缩 wasm（Brotli，通常 54 MB → 12–15 MB）；
  2. W2 外置 CDN + 按需拉取（把 ~40 MB 卡图移出首屏）。

### 2.4 ⚠️ 关键边界（不遵守会毁图）

- **`process/size_limit=512` 只能用于卡面。** UI 背景/面板（`桌面1-9.jpg`、`堆叠1-2.jpg`、`牌手信息.jpg`、`手牌.jpg`）是 1300×370 / 1350×100 之类的宽幅图，`size_limit=512` 会把它们压成 512×38 **直接毁掉**。
- **本次落地的实际取舍：UI 图与卡背完全不碰**（保持 `mode=0 / q0.7 / limit=0`）。
  理由：15 张 UI 图 ctex 合计仅 **4.90 MB（1.1%）**，而它们全屏铺底，有损压缩的风险是整屏色带；收益与风险不成比例。
  卡背（`CardBack.jpg` / `AreaCardBack.jpg`，744×1039）同理，2 张、收益 <2 MB，留给人工判断。
- 作用范围严格白名单：`Cards/Image/PlayerCards/**`、`Cards/Image/CouncilCards/**`、`Cards/Image/AreaCards/**`。
  脚本 `工具/Web/卡图压缩W1.py` 只遍历这三个目录，根目录背景图不会被误伤。

### 2.5 落地与回滚

```bash
# 1) 改参数（dry-run 先看样例 diff；确认后加 --apply）
python 工具/Web/卡图压缩W1.py
python 工具/Web/卡图压缩W1.py --apply

# 2) 重导（61 秒 / 779 张）
"<引擎目录>/Godot_v4.7.2-stable_mono_win64_console.exe" \
  --headless --import --path "<工程根>"

# 3) 回滚（参数逆向，再重导一次即可；也可直接 git checkout -- Cards/Image）
python 工具/Web/卡图压缩W1.py --revert --apply
```

- 脚本按 **完整行** 正则替换，不会误伤 `mode=10` 之类的子串；
- 采用「先读全文 → 再写」的顺序（旧版 `prepare_import.py` 曾因 `open(...,"w")` 在参数求值阶段截断文件，清空了 19 个 `.import`）；
- 每个文件恰好 3 行变化 → 779 文件 / 2337 insertions，diff 干净可 review。
- ⚠️ 重导会顺带生成约 147 个未跟踪的 `*.uid`（Godot 4.4+ 伴生文件）。仓库已有 533 个 `.uid` 入库，本次一并提交以保持一致；若不想提交，删除即可，下次重导会再生成。

---

## 三、若 W1 仍不够：W2 外置 CDN + 按需拉取

### 3.1 前提（现有架构已具备）

`Script/Net/GameSnapshot.cs` 的 `ZoneCardRef` 带 `TemplateUid`（指向静态卡数据）与 `IsHidden`（对手手牌只画卡背）。因此客户端能确切知道本局需要哪些卡，单局实际拉取量 = 双方可见牌 + 地区 + 秘社 ≈ **40–60 张**，而非 779 张。

### 3.2 实现要点

```
【客户端】进房间 → 拿到本局 TemplateUid 清单 → 查本地缓存(IndexedDB) → 只 HTTPRequest 拉缺失的
         → 边到边显示卡背占位 → 用 TextureLoader / HTTPRequest + ImageTexture 落地
【服务端】可下发清单，或客户端本地按 Decks/*.json 计算
```

- 需要静态托管（对象存储 + CDN）、HTTPS；
- 需处理离线/弱网与缓存失效。

### 3.3 ⚠️修正：`exclude_filter` 必须跟"最终源扩展名"

| W1 走的路线 | 源文件扩展名 | `exclude_filter` 应写 |
|---|---|---|
| **`.import` 参数路线（推荐）** | 仍是 `.jpg` | `Cards/Image/**/*.jpg`（旧文档写法正确） |
| 真转 WebP | 变成 `.webp` | **必须写 `.webp`**；旧文档的 `*.jpg` 会失效 |

---

## 四、⚠️修正：卡图路径解析的真实位置（旧文档已过时）

旧文档只写了 `CardUI.cs:764` 与 `ResourceDirScan.cs:85-99`，**已过时**（764 行现在是翻面动画的标签显隐逻辑）。实测存在**两套独立解析**：

| 解析器 | 位置 | 被谁使用 |
|---|---|---|
| `CardArtPath` | `Script/UI/CardArtPath.cs`（`.jpg` 硬编码 4 处：`ForPlayer/ForCouncil/ForTemplate/ForInstance`） | `ArenaOl` / `StackEntryUI` / `TriggerEntryUI` / `PublicRevealToast` |
| `CardUI.ResolveCardImagePath` | `Script/UI/CardUI.cs:1111-1157`（`ResourceLoader.Exists` + `DirAccess` 模糊匹配） | `CardUI` 正面加载、`DeckBuilder`（3 处）、`CardHoverPreview` |

**重要**：走 `.import` 参数路线时，源仍是 `.jpg`，**以上两处都不需要改**。只有"真转 WebP"才需要把两处都解耦成"按 UID 匹配、忽略扩展名"。

---

## 五、⚠️修正：资产入库与多设备同步

- `Cards/Image` 下 **794 张 `.jpg` + 794 个 `.jpg.import` 已入库**（约 517 MB；其中卡面 779、UI 根目录 15）。卡图**不是** untracked。
- 因此：
  - **`.import` 参数路线**：git diff 只有 779 个小文本文件（约 1–2 MB），轻量、可正常在两台设备间同步。
  - **"真转 WebP"**：等于删 781 jpg + 加 781 webp + 改 781 .import，是 **500 MB+ 级二进制提交**，仓库与历史都会膨胀，慎用。
- 重导后 `.godot/imported/*.ctex` 属 gitignore，各设备打开工程会自动重建。
- 两台设备并发改时：`.import` 路线只动 `Cards/Image/**/*.import`，与平滑移动的 `Script/UI/*.cs` 零交集；`git checkout --` 可随时还原参数。

---

## 六、与"平滑移动"并行（结论）

- 平滑移动改 `CardFlyLayer / CardFlipAnim / CardFaceRule / CardMoveAnim / Layers / ArenaOl / CardUI(翻面区)`；
- 本方案（W1 `.import` 路线）**不碰任何 `.cs`**，只改 `Cards/Image/**/*.import`，二者**零文件交集**；
- 无强制先后。先做 W1 不会造成 W2 返工：W1 的产物（缩小后的卡图）正是 W2 的输入；W2 只需再加"外置 + 按需加载"。

---

## 七、行动清单

- [x] 抽样 20 张实测体积/画质（2026-11-04，见 §2.2）
- [x] 批量把卡面 `.import` 改为 `mode=1 / lossy_quality=0.78 / size_limit=512`（779 张，PlayerCards / CouncilCards / AreaCards）
- [x] UI 背景/面板/卡背：**维持无损不动**（收益仅 4.9 MB，风险是整屏色带）
- [x] `godot_console.exe --headless --import --path <工程根>` 重导（779 steps / 61 秒）
- [x] 量 `.godot/imported` ctex 总量：**429.26 MB → 34.91 MB**（卡面 29.60 MB，目标 ≤ 40 MB 达成）
- [x] 画质验收：真实 ctex 导 PNG 同尺寸并排，正文清晰、仅超大卡风味文字略软
- [x] 全量回归 230 套件 / 2069 用例，0 失败（`logs/w1-cardart-lossy.txt`）
- [x] 导出 pck 实测：桌面预设 49.62 MB（**不可代表 Web**）；Web 预设实际 **109.8 MB**，详见 §2.x 更正
- [ ] 导出 pck，量实际体积
- [ ] 真机网络实测首屏
- [ ] （可选）若仍大，再上 W2 外置 CDN + 按需拉取

---

## 附：实测复现

**正式工具（入库，可复用到任意机器）**

- `工具/Web/卡图压缩W1.py`
  - 默认 dry-run；`--apply` 写入；`--revert --apply` 回滚
  - 作用范围写死在脚本内（三个卡面目录），根目录 UI 图不会被误伤

**一次性实验脚本与对比图（`.workbuddy/tmp/webp-test/`，不入库）**

- `select_and_sim.py` / `sim_fixed.py`：体积 + PSNR 模拟
- `measure_ctex.py`：真实 ctex 前后对比
- `w1cmp_BH002.png` / `w1cmp_JC074.png` / `w1cmp_DQ001.png`：落地后真实 ctex 画质对比（左原图 / 右 W1）
- `realcmp_*.png`：抽样阶段的对比图
- 汇总 JSON：`sim_fixed.json`、`import_test_info.json`

**重导命令**

```bash
"<引擎目录>/Godot_v4.7.2-stable_mono_win64_console.exe" \
  --headless --import --path "<工程根>"
```
