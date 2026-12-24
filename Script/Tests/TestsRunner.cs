using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// Godot 编辑器内一键运行测试：将该脚本挂到一个 Node 上，运行场景即可在输出面板看到结果。
    /// 按 P0→P5 优先级顺序执行各系统逻辑正确性测试。
    /// </summary>
    [GlobalClass]
    public partial class TestsRunner : Node
    {

        /// <summary>
        /// 【套件注册表】单独抽出来，好让"分层/分片"这类**需要知道全部套件名**的门禁
        /// （`TestTierAuditTests` 校对 `--tier=fast` 里的名字有没有写错、能不能匹配到套件）
        /// 复用同一份事实。构造套件本身不碰游戏状态，重复调用是安全的。
        /// </summary>
        public static List<TestRunner> BuildRunners()
        {
            var runners = new List<TestRunner>
            {
                new EffectSchemaTests(),        // P4
                new JCDataTests(),              // P5
                new TargetInterceptTests(),     // P0
                new EffectStackTests(),         // P1
                new EffectDisplayTextTests(),   // 效果文案口径（排序窗/堆叠区同源 + JC 每条堆叠效果必有精确卡文）
                new ContinuousRegistryTests(),  // P2
                new ModStackTests(),            // P3
                new JC001Tests(),               // JC001 通灵猫头鹰（静止不可结附/白眼先手调查授予/多源叠加/Reset保留）
                new RevealCovertTests(),        // 暗藏者现身（门禁/费用/翻面/进栈/结算回地区）
                new TargetLossTests(),          // 目标丢失规则（D16 丢失校验链）
                new TargetLossBusTests(),        // 目标丢失事件总线（发点收敛 + 过程记忆字段）
                new JC002TriggerChainTests(),    // JC002 完整进场触发链路 · 目标=自身时本地区丢失(规则⑥)
                new JC002003LostTargetTests(),   // JC002/JC003 丢失目标矩阵（离场/翻面/本地区/无视地区豁免）
                new CouncilActivateEligibilityTests(), // 秘社激活资格矩阵（玩家/优先权/先后手/堆叠/12 阶段）；原名 CouncilActivateWindowTests（不碰窗口，2026-10-27 改名）
                new JC012Tests(),                 // JC012 帷幕守望徽记（打出目标/激活目标/一次性减费）
                new JC015Tests(),                 // JC015 驱魔人（目标合法性矩阵/夺控换边判丢失）
                new JC030Tests(),                 // JC030 巨型蝙蝠（静止/条件持续/袭击1本地区与换地区丢失）
                new JC035Tests(),                 // JC035 川美魔咒（打出目标地区/触发条件/附属区生效）
                new JC060Tests(),                 // JC060 神秘学顾问（光环授予/撤销/源卡排除）
                new JC014Tests(),                 // JC014 公路骑士（持续公开手牌区/机动触发结构与目标）
                new JC068Tests(),                 // JC068 阿格斯IV（强制准备触发/持续封锁前提/横置解除/未结附不生效）
                new JC020Tests(),                 // JC020 隐蔽的飞刀（打出结附本方正面角色/两效果本地区限定/牺牲清结附关系）
                new JcRulingATests(),
                new JcRulingBTests(),
                new JcRulingCTests(),
                new JcAdmissionATests(),
                new JcAdmissionBTests(),
                new JcAdmissionCTests(),
                new JcCouncilAdmissionTests(),
                new JcSecondCTests(),
                new JcSecondATests(),
                new JcSecondBTests(),
                new JC005Tests(),                 // JC005 裂解术（取目标阶段【心】判定/三种附属靶标/结算复检跳过/事务卡聚合）
                new NetCSTests(),                  // C/S 化 P0/P1 内核验证（异步输入链路 + 快照序列化往返）
                new NetP2Tests(),                  // C/S 化 P2 端到端验证（NetworkInputGateway + LoopbackTransport；含 R37 掉线挂起）
                new Wm084ReconnectTests(),          // WN03：WM084 逐玩家决策 × 真实对局掉线重连（两席各一例）
                new NetGodotTests(),               // C/S 化 P3·模块A 真实 ENet 联机回环验证
                new NetP3CTests(),                 // C/S 化 P3·模块C 意图指令通道（DTO序列化 + 服务端权威校验 + 回环闭环）
                new NetP3BTests(),                 // C/S 化 P3·模块B 客户端渲染切换（快照差异引擎 + 渲染驱动路由）
                new NetP3ETests(),                 // C/S 化 P3·模块E 断线重连（可复原PRNG + 随机源Hub + 重连管线）
                new NetP1Batch1Tests(),            // C/S 化·第一批迁移三方验证（Loopback端到端 / 单机回归 / Enet真实联机）
                new NetP1Batch1MatchTests(),        // C/S 化·第一批迁移端到端联机（NetworkMatchLauncher 回环 + 客户端投影一致）
                new NetCrossProcessSimTests(),      // 【临时】伪跨进程 + ResolveInstance 从模板重建验证（跨进程联机核心点，验证后移除）
                new OnlineEffectChainTests(),        // 联机效果系统接入：客户端可发动判定 / 费用修正快照 / 服务端目标校验
                new NetPhaseBTests(),                // Phase B：信息隔离（按玩家过滤快照 + 占位实例）/ 信封 v2 / 决策超时按 Kind
                new NetChoicePanelTests(),           // 第 3 版：触发排序顺序应用/强制忽略取消、PayOrTap PayAllowed、蒙版资格、决策窗口场景
                new ChoiceWindowLayoutTests(),        // 【2026-11-14】决策窗长卡文自动换行 + 窗口按内容撑大（含卡名搜索窗加宽）
                new TriggerWindowBatchTests(),        // 触发窗口改造：单列表场景契约 / 非批量视图回归 / 全部入堆叠批量预选与整体中止
                new LobbyProtocolTests(),            // 批次 1：大厅协议往返 / RoomState 按查看者裁剪（对手卡组不可见）/ 信封新类型 / 服务端配置
                new SessionRoutingTests(),           // 批次 1：会话生命周期 / SendToSession 定向投递 / 连接上限 / 真实 ENet 两会话不串
                new SessionGuardTests(),             // 批次 1：未 Hello 拒绝 / 版本不匹配断开 / 幂等（重复 RequestId）/ 脏数据 / 非对局通道拒绝
                new MatchIsolationTests(),           // 批次 2：一个进程两场对局互不串（世界/效果结算/MatchHost 路由与快照下行/停服清理）
                new LobbyFlowTests(),                // 增量 A：完整流程自检（真实 ENet 双客户端走完 建房→加入→卡组→准备→开局→结束→重开）+ 权限边界
                new OnlineBotRoomTests(),             // 加入 BOT：IsBot 标记 / 房主可见 BOT 卡组 / 真人卡组不可见 / 只剩 BOT 解散 / 踢 BOT / 双座位 UI
                new WebSafeNumberFormatTests(),       // Web 红线：负数/浮点格式化必崩 wasm ⇒ 卡面四项 / 地区合计 / 分区签名 / 倒计时续订顺序
                new SnapshotDeltaTests(),             // B-2 增量快照：Zones 无损增量（指纹全字段/还原逐字相同/失配拒收/信息隔离）
                new CardRotatedPoseTests(),           // 横置卡坐标：静止位重算必须含枢轴项（唯一公式 RestGlobalOrigin）
                new CardTemplateLookupTests(),        // Web 进对局卡死：模板查表登记后不得二次 Load（wasm abort 的源头）
                new ClientServerParityTests(),        // P0~P2：服务端权威 vs 真跨进程客户端投影的规则判定一致性（同解闸门）
                new P1EffectFoundationsTests(),       // P1：触发接线 / 新增目标限制 / 图标属性 / Gain负数 / 潜伏现身 Pay / 费用过滤串
                new P1NewCardsTests(),                // P1 新卡：JC006/010/029/039/042/058/071/075/088/090/091/102/103/112（结构 + 关键行为）
                new TriggerSceneSemanticsTests(),     // 触发语义：触发不看当前场景（死亡触发/进场即死）+ 本地区=触发时所处地区 + 离场护栏
                new P2DiscardTests(),                 // P2：弃牌原语（自选/随机/被指定者自选/施术者指定）+ OnDiscard 接线 + 弃牌非死亡
                new P2SealSearchShuffleTests(),        // P2：封印（方向矩阵/牌库顶/手牌/背面隔离/OnSealed）+ 检索（筛选/范围/去向/洗牌口径）+ 洗牌
                new P2SearchCardsTests(),              // P2 落地卡：JC007（检索≤2费法术/书籍+展示）/ JC025（牺牲检索猎手）/ JC130（抓2弃1）/ JC131（检索任意牌）
                new P2MoreCardsTests(),                // P2 落地卡（第3批）：JC026/053/066/076/085/099/100/108/109/119 的"前提已具备"效果行
                new P3KeywordsTests(),                 // P3 词条：隐匿 / 屏障 / 撤回 / 非资产 / XX标志X（PlaceCounter）/ 杀伤X
                new P3SimultaneousDamageTests(),       // 同时伤害的判定一致性（死亡批次）：灵体 vs 群体伤害 / 战斗分配
                new P4LeaderTests(),                   // P4 词条：领袖（同控制者场上至多 1 个；进场超限立刻选一个牺牲、不入堆叠；进场触发照常）
                new P4CurbTests(),                     // P4 原语：遏制X（RemovePowerMark / X≥总数自动全清 / 按地区分配且每地区上限=该地区标记数）
                new P4PredictionTests(),               // P4 原语：预测X（牌库顶 X 张任意数量置顶/底；复用调查对抗分配窗口与联机字段）
                new JC051Tests(),                      // P4：JC051 检索『结附』去向按被检索卡自身 TargetRules 选宿主；无合法宿主按"无合法目标"处理
                new P3PhaseGateTests(),                // P3·K26：阶段排除（ExcludedPhases／分配战斗伤害阶段；覆盖 JC008 灵能激发）
                new P3UseLimitTests(),                 // P3·K23：次数上限（每张卡每回合每能力；版本号变动重置；覆盖 JC032 血族长老）
                new P3TargetZoneTests(),               // P3·K14：墓地/手牌/资产目标（候选池/筛选/阵营/版本号丢失；覆盖 JC086 窃尸人）
                new P3MassTests(),                     // P3·K2：群体动作（AllInArea 集合 + 一次结算完整执行；覆盖 JC052 终焉的诗寇蒂 / JC050 丧钟回响）
                new P3DynamicValueTests(),             // P3·K1：动态数值 X（求值来源 / $X 替换 / X=0 不发动；覆盖 JC040 安普莎 / JC097 阿斯旺）
                new P3DrawBatchTests(),                // P3·OnDraw 按批粒度 + JC080 凯拉（一次抓牌＝一批，X＝该批张数；TriggerBySelf）
                new P3MultiTargetTests(),              // P3·K15：多目标槽位（至多 2 个目标/至少 1 个/禁止原地移动）+ JC021 狭路相逢
                new P3ConditionalBranchTests(),        // P3·K17：条件式动作分支（If/Else 二选一）+ JC004 力场法师
                new P3RemoveTokenTests(),              // P3·A：RemoveToken（地区势力标志移除，直接移除不走遏制分配）+ JC095 唐·格鲁尼
                new P3PrereqKindTests(),               // P3·B：持续前提扩展（所在地区无敌方角色 / 有本方·敌方势力标志）+ JC016 / JC084
                new P3PutToAreaTests(),                // P3·C：PutToArea（墓地角色牌置入地区）+ K15 双目标 + JC092 死灵召唤 / JC133 操控死尸
                new P3GrantToHostTests(),              // P3·D：持续授予落点＝结附宿主（GrantToHost）+ JC116 左轮 / JC073 捕梦网
                new TkCqFirstBatchTests(),             // 后续卡包首批：TK 首组 7 张 + CQ 首组 5 张 + NP37-A/NP02-C/D/NP37-B/NP06-B
                new CqSecondBatchTests(),              // CQ 第二批：CQ002/006/011/023/026/037（全部走既有原语）
                new Np42PrereqKeywordTests(),          // NP42：带前提关键词的读取侧（HasActiveKeyword 模板回退）
                new CqTkThirdBatchTests(),             // 第三批：CQ037 前缀词条补全 / CQ030 / CQ034 / CQ025 ＋ TK004 / TK009
                new Np44DeathAreaTests(),              // NP44：本地区敌方角色死亡（死亡地区快照读取口径 ＋ 新谓词）
                new XgFirstBatchTests(),               // XG 首批：NP53 前提"或"组合 ＋ 九张卡的前缀词条门控
                new XgSecondBatchTests(),              // XG 二批：A8「行动」常规档 ＋ A11 前缀只管紧邻（XG043）
                new XgThirdBatchTests(),               // XG 三批：NP57 按标志数双向缩放防御 ＋ NP60 图标计数/筛选
                new XgStackAndResetTests(),
                new XgNextRoundDsTests(),              // XG 下一轮 DS4.1F：XG009/010/012/014/017/022/026/028/038/045 实卡验收
                new XgRoundTwoDsTests(),               // XG 第二轮 DS4.1F：D4/D5/D6 共 11 张实卡验收
                new XgRoundThreeDsTests(),             // XG 第三轮 DS4.1F：D7/D8/D9 共 5 张实卡验收
                new XgSharedRegressionTests(),        // XG 第三轮共享规则回归
                new WmPlanAdvanceTimingTests(),        // WM 对局反馈 S02：标准付费推进的步骤归属与空栈门禁
                new WmFeedbackD2Tests(),               // WM 对局反馈 S03/S06：取消收尾与遏制主动确认
                new WmFeedbackD3Tests(),               // WM 对局反馈 S04：传闻只认效果造成的入墓
                new WmAbilityEvidenceTests(),          // WM-R7-4：后续 64 条里只补"声明级+动词级"都验不到的那几格
                new WmResidualEvidenceTests(),         // WM 剩余 11 条：条件授予实时开关／结附目标的真实打出
                new WmFeedbackD4Tests(),               // WM 对局反馈 S05：袭击 X 收集时锁定
                new WmFeedbackD5Tests(),               // WM 对局反馈 S07：WM041 条件公开光环
                new GuiInputSmokeTests.InputParityTests(),
                new GuiInputSmokeTests.HandControlsGuiTests(),
                new GuiInputSmokeTests.XgRoundTwoGuiTests(),
                new GuiInputSmokeTests.XgRoundThreeGuiTests(),    // XG 第三轮 GUI：XG025 角标激活 / XG043 弃牌座位隐秘
                new GuiInputSmokeTests.WmFeedbackFollowupGuiTests(),
                new GuiInputSmokeTests.WmPlanGestureGuiTests(),   // WM 对局反馈 S01：计划双击「推进 / 快速行动」二选一
                new GuiInputSmokeTests.CqPaidRevealGuiTests(),
                new GuiInputSmokeTests.BqAssetActionGuiTests(),
                new GuiInputSmokeTests.CoreAreaLayoutGuiTests(),
                new GuiInputSmokeTests.TimeMarkerGuiTests(),
                new GuiInputSmokeTests.SecretPlanDropGuiTests(),
                new Np40MarkerCopyTests(),             // NP40：本次标志名透传 ＋ 复制标志防自指（CQ023④）
                new Np47Np49Tests(),                   // NP47 本回合曾赢隐秘对抗（CQ009②）＋ NP49 墓地牌封印夺控（CQ032③）
                new Np48Np51Tests(),                   // NP48 牺牲 N 个作发动代价 ＋ NP51 我方墓地→牌库底（CQ027）
                new Np64Tests(),                       // NP64 虚拟附属「不在场」＋ 计数:操控 ＋ CQ039/CQ007
                new Np63Tests(),                       // NP63 横置一个不减费的额外费用 ＋「已支付额外费用」（CQ003）
                new Np67Tests(),                       // NP67 事件卡标志门禁 ＋ CQ018 / CQ038
                new CqNp68Tests(),                     // NP68 A 档：CQ035 / CQ013 / CQ021 / CQ024
                new CqNp70Tests(),                     // NP70 B 档（可做部分）：CQ010 / CQ008
                new CqRulings20261119Tests(),           // 裁定批次 2026-11-19：A13 离场 / A14 图标标志 / A2 死亡快照 / NP71 同名锁 / A1 计分区 / A3 推进
                new CqAdmissionTests(),                // 门禁接入：CQ003 / CQ007 的真实卡生产路径验收场景（[Scenario] 背书）
                new CqAdmissionNp69Tests(),            // NP69 门禁接入：CQ004 / CQ008 / CQ020 / CQ038 的真实卡生产路径验收
                new CqPlanAdvanceNp25Tests(),          // NP25 计划推进：AdvanceInRange 三档互斥 / 顺序槽执行 / 目标丢失
                new CqPickTwoNp02eTests(),             // NP02-E 选两项可重复：CQ028 咒欲之门（逐项独立结算）
                new Cq029LoyaltySubstitutionTests(),   // CQ029 忠诚替代（1:1 点数替代）＋旁观独有角色进场→双方屏障
                new Cq033HouseOfFleshTests(),          // NP73/NP74 每人封印（含附属/排除自身）＋赢得本地区（结算期排队）
                new Cq014GraveCastNp75Tests(),         // NP75 有条件墓地打出＋弃指定颜色手牌作额外费用（CQ014①）
                new Cq014AreaAllocNp79Tests(),         // NP79 按地区分配生成指示物（CQ014②）＋横置进场
                new Cq015BladesNp76Tests(),            // NP76/NP77/NP78 授予整条能力＋移回手中代价＋三区同名检索封印（CQ015）
                new Cq005CopyF01Tests(),               // CQ-F01：CQ005 行动2 成为目标角色的复制品（只改实例/不改模板）
                new CqTenQuestionsFinishTests(),       // CQ-F02/F03/F04/F05/F06/F09/F10 + 十问§4.4 CanTargetSelf/CQ027 墓地锁
                new Np41Tests(),                       // NP41 牌库顶 N 张受限检索（条件式上限 ＋ 任意数量；CQ002①）
                new CqTkFourthBatchTests(),            // 第四批：CQ009 / CQ027 / CQ032 / CQ036
                new P3AuraFilterTests(),               // P3·E：光环筛选扩展（组织/关键词/仅本地区/防御力授予）+ JC051 / JC059 / JC105
                new P3ModeBranchTests(),               // P3·K16：模式分支（打出付费前选定、入堆叠不可改）+ JC063 警车追捕
                new P3OptionalPayTests(),              // P3·K11：可选支付 + 数值输入框（支付N/不支付；挂起续算）+ JC061 / JC100
                new P3StrikeStackingTests(),           // P3·K13：袭击数值叠加 + 运行期授予的袭击参与触发收集 + JC038 列恩
                new P3ScaledGrantTests(),              // P3·F：按计数缩放的持续授予（ScaleExpr）+ JC037 / JC045 / JC109
                new P3ZoneConvertTests(),              // P3·G：MoveToZone 区域转换（牌库顶→资产区 / 自身→资产区）+ JC126 / JC120
                new P3InspectTests(),                  // P3·H：检视（私密查看，不改状态）+ JC062 调查档案（至多两个目标暗藏者）
                new P3PlayerTargetTests(),             // P3·K24：玩家目标（任意/本方/对手 + 独立窗口 + 与槽位组合）+ JC111 混沌蝴蝶
                new P3InvestigationWonTests(),         // P3：调查对抗获胜时机（OnInvestigationWon）+ JC072 博学的贤者
                new P3DeathBranchTests(),              // P3：门禁+分支双条件（BranchPredicate）+ JC031 唤灵师
                new P3TurnMemoryTests(),               // P3：回合内事件记忆位（势力标志被移除）+ 激活前门禁 + JC053 鸣钟教派徽记②
                new P3TwoPlayerDiscardTests(),         // P3：多玩家弃牌编排（双方各弃一张）+ JC041 禁婆②
                new P3PendingEffectTests(),            // P3：宿主种类前提 + 一次性待触发承诺 + JC082 索亚之书
                new P3StepPledgeTests(),               // P3：步骤级承诺（下个准备步骤免费现身）+ JC024 S.P.T董事局②
                new P3ControlTransferTests(),          // P3：控制权转移 + 到期归还 + JC129 操控心智
                new P3ActionOutcomeTests(),            // P3：动作成果判定（"若你如此做"）+ JC009 远东六号科研所 / JC087 格鲁尼的走私客
                new P3DestroyOnTargetTests(),          // P3·K2 扩展：消灭"目标卡上"的整组卡 + JC013 貘 / JC017 除咒师
                new P3SpiritKeywordTests(),            // 灵体前缀必须授予关键词：6 张卡的灵体防止伤害（JC022 实测 + 同类排查）
                new P5LayoutMathTests(),               // UI 几何：横置卡视觉中心＝Position+PivotOffset（附属/封印排版与卡位摆放基准）
                new BadgePeekTests(),                  // UI 契约：角标分家（封印/附属各自悬浮）+ 展开面板双击＝发动激活能力
                new OnlineViewMirrorTests(),           // UI 契约：联机镜像视图（本地座位 2）座位→槽位映射不得直取面板
                new UiPilePickTests(),                 // UI 契约：资产区折叠/资产+墓地悬停展卡/联机选卡窗
                new CardPickChannelTests(),            // UI 契约：cat-1/cat-2 分类（混合候选必须弹选择窗）+ 联机接线 + 快照跨局复位
                new UiTextFixTests(),                  // UI 契约：提示文字 GM 开关 / 指示物角标顺序 / 地区附属身份标 / 红蓝势力与命名 / 张数绝对层
                new StatsAnchorHoverInfoTests(),       // UI 契约：对手合计条进地区卡顶沿 / 秘社卡只留实例编号 / 悬浮浮层测试信息（阴影）
                new StackArrowColorTests(),            // UI 契约：堆叠箭头红/蓝按座位、未知归属用灰、选择者与箭头同源
                new CardHoverTests(),                  // UI 契约：悬浮区域策略表 / 浮层定位几何 / HOVER 面板内成员浮层
                new TriggerEntryHoverTests(),          // UI 契约：触发排序窗条目悬浮预览（G6，含"不得吞双击"）
                new LocalPresentationTests(),          // 预测表现：范围白名单 + GhostCard 轻量卡 + 落地保留（P1a/P2a）
                new RebuildTimingTests(),              // R1 打点：只读时间、四段可分别读出（不改变行为）
                new StackEntryDiffTests(),             // S7 堆叠条目差异淡入：只淡入新增那条、不改高度
                new PmPadSpecTests(),                  // PM 面板：schema↔服务端分发逐条对齐 / token 形状（0-based 地区、jumpto 后缀）
                new PmPadViewTests(),                  // PM 面板：默认收起 / 开关 / 武装让位 / 回填即预览
                new PmPadContractTests(),              // PM 面板：源码契约（_Input 三段顺序、武装不摘焦点、不耦合 Manager）
                new PmPadIntentTests(),                // PM 面板：面板→DebugCommand 意图整条链路（身份跟随视角座位）
                new PmNewCommandTests(),               // PM 新命令：隐秘对抗 / 遏制 / 更换地区（含面板拼装）
                new CardMoveAnimTests(),               // UI 契约：换区平滑移动（阈值/帧率无关/层级/接入顺序）
                new CardTransitionAnimTests(),         // UI 契约：牌库进出飞行 / 堆叠进出 / cat-2 折叠 / 地区卡换区
                new CardTransitionPlannerTests(),      // 【A3】迁移规划器：同一 StableId 换桶 ⇒ 一条迁移（七类 + 反例 + 地区池）
                new CardDrawRealSnapshotTests(),       // 【A3】同上，但用**真实引擎快照**（含对手抽牌的隐藏手牌）
                new ArenaDrawAnimTests(),              // 抽牌动画端到端：真服务端→真网络→真战场（A1）
                new ArenaZoneChangeAnimTests(),        // 【A6】同地区内夺控换半边 / 墓地→牌库交给飞行层（端到端）
                new PartialRebuildTests(),             // 【7-1】分区脏重建：零变化跳过 / 抽牌只重放手牌 / 跨区无幽灵卡 / 与全量重建指纹一致
                new DeckBackIncrementalTests(),        // 【4-1b】牌库卡背差量：只增删差量节点 / 位置按新总数重排 / 外部动过退回全量
                new OpponentSeatProbeTests(),          // 【B-1/B-2】对手区域取证：控制者为 0 的归属半边 / 回牌库落点兜底
                new OpponentAttachAnimTests(),         // 【B-3】cat-2 进/出宿主取证：进场起点 / 出场 AttachReveal
                new OpponentAnimMatrixTests(),         // 【B-6】对手侧桶×桶迁移矩阵（纯函数，全格不变式）
                new ArenaAttachMoveProbeTests(),       // 【C1】结附后宿主跨区：附属不得从手牌起飞（端到端取证）
                new ArenaBucketReachProbeTests(),      // 【D2】端到端矩阵前置：哪些桶能用生产原语造出来（可达性表）
                new CouncilDisplayProbeTests(),        // 【批4·第5条】秘社区整块空白：四跳探针 + 容器节点数守门
                new DiscardCauseAttributionTests(),    // 【批5·第1条】夺控卡死亡触发：选择者与**致因**必须同为控制者
                new SubCategoryRefreshTests(),         // 【批5·第2条】只改子类别（XQ015）⇒ 卡面「子类型」标签当份快照必须刷新
                new ZeroDiffSnapshotPresentationTests(),// 【批5·第3条】零变化快照也必须对账本地预测（否则卡卡在手牌区外）
                new ArenaMoveMatrixProbeTests(),       // 【D2】端到端区域矩阵：7 桶逐格断言"看得见位移"
                new CardStableIdTests(),               // 不透明稳定身份 StableId：赋予/透传/隐藏替换不漂移（A2）
                new MatchSoundsTests(),
                new CardVisualChangeTests(),           // 视觉变化判据（控制权转移/翻面/横置/封印）
                new CardPoseLedgerTests(),             // 【A3】姿态账本：跨重建存活 / 剪枝 / 身份未知不入账
                new CardFlipAnimTests(),               // UI 契约：朝向唯一真源 / 翻面曲线 / 视角分流 / 悬浮让位（M0）
                new CardZoneScaleAnimTests(),          // UI 契约：换区尺寸过渡（牌库缩略牌 ↔ 战场卡，Scale 唯一写入口）（M5）
                new CardTapRotationTests(),            // UI 契约：横置/重置旋转过渡（S1）+ 同锚点多张起飞错峰（S5）
                new DeckBoardLayoutTests(),            // 卡组编辑器：同名堆叠 / 50 张切分 / 换列 / 压缩 offset 布局算法
                new P3RuntimeKeywordTests(),           // P3·K13：运行期授予的触发类关键词参与收集 + 群体 Gain 主体 + JC024①/ JC089
                new P3CompositeTargetTests(),          // P3：复合目标限制（SpecAlt 两条声明 OR）+ HostIsCouncil + JC043 纵火狂
                new P3LatentTests(),                   // P3：新时机「被潜伏/翻面时」(OnLatent) + 群体伤害 + JC054 蒙古死亡蠕虫①
                new P3GraveyardPlayTests(),            // P3·K27：来源门禁 + 墓地行动（从墓地正面打出）+ JC085 复生行尸②
                new P3HandActivateTests(),             // P3·K27：手牌行动（Scope=HandZone 的激活）+ 来源生效区门禁 + JC110 闲人的绿地①
                new P3RenewableCostModTests(),         // P3：持续性玩家级费用修正（每回合可再生的一次性）+ JC026 洛特尼科夫①
                new P3RevealCostTests(),               // P3：付费通道隔离（打出/现身）+ JC033 家族传承①
                new P3PreventDamageTests(),            // P3·K3 第一批：防止伤害（伤害护盾）+ JC078 光能盾
                new P3MirrorSealedIconsTests(),        // P3：图标镜像（持续授予来源改写＝被封印角色牌的能力图标）+ JC066 封魔瓶瑟琳娜②
                new P3SkipAreaCombatTests(),           // P3·K18 第一批：地区级"略过对抗"（静态规则）+ JC098 陷入疯狂的人群②
                new P3CovertPowerExclusionTests(),     // P3·K21：地区级"敌方暗藏者不参与势力对抗" + JC023 范·弥尔顿
                new CovertFieldIdentityTests(),        // R187 暗藏期间的费用、群体效果与地区附属
                new P3CounterTargetTests(),            // P3·K21：目标须带卡上标志（HasCounter）+ 移动到目标所在地区 + JC069 警犬②
                new P3AreaWinTriggerTests(),           // P3：赢取地区触发（触发先结算、赢取条目后入栈）+ JC079/JC120
                new P3AreaWinTriggerEffectsTests(),    // P3：地区卡自身"赢取触发"能力（步骤5，AreaWinTrigger 栈条目）+ DQ007/DQ005
                new P3AreaStaticEffectsTests(),        // 地区卡批次3：DQ016 额外势力对抗/声望双触发、DQ018 授予移动能力、DQ022 授予灵体
                new P3AreaBatch3Tests(),               // 地区卡批次3：DQ029 每位玩家从手中免费放置角色/附属进场
                new P3AreaActivatedTests(),            // 地区卡批次4：DQ014/DQ019 地区行动能力（双击地区发动 + 双方独立计数）
                new P3AreaAuditTests(),                // 地区卡复核：逐人刷新时序 / 由赢取者开始 / 行动能力合法性投影
                new JC127To133FixTests(),              // 2026-11-01 用户实测四连修：JC127 地区目标/计数 · JC128 玩家目标 · JC130 CAT1 · JC133 CAT2
                new P3NoUntapSealedTests(),            // P3·K29：重置步骤钩子 + "其上有封印的敌方角色不能被重置" + JC108 织梦人②
                new P3ExtraPowerContestTests(),        // P3·K18 第二批：地区级"额外进行一次势力对抗" + JC067 约翰·F·纳特里②
                new P3SacrificeCostTests(),            // P3·K22 第一批：牺牲一个角色作代价（发动者自选/不可暗藏者/触发死亡时机）+ JC094
                new P3SacrificeCost2Tests(),           // P3·K22 续：JC093 授予结附宿主 / JC096 可牺牲自身 / JC038 子类别筛选 + 玩家弃牌
                new P3TurnAreaCombatSkipTests(),       // P3·K18 第二批·本回合型：地区三步骤全略过 + JC118 停战协议
                new P3DamageRedirectTests(),           // P3·K3·持续型伤害重定向：JC077 庇佑圣灵 / JC121 空鸣御守
                new P3IconReplaceTests(),              // P3·K20 第一批·图标替换＝属性替换 + JC106 酒神秘仪
                new P3IconSuppressionTests(),          // P3·K20·持续型"失去图标" + JC123 饮魂者朱迪②
                new P3DomainSuppressionTests(),        // P3·K20·持续型"失去魔法领域图标" + JC099 徘徊的鬼魂③
                new P3TextBlankTests(),                // P3·K20 收尾：文本空白（失去效果）+ JC101 直视深渊
                new P3GrantedAbilityTests(),           // P3·K13·运行期授予激活能力 + JC019 弥尔顿的镇魔枪
                new P3ActivationAreaTargetTests(),     // P3·K15·激活能力的"目标地区"：JC117 红眼航班 / JC033 家族传承①
                new P3TriggerModeChoiceTests(),        // P3·K16·触发版「选择一项」（入堆叠时选定）：JC110 闲人的绿地②
                new P3DeathSealTests(),                // P3·K3·死亡类第一批（触发路线）：JC105 噩梦领主②
                new TriggerSystemBatchTests(),          // 触发系统：同时死亡/封印的收集粒度 + 入堆叠快照刷新
                new P3DrawFromBottomTests(),           // P3·非抓牌式取牌（不广播 OnDraw）：JC049 深渊细语②
                new P3RulingBatchTests(),              // 用户口径批：JC022 战斗获胜近似判定 / JC074 快速行动授予 / JC122 锁定者禁现身
                new JCCardTextAuditTests(),            // 【2026-09 整体复查】JC 包卡面自检（门禁/强制/关键字装载/时机/输入框；豁免表可审计）
                new JCEnginePathContractTests(),       // 【判据㉖–㉙】旁路同判 / 多声明 OR / 落地路径一致 / 交互收尾 / 联机孪生
                new JCBugfixBatchTests(),             // 【2026-10 实测 BUG 批】声望去重 / JC078 目标 / JC082 秘社结附 / JC083 触发 / 屏障拦袭击
                new JCBugfixBatch2Tests(),            // 【2026-10 实测反馈四批】未横置才有词条（威名/声望）/ JC085 墓地行动 / JC089 减防致死 / JC092 提示文字 / JC093 次数用尽
                new JCBugfixBatch3Tests(),            // 【2026-10 实测反馈五批】JC098 略过步骤＝流程里不存在 / JC100 发动时付费+减防致死刷 UI / JC107 资产目标 / JC108 可取自身
                new JCBugfixBatch4Tests(),            // 【2026-10 实测反馈六批】JC103 一次性减费消费 / JC104 预测窗文案 / JC105 光环覆盖运行期灵体 / JC106 灵体免伤 / JC108 双击激活 / JC110 手牌双击 / JC111 防御1
                new JCEffectSelfAuditTests(),          // 【2026-10 JC 效果代码自查】效果结构层面（㉑切分/③区域/④朝向/⑫类别/⑬白名单/⑮门禁/⑤目标/⑳结构/⑭代价/⑩注册；豁免表可审计）
                new XQEffectSelfAuditTests(),          // 【2026-11-02 结构审计·XQ】同一套判据换包目录（不写第二套），JC 行为不变
                new LCEffectSelfAuditTests(),          // 【2026-11-07 结构审计·LC】同上，让 LC 包也受同一套 24 条结构判据约束
                new JCContinuousGrantAuditTests(),     // 【2026-10 层系统前置审计】卡文(.tres)承诺的能力图标 ⇒ 脚本必须真的授予（查出 4 张漏授，[KnownDefect] 可见）
                new P3PathUniquenessTests(),           // P3·K25「道途」唯一性（与领袖同款：玩家选一个牺牲）：JC034①
                new P3TemporaryManaTests(),            // P3·K19 临时费用池（优先花费 + 步骤结束清除）：JC115
                new P3CounterCostTests(),              // P3·K5 计数器作发动代价（发动者选择）：JC044②
                new P3MarkerAreaTests(),               // 准备步骤放标志（JC055①）/ 地区标志数条件与清标志（JC127）
                new P3CombatWonAllyTests(),            // A14 近似：赢下战斗对抗 + 本方吸血鬼参与 → 目标对手弃牌：JC034③
                new P3HourglassTests(),                // 准备步骤放标志 + 按地区标志数群体伤害 + ≥3 牺牲自身：JC048
                new P3AttachSelfTests(),               // P3·K12 附属进场自选结附目标（Attach 执行器）：JC121①
                new P3MultiSacrificeTests(),           // K22 多玩家/对手侧自选牺牲（先手先选→一起牺牲）：JC046/113/134/065
                new P3AtomicDecisionLockTests(),       // 原子操作期间的玩家选择：决策持锁（单机窗口/引擎挂起/联机回包/打出/激活/恢复步骤）
                new P3FieldZoneGateTests(),            // 通用红线：效果只在场上（正面）提供（声望/撤回/灵体/屏障/关键字筛选/JC121不能移动/去处替代/激活G0）
                new PMCommandTests(),
                new P3EmbraceTests(),                  // P3·K4 持续夺控 + 子类别改写 + 「宿主翻面⇒附属被消灭」：JC036 初拥
                new P4ExtraCostTests(),                // P3·K10 额外费用（牺牲/支付X费）：JC049① / JC135① ②
                new P4ChooseNumberTests(),             // K1「玩家选择」型动态值 + JC083 睿智的斯芬克司
                new P4CounterCostXTEsts(),             // K5·JC055② 移除 X 个时间标志作代价 → 下一张灾难牌减费 X
                new P4HackerTests(),                   // JC114 查看目标玩家手牌 → 可选牺牲自身 → 由施术者指定弃牌
                new P4FormChangeTests(),               // P3·K4 实例级形态转换：JC027 成地精角色 / JC028 成「鲜血」附属
                new P4MartialLawTests(),               // P3·K21·JC064 戒严：非国家机构角色不可进入本地区 + 支付1否则牺牲
                new P4WaterRevealTests(),              // P3·K21·JC041 禁婆①：暗藏者专用激活 + 水域地区前提 + 现身
                new P4KeeperTests(),                   // JC119 守秘人②：展示封印牌 → 免费打出其中一张（视作快速、忠诚照常）
                new P4AttachWhitelistTests(),          // JC081 [前缀] 除装备与祝福外不受附属（子类别白名单静止规则）
                new P4PhilosopherStoneTests(),         // JC124 哲人石：构筑级（卡组级）全局触发（死亡 → 回场，由拥有者操控）
                new JCBrownBatchTests(),               // JC112–JC135 棕色（中立）24 张：按现行判据复测（忠诚/暗藏者目标/每位玩家牺牲/决策窗登记）
                new P4CovertInspectTests(),            // JC057 监控员②：持续"随时检视本地区任一暗藏者" + 悬浮预览可见性
                new P4CovertContinuousTests(),         // 暗藏者（背面朝上）的持续/静止效果失效（与触发/激活/光环对齐）
                new P4OnlineGuardTests(),              // 联机回包权威复检（检索/弃牌越权回包被拒）+ 候选显示名随请求下发
                new P4OnlineGatewayWiringTests(),      // A55：服务端"需要玩家选择"的效果全部经网关问玩家（检索/弃牌/封印/支付/数字/牺牲）+ 挂起-续算与原子锁
                new P4OnlineActivationTests(),         // 联机激活接管：目标地区（JC117）/ 牺牲代价 / 标志代价逐卡分配（1:1 单机窗）
                new P4RevealExtraCostTests(),          // K10 现身校验额外费用（JC081 展示减免 / 必须支付类 fail-closed）+ 联机接管
                new P4FlipTappedSealTests(),           // 【2026-10】翻面保留横置（RevealCard/Latent/GM flip/付费现身跨堆叠）+ 封印只在版本号变动时回手 + 翻面清附属封印
                new P5FlowOptimizationTests(),         // 流程优化：步骤中文名 / 免让过推进 / 优先权交换修复 / 秘社起手数 / 调度结算 / 卡组张数校验
                new PlayGateDiagnosticsTests(),        // 【2026-11-22】出牌拒绝：具体原因 + 入口先过闸（行动权→门禁→忠诚），不先弹选择窗
                new P5CouncilRestrictionTests(),       // 秘社构筑限制：CouncilRestriction.Describe / ValidateDeckDetailed / MSJC001 需 ≥25 张黄色牌
                new DeckCopyLimitTests(),              // 【2026-10-31】同名张数构筑规则：同名牌 ≤3 / 唯一 ≤1 / JC125 数量不限；服务端与构筑界面共用 DeckCopyLimit
                new DeckBuilderSmokeTests(),           // 【2026-10-31】卡组编辑界面冒烟：挂真 DeckBuilder.tscn，覆盖"刷秘社面板误删同名面板"崩溃 + 保存校验链路
                new DeckFilterLiveTests(),             // 【2026-11-02】高级筛选"条件改动即时生效"：按钮已删/文本防抖/离散立即/结果未变跳过重绘
                new DeckFilterIconsTests(),             // 【2026-11-20】构筑图标：颜色/领域/属性/组织映射完备 + 组织 Inline 反色（仅组织反色）
                new CouncilEffectTests(),              // 秘社效果：MSJC001 按卡文落地（先手标志前提 / 独有检索 / 每局一次）＋【A57】每局上限 + 独有筛选
                new CouncilEffectBatch2Tests(),        // 秘社效果批次2：MSJC010~017 按卡文落地 + 牌作代价/卡上标志门槛/磨牌/抓牌方向/静态子类别授予/开局效果
                new CouncilBatch3Tests(),              // 秘社批次3：开局标志（联机幂等）/貘组②一按钮二选一/貘组③第三窗/激活返回码
                new CouncilBatch4Tests(),              // 秘社批次4：哨兵选锁定者/隐士经堆叠/置灰原因/墓地类别目标/杀伤属性/灵体压制/多选窗
                new CouncilBatch5Tests(),              // 秘社批次5：CAT1/CAT2 分流/混合目标并入争夺区/先地区后墓地/授予灵体/seal 改封
                new SecretDuelTests(),                 // 【隐秘对抗·2026-10-31】隐秘/暴露标志 + 手牌上限 + 隐秘能力值 + 四步动作组合 + 跨动作取值 + 【隐秘】条件关键词
                new BtSealedHostTests(),
                new BtPrintedDomainTests(),
                new BtSourceLockReproTests(),
                new BtOptionalPayTests(),
                new BtOpportunityReproTests(),
                new BtPaymentCostReproTests(),
                new BtCostChannelTests(),               // 【P06】翻面减费五卡的付费通道（打出/现身共用同一条目）
                new XQPrimitiveTests(),                // 【XQ 批1·2026-10-31】移除卡上标志 + 洗入牌库 + 印刷防御力「成为」固定值（三个新原语）
                new XQCardTests(),                     // 【XQ 卡效果·批A】横置族：XQ003 / XQ005 / XQ011（含旁观进场 + 防御力门槛两个小原语）
                new XQCardBatchBTests(),               // 【XQ 卡效果·批B】消灭族：XQ008 / XQ027 / XQ045（含封印筛选 + 动作级可选 + 跨地区群体）
                new XQCardBatchC1Tests(),              // 【XQ 卡效果·批C1】结附/持续授予族：XQ014 / XQ042 / XQ047（含重新结附 + 撤回 Scope 修复）
                new XQCardBatchC2Tests(),              // 【XQ 卡效果·批C2】图标替换/印刷值改写族：XQ013 / XQ043 / XQ007 / XQ039
                new XQCardBatchDTests(),               // 【XQ 卡效果·批D】封印族：XQ040 / XQ041 / XQ044
                new XQCardBatchETests(),               // 【XQ 卡效果·批E】抓牌/弃牌/牌库顶入墓族：XQ012 / XQ017 / XQ036 / XQ038 / XQ049
                new XQCardBatchFTests(),               // 【XQ 卡效果·批F】洗入牌库族：XQ002 / XQ033
                new XQCardBatchGTests(),               // 【XQ 卡效果·批G】检索/放置进场族：XQ028 / XQ048（精确卡名 + 至多N张多选）
                new XQCardBatchH1Tests(),              // 【XQ 卡效果·批H1】翻面族：XQ016 / XQ024（单个"另一个" / 本地区费用≤N 群体）
                new XQCardBatchH2Tests(),              // 【XQ 卡效果·批H2】持续光环：XQ031（按关键词筛选 + 自身那一份由光环自我授予）
                new XQCardBatchH3Tests(),              // 【XQ 卡效果·批H3】地区标志/略过对抗：XQ037（新谓词 AreaMarkOwner）/ XQ051（只略过战斗）
                new XQCardBatchH4Tests(),              // 【XQ 卡效果·批H4】资产往返：XQ023（资产回手 → 自身横置进资产区）
                new XQCardBatchITests(),               // 【XQ 卡效果·批I】卡上标志：XQ018（现身触发 · 放置/移除时间标志二选一）
                new XQCardBatchH5Tests(),              // 【XQ 卡效果·批H5】代价型动态X：XQ050（牺牲资产 → X＝其印刷费用 → 群体消灭费用≤X 的附属）
                new XQCardBatchJTests(),               // 【XQ 卡效果·批J】XQ001 能力封锁 / XQ010+XQ034 手牌弃牌触发 / XQ019 手牌行动+场上标志 / XQ032 调查对抗获胜
                new XQCardBatchKTests(),               // 【XQ 卡效果·批K】XQ022 双向可发动+封锁事务牌 / XQ006 非战斗伤害防止+封印到本方秘社
                new ActivationRequesterChainTests(),   // 【R01·2026-11-17】激活意图的请求者身份链 + 可发动投影按座位 + XQ022 费用 2
                new XQCardBatchLTests(),               // 【XQ 卡效果·批L】XQ009 翻面+回合结束潜伏 / XQ020 整组标志移动（同控制者双卡槽）/ XQ025 派遣加价
                new XQCardBatchMTests(),               // 【XQ 卡效果·批M】XQ021 指示物选择窗 / XQ015 拥有者类别改写 / XQ030 本方光环+图标抑制+墓地回手 / XQ026 卡名输入+同名埋伏 / XQ004 终止堆叠中的打出
                new XQCardBatchNTests(),               // 【XQ 卡效果·批N】XQ 收尾三卡：XQ029 黑眼+声望限时 / XQ035 墓地行动·封印代价回场 / XQ046 公开
                new ChoiceWindowContractsTests.LcAdmissionUiTests(), // LC客户端真实CAT1与创伤窗口几何验收
                new LcAdmissionCoverageTests(),           // LC真实资源接入与窗口/版本/目标反例；保留红用例
                new LcFixBoundaryTests(),                 // LC修复的真实入口与独立反例
                new LcFeedbackRegressionTests(),          // 2026-11-20 LC反馈的真实资源/堆叠/分配边界
                new ChoiceWindowContractsTests.LcFeedbackUiTests(), // 真实拖放及挂起效果展示
                new ChoiceWindowContractsTests.Jz021CancelUiTests(), // JZ021真实联机取消两类牺牲窗后仍可再发动
                new ChoiceWindowContractsTests.JzSettlementUiTests(),
                new ChoiceWindowContractsTests.JzPackageAuditTests(),
                new ChoiceWindowContractsTests.WmSettlementUiTests(),
                new WmAdmissionCoverageTests(),           // WM真实入口、支付、挂起与声明缺漏；保留失败
                new LCCardBatchATests(),               // 【LC 卡效果·批A】九张零新原语卡（LC003/012/017/019/020/023/024/027/028）＋三小原语（创伤标记 / RemoveTrauma / Seal 墓地来源）
                new LCCardBatchBTests(),               // 【LC 卡效果·批B1】七张关键词/结附卡（LC002/007/016/018/021/022/025/030）＋四小原语（Search 墓地去向 / 结附附属计数 / HasAttachedSub / Gain 护卫）
                new LCCardBatchB2Tests(),              // 【LC 卡效果·批B2】三张（LC008/010/011）＋三小原语（光环子类别筛选 / 牌作代价本地区限定 / AreaHasSubCategory 前提）
                new LCCardBatchB3Tests(),              // 【LC 卡效果·批B3】三张零新原语（LC011-1 本回合跳战斗 / LC014 灵体屏障 / LC026 牺牲自身横置宿主）
                new LCCardBatchB4Tests(),              // 【LC 卡效果·批B4】墓地行动通道（LC026③：Scope=Graveyard 的激活能力）
                new LCCardBatchB5Tests(),              // 【LC 卡效果·批B5】受伤/受创伤两个新时机（LC006 受创伤抓两张、LC007 受伤反弹等量创伤）
                new LCCardBatchB7Tests(),              // 【LC 卡效果·批B7】LC015 莲月合一（永恒替代式／免付费免忠诚／墓地整组回手）
                new CouncilLcBatch1Tests(),            // 【LC 秘社·批1】MSLC01 预测1＋敌方最厚地区检索 / MSLC02 赢取地区可选支付1抓1 / MSLC04 横置僧侣放标志
                new MswmCouncilTests(),               // 【WM 秘社·2026-12-01】MSWM01 隐藏对抗阴魂+1／发动后授予阴魂类别／暴露门禁＋横置阴魂抓牌
                new CouncilLcBatch2Tests(),            // 【LC 秘社·批2】MSLC03 名誉点＋警察指示物 / MSLC05 黄昏地区略过战斗 / MSLC06 检索＋图标标志
                new RenownPointTests(),                // 【名誉点＝秘社上的指示物】对战可用资源：获得/支付/作为费用二选一
                new JZCardBatchATests(),               // 【JZ 卡效果·批A】间奏包首批 10 张（零新原语：关键词/死亡·现身·进场触发/检索/遏制）
                // ← WM 包新增测试类追加点
                new WMCardBatchATests(),               // 【WM 卡效果·批A①】帷幕包首批 4 张（【暴露】前缀前提/进场触发/激活检索/潜伏+可选移动/单动词隐秘对抗）
                new WMCardBatchBTests(),               // 【WM 卡效果·批B①】第二批 10 张（附属持续授予/秘社标志族/传闻/跨动作取值）
                new WMCardBatchB2Tests(),              // 【WM 卡效果·批B②】第三批 5 张（ElseBranch 分支/光环类别授予/双向隐秘对抗/进入地区触发）
                new WMCardBatchDTests(),               // 【WM 卡效果·批D】第四批 20 张（前缀关键词族/群体消灭/秘密计划·可推进前置段）
                new WMCardBatchETests(),               // 【WM 卡效果·批E】第五批 6 张（相邻地区搬标志/有条件隐秘值/附属持续授予/可选二选一）
                new WMCardBatchFTests(),               // 【WM 卡效果·批F】解阻塞批 12 条（推进触发/前缀关键词/至多/抓至/目标子类别）
                new WMCardBatchGTests(),               // 【WM 卡效果·批G】复核后已通 6 条（隐秘后闪烁/可选支付/动态现身减费/双方暴露倍增/自身+旁观封印触发）
                new WMCardBatchHTests(),               // 【WM 卡效果·批H】条件 AND ＋抓牌阶段事实（WM005-1 黄血双门禁 / WM006-4 对手步骤外抓牌）
                new WMCardBatchITests(),               // 【WM 卡效果·批I】整卡新建 4 张（WM001 公开+隐秘后预测/ WM011 迟缓+横置获临时费用/ WM036 牺牲/ WM043 二选一）
                new WMCardBatchJTests(),               // 【WM 卡效果·批J】⛔ 复核解阻塞（WM010-5 墓地触发回手／WM041-4 公开角色牌／WM069 赢得隐抗封印自身）
                new WMCardBatchKTests(),               // 【WM 卡效果·批K】通道已具备的四条（WM017 两槽取值／WM025·WM032 集合落点／WM046 达成推进2／OR 谓词）
                new WMCardBatchLTests(),               // 【WM 卡效果·批L】关键词族与转变（WM022 隐抗弃牌／WM023 暴露公开＋从手牌放置／WM031 首次标志创伤／WM048·ZHWM048 转变／ZHWM026／WM049 分值与计分区）
                new WMCardBatchMTests(),               // 【WM 卡效果·批M】事务卡与牌上标志作代价（WM007 隐秘后横置＋快速行动伤害／WM077 时间标志检索到牌库顶／WM058 现身清敌方势力标志）
                new WMCardBatchNTests(),               // 【WM 卡效果·批N】关键词前提与封印自伤（WM029 公开／WM040 暴露公开＋暴露机动／WM080 迟缓封印自伤／WM095 传闻结附秘社）
                new WMCardBatchOTests(),               // 【WM 卡效果·批O】公开前缀／邪教徒光环／秘社结附＋哨兵锁定／罪犯计数放标志／地区迟缓与预测放暴露
                new WMCardBatchPTests(),               // 【WM 卡效果·批P】额外费用乘算／非资产／秘社结附＋牺牲／【隐秘】创伤／封印宿主自判／资产区打出／结附角色与地区
                new CqBecomeTargetTests(),             // 【NP65·2026-11-28】「成为目标」时机：CQ007-2／CQ022-2（事件主体 vs 事件卡两侧门禁）
                new WmSnapshotFactsTests(),            // 【WM 十问·S01~S03】触发快照消费：集合落点筛选／区域计数与缺省落点／预测席位与秘社放置
                new WmD04D07GrantTests(),              // 【WM 十问·D04/D07】按「卡自己」的状态判：WM029 标志/封印两段＋死亡群体授予／WM041 公开光环＋敌方失去声望
                new WmCardTextGapTests(),              // 【WM 十问·§2】卡文差异补齐（D06 WM040 快速行动＋本地区本方群体清创伤）
                new WmModalityAuditTests(),            // 【WM 十问·§6.4】普通触发默认可放弃：整包 Forced 白名单审计（11 条误强制回归锚）
                new DestructionMarkTests(),            // 【毁灭地区】每地区最多 1 标志 / 赢取时随地区进计分区每个 -1 分 / 动词·谓词·取值
                new CardTransformTests(),               // 【转变】换面（失去原效果获得新效果）/ 再转变变回 / 快照双面还原 / UI 倒置
                new IconCountAndBothSidesTests(),       // 【WM 批B】图标计数（计数:图标/谓词 本方图标多于敌方）＋ 条件式双向发动（BothSidesPrereq）
                new CrossActionOutcomeTests(),          // 【跨动作取值】RemoveToken 补记实际移除数（JC095/WM072「移除…然后放置等量」）
                new PlanAdvanceTests(),                 // 【秘密计划】推进＝标准行动能力（行动阶段＋行动权＋1 法力＋放一个推进标志＋广播 OnMarkerPlaced）
                new InherentKeywordRuleTests(),         // 【2026-11-10 BUG】卡面固有关键词此刻是否成立（尊重 PrereqSpec；传闻委托一致性）
                new StateTriggerTests(),                // 【状态触发】条件达成即触发：入堆一次 / 谓词白名单 fail-closed / 收尾门禁
                new DrawToAtMostRemoveTests(),          // 【抓至 / 至多移除】补差额 vs 固定张数；至多=容量上限、至少=费用下限
                new SecretDuelAfterEffectTests(),       // 【隐秘对抗·「隐秘：」后段】本卡参与才触发/未参与不触发/平手触发/回底先于结算
                new JZFlickerTests(),                    // 【闪烁】潜伏→现身串联：两时机各一次/附属离场/净结果正面/暗藏者与非角色不能闪烁
                new JZCardBatchBTests(),                 // 【JZ 批B1】纹身附属：授予落点＝宿主/四条授予通道/先手标志前提按玩家分叉
                new JZCardBatchB3Tests(),                // 【JZ 批B3/B2】DestroyAll 全灭/城市出场限制/目标具有标志·类别谓词/旁观进场触发+闪烁
                new JZCardBatchCTests(),                 // 【JZ 批C】迟缓横置进场/本地区其他本方某类角色前提/对手牺牲/双入口触发/宿主受伤追加创伤/检索封印/结附城市略过调查
                new JZCardBatchDTests(),                 // 【JZ 批D】敌方赢得本地区调查谓词/非资产·结附秘社/纹身授予宿主（防御·护卫·类别）
                new JZCardBatchETests(),                 // 【JZ 批E】结附地区机动/牺牲自身后宿主屏障（死亡快照兜底）/目标所在地区标志阈值
                new JZCardBatchHTests(),                 // 【JZ 批H】⑯ 动态防御力（防御力＝动态值）＋ 转变后重注册新面
                new JZCardBatchITests(),                 // 【JZ 批I】②搜索区域扩写（墓地）·③触发选目标地区·④离开墓地广播
                new JZCardBatchJTests(),                 // 【JZ 批J】零新机制：JZ007③预测1 · JZ010①创伤袭击1
                new JZCardBatchLTests(),                 // 2026-11-12 裁定：古卷闪烁入墓触发收藏；海怪入墓封印/抓牌限制/封印调查
                new ScopedZoneCountTests(),             // JZ/WM 原语批1：地区范围 / 排除自身 / 多子类别
                new AssetLoyaltyPredicateTests(),        // 颜色与领域忠诚的数量 AND 条件
                new CardMarkerEqualsTests(),            // 标志精确为零 / WM034 准备触发
                new CouncilOrganizationNotTests(),      // 秘社组织否定，缺失数据 fail-closed
                new HostSubCategoryPrereqTests(),        // WM075 持续二选一：宿主 / 非宿主
                new JzWmEventPrimitiveTests(),
                new JzWmContinuousPrimitiveTests(),
                new JzWmMultiSacrificeTests(),
                new JzWmDeathCounterTransferTests(),
                new JzWmPermissionAndValueTests(),
                new JzWmGroupPrimitiveTests(),
                new JzWmLifecyclePrimitiveTests(),
                new JzWmSearchCostAndDuelTests(),
                new ActualAbilityIconFilterTests(),
                new JzWmCardWiringTests(),
                new JzRemainderCardTests(),
                new WmGapCardTests(),                     // 【WM 收尾批】7 条无声明卡面触发：WM027-2／WM055-2／WM079／WM094／WM098-2·3／MSWM03
                new JzDualCategoryTargetTests(),          // 【2026-11-27】JZ072/JZ073 双类别地区附属：角色/附属两侧都能取目标
                new JzBatch8FixTests(),                  // 【JZ批8】毁灭角标 · 声望 · 翻面归还控制权 · 次数口径 · 效果连续
                new JzContractCompletionTests(),         // 【契约补证】JZ029/JZ032 挂起生命周期 · JZ002 检索封印 · JZ003 进入路径
                new CounterLifetimeTests(),              // 【指示物】离场/翻面即消失 · 图标标志折属性 · 标志名守门
                new CouncilOrganizationLegalityTests(),
                new QuickNonResponsivePlayTests(),
                new UniqueTargetRestrictionTests(),
                new JZCardBatchMTests(),
                new JZCardBatchKTests(),                 // 【JZ 批K】前缀行专项：9 张卡的 KeywordEffects/StaticKind/TargetRules 组装
                new JZCardGapFillTests(),                // 【JZ 批F】缺口补齐：旁观者监听他人现身（UncoverTriggerOther）
                new JZCardBatchGTests(),                 // 【JZ 批G】牺牲代价卡的引用（所牺牲角色所在地区/类别）
                new JZFeedback20261123Tests(),          // 【JZ 2026-11-23 验收】T01 移动提交驱动 ThenDependent · T02 展示先于迁区 · T03 空间法术双筛选 · RF01 双现身路径迟缓 · RF02 原子锁期间触发一次性推送 · RF03 地区时间标志角标 · RF04 混合目标同窗 · RF05 标志落目标 · RF06 封印宿主可写卡上标志
                new TenSystemGuaranteeTests(),          // 【SYS 系统保证 2026-11-24】原子分段嵌套（内层释放不开窗/最外层整批派发）· 结算会话真实完成才清理区位与展示
                new JzResidualFixTests(),               // 【JZ 剩余缺陷 2026-11-24】F01 触发同窗两条（付费/效果现身）· F02 付费现身按最终落点迟缓 · F04 检索只展示取走的牌
                new DeathBatchListenerTests(),           // 【SYS-01 补项 2026-11-24】角色死亡批次与监听资格：同批死亡按同一离场前状态收集、顺序无关
                new DeathBatchEntryAuditTests(),         // 【SYS-01 补项 2026-11-24】门禁：多死亡生产入口必须接在共享死亡批内
                new DeathEntryMatrixTests(),             // 【SYS-01 补项 2026-11-25】B1-3 执行侧入口矩阵：真实战斗分配/多重牺牲代价/间接助手/牺牲回场
                new RuleSacrificeLockTests(),            // 【SYS-01 2026-11-25】领袖/道途/独有共用规则牺牲调度器：持锁到提交、单请求串行收敛、失败与换局出口
                new Sys02EnterRevealTests(),             // 【SYS-02 2026-11-26】B2-1 真实进场/附属进场/真实带动触发收集与落点（CQ 批）
                new Sys02NonHandPlayTests(),             // 【SYS-03a 2026-11-26】B2-2 非手牌打出真实链路：墓地/封印区来源、落点声明、额外费用与拒绝无副作用
                new Sys03VersionLockTests(),             // 【B3-1 2026-11-26】身份锁真实证据：机动版本锁（JZ047／ZHWM048）＋WM048 快速转变
                new Sys03GrantTests(),                   // 【B3-2 2026-11-26】条件授予三态往返：隐秘／暴露／操控子类别／操控指名／墓地门槛
                new Sys04Batch3Tests(),                  // 【B3-4/B4-1 2026-11-26】公开/护卫/非资产真实门禁＋快速行动检索落点＋准备步骤条件收集＋牺牲真实落地＋不能移动行为
                new Sys05KeywordFamilyTests(),           // 【B3-3/B3-4 2026-11-26】词条族批量验收：非资产/公开/领袖/灵体/屏障/混乱/护卫/迟缓/传闻 三层（模板·登记·消费）
                new Sys06PrimitiveBatchTests(),          // 【B4-1 2026-11-26】独立节点批（CQ 系）：光环并集/法术伤害/两时机指示物/结束步骤放置/充能代价/宿主授予/不能移动/黑刀标志/赢对抗生成
                new Sys06PrimitiveBatchBTests(),         // 【B4-1 2026-11-26】独立节点批（JZ/XG/TK 系）：移动/准备步骤指示物/受伤创伤/遏制抓牌/本方法术抓牌/图标创伤/地区类别/减费与展示加成口径
                // ---- 【JZ 新增反馈 2026-11-24】Token 生命周期 / JZ065 / JZ067 / JZ064·066 / JZ034 / JZ021 ----
                new TokenLifecycleTests(),               // 【Token 2026-11-24】指示物离场即消失（JZ053 真实入口回归＋跨类型矩阵）
                new Jz065SealThresholdTests(),           // 【JZ065】三张封印立即转变（含 PM 直调）＋ 转变后卡图回落基础面
                new Jz067RevealThenMoveTests(),          // 【JZ067】先展示、回执后才置顶（展示期间牌仍在手牌）
                new Jz064DrawFromBottomTests(),          // 【JZ064/JZ066】「置于手中」不计抓牌；实际抓牌统一受限
                new Jz034SacrificeThenDestroyTests(),    // 【JZ034】牺牲没做成 ⇒「然后」的毁灭不执行
                new Jz021ActivationCancelTests(),        // 【JZ021】取消目标/牺牲选择后释放本次持锁（自愈验证）
                new SecretPlanTests(),                  // 【秘密计划】背面结附（效果照常生效/展示/对手只看到卡背/【隐秘】门禁）
                new TransmigrationTests(),              // 【转生】以任意形式进墓地 ⇒ 洗入牌库（触点＝MoveToGraveyard 唯一出口）
                new FamousKeywordTests(),               // 【传闻】从手牌/牌库进墓地 ⇒ 触发并封印到场上角色（关键词固有时机）
                new LCTraumaAllocationTests(),         // 【LC·创伤 N】双池分配判据（守恒/＋−置灰/确认键/提交校验）＋关键词＋上限求和
                new LCGuardAllocationTests(),          // 【LC·护卫 N】战斗伤害分配的护卫约束（先填满/只约束伤害/不互锁）
                new CouncilAssignTests(),              // 秘社归属：双方各拿自己卡组的秘社 / 起手数各自取 / 无卡组方回退默认秘社 / 重开不串场 / 开局效果落最终实例
                new CouncilEffectAuditTests(),         // 【2026-10-31】秘社整体审计：卡文行动行↔选项/目标通道(A57)/每局一次/构筑限制/起手数/持续通道/谓词动词登记
                new DeckInstanceBindingTests(),        // 开局发牌必须沿用 View 绑定的同一批卡实例（单人模式"看不到起始手牌/PM draw 无 UI"根因回归）
                new LocalHostTests(),                  // 增量 D：首页「建立主机」内嵌服务端（起/连自己/自动建房、端口顺延、Stop 同步释放端口）
                new DeckFilterTests(),                 // 卡池结构化检索：类别位掩码包含/属性≥/领域/忠诚AND且点数≥/文本与独有 + 真实索引一致性
                new CardArtPathTests(),                // 卡图路径唯一真源：秘社走 CardImagePath / 只有 UID 时退回 JC 目录 / 玩家按 UID 前缀 / 快照 SourceArtPath 往返
                new CardArtWebpTests(),                // 【A-1】卡图全量 WebP + 资源边界：667 张可取图 / 卡表指向 webp / 目录无 jpg / 长边≤640 / 源码无 .jpg 字面量 / Cards-Image 根层只有卡图 / Assets 路径全存在 / Color 目录按颜色命名
                new CardArtStoreTests(),               // 【A-2】卡图外置：URL 拼接 / 取不到返回 null 不抛 / 缓存同一实例 + 同步回调 / 源码不得绕过 CardArtStore / Web 预设不打包卡图
                new WebSocketUrlTests(),               // 【W-2】Web 连接地址推导：https 页面必须同源 wss（否则混合内容拦死）/ 非 Web 与 http 行为不变 / 外部服务器不劫持
                new DeckStorageTests(),                // 【W-3】Web 版卡组存不下来：写入必须落 user://Decks（res:// 在导出包里只读）/ 往返一致 / 清单合并且同名用户优先
                new AccountTests(),                    // 【账号】游客设备身份 / 绑定与登录 / 令牌优先与过期 / 云端卡组 / 重启后索引可重建 / 写盘失败必须报错
                new FontSubsetTests(),                 // 【A-3】字体子集化：工程每个用字都必须有字形（否则 Web 上方框）/ 字体不得回退成全量 / 常用字覆盖抽样
                new P5VictoryAndUniqueTests(),         // 【2026-10-27 规则书批次】防御0进场即死 / 灵体与光能盾不防创伤 / 同分继续 / 抓牌失败判负与平局 / 独有身份复数裁决
                new TraumaMarkerTests(),               // 【2026-11-16 创伤模型改造】创伤＝「创伤标志」（可复制/搬运）⇒ 上限 -1 / 判据不重复计创伤 / 无防御不受削减
                new BattleTimelineTests(),
                new TrainingRecordTests(),
                new LocalMatchFlowTests(),             // 【单机改造·批 2】本地对局启动器：内嵌服务端+双会话自动走完开局 / 两座位各收快照 / Stop 收干净 / 源码契约
                new ArenaInputFocusTests(),            // 【2026-10-27 报障】PM 命令框抢焦点 ⇒ 空格/F1/F2 失效：点框外须摘焦点、点框内须保留、键盘守卫源码契约
                new SnapshotRoundTripTests(),          // 【结算回滚·第1步】Build→RestoreFromSnapshot→Build 逐字段相等 / 移卡后真回退 / 幂等 / 两处已知缺口(G1临时费用 G2行动次数)
                new ChoiceLifecycleTests(),            // 【决策窗生命周期·档A】前端纳入机器核查：弹窗只能由请求驱动/内容来自服务端/回包到达服务端/连续请求换新窗/关窗时机（已知缺陷）
                new ChoiceSpecAuditTests(),            // 【A1/A2·决策窗期望值】每卡声明（时机/类型/存活期/关闭原因）+ 覆盖判据 + 时机与卡数据一致性
                new JCRealCardChoiceTests(),           // 【A2 收尾·真实卡行为】真实模板+真实引擎+真实网关跑一张卡的决策窗，检验声明是不是事实
                new ChoiceWindowContractsTests.CardGlowTests(),
                new ChoiceWindowContractsTests(),      // 【A2 延伸·专用窗】6 种高频专用窗各自的 P1~P4′ 端到端契约（含"提交后不关窗"等差异化关闭语义）
                new ChoicePickOrderAuditTests(),       // 【反下标错位】凡只用"默认首候选"的用例文件必须补显式候选证据 + 6 条契约不得退化/被删
                new ChoiceSeatAuditTests(),            // 【决策窗推给谁】全卡扫描：选择者≠发动方的动作必须逐条登记理由，数据与登记双向对账
                new CombatParticipationTests(),        // 【参与对抗】"横置＝没参战"的全部消费点：杀伤 / JC022 / JC072；含旧谓词反向护栏
                new ModalityConsistencyAuditTests(),   // 【批1①·模态一致性】卡文"必须/强制"↔ Forced=true、"可以"↔ Forced=false（JC011/045/052/056 的根因）
                new XQLCCardTextAuditTests(),          // 【XQ/LC 卡文核查】模态/自身/地区三条结构化判据（JC 之外两包此前无护栏）
                new BugIndexAuditTests(),              // 【批1·机制层】BUG 编号索引里标"已修"的条目必须有回归用例标注（防"修了但没测"）
                new EngineErrorGateTests(),            // 【引擎错误门禁】证明门禁真挂在引擎错误流上（真 GD.PushError 撞一次）+ 白名单只许收缩
                new ShardPlanTests(),                  // 【分片】--shard=i/N 的划分必须互斥且并集=全集（防"分四次跑完≠跑全量"）
                new TestTierAuditTests(),               // 【分层】--tier=fast 的名单不得与注册表脱节、不得超耗时预算
                new EffectLedgerAuditTests(),          // 【效果台账·2026-10-31】全卡逐效果台账 ↔ 卡库/实现代码双向门禁（防漏卡、虚标✅、阻塞不写原因）
                new TimingEmitCoverageTests(),         // 【批3③·时机接线】事件型 EffectTiming 必须有 Emit；豁免集必须与实测一致（防"挂了个永不广播的时机"）
                new ChoiceRealCardCoverageTests(),     // 【批5⑤·真实卡驱动】登记的决策窗必须有真实卡用例（静态声明替代不了"窗的类型根本不对"）
                new PickPresentationTests(),           // 【⑧·收敛执行器】呈现形态判定（全 cat-1 / 含 cat-2 / 全隐藏 × 单选多选）＋实现只能被执行器调用
                new JCRealCardTableTests(),            // 【批5⑤·表驱动】17 张 OnSorceryCast 真实卡：摆上场、正式打出、Verify 验收
                new GuiInputSmokeTests(),              // 【GUI 注入】真实鼠标事件驱动（Viewport.PushInput）逼近真机手测的交互回归样板
                new AutoPassTests(),                   // 【2026-11-04】自动让过（直到某阶段/游戏结束）与智能让过（无可操作内容才过）：规则层 + 按钮栏 UI 切换互斥
                new BotArchetypePolicyTests(),         // 上游 Bot 卡组的调度、暗藏、失控资源和目标价值。
                new BotUpstreamParityTests(),
                new BotHandForecastTests(),
                new BotBlueProtectionTests(),
                new BotPaymentReserveTests(),
                new BotEffectStatisticsTests(),
                new BotDecisionStatisticsTests(),
                new BotExplorationTests(),
                new BotBrainTests(),                   // 【对战自动机·路线B】Bot 决策大脑：决策回包形状 + 行动窗口优先级（纯逻辑，不占端口）
                new BotPlayProfileTests(),             // 【对战自动机·路线B】卡模板 → 打出形态：废牌/地区目标/服务端接管（真 .tres 断言）
                new BotDeckCatalogTests(),
                new BotExperimentTests(),
                new BotCurvePlannerTests(),
                new BotScoringTests(),
                new BotTrainingGateTests(),
                new BotReleaseTests(),
                new BotAutoDeckTests(),
                new BotPoolTests(),
                new BotPassiveLifecycleTests(),
                new BotEffectWindowTests(),
                new BotCombinationTests(),
                new BotFrozenInteractionTests(),
                new BotComboLoopTests(),
                new BotTurnBoundaryTests(),
                new BotHeadquartersTests(),
                new BotEffectWitnessTests(),
                new BotRiskSampleTests(),
                new BotExceptionPathTests(),
                new BotRosterMatchTests(),
                new BotBugScreenTests(),
                new HardBotParityMatchTests(),
                new SmartBotMatchTests(),              // 【对战自动机·路线B】两 Bot 经内嵌服务端跑真实对局（推进到第 2 回合＋确有意图）
                new SeededBotMatchTests(),             // 双会话正式终局、同种子复跑、动作上限复现
                new SeededBotShoggothMatchTests(),
                new SeededBotAreaWinRegressionTests(), // 种子 71 旧组合：赢取归位后解锁并继续下一回合
                new DeckBottomOrderTests(),            // 【6-1】赢取地区归位顺序：按回包落地(左→右=顶→底) / 双方隔离 / 撤回不入序 / 单张不问 / 取消回落原序 / body 内不得 await
                new XQLCQuickActionWindowTests(),       // 【XQLC 十问体检·E2】「快速行动」不得被 `Contains("行动")` 锁进行动档（分类矩阵 + 端到端 + 数据侧 + 源码契约）
                new XQLCBarrierMassTests(),              // 【XQLC 十问体检·E1】屏障只拦"被指定为目标"：群体集合必须包含敌方屏障角色（含真实卡 XQ007）
                new XQLCPlayPathTests(),                 // 【XQLC 十问体检·C1/E3】附属缺 TargetRules＝可选宿主超范围（XQ025）；事务卡打出侧必须采纳玩家选定的目标玩家（XQ002）
                new XQ008ShotTests(),                    // 【XQLC 十问体检·C4/C5】XQ008 银弹爆头：人类不可被消灭 / 非吸血鬼不得弹"放标志"（真实卡 + 正式打出路径）
                new XQ004StackTargetTests(),             // 【XQLC 批2·XQ004】堆叠里有卡时打出「终止目标堆叠中的卡牌」必须能取到目标（候选池补堆叠区）
                new LC028CannotBeRespondedTests(),       // 【XQLC 批2·LC028】「不能被响应」＝堆叠未结算前禁止打出与激活，只有触发效果不拦
                new XQ029OptionalTargetTests(),          // 【XQLC 批2·XQ029】「然后你可以…」＝目标可选：空墓地仍可发动，只结算前半段
                new LeaderCrossSideSacrificeTests(),     // 【XQLC 批2·领袖】敌方领袖被夺控进本方后必须出现在牺牲候选里
                // ---- 【XQLC 教训落地批】把两批体检总结出的"判据设计缺口"做成守门用例 ----
                new BarrierTargetSemanticsMatrixTests(), // 【E1】屏障 ×{被指定/按条件扫}×{敌/我} 交叉矩阵：两个各自正确的套件，交叉点是盲区
                new AttachFallbackNotUsedTests(),        // 【C1】字段有 fallback ⇒ 必须断言 fallback 没被用到（附属宿主范围）
                new SubCategoryEffectiveFilterTests(),   // 【C4】目标筛选读有效类别（HasSubCategory），禁直接读实例集合
                new CandidateEntryExhaustiveTests(),     // 【批2①】同一语义的三条手写候选入口必须逐条守住（含 ArenaOl 兜底）
                // ---- 【XQLC 批3·2026-11-12 用户实测】三条"结算时机"缺陷 ----
                new XQ009TurnEndLatentOrderTests(),      // 【XQ009】回合结束潜伏：必须在结束步骤（早于弃牌）+ 版本号门禁
                new XQ010DiscardAttributionTests(),      // 【XQ010】致因归因按"发动时控制者"，不是拥有者（死亡会重置控制者）
                new XQ015SnapshotSubCategoryTests(),     // 【XQ015】改写掉的类别必须随快照下发，否则客户端把「人类」加回来
                new LeaderGatewayChoiceTests(),          // 【领袖】夺控放置后必须先同步投影再问，且候选含刚移进来的那张
                // ---- 【XQLC 批4·2026-11-12 用户实测】结算期触发缓冲 / 决策权归属 / 领袖窗优先 ----
                new XQ008TriggerBufferTests(),           // 【XQ008】结算期内收集的触发不得另开排序窗（可选动作窗必须先弹）
                new TriggerChooserControllerTests(),     // 【XQ012】夺控来的卡死亡时决策权归控制者，不是拥有者
                new LeaderWindowPriorityTests(),         // 【领袖】牺牲窗必须早于触发排序窗
                // ---- 【规则契约·S01】人工输入与契约登记的结构门禁（不判语义，只判字段／引用／空扫描） ----
                new RuleManagementSchemaTests(),         // 裁定记录／卡级验收承诺／十个契约：字段齐、引用存在、空扫描不算通过
                new RuleManagementExportTests(),         // 真对象导出：递归展开 Modes／GrantedAbility／FormChange／卡级规则，产物确定性
                new RuleManagementTargetTests(),         // 目标判定共同入口：JC039／JC117／XQ039 三处试点 BUG ＋ 阶段策略
                new RuleManagementKeywordTests(),        // 当前关键词共同查询：光环筛选走 HasActiveKeyword，印刷查询保持独立
                new RuleManagementActionOutcomeTests(),  // 动作真实结果：Draw 回报实际张数／禁抓阻断从属段；可选牺牲消费 ResolveDeath
                new RuleManagementIdentityTests(),       // 对象身份与事件历史事实：封印宿主锁／死亡瞬间关键词与控制者／J07·Q08 声明门禁
                new RuleManagementSettlementTests(),     // 结算会话：挂起状态与持锁／重复收尾／取消落点／换局终止旧回包
                new RuleManagementCostTests(),           // 费用共享一笔：真实打牌／付费翻面的消费顺序、查询不消费、单通道不串台
                new RuleManagementVisibilityTests(),     // 查看授权：JC057／LC001 的实时条件、文本失活撤权、顶牌不泄漏全序
                new RuleManagementScenarioGapTests(),    // S11.3 场景缺口：13 张卡的行为断言（把 场景缺口.json 里排队的每条场景真正证明）
                new XqChoiceWindowTests(),               // XQ 侧决策窗：真跑断言"有没有请求下发"（覆盖判据已扩到 XQ）
                new Xq011KeywordTimingTests(),            // V01：XQ011 的撤回／杀伤在消费者（赢取地区／战斗）真的兑现
                new XqAdmissionCoverageTests(),           // XQ 整包接入与真实词条／持续规则补缺
                new RuleManagementEvidenceTests(),       // 证据链自洽：契约图↔注册表、缺口↔绑定不冲突、U02 队列↔费用范围
                new RuleManagementArchitectureTests(),   // 架构反例：Wired 消费者绕过公共入口／新增能力漏承诺／兄弟模式互相掩盖／空扫描
                new RuleManagementMigrationTests(),      // 迁移清单：三态由承诺+绑定派生、受管卡无 Pending、首批与受管范围一致
                // ---- 【BH/BQ 首批接入·2026-12-06】BH 12 卡（含智谋模板/C-S5/DeckSearchFilter/MSBQ04）+ BQ 21 卡 ----
                new BhFirstBatchTests(),                 // BH 首批第一组 7 卡：BH003/004/007/013/045/047/052
                new BhSecondBatchTests(),                // BH 首批第二组 5 卡（BH001/002/006/008/009）+ 智谋模板 + C-S5 + DeckSearchFilter OR + MSBQ04
                new BqFirstBatchATests(),                // BQ 首批第一组 11 卡：BQ003/004/006/014/021/040/042/054/061/068/077
                new BqFirstBatchBTests(),                // BQ 首批第二组 10 卡：BQ078/080/083/091/094/103/104/105/108/110
                // ---- 【BH/BQ 第二批接入·2026-12-06】2项引擎修复 + BH 9 卡 + BQ022/072 ----
                new BhThirdBatchTests(),                 // BH 第三批 9 卡（BH018/020/030/033/034/037/039/050/053）+ 2项引擎修复
                new BqSecondBatchReadyTests(),           // BQ 第二批就绪 2 卡：BQ022/BQ072
                new BqNewCardTests(),
                new BqCoreAreaTests(),
                new BqVisionTests(),
                new BqTacticalEffectsTests(),
                new BqTacticalFollowupTests(),
                new BqHeadquartersTests(),
                new BqEquipmentTests(),
                new BqArmoryTests(),
                new BqHostDeathAttachmentTests(),
                new BqBatAttachmentTests(),
                new BqSealedAndAreaTests(),
                new BqSealedPlayTests(),
                new BqThirdBatchTests(),                 // BQ 第三批 10 卡（BQ001/005/010/012/018/053/064/084/096/097）+ 7项封印/标志原语
                new BqFourthBatchATests(),               // BQ 第四批A 6 卡（BQ017/030/035/036 + BH042 + MSBQ03）+ 4项附属/光环原语
                new BqFourthBatchBTests(),               // BQ 第四批B 6 卡（BQ013/073/075/087/089/093）+ 6项小原语扩展
                new BhFourthBatchTests(),                // BH 第四批 7 卡（BH010/011/012/017/035/043/055）+ 威名声望来源标记/无堆叠势力直结/游戏外置墓/不能被锁定/颜色∪子类别图标替换
                new MysticGambitBatchTests(),            // 神秘学博弈族引擎通道 + 8 卡（BH040/046 + BQ002/011/020/074/090/102）
                new DrinkBloodBatchATests(),             // 饮血族共享引擎 + 8 卡（MSBQ01 + BH016/019 + BQ027/029/031/032/037）
            };
            return runners;
        }
        public override void _Ready()
        {
            // 【测试宿主·可自动化】先解析 `--` 之后的用户参数：拼错就立刻以退出码 2 结束，
            // 不要"跑完 10 分钟才发现 --only 写错"。
            var options = TestRunOptions.Parse(OS.GetCmdlineUserArgs());
            FixedEffectTrace.Enabled = options.EffectTrace;
            if (!string.IsNullOrEmpty(options.Error))
            {
                GD.PrintErr($"[test] 参数错误：{options.Error}");
                GD.Print("[test] 用法：-- --only=JC021,JC0 --report=<绝对路径> --list --repeat=3 --seeds=1-8");
                GD.Print("[test] 探索：--only=BotBugScreenTests --bot-pair=yellow-white-spells,white-anglican --bot-explore=WM008 --bot-explore-seat=1 --seed=72");
                GD.Print("[test] 单局配置 --only=BotBugScreenTests --bot-experiment=<JSON 路径>");
                GetTree().Quit(ExitCodes.Config);
                return;
            }

            var runners = BuildRunners();
            foreach (var pool in runners.OfType<BotPoolTests>()) pool.OutputPath = options.BotPoolPath;
            foreach (var candidateGate in runners.OfType<BotTrainingGateTests>()) candidateGate.InputPath = options.BotGatePath;
            foreach (var screen in runners.OfType<BotBugScreenTests>())
                screen.Configure(options.BotPair, options.BotFull, options.BotCalibration, options.BotDifficulties, options.BotFirstPlayer,
                    options.ExploreCard, options.ExploreSeat ?? 1, options.BotExperimentPath);

            // ================= 测试宿主（可自动化改造）=================
            var report = new TestReport
            {
                StartedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                RegisteredSuites = runners.Count,
                Filter = options.Only.Count > 0 ? string.Join(",", options.Only) : null,
                GodotVersion = SafeGodotVersion(),
            };

            // 选择要跑的套件：套件名或任一用例名命中 --only 即选中（无 --only 则全选）
            var selected = new List<TestRunner>();
            foreach (var r in runners)
            {
                if (options.Matches(r.GetType().Name, CaseNamesOf(r))) selected.Add(r);
            }
            if ((options.ExploreCard != null || options.BotExperimentPath != null) &&
                (selected.Count != 1 || selected[0] is not BotBugScreenTests))
            {
                GD.PrintErr("[test] 探索或配置对局仅允许 --only=BotBugScreenTests");
                GetTree().Quit(ExitCodes.Config);
                return;
            }
            if ((options.BotPair != null || options.BotFull || options.BotCalibration || options.BotDifficulties != null ||
                 options.BotFirstPlayer.HasValue) && !selected.Any(r => r is BotBugScreenTests))
            {
                GD.PrintErr("[test] --bot-* 筛查参数需要选中 BotBugScreenTests");
                GetTree().Quit(ExitCodes.Config);
                return;
            }

            // 【分层】与 --only 是交集：先按层划范围，再在范围内按 --only 筛。
            if (options.Tier != null)
            {
                var tierSet = TestTiers.SetOf(options.Tier);
                var before = selected.Count;
                selected = selected.Where(r => tierSet.Contains(r.GetType().Name)).ToList();
                GD.Print($"[test] 分层 {options.Tier}：{selected.Count} 个套件（{before} → {selected.Count}，"
                         + $"估算 {ShardPlanner.EstimateMs(selected, r => r.GetType().Name) / 1000.0:F1}s）");
            }

            // 【分片】在 --only 过滤**之后**再切，语义是"把这次本来要跑的这批再切成 N 段"，
            // 而不是"先切全量再过滤"（后者配 --only 时会切出空片）。
            if (options.ShardCount > 1)
            {
                var ord = new Dictionary<TestRunner, int>();
                for (int i = 0; i < runners.Count; i++) ord[runners[i]] = i;
                var before = selected.Count;
                selected = ShardPlanner.Pick(selected, options.ShardIndex, options.ShardCount,
                    r => r.GetType().Name, r => ord[r]);
                if (!string.IsNullOrEmpty(ShardPlanner.LoadWarning))
                    GD.PrintErr(ShardPlanner.LoadWarning);
                GD.Print($"[test] 分片 {options.ShardIndex}/{options.ShardCount}：{selected.Count} 个套件"
                         + $"（过滤后共 {before} 个，估算 {ShardPlanner.EstimateMs(selected, r => r.GetType().Name) / 1000.0:F0}s）");
                if (selected.Count == 0)
                    GD.PrintErr($"[test] 分片 {options.ShardIndex}/{options.ShardCount} 是空的 —— "
                                + "分片数多于（--only 过滤后的）套件数，或权重文件把套件分错了");
            }
            report.SelectedSuites = selected.Count;
            report.ShardIndex = options.ShardCount > 1 ? options.ShardIndex : 0;
            report.ShardCount = options.ShardCount;

            string reportPath = ResolveReportPath(options.ReportPath);
            GD.Print($"[test] 报告路径：{reportPath}");

            if (selected.Count == 0)
            {
                GD.PrintErr($"[test] --only={report.Filter} 没有匹配到任何套件（通常是参数拼错）");
                GetTree().Quit(ExitCodes.Config);
                return;
            }

            if (options.ListOnly)
            {
                foreach (var r in selected)
                {
                    var cases = CaseNamesOf(r);
                    report.Suites.Add(new SuiteReport
                    {
                        Name = r.GetType().Name,
                        Cases = cases.Length,
                        Status = "list",
                    });
                    GD.Print($"{r.GetType().Name}\t{cases.Length}");
                }
                report.Status = "list";
                report.Ok = true;
                report.ExitCode = ExitCodes.Ok;
                if (!report.WriteTo(reportPath, out string listErr))
                    GD.PrintErr($"[test] 报告写入失败：{listErr}");
                GD.Print($">>> 套件清单：选中 {selected.Count} 个 / 注册 {runners.Count} 个");
                GetTree().Quit(ExitCodes.Ok);
                return;
            }

            var swAll = System.Diagnostics.Stopwatch.StartNew();

            // 【引擎错误门禁】从这一刻起订阅 Godot 引擎自己的错误流（USER ERROR / SCRIPT ERROR /
            // SHADER ERROR），并把每条错误归因到"当时正在跑的套件/用例"。收尾时判红。
            // 详见 EngineErrorGate 头注释：它补的是"逻辑跑完、断言全过、引擎却报了错"这一类盲区。
            EngineErrorGate.Install();
            // 宿主覆盖窗口的起止标记：脚本层（build-and-test.sh）只检查**窗口之外**的引擎错误，
            // 窗口之内一律交给宿主判定（宿主有白名单，且能归因到用例）。这样白名单只有一份，不会两边漂移。
            GD.Print(">>> ENGINE-GATE-BEGIN");

            // 【种子扫描】未指定 --seed(s) 时以一个虚值 -1 走一轮（= 不干预，各用例用自己硬编码的种子）。
            var seedList = options.Seeds.Count > 0 ? new List<int>(options.Seeds) : new List<int> { -1 };
            if (options.Seeds.Count > 0) report.Seeds = new List<int>(options.Seeds);
            report.SeedRuns = options.Seeds.Count > 0 ? new List<SeedReport>() : null;

            foreach (int seed in seedList)
            {
                SeedReport seedReport = null;
                var swSeed = System.Diagnostics.Stopwatch.StartNew();
                if (seed >= 0)
                {
                    Script.Game.SeededRandomSource.SeedOverride = seed;
                    seedReport = new SeedReport { Seed = seed };
                    GD.Print($"[test] ===== 种子 {seed} =====");
                }

            // 【--repeat=N】把选中的套件整体重跑 N 轮（默认 1）。轮次之间套件实例各自重建，
            // 但**跨套件的静态单例不在隔离范围内** —— 重跑若「稳定」失败，先怀疑测试隔离而不是业务 bug。
            for (int pass = 1; pass <= options.Repeat; pass++)
            {
                if (options.Repeat > 1)
                    GD.Print($"[test] ===== 第 {pass}/{options.Repeat} 轮 =====");
            foreach (var r in selected)
            {
                string suiteName = r.GetType().Name;

                // 进度标记：每跑一个套件前重写报告。若进程被 timeout 杀掉，报告里的 CurrentSuite
                // 就是"卡住的那个套件"——单线程引擎无法抢占套件内部的死循环，这是唯一线索。
                report.CurrentSuite = suiteName;
                EngineErrorGate.CurrentSuite = suiteName;   // 归因：之后发生的引擎错误都算这个套件的
                EngineErrorGate.CurrentCase = null;
                report.WriteTo(reportPath, out _);

                var swSuite = System.Diagnostics.Stopwatch.StartNew();
                string crash = null;
                // 每换一个用例就把名字刷进报告：原生崩溃（Godot RefCounted finalizer FATAL / 0xC000001D）
                // 会直接打死进程，C# 的 catch 与收尾都跑不到，此时"最后写下的 CurrentCase"就是唯一线索。
                r.OnCaseStart = caseName =>
                {
                    report.CurrentCase = caseName;
                    EngineErrorGate.CurrentCase = caseName;
                    report.WriteTo(reportPath, out _);
                };
                try
                {
                    r.RunAll();
                }
                catch (Exception ex)
                {
                    // 套件级异常（如构造/静态初始化崩溃）此前会中断整个 _Ready，日志里连 FAIL 行都没有，
                    // 看起来像"全绿"。现在记为崩溃并继续跑后续套件。
                    crash = $"{ex.GetType().Name}: {ex.Message}";
                    r.CrashMessage = crash;
                }
                swSuite.Stop();

                GD.Print(r.Report());
                if (crash != null)
                    GD.PrintErr($"[CRASH] {suiteName}: 套件整体异常（计入失败，后续套件继续跑）→ {crash}");

                var sr = new SuiteReport
                {
                    Name = suiteName,
                    Cases = CaseNamesOf(r).Length,
                    Passed = r.NormalPassCount,
                    Failed = r.FailureCount,
                    KnownFailed = r.KnownFailedCount,
                    FixedSuspects = r.FixedSuspectCount,
                    DurationMs = swSuite.ElapsedMilliseconds,
                    Status = crash == null ? "ok" : "crashed",
                    Error = crash,
                    // 【S10.2】逐用例流水（含 [Scenario] 声明）：场景证据的落点
                    Methods = new List<CaseResult>(r.CaseResults),
                };
                report.Suites.Add(sr);
                report.RunningSuites++;
                report.CasesPassed += sr.Passed;
                report.CasesFailed += sr.Failed;
                report.CasesKnownFailed += sr.KnownFailed;
                report.CasesFixedSuspects += sr.FixedSuspects;

                if (crash != null)
                {
                    report.CrashedSuites++;
                    report.Failures.Add(new TestFailureRecord
                    {
                        Suite = suiteName,
                        Case = "<suite>",
                        Kind = "crash",
                        Message = crash,
                    });
                }
                foreach (var rec in r.Records)
                {
                    rec.Suite = suiteName;
                    // 算失败的三类进 Failures；[KNOWN]/[FIXED?] 进 Notes（全绿时 Failures 必须为空）
                    if (rec.Kind == "knownFailed" || rec.Kind == "fixedSuspect")
                    {
                        report.Notes.Add(rec);
                        if (rec.Kind == "knownFailed" && seedReport != null) seedReport.CasesKnownFailed++;
                    }
                    else
                    {
                        report.Failures.Add(rec);
                        seedReport?.FailedCases.Add($"{suiteName}.{rec.Case}");
                    }
                }

                // 【稳定性】每个套件之间主动做一次"完整 GC + 终结器排空"：
                // 测试会创建大量 RefCounted（PlayerCardData/EffectData/TargetSpec/EffectAction…），
                // 若交给 GC 在任意分配点触发终结，会命中 Godot 的 RefCounted 终结器竞态
                // （`gchandle.is_released()` → Fatal error 0xC000001D），表现为**偶发原生崩溃**（与业务逻辑无关）。
                // 在套件边界集中回收，可把终结时机钉在确定、串行的位置。
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
            }
            }   // end for (--repeat 轮次)

                if (seedReport != null)
                {
                    swSeed.Stop();
                    seedReport.DurationMs = swSeed.ElapsedMilliseconds;
                    seedReport.CasesFailed = seedReport.FailedCases.Count;
                    report.SeedRuns.Add(seedReport);
                    GD.Print(seedReport.CasesFailed == 0
                        ? $"[test] 种子 {seed}：全绿（{seedReport.DurationMs}ms）"
                        : $"[test] 种子 {seed}：失败 {seedReport.CasesFailed} 例 → {string.Join(", ", seedReport.FailedCases)}");
                }
            }   // end foreach (种子)

            // 扫描结束必须还原，否则后续任何在本进程内创建的对局都会沿用最后一个种子。
            Script.Game.SeededRandomSource.SeedOverride = null;

            swAll.Stop();
            report.DurationMs = swAll.ElapsedMilliseconds;
            report.CurrentSuite = null;
            report.CurrentCase = null;

            // 【引擎错误门禁】注销并把收集到的错误并进结论（启动/关闭阶段的错误由脚本层 grep 兜底）。
            var gate = EngineErrorGate.Uninstall();
            GD.Print(">>> ENGINE-GATE-END");
            if (gate != null)
            {
                int whitelisted = 0, warnings = 0;
                foreach (var e in gate.Entries)
                {
                    if (e.WhitelistReason != null)
                    {
                        whitelisted++;
                        continue;
                    }
                    if (!e.IsFailure)
                    {
                        warnings++;
                        report.EngineWarnings.Add(new TestFailureRecord
                        {
                            Suite = e.Suite ?? "<engine>",
                            Case = e.Case ?? "<outside-case>",
                            Kind = "engineWarning",
                            Message = e.Describe(),
                        });
                        continue;
                    }
                    report.EngineErrors++;
                    report.Failures.Add(new TestFailureRecord
                    {
                        Suite = e.Suite ?? "<engine>",
                        Case = e.Case ?? "<outside-case>",
                        Kind = "engineError",
                        Message = e.Describe(),
                    });
                }
                if (gate.OverflowCount > 0) report.EngineErrors += gate.OverflowCount;
                GD.Print($"---- 引擎错误 ---- 计入失败 {report.EngineErrors} · 警告(不计) {warnings} · 白名单豁免 {whitelisted}"
                         + (gate.OverflowCount > 0 ? $" · 溢出未留明细 {gate.OverflowCount}" : ""));
            }

            // 防"少跑"：实际跑完的套件数必须等于应跑数
            // （--only 过滤后的数量 × --repeat 轮次 × 种子数）。
            // 单靠退出码防不住"某个套件压根没跑但进程正常结束"。
            bool countOk = report.RunningSuites == report.SelectedSuites * options.Repeat * seedList.Count;
            if (!countOk)
            {
                GD.PrintErr($"[test] 套件数不符：实际跑 {report.RunningSuites} / 应跑 {report.SelectedSuites * options.Repeat * seedList.Count}");
            }

            report.Ok = report.CasesFailed == 0 && report.CrashedSuites == 0 && countOk && report.EngineErrors == 0;
            report.Status = report.CrashedSuites > 0 ? "suiteError" : "completed";

            int code;
            if (report.Ok) code = ExitCodes.Ok;
            else if (report.CasesFailed > 0 || report.CrashedSuites > 0 || report.EngineErrors > 0) code = ExitCodes.Failed;
            else code = ExitCodes.Config;      // 仅"套件数不符"：需人工看，不能当通过
            report.ExitCode = code;

            string writeErr;
            if (!report.WriteTo(reportPath, out writeErr))
            {
                GD.PrintErr($"[test] 报告写入失败：{writeErr}");
                if (code == ExitCodes.Ok) code = ExitCodes.ReportWriteFailed;
                report.ExitCode = code;
            }

            GD.Print("---- 汇总 ----");
            GD.Print($"套件 {report.RunningSuites}/{report.SelectedSuites * options.Repeat * seedList.Count}（注册 {report.RegisteredSuites}，选中 {report.SelectedSuites}"
                     + (report.ShardIndex > 0 ? $"，**分片 {report.ShardIndex}/{report.ShardCount}**" : "")
                     + (options.Repeat > 1 ? $"，重复 {options.Repeat} 轮" : "")
                     + (report.Seeds != null ? $"，种子 {report.Seeds.Count} 个" : "")
                     + $")· 崩溃 {report.CrashedSuites} · 耗时 {report.DurationMs}ms");
            GD.Print($"用例 通过 {report.CasesPassed} / 失败 {report.CasesFailed} / 已知缺陷未修 {report.CasesKnownFailed} / 疑似已修 {report.CasesFixedSuspects}");
            GD.Print($"引擎错误 {report.EngineErrors}（USER/SCRIPT/SHADER ERROR；非 0 即判失败）");
            if (report.SeedRuns != null)
            {
                // 种子矩阵：一眼看出"同一用例在某些牌序下红、另一些下绿"（＝依赖牌序，不是稳定逻辑错误）
                GD.Print("---- 种子矩阵 ----");
                foreach (var s in report.SeedRuns)
                    GD.Print($"  种子 {s.Seed,-10} 失败 {s.CasesFailed,-4} 已知 {s.CasesKnownFailed,-4} {s.DurationMs}ms"
                             + (s.CasesFailed > 0 ? "  ← " + string.Join(", ", s.FailedCases) : ""));
            }
            foreach (var f in report.Failures)
                GD.Print($"  [失败] {f.Suite}.{f.Case}（{f.Kind}）{f.Message}");
            foreach (var n in report.Notes)
                GD.Print($"  [备注] {n.Suite}.{n.Case}（{n.Kind}）{n.Message}");
            GD.Print(code == ExitCodes.Ok
                ? ">>> 全部逻辑正确性测试通过"
                : ">>> 存在失败用例，详见上方明细");
            GD.Print($">>> TEST_EXIT={code}");

            // 退出码是给 CI / AI 的唯一可靠信号：0 全绿，非 0 即问题。
            // 注意：报告必须在 Quit 之前写完（WriteTo 是同步写，已 flush）。
            GetTree().Quit(code);
        }

        // ================= 测试宿主辅助 =================

        /// <summary>取出套件下所有 `Test*` 方法名（无参），供 --only 匹配与 --list 计数。</summary>
        private static string[] CaseNamesOf(TestRunner runner)
        {
            var names = new List<string>();
            foreach (var m in runner.GetType().GetMethods())
            {
                if (m.Name.StartsWith("Test", StringComparison.Ordinal) && m.GetParameters().Length == 0)
                    names.Add(m.Name);
            }
            return names.ToArray();
        }

        private static string SafeGodotVersion()
        {
            try
            {
                var info = Engine.GetVersionInfo();
                if (info != null && info.TryGetValue("string", out var v)) return v.AsString();
            }
            catch
            {
                // 版本信息只用于报告标注，取不到不影响测试结果
            }
            return null;
        }

        private static string ResolveReportPath(string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath)) return explicitPath;
            return ProjectSettings.GlobalizePath("user://test-report.json");
        }
    }
}
