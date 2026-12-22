# 八套同步换代与第 0 代基准

本机已建立 G0，尚未启动 G1 正式训练。第 0 代固定中等难度，八套均有训练资格，每局只在一个席位提出新方案。名单只用于离线训练，不改变玩家匹配和 Cards/bot_release.json。

|卡组|标识|G0 策略|
|---|---|---|
|圣公会|white-anglican|angel-pivot|
|绿黑速攻|green-black-renown|renown-victory|
|黄白法术|yellow-white-spells|spell-force-window|
|蓝黑王座会|blue-black-throne|blue-black-throne-street-lane|
|现代红黑|red-black-modern|bell-keeper-v1|
|红黄鸣钟|bell-mages|bell-mages-v2|
|午夜电台|radio-luoteren|radio-v2|
|黑白复活|revival|revival-v2|

## 固定与复现

本机根目录为 %LOCALAPPDATA%/UnderWorldPro/BotTraining/eight-sync。zero/baseline.json 含八份完整构筑、策略、运行环境指纹和空的初代学习参数。zero/runtime 保存独立的无界面模拟工程，含 Godot 项目、程序集、数据和脚本。zero/tools 保存本次 Python 训练工具副本。系统安装的 Godot 使用原路径并核对哈希，未复制引擎本体。移动设备时需一并保留 zero、历代目录和 current.json 以及匹配的运行环境。

当前系列全程固定 G0 构筑和基础代码。项目目录以后重新编译不会改动本系列。若要换卡或引入人工修改的基础策略，另用新根目录初始化系列，不能把不同规则与构筑的成绩直接接上。旧训练目录仍保留。归档程序集 SHA256 为 392E6ED3348F3CE64F4B64E22B185534C5E3A7E78BCDE5558C89049F737FDA18。

每批 56 个有方向对局构成一轮，四轮覆盖所有席位与先手组合。训练 1224 组、开发验证 224 组、独立验收 328 组，共 5000 局，不含重试。每套 153、28、41 组。每个阶段的每套对七个对手的组数差不超过 1。不同代和不同阶段使用不同种子区间。

## 学习、验收与发布

1. 上代每套已接受的策略按代追加，双方加载相同的冻结版本。每层的动作类型、起始回合和轮转参数由本局种子与该层保存的偏移量确定。同局同侧各分支保持一致。先完成已开始的连续操作，已接受策略选中的动作优先。仅受测方可新增实验方案。
2. 延续连续操作训练，包含暗藏后立即现身、调查前现身、战斗前现身、按局面判断、留到下回合、延后快速操作和绿黑同卡换区。每个训练与开发开局均跑基线、原动作复现、替代。尚未自动搜索任意组合技。
3. 仅训练分区拟合岭回归。每类至少 40 个样本，特征至少 12 次，开发至少 8 次触发且净增至少 2 胜。优先使用本套通过的模型，样本不足时可用全体共享模型，本套开发净负则否决共享方案。开发未过的权重不进入验收。
4. 独立验收比较上代与上代加候选，包含未触发的对局。单套必须有 41 个完整有效配对、覆盖七个对手、至少 4 次实际触发、净胜至少增加 2 场。此为离线筛选默认值，不代表显著性检验。异常样本不计胜率，验收缺组的卡组保持原样。
5. 全部评测完成才写 generation.json，最后原子更新 current.json。未通过的卡组继承原有全部策略。即使全部保留也记录本批，以便下一批使用新种子。重新指定已完成的当前代只读取报告。旧代快照和 G0 不覆盖。训练分块、结果摘要及输入校验随批次保存，续跑须使用相同版本。
6. 独立基准复测对每个有方向组合跑四组，合计 224 组、448 局。基线为 G0 对 G0，候选为当前代对 G0。只供跨代观察，不参与模型筛选。训练批次本身不自动追加这部分局数。

## 命令

在项目根目录使用 PowerShell。本机建议固定使用本次归档脚本。开发入口为 工具/bot_player_generation.py，工具/bot_player_night.py 默认也转入同步换代模式，旧单批入口另加 --single-batch。

```powershell
$g = Join-Path $env:LOCALAPPDATA 'UnderWorldPro/BotTraining/eight-sync'
$runner = Join-Path $g 'zero/tools/bot_player_generation.py'
# 小范围流程验证，不发布
python -X utf8 $runner --generation 1 --smoke
# 下列正式任务尚未启动。中断后重复相同命令
python -X utf8 $runner --generation 1 --train --workers 2
# G1 完成后单独复测长期标杆
python -X utf8 $runner --generation 1 --benchmark --workers 2
```

可用 --pilot 预跑正式训练前 8 个开局，后续 --train 复用分块。G2 使用 --generation 2。查看 g0001 下的 progress.json、训练报告.md、model.json 和 summary.json。不要直接使用旧版单批工具写入代际目录。

## 本次验证

- 14 项 Python 测试通过，包含模拟两代发布、开发否决、独立验收隔离、断点与受损分块、名单和预算。四套 Godot 逻辑测试共 417 项通过。
- smoke-0001 正常策略跑 8 个训练开局、8 个独立流程开局，共 40 局全部有效，训练实际发生 7 次替代，开发集为空，验收只检验基线一致性。归档工具重新运行复用分块。未发布任何策略。
- integration-both 使用两层强制触发测试参数验证双方加载。8 组中 7 组正常，另 1 组单独复现为种子 109910001，黄白一席、绿黑二席。第 20 回合达到 2000 次操作上限，含 1375 次让过、384 次选择、146 次出牌，零拒绝。记录保存在 check-109910001，未确认卡效异常。强制触发数据全部隔离。
- 旧三轮胜率表位于 %LOCALAPPDATA%/UnderWorldPro/BotTraining/night-5000-sequence/八套卡组胜率矩阵.md。当时含纯蓝和早期红黑，且四套陪练之间没有互打。黄白合计 498/1872，对绿黑 48/378。现代红黑开发配对见《BOT现代红黑鸣钟构筑与守秘人决策》。旧成绩只用于确定复盘优先级。

