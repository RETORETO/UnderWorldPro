using System.Collections.Generic;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P3·M1 纯托管 Server 内核】意图路由抽象（服务端权威结算入口）。
    ///
    /// 用途：把 <see cref="IntentHub"/> 对 Godot 业务层（PlayerActionService / CardManager）的硬引用
    /// 解耦为纯托管接口，使 Script.Net（非 Godot 子目录）可脱离 Godot 独立编译，作为纯托管 Server 内核的
    /// 通信/DTO 地基。
    ///
    /// 签名全部为纯数据（int/string/bool），不出现 CardInstance / EffectData / Godot 类型——具体的
    /// 实例查找、效果解析由实现方（Godot 桥接层或纯托管 Server 规则内核）内部完成，本接口只约定"能执行
    /// 一条权威意图"。
    /// </summary>
    public interface IIntentRouter
    {
        bool InspectByHover(int playerId, string cardUid) => false;
        /// <summary>让过（回合/响应窗口）。</summary>
        void Pass(int playerId);

        /// <summary>
        /// 出牌。**返回 false 表示服务端权威拒绝**（不满足行动步骤 / 费用 / 目标 / 时机之一），
        /// 原因写入 <paramref name="error"/>，由 `IntentHub` 回填 `IntentResult.Error` 下行。
        ///
        /// 【为什么必须回报】此前签名是 `void`，`PlayerActionService.PlayCard` 的 `false` 被直接丢弃
        /// ⇒ 服务端拒绝、客户端却收到 `Success=true`。表现是"发了意图，局面纹丝不动，客户端永远不知道"
        /// （2026-11-06 Bot 调试实录：后手在 `ActionFirst` 出牌被 `CanEnterBasicActionMask` 拒绝，
        /// 静默失败让 Bot 卡在原地 43 秒）。与 <see cref="DebugCommand"/> 同款契约。
        /// </summary>
        bool PlayCard(int playerId, string cardUid, string targetUid, string targetCardUid, out string error);

        /// <summary>暗藏。</summary>
        void DeployCovert(int playerId, string cardUid, string areaUid);

        /// <summary>暗藏者现身。</summary>
        void RevealCovert(int playerId, string cardUid);

        /// <summary>建立资产。返回 false ＝ 服务端拒绝（阶段 / 行动权 / 次数 / 非资产 之一），原因写入 <paramref name="error"/>。</summary>
        bool EstablishAsset(int playerId, string cardUid, out string error);

        /// <summary>退回牌库。</summary>
        void ReturnCardToDeck(int playerId, string cardUid, bool toTop);

        /// <summary>退回手牌。</summary>
        void ReturnCardToHand(int playerId, string cardUid);

        /// <summary>抽牌。</summary>
        void DrawCards(int playerId, int count);

        /// <summary>对目标实例造成伤害（targetUid 由实现方解析为实例）。</summary>
        void DealDamage(string targetUid, int amount, bool isTrauma);

        /// <summary>地区群体伤害。</summary>
        void DealAreaDamage(string areaUid, int amount, bool isTrauma);

        /// <summary>投降。</summary>
        void Concede(int playerId);

        /// <summary>
        /// 发动能力（sourceUid/effectId/targetUid 由实现方解析）。
        ///
        /// <para>【2026-11-17·R01】`requesterId`＝**已认证的请求者座位**（`IntentHub` 已核过它与会话座位一致）。
        /// 必须沿本接口透传到服务入口并由其校验——不能用"来源控制者"或"当前优先权玩家"顶替：
        /// 前者会误拦合法的"双方可发动"（XQ022 对手发动），后者会让"谁按下"变成"谁该按"，
        /// 从而允许无行动权的座位替优先权玩家发起激活（模式窗/费用都会落到别人头上）。</para>
        /// </summary>
        void ActivateAbility(string sourceUid, string effectId, string targetUid, int requesterId);

        /// <summary>重置行动次数。</summary>
        void ResetActionCharges(int playerId);

        /// <summary>
        /// 执行一条 PM 调试命令（仅调试/验证用；服务端权威执行，字符串为整行命令）。
        /// 返回 false 并把失败原因写入 <paramref name="error"/>：服务端会把该原因回填到 `IntentResult.Error`
        /// 下行给客户端，解决"联机下 PM 命令失败后玩家毫无反馈"（此前只打到服务端 headless 日志）。
        /// </summary>
        bool DebugCommand(int playerId, string commandLine, out string error);

        /// <summary>
        /// 【第0回合·调度】客户端主动上报调度选择：`pickedUids` 为**要换掉**的手牌 UID（任意数量、可空）。
        /// 服务端按该玩家真实手牌权威复检；双方都上报后自动结算（抽等量 → 置底 → 洗牌）并开始第一回合。
        /// </summary>
        void MulliganReport(int playerId, System.Collections.Generic.IList<string> pickedUids);

        /// <summary>
        /// 横置一张未横置的本方卡，立即取得临时费用，再按当前步骤重新分配行动权。
        /// 失败请抛异常（`IntentHub` 会把消息回填 `IntentResult.Error` → 客户端提示），
        /// 因为本操作没有"部分成功"语义：要么横置并产费，要么什么都不该发生。
        /// </summary>
        void TapForMana(int playerId, string cardUid);

        void TapForAssetPlay(int playerId, string cardUid)
            => throw new System.NotSupportedException("当前路由不支持资产区打出准备");

        /// <summary>
        /// 【地区行动能力·2026-11】**双击地区**发动该地区卡自身的「行动」能力（`EffectTiming.AreaActivated`，
        /// DQ014 古城瓦莱塔 / DQ019 梦之回廊）。`areaUid`＝地区 UID，`effectId` 可空（该地区只有一条时省略）。
        ///
        /// 与 <see cref="ActivateAbility"/> 分开：地区实例不在任何 Zone 里、控制者是赢取者而非发动者，
        /// 与"玩家卡/秘社卡激活"的三条前提全不成立。使用次数**双方各自计数**。
        /// 失败请抛异常（`IntentHub` 回填 `IntentResult.Error` → 客户端提示），本操作无"部分成功"语义。
        /// </summary>
        void ActivateAreaAbility(int playerId, string areaUid, string effectId);

        /// <summary>
        /// 【WM010·2026-11-30】**付费推进**一张「可推进」的计划（标准行动能力，`TurnManager.AdvancePlan`）。
        ///
        /// 返回 false ＝服务端拒绝（阶段 / 行动权 / 原子操作 / 操控者 / 归属秘社 / 未声明可推进 / 费用），
        /// 原因写入 <paramref name="error"/>，由 `IntentHub` 回填 `IntentResult.Error` → 客户端提示窗
        /// （与 `PlayCard` / `EstablishAsset` 同款契约：**拒绝必须回报**，否则就是"点了没反应"）。
        /// </summary>
        bool AdvancePlan(int playerId, string cardUid, out string error);
    }

    /// <summary>
    /// 【窄接口】建卡 UID 观察窗（C/S 化 UID 下发辅助）。
    /// 从 IIntentRouter 拆出，避免把"实现细节"暴露在主路由契约上：
    /// 仅当路由实现同时需要收集"本次意图新建实例 UID"时才实现本接口，
    /// IntentHub 通过类型判断（is IUIDWatch）按需启用，不污染主路由抽象。
    /// </summary>
    public interface IUIDWatch
    {
        /// <summary>标记观察窗开始：其后第一次建卡产生的 UID 可被 ConsumeCreatedUid 取出。</summary>
        void MarkCreateWatch();

        /// <summary>取出观察窗内新建实例 UID（仅一次），无则返回 null。</summary>
        string ConsumeCreatedUid();
    }
}
