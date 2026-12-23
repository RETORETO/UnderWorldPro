using System.Collections.Generic;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P3·模块C】玩家意图指令通道 DTO（纯数据，不依赖 Godot / Manager）。
    ///
    /// 设计动机（收口前置条件 ⑥"意图 100% 收口可序列化"）：
    /// 原 PlayerActionService 仅是把"本地方法调用"集中收口，但调用方（View / 测试）直接在进程内
    /// new PlayerActionService 并同步调方法，仍属"单机命令总线雏形"——无法经网络下发服务端权威裁决。
    /// 本 DTO 把每个玩家写操作抽象为一条可序列化指令：
    ///   - 客户端构造 PlayerIntent（含玩家编号、意图种类、参数）
    ///   - 经 INetTransport 上行到服务端
    ///   - 服务端 IntentHub 反序列化、做身份/合法性校验（权威裁决），再路由到本地 PlayerActionService 执行
    ///   - 回 IntentResult（成功/失败原因 + 服务端新分配的 UID，解决 C/S 下双 Client 撞 UID 问题）
    ///
    /// 与 ChoiceRequest/ChoiceResult 的关系：
    ///   - Choice* 是"服务端→客户端"的"请做选择"请求（下行，阻塞服务端结算）；
    ///   - PlayerIntent/IntentResult 是"客户端→服务端"的"我要这么做"主动意图（上行，服务端裁决）。
    ///   两者共同构成 MTGA 类服务端权威架构的双向消息环。
    ///
    /// 纪律：本文件及 Net/ 目录下的类型不得 using Godot / Script.UI / Script.Game.Entities / Script.Manager，
    /// 以保证可被 System.Text.Json 等纯托管序列化器处理（Headless 服务端无 Godot 运行时）。
    /// </summary>
    public class PlayerIntent
    {
        /// <summary>意图唯一标识（correlation id），客户端生成，服务端回 IntentResult 时原样带回。</summary>
        public string IntentId;

        /// <summary>发起方玩家编号（游戏内 1/2）。服务端会校验该编号与连接映射一致，防止越权代操作。</summary>
        public int PlayerId;

        public const string AssetPlayPreparation = "asset-play";

        /// <summary>意图种类（对应 PlayerActionService 的各写操作入口）。</summary>
        public enum Kind
        {
            Pass,               // 让过（回合/响应窗口）
            PlayCard,           // 出牌（Args: cardUid[, targetUid][, targetCardUid]）
            DeployCovert,       // 暗藏（Args: cardUid, areaUid）
            RevealCovert,       // 暗藏者现身（Args: cardUid）
            EstablishAsset,     // 建立资产（Args: cardUid）
            ReturnCardToDeck,   // 退回牌库（Args: cardUid[, toTop=1/0]）
            ReturnCardToHand,   // 退回手牌（Args: cardUid）
            DrawCards,          // 抽牌（Args: count）
            DealDamage,         // 伤害（Args: targetUid, amount[, isTrauma=1/0]）
            DealAreaDamage,     // 地区群体伤害（Args: areaUid, amount[, isTrauma=1/0]）
            Concede,            // 投降（Args: 无，用 PlayerId）
            ActivateAbility,    // 发动能力（Args: sourceUid, effectId, targetUid[可空]）
            ResetActionCharges, // 重置行动次数（Args: 无）
            DebugCommand,       // PM 调试命令（Args: 整行命令字符串；仅调试/验证用）
            MulliganReport,     // 【第0回合·调度】客户端主动上报调度选择（Args: 要换掉的手牌 UID，任意数量、可空）
                                //   说明：第 0 回合**不走服务端下发决策请求**（会早于客户端订阅决策请求而丢失），
                                //   改由客户端弹调度框、玩家确认时上行本条意图；上报即代表客户端已就绪。
            TapForMana,          // 【2026-10-30·双击横置取费】横置一张未横置的本方卡（资产区卡 / JC115 类附属）
                                //   Args: cardUid。服务端完成取费后，下发费用池与新的行动权。
            ActivateAreaAbility, // 【地区行动能力·2026-11】双击地区发动该地区的「行动」能力（DQ014/DQ019 类）
                                //   Args: areaUid[, effectId]。**不传被横置的角色**：候选有多个时由服务端
                                //   逐项问（`ChoiceRequest.Kind.SelectTarget`），客户端选完回包即可。
                                //   计数按 `地区UID#EffectId#玩家号` 分桶 ⇒ 双方各自计时（A 用过 B 仍可发动）。

            ClockSync,           // 【行动权计时·2026-11-05】"我在画倒计时进度条，请给我发时钟"（Args: 无）。
                                //   **不是行动**：服务端在 `MatchHost.HandleMessage` 里提前拦掉，
                                //   既不入 `IntentHub`、也不重置 3 分钟行动计时（否则刷订阅可逃避超时判负）。
                                //   订阅带 TTL，战场页挂载期间每 2 秒续一次；无 UI 的驱动方（机器人）
                                //   永不订阅 ⇒ 一条时钟也收不到，避免额外的每秒信封干扰它们。
            InspectByHover,      // 获得许可的悬浮检视（Args: cardUid）；服务端再次核对许可。
            AdvancePlan,         // 【WM010·2026-11-30】**付费推进**一张「可推进」的计划（标准行动能力）。
                                //   Args: cardUid。服务端校验操控者/归属秘社/行动窗口/原子状态/费用后
                                //   付 1 点法力、放 1 枚「推进标志」，并按既有全回合规则重开行动权。
                                //   与 `ActivateAbility` 分开：推进**不进堆叠、不可响应**，且不是"发动效果"。
            UndoRequest, UndoAccept, UndoClose, Undo,
        }

        // 仅服务端 MatchHost 处理。回退后拒绝上一分支仍在途的指令。
        public int Timeline;
        public Kind IntentKind;
        /// <summary>意图参数（按 Kind 约定顺序填充，字符串承载，服务端解析为对应类型）。</summary>
        public List<string> Args = new List<string>();

#if GODOT_WEB
        // 当前 Web 模板中 Guid.NewGuid() 在连续操作间重复。回执按连接原样回送，
        // 同一页面的所有座位共享递增编号，避免拒绝回执撤销另一张牌的预演。
        private static long _webSequence = System.DateTime.UtcNow.Ticks;
#endif

        /// <summary>便捷构造：生成意图 id（客户端侧调用）。</summary>
        public static PlayerIntent Create(int playerId, Kind kind, params string[] args)
        {
            var intent = new PlayerIntent
            {
#if GODOT_WEB
                IntentId = "int_web_" + System.Threading.Interlocked.Increment(ref _webSequence),
#else
                IntentId = $"int_{System.Guid.NewGuid():N}",
#endif
                PlayerId = playerId,
                IntentKind = kind,
            };
            if (args != null) intent.Args.AddRange(args);
            return intent;
        }
    }

    /// <summary>
    /// 【C/S 化 P3·模块C】服务端对 PlayerIntent 的裁决结果（纯数据）。
    /// 下行回客户端，用于反馈成功/失败，并携带"服务端权威分配的资源"（如新卡 UID）。
    /// </summary>
    public class IntentResult
    {
        /// <summary>对应请求的 IntentId，客户端据此匹配异步等待（correlation id）。</summary>
        public string IntentId;

        /// <summary>是否成功执行。</summary>
        public bool Success;

        /// <summary>失败原因（Success=false 时填充），如"非该玩家优先权""参数非法""越权"。</summary>
        public string Error;

        /// <summary>
        /// 服务端权威分配的新 UID 列表（如 CreateCardInstance 经意图创建卡时分配的 inst_xxx）。
        /// 客户端据此用服务端 UID 建本地投影，避免双 Client 各自自增撞 UID（前置条件 ⑥ 残余①）。
        /// 无新分配时为空。
        /// </summary>
        public List<string> AssignedUids = new List<string>();
    }
}
