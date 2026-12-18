# UWPro

1v1 卡牌对战游戏 —— Godot 4.7.2 + C#（.NET 9），桌面与 Web 同源。

> 仓库名 `UnderWorldPro`，工程内部代号 `UWPro`（`project.godot` 里的 `config/name`）。
> 本仓库只放源码、卡池与文档，**不含任何启动 / 打包脚本**，下面直接给命令行。

## 快速开始

先装 **.NET（mono）版** Godot 4.7.2 —— 标准版加载不了 C# 脚本。

### 只想玩：加入公开测试服

测试服常驻 `120.76.248.92:28950`（WebSocket 传输，桌面 / 浏览器同服）。

用 Godot 打开 `project.godot`（首次会还原 NuGet 依赖，需要联网），F5 进主菜单，在联机页填地址即可；
或者命令行直接落在大厅：

```
Godot_v4.7.2-stable_mono_win64.exe --path . res://Scenes/Net/NetEntry.tscn -- --lobby 120.76.248.92 28950 你的昵称
```

### 本地起一个大厅服务端

```
Godot_v4.7.2-stable_mono_console.exe --headless --max-fps 30 --path . res://Scenes/Net/NetServer.tscn -- --port 28950
```

> `--max-fps 30` 别省：headless 不限帧会吃满一整个核。

### 本地三开自测

起一个服务端（上面那条），再开两个客户端（昵称不同）指向 `127.0.0.1:28950`：

```
Godot_v4.7.2-stable_mono_win64.exe --path . res://Scenes/Net/NetEntry.tscn -- --lobby 127.0.0.1 28950 玩家A
```

## Web 版

Web 构建带线程（SharedArrayBuffer），浏览器要求页面处于**跨源隔离**状态，所以必须通过 HTTP 打开、并带 COOP/COEP 响应头（配置示例见 `web_deploy_headers/`），直接双击 `index.html` 会报错。

自己导出需要 **魔改版 Godot**（官方版不支持 C# 导出 Web）。三条硬约束与踩坑记录见 `文档/设计/Web/Web导出环境状态与下一步.md`，要点是：引擎锁 4.7.2-stable、`TargetFramework` 必须与引擎内静态链接的 mono 运行时同代、导出后确认 pck 里 `Cards/card_index.json` 与 `Decks/*.json` 都在。

## 工程结构

| 目录 | 内容 |
|---|---|
| `Script/` | 全部 C# 代码：`Manager/` 规则引擎、`Cards/` 卡牌效果、`Net/` 联机、`UI/` 界面、`Tests/` 自检 |
| `Scenes/` | 场景；`TestsRunner.tscn` 是自检入口 |
| `Cards/` | 卡池：`Data/` 为 `.tres` 卡数据，`Image/` 为卡面，`card_index.json` 为索引 |
| `Decks/` | 预置卡组（含各色全量测试卡组） |
| `制作指南/` | 各类效果 / 卡型的制作规范，改卡前先看这份 |
| `文档/` | 需求原文、设计稿、进度账本 |
| `工具/` | Web 包检查、压测、文档链接修正等辅助脚本（Python / Node） |
| `fonts/` | Web 端字体兜底与授权说明 |

## 自检

```bash
dotnet build UWPro.csproj -c Debug
"<Godot 4.7.2 console 版>" --headless --path . res://Scenes/TestsRunner.tscn
```

末行出现 `>>> 全部逻辑正确性测试通过` 即全绿（当前 160+ 套件，约 1~2 分钟）。

### Web 对局性能回归

改动快照、规则扫描、Bot、卡牌动画、UI 刷新或资源生命周期后，可在任意窗口从工程根目录运行。普通卡牌数据、文案和局外页面调整通常只需对应功能测试。新增会批量触发或持续生成单位的卡牌应另加对应组合技场景。

使用 Python 3.10+、Chrome 或 Edge 和支持 C# Web 导出的 Godot。设置环境变量 `UW_WEB_GODOT` 为该可执行文件的完整路径，准备好 `build/web/art`。以下 PowerShell 命令使用新目录，生成仅供本地诊断的 Web 包，结束后在 `logs` 留下轨迹。

```powershell
python -X utf8 工具/Web/检查对局性能.py "logs/check-$(Get-Date -Format yyyyMMdd-HHmmss)" --export --rounds 4
```

已有诊断包可直接传目录并省略 `--export`。传入 JSONL 文件可离线复核，追加 `--baseline 旧轨迹.jsonl` 可比较预热后的中位数。使用同一机器、浏览器和相同活动负载。建议开发时先跑 4 轮，出现漂移或调整对象生命周期时复测 24 轮，集中发布前再做长时间验收。检查跨局对象、孤儿节点、堆叠峰值和采样完整性，耗时和分配差异由报告列出。固定黑黄紫电台场景不能替代墓地循环、联机或真实设备测试。

### BOT 自跑筛查

```text
<Godot console 版> --headless --path . res://Scenes/TestsRunner.tscn -- --only=BotBugScreenTests --seeds=71,173
<Godot console 版> --headless --path . res://Scenes/TestsRunner.tscn -- --only=BotBugScreenTests --seed=71 --bot-pair=white-anglican,green-black-renown --bot-full
```

默认让内置 BOT 按目录顺序循环配对，每个种子覆盖 11 场，每场最多做 70 次有效操作。指定 `--bot-pair` 可按报告中的座位重新跑同一场，追加 `--bot-full` 会继续跑到终局或达到动作上限。卡组 ID 见 `Script/IO/BotDeckCatalog.cs`。

单场 JSON 写入 `logs/bot-matches/`，包含种子、双方卡组指纹、动作轨迹、拒绝原因统计、卡牌与地区出牌统计。卡局、引擎异常、无效待决座位、预算内未推进、终局视图不一致会判失败。失败报告附复跑参数及双方最近快照，并尽可能保存权威快照。正常的规则拒绝落入诊断计数。

改了 `Cards/` 下的卡表后**必须**重生成索引，否则卡组构建器读不到新卡：

```bash
"<Godot console 版>" --headless --path . --script res://Script/Tools/CardIndexRunner.cs
```

## 卡牌素材

卡面美术与卡牌文本版权归**原作者**所有。本仓库是其非商业的电子化实现，仅用于开发与内部测试，不作商业分发；如原作者认为有不妥之处，请开 issue，会立即移除相关素材。

字体：Noto Sans SC / Noto Emoji（SIL OFL 1.1）、DejaVu Sans（Bitstream Vera），见 `fonts/字体授权说明.md`。

## 许可

代码暂未附开源协议（保留所有权利）。需要 MIT / Apache-2.0 之类的协议请开 issue 说明。
