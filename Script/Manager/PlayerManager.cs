using Godot;
using Script.Game.Entities;
using Script.Data.Cards;
using Script.Enums;
using System;
using System.Collections.Generic;

public partial class PlayerManager : Node
{
    // ============================================================
    // 玩家数据类（仅存储玩家属性，卡牌列表由 CardManager 统一管理）
    // ============================================================
    public class PlayerData
    {
        public int PlayerId;
        public string Name;
        public bool IsFirstPlayer = false;
        public int DeployCovertCount = 1;
        public int EstablishAssetCount = 1;
        public int FirstPrivilegeCount = 1;
    }

    /// <summary>
    /// 胜利规则（**2026-10-27 按规则书 15.6 重写**）：
    ///  (1) 总分达标胜 —— 某玩家实时总分 ≥ **该玩家**的获胜阈值（基准 `VICTORY_SCORE_THRESHOLD`＝8，
    ///      可被卡文「你获胜所需的分数减少 N」逐玩家下调，见 `GetVictoryThreshold`）且**高于对手**；
    ///      双方同时达标 ⇒ 分数高者胜；**同分 ⇒ 继续游戏**（不是平局、不是先手胜），
    ///      直到任一方再得分（分数区变动 → `CheckGameOver`）立刻判出胜者。
    ///  (2) 抓牌失败负 —— 某玩家**需要抓牌而牌库为空**（含"要抓 3 张只有 2 张"的部分失败）⇒ 该玩家立即负。
    ///      判定收口＝`NoteDrawFailure`（抓牌时登记）/ `ResolveDrawFailures`（批次结束结算）。
    ///      双方**同时**抓牌失败 ⇒ 分数高者胜；分数仍相同 ⇒ **平局**（`TriggerGameOver(0)`）。
    ///  (3) 投降负 —— `Concede`。
    /// 阈值设为常量，便于规则调整。
    /// </summary>
    public const int VICTORY_SCORE_THRESHOLD = 8;

    // ============================================================
    // 【DQ012 武陵源·2026-11】**逐玩家**的胜利分数阈值修正
    // ============================================================
    /// <summary>
    /// 卡文「本局游戏中，你获胜所需的分数减少 2」（DQ012 武陵源的赢取触发）落点。
    /// 存**修正量**（负数＝门槛更低），不是最终阈值——最终阈值见 <see cref="GetVictoryThreshold"/>。
    ///
    /// 为什么不写成"改 <see cref="VICTORY_SCORE_THRESHOLD"/> 常量"或"给 PlayerData 加字段"：
    ///  · 常量是全玩家共享的，一改就**双方同时**降门槛，与本卡"**你**获胜所需"不符；
    ///  · `PlayerData` 每次 <see cref="Reset"/> 都重建，临时状态放这里更贴近"本局游戏中"的语义，
    ///    且 `Reset()` 会一并清空（新一局从 8 开始）。
    /// </summary>
    private readonly System.Collections.Generic.Dictionary<int, int> _victoryThresholdDelta
        = new System.Collections.Generic.Dictionary<int, int>();

    /// <summary>
    /// 【DQ012】给某玩家累加"获胜所需分数"的修正量（`delta` 为负＝门槛降低）。
    /// 同一条效果重复结算会**累加**（卡文没有写"每个地区只一次"，按累计处理）；
    /// 最终阈值下限为 1（不出现"0 分即胜"）。
    /// </summary>
    public void AddVictoryThresholdDelta(int playerId, int delta)
    {
        if (playerId <= 0 || delta == 0) return;
        int cur = _victoryThresholdDelta.TryGetValue(playerId, out var v) ? v : 0;
        _victoryThresholdDelta[playerId] = cur + delta;
        GD.Print($"[PlayerManager] 玩家{playerId} 获胜所需分数修正 {cur}{delta:+0;-0} " +
                 $"⇒ 阈值 {GetVictoryThreshold(playerId)}（基准 {VICTORY_SCORE_THRESHOLD}）");
    }

    /// <summary>【DQ012】某玩家**获胜所需分数**（基准 8 ± 修正，下限 1）。</summary>
    public int GetVictoryThreshold(int playerId)
    {
        int d = _victoryThresholdDelta.TryGetValue(playerId, out var v) ? v : 0;
        int t = VICTORY_SCORE_THRESHOLD + d;
        return t < 1 ? 1 : t;
    }

    // ============================================================
    // 游戏结束状态与事件（2026-08-07 落地）
    // 胜利/失败判定唯一收口于 PlayerManager；UI 仅订阅 OnGameOver 展示，不写规则。
    // 触发胜利瞬间（分数达阈值/对方牌库耗尽/投降）立即结算：丢弃未结算堆叠效果、广播事件。
    // ============================================================
    private bool _isGameOver = false;
    /// <summary>游戏是否已结束（幂等保护，避免重复结算）</summary>
    public bool IsGameOver => _isGameOver;
    /// <summary>游戏结束事件，参数为获胜玩家 ID（1 或 2）；UI 订阅以弹胜负 LABEL 并切回主界面</summary>
    public event Action<int> OnGameOver;

    // ============================================================
    // 玩家数据
    // ============================================================
    public PlayerData Player1 { get; private set; }
    public PlayerData Player2 { get; private set; }

    /// <summary>
    /// 初始化玩家数据。抽成独立方法以便构造函数与 _Ready 复用：
    /// 测试中直接 new PlayerManager() 不经 Godot 场景树（_Ready 不触发），
    /// 故构造函数中预建 Player1/Player2，避免 StartGame→SetFirstPlayer 访问到 null。
    /// _Ready 中再调一次保持幂等（场景树晚绑定覆盖）。
    ///
    /// 【2026-10-30·用户口径】默认显示名＝**红方/蓝方**（`PlayerSide` 唯一真源），
    /// 不再写死"玩家1/玩家2"：目标玩家选择窗（`Kind.SelectPlayer` 的 `OptionLabels`）、
    /// 区域标签、遏制确认条等一切读 `PlayerData.Name` 的地方随之统一（实测缺陷：
    /// JC114 选目标玩家时按钮写着"玩家1/玩家2"，与回合栏的红/蓝方口径不一致）。
    /// </summary>
    private void InitPlayers()
    {
        Player1 = new PlayerData { PlayerId = 1, Name = Script.UI.PlayerSide.Red };
        Player2 = new PlayerData { PlayerId = 2, Name = Script.UI.PlayerSide.Blue };
    }

    public PlayerManager()
    {
        InitPlayers();
    }

    public override void _Ready()
    {
        InitPlayers();
        GD.Print("✅ PlayerManager 初始化完成");
    }

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 调用：复位游戏结束标记并重建玩家数据（计数/先手复位为默认）。
    /// 先手归属由后续对局流程（掷先手/首回合）重新决定。
    /// </summary>
    public void Reset()
    {
        _isGameOver = false;
        _drawBatchDepth = 0;
        _pendingDrawFailures.Clear();
        TerminalDrawFailures = null;
        Player1 = new PlayerData { PlayerId = 1, Name = Script.UI.PlayerSide.Red };
        Player2 = new PlayerData { PlayerId = 2, Name = Script.UI.PlayerSide.Blue };
        // 【DQ012】"本局游戏中"⇒ 新一局必须回到基准阈值（8），否则上一局的降低会漏进下一局。
        _victoryThresholdDelta.Clear();
        GD.Print("[PlayerManager] Reset: 玩家数据已重建, _isGameOver=false");
    }

    public PlayerData GetPlayer(int id) => id == 1 ? Player1 : Player2;
    public PlayerData GetCurrentPlayer() => Player1; // 本地玩家（玩家1）

    // ============================================================
    // 分数累计（核心需求 2.2 / 6.6）：分数区内所有卡（含角色/附属/赢取地区实例）的 Score 相加
    // 彻底方案B：地区卡实例赢取时 MoveToScore 进 ScoreZone，总分由 GetScoreTotal 实时计算，
    // 不再依赖独立的 WonAreaScore 字段。
    // ============================================================
    /// <summary>实时计算某玩家总分 = 分数区所有卡（角色/附属/地区实例）的 Score 之和。
    /// 地区卡实例通过 Template.Score 取分（BaseCardData 基类属性，玩家卡与地区卡通用）。</summary>
    public int GetScoreTotal(int playerId)
    {
        if (_zoneManager == null) return 0;
        int total = 0;
        foreach (var card in _zoneManager.GetZoneCards(CardZone.ScoreZone, playerId))
        {
            if (card?.Template != null)
                total += card.ScoreGainPrevented ? Math.Min(0, card.Template.Score) : card.Template.Score;
            // 【毁灭·2026-11-08 用户口径】"每个毁灭标志 -1 分"。
            // 毁灭标志存放在**地区卡实例**上（赢取时跟着卡一起进计分区），故这里按张扫：
            // 计分区里每有 1 个毁灭标志就扣 1 分。可以为负——本作分数不设下限，
            // 胜负判定读的也是这个净值（`CheckGameOver` 直接用 `GetScoreTotal`）。
            if (card?.Counters != null
                && card.Counters.TryGetValue(AreaManager.DestroyMarkName, out var marks) && marks > 0)
                total -= marks;
        }
        return total;
    }

    /// <summary>
    /// 【毁灭·2026-11-08】某玩家计分区里的毁灭标志总数（WM032「或你的计分区有毁灭标志」的取数口）。
    /// </summary>
    public int GetScoreZoneDestroyMarks(int playerId)
    {
        if (_zoneManager == null) return 0;
        int n = 0;
        foreach (var card in _zoneManager.GetZoneCards(CardZone.ScoreZone, playerId))
            if (card?.Counters != null
                && card.Counters.TryGetValue(AreaManager.DestroyMarkName, out var m) && m > 0) n += m;
        return n;
    }

    // ============================================================
    // 基础行动次数（派遣暗藏 / 建立资产）：每回合各 1 次
    // 仅"成功完成行动"才扣减；切换蒙版等纯 UI 行为不扣减；次数为 0 禁止触发
    // ============================================================
    /// <summary>查询某玩家是否还有该基础行动的剩余次数（>0 才可点击对应按钮）</summary>
    public bool HasDeployCovertCharge(int playerId) => GetPlayer(playerId).DeployCovertCount > 0;
    public bool HasEstablishAssetCharge(int playerId) => GetPlayer(playerId).EstablishAssetCount > 0;

    /// <summary>【2026-11-05】剩余次数计数视图（快照下发用；语义同 `HasXxxCharge`）。</summary>
    public int GetDeployCovertCount(int playerId) => GetPlayer(playerId)?.DeployCovertCount ?? 0;
    public int GetEstablishAssetCount(int playerId) => GetPlayer(playerId)?.EstablishAssetCount ?? 0;

    /// <summary>成功完成派遣暗藏后扣减 1 次（返回是否扣减成功）</summary>
    public bool ConsumeDeployCovert(int playerId)
    {
        var p = GetPlayer(playerId);
        if (p.DeployCovertCount <= 0) return false;
        p.DeployCovertCount--;
        GD.Print($"⚑ 玩家{playerId} 派遣暗藏次数 -1，剩余 {p.DeployCovertCount}");
        return true;
    }

    /// <summary>成功完成建立资产后扣减 1 次（返回是否扣减成功）</summary>
    public bool ConsumeEstablishAsset(int playerId)
    {
        var p = GetPlayer(playerId);
        if (p.EstablishAssetCount <= 0) return false;
        p.EstablishAssetCount--;
        GD.Print($"⚑ 玩家{playerId} 建立资产次数 -1，剩余 {p.EstablishAssetCount}");
        return true;
    }

    /// <summary>回合开始重置：恢复基础行动次数 与 破平特权次数 为 1</summary>
    public void ResetActionCharges(int playerId)
    {
        var p = GetPlayer(playerId);
        p.DeployCovertCount = 1;
        p.EstablishAssetCount = 1;
        p.FirstPrivilegeCount = 1;   // 破平特权次数恢复（与派遣暗藏/建立资产一致）
        GD.Print($"🔄 玩家{playerId} 基础行动次数已重置（派遣暗藏/建立资产/先手破平 各 1）");
    }

    // ============================================================
    // 先手破平特权（2026-08-05 落地，MVC：纯逻辑层，不触 UI）
    // 规则：仅先手玩家可用；触发需同时满足「有可用费用」与「破平次数>0」；
    //       确认破平消耗 1 费用（横置 1 张未横置资产）+ 1 次破平次数。
    // ============================================================
    /// <summary>先手玩家当前是否可发起破平：有可用费用 且 破平次数>0。</summary>
    public bool CanTieBreak(int playerId)
    {
        var p = GetPlayer(playerId);
        if (p == null || p.FirstPrivilegeCount <= 0) return false;
        return GetAvailableMana(playerId) > 0;
    }

    /// <summary>消耗一次破平特权：横置 1 张未横置资产（费用）+ 破平次数-1。前置应已判 CanTieBreak。</summary>
    public void ConsumeTieBreak(int playerId)
    {
        var p = GetPlayer(playerId);
        if (p == null) return;
        // 消耗 1 费用（横置 1 张未横置资产），不足则跳过横置但不报错（理论上 CanTieBreak 已保证）
        if (GetAvailableMana(playerId) > 0) SpendMana(playerId, 1);
        p.FirstPrivilegeCount--;
        GD.Print($"⚡ 玩家{playerId} 使用先手破平特权：消耗 1 费用 + 1 次数，剩余破平次数 {p.FirstPrivilegeCount}");
    }

    // ============================================================
    // 区域依赖（忠诚/费用都来自资产区，需要 ZoneManager）
    // ============================================================
    private ZoneManager _zoneManager;
    public void SetZoneManager(ZoneManager zoneManager) => _zoneManager = zoneManager;
    internal bool IsRegisteredCoreCharacter(CardInstance card) => _zoneManager?.GetCoreAreaOwner(card) > 0;

    internal int CountCouncilMarks(int playerId, string mark)
        => Script.Manager.CouncilMarks.CountFor(_zoneManager, playerId, mark);

    private StackManager _stackManager;

    // ============================================================
    // 忠诚系统（6.1）：资产区每张卡按其颜色/领域提供忠诚值
    // ============================================================
    public Dictionary<CardColor, int> GetColorLoyalty(int playerId)
    {
        var result = new Dictionary<CardColor, int>();
        if (_zoneManager == null) return result;
        foreach (var card in _zoneManager.GetZoneCards(CardZone.AssetZone, playerId))
        {
            var t = card.PlayerTemplate;
            if (t == null) continue;
            foreach (var c in t.Colors)
            {
                int cur = result.TryGetValue(c, out int v) ? v : 0;
                result[c] = cur + 1;
            }
        }
        return result;
    }

    public Dictionary<MagicDomain, int> GetDomainLoyalty(int playerId)
    {
        var result = new Dictionary<MagicDomain, int>();
        if (_zoneManager == null) return result;
        foreach (var card in _zoneManager.GetZoneCards(CardZone.AssetZone, playerId))
        {
            var t = card.PlayerTemplate;
            if (t == null) continue;
            foreach (var d in t.MagicDomains)
            {
                int cur = result.TryGetValue(d, out int v) ? v : 0;
                result[d] = cur + 1;
            }
        }
        return result;
    }

    /// <summary>
    /// 【CQ029·2026-11-21】效果引擎引用——忠诚替代许可（`EffectData.LoyaltySubstitution`）的**唯一查询入口**。
    /// 由 `GameInitializer` 在 `SetZoneManager` 之后注入（与 `TurnManager.EffectEngineRef` 同款装配顺序）。
    ///
    /// 为什么不自己遍历场上卡：`EffectEngine.ActiveDeclarations()` 已经收口了"持续效果是否在生效区、
    /// 前提是否满足、来源是否暗藏/被打断"这一整套判据；在这里再写一份必然漂移。
    /// 未注入（单测/旧路径）⇒ 按"没有替代"处理，行为与改造前逐字一致。
    /// </summary>
    public Script.Manager.EffectEngine EffectEngineRef { get; set; }

    public bool HasCoreLoyalty(int playerId)
        => _zoneManager?.HasCoreArea(playerId) == true;

    /// <summary>
    /// 检查玩家是否满足某张卡的忠诚需求（颜色+领域均≥需求，允许冗余）。
    ///
    /// 【CQ029·2026-11-21】新增**忠诚替代**：精确匹配不满足时，再问一遍"当前生效的替代许可"
    /// （`EffectEngine.GetLoyaltySubstitutions`）；由 `PlayerCardData.ValidateLoyalty` 按 1:1 点数替代判定。
    /// 精确匹配是**快路径且优先**——满足时根本不查替代，旧卡行为零变化。
    /// </summary>
    /// <param name="channel">付费通道：`打出`（`PlayCard` / 免费打出）/ `现身`（`RevealCovert` 付费翻面）。</param>
    public bool CanPayLoyalty(int playerId, PlayerCardData card, string channel = "打出")
    {
        return CanPayLoyaltyCore(playerId, card, channel, null);
    }

    // Owned by a single viewer's synchronous legality pass. Never retained by a manager.
    internal sealed class LoyaltyAssets
    {
        internal Dictionary<CardColor, int> Colors;
        internal Dictionary<MagicDomain, int> Domains;
        internal HashSet<CardColor> Ignored;
        internal List<Script.Data.Effects.LoyaltySubstitutionSpec> Substitutions;
    }

    internal bool CanPayLoyaltyCore(int playerId, PlayerCardData card, string channel, LoyaltyAssets assets)
    {
        if (card == null) return true;
        if (card.RequiresCoreLoyalty && !HasCoreLoyalty(playerId)) return false;
        if (card.ColorLoyaltyRequirements.Count == 0 && card.DomainLoyaltyRequirements.Count == 0) return true;
        var colors = assets == null ? GetColorLoyalty(playerId) : (assets.Colors ??= GetColorLoyalty(playerId));
        var domains = assets == null ? GetDomainLoyalty(playerId) : (assets.Domains ??= GetDomainLoyalty(playerId));
        if (card.ValidateLoyalty(colors, domains)) return true;

        // 【MSWM04②·2026-12-01】秘社持续"忽略某颜色忠诚需求"（梦魇主母：忽略所有【紫】忠诚需求）。
        // 顺序：精确匹配 → **忽略颜色重判** → 替代。忽略插在替代之前：需求按不存在处理，
        // 就不该再消耗替代池（替代是"补缺口"，本条是"需求不存在"，两者语义不同）。
        // 查询入口＝`EffectEngine.GetIgnoredLoyaltyColors`（未注入/无秘社持续 ⇒ 空 ⇒ 本段零影响）。
        var ignoredColors = assets == null ? EffectEngineRef?.GetIgnoredLoyaltyColors(playerId)
            : (assets.Ignored ??= EffectEngineRef?.GetIgnoredLoyaltyColors(playerId));
        if (ignoredColors != null && ignoredColors.Count > 0
            && card.ValidateLoyaltyIgnoringColors(colors, domains, ignoredColors)) return true;

        var substitutions = assets == null ? EffectEngineRef?.GetLoyaltySubstitutions(playerId)
            : (assets.Substitutions ??= EffectEngineRef?.GetLoyaltySubstitutions(playerId));
        if (substitutions == null || substitutions.Count == 0) return false;

        bool ok = card.ValidateLoyalty(colors, domains, substitutions, channel);
        GD.Print($"[PlayerManager] 忠诚替代判定：玩家{playerId} 打出/现身「{card.CardName}」"
            + $"（通道={channel}）→ {(ok ? "满足" : "不满足")}");
        return ok;
    }

    // ============================================================
    // 费用系统（6.2）：横置资产区卡牌产生无色费用，每张 1 点
    // 忠诚值不因资产横置而减少（统计时不区分横置状态）
    // ============================================================
    /// <summary>可用无色费用 = 未横置的资产卡数量 + **临时费用**（K19：JC115「你获得1」）</summary>
    public int GetAvailableMana(int playerId)
    {
        if (_zoneManager == null) return GetTemporaryMana(playerId);
        int count = GetTemporaryMana(playerId);
        foreach (var card in _zoneManager.GetZoneCards(CardZone.AssetZone, playerId))
            if (!card.IsTapped) count++;
        return count;
    }

    // ============================================================
    // 【P3·K19】临时费用池（JC115 备用资金「快速行动，横置：你获得1」）
    // 口径（用户 2026-09，§7.4b A26）：本作**没有"有色费用"**，所有费用都是**无色费用**；
    // 临时费用在**任意步骤结束时清除**（六个步骤：先手/后手/预对抗/调查对抗/战斗对抗/势力对抗，
    // 实现上＝`TurnManager.EnterPhase` 每次阶段流转时清空——每个步骤的结束都恰好是一次流转）。
    // 支付顺序：**优先花费临时费用**，不足的部分再横置资产卡（用户 2026-09 确认）。
    // ============================================================
    private readonly Dictionary<int, int> _temporaryMana = new Dictionary<int, int>();

    /// <summary>该玩家当前剩余临时费用。</summary>
    public int GetTemporaryMana(int playerId)
        => _temporaryMana.TryGetValue(playerId, out int v) ? v : 0;

    /// <summary>获得 N 点临时费用（可叠加；步骤结束时清除）。</summary>
    public void GrantTemporaryMana(int playerId, int amount)
    {
        if (playerId <= 0 || amount <= 0) return;
        _temporaryMana[playerId] = GetTemporaryMana(playerId) + amount;
        GD.Print($"⚡ [PlayerManager] 玩家{playerId} 获得 {amount} 点临时费用（当前 {_temporaryMana[playerId]}）");
    }

    /// <summary>清除某玩家的临时费用（步骤结束／重置时）。</summary>
    public void ClearTemporaryMana(int playerId)
    {
        if (_temporaryMana.TryGetValue(playerId, out int v) && v > 0)
            GD.Print($"⚡ [PlayerManager] 玩家{playerId} 步骤结束 → 清除临时费用 {v} 点");
        _temporaryMana.Remove(playerId);
    }

    /// <summary>清除双方的临时费用（`TurnManager.EnterPhase` 每次阶段流转时调用）。</summary>
    public void ClearAllTemporaryMana()
    {
        ClearTemporaryMana(1);
        ClearTemporaryMana(2);
    }

    /// <summary>支付费用：**先花临时费用**，不足部分横置 playerId 的未横置资产卡；不足返回 false</summary>
    public bool SpendMana(int playerId, int amount)
    {
        if (amount <= 0) return true;
        if (GetAvailableMana(playerId) < amount)
        {
            GD.Print($"❌ [PlayerManager] 可用费用不足，无法支付 {amount}（当前 {GetAvailableMana(playerId)}）");
            return false;
        }
        int remaining = amount;
        // ① 优先花费临时费用（K19，用户 2026-09 口径）
        int temp = GetTemporaryMana(playerId);
        if (temp > 0)
        {
            int used = System.Math.Min(temp, remaining);
            _temporaryMana[playerId] = temp - used;
            remaining -= used;
            GD.Print($"⚡ 玩家{playerId} 支付：先花临时费用 {used} 点（剩余临时费用 {_temporaryMana[playerId]}）");
        }
        // ② 不足部分横置资产卡
        var tappedNames = new List<string>();
        if (remaining > 0 && _zoneManager != null)
        {
            foreach (var card in _zoneManager.GetZoneCards(CardZone.AssetZone, playerId))
            {
                if (remaining <= 0) break;
                if (!card.IsTapped)
                {
                    card.SetTapped(true);   // 实例层面完成横置（SetTapped 发 TappedChanged）
                    tappedNames.Add(card.PlayerTemplate?.CardName ?? card.UID);
                    remaining--;
                }
            }
        }
        GD.Print($"⚡ 玩家{playerId} 支付 {amount} 费用：横置资产卡 [{string.Join(", ", tappedNames)}]，实例 IsTapped 已置 true");
        return true;
    }

    // ============================================================
    // 【2026-10-30 用户口径·双击横置取费】
    // 玩家**有行动权**时可双击「资产 HOVER 面板 / 附属 HOVER 面板」里的卡 → 横置该卡、直接获得临时费用。
    //  · 每横置一张卡 = 1 点费用（资产规则 3.3）；附属 JC115 一类"横置：你获得N"按卡文数量产费；
    //  · 费用立即到账，行动权由 TurnManager 在取费完成后分配；
    //  · 与 `SpendMana`（支付瞬间才横置）的区别：这是"先把费用攒进池"，可跨多个动作使用，步骤结束清空。
    // ============================================================
    /// <summary>把一张**未横置**且由 playerId 控制的卡横置，并把 amount 点费用加入临时费用池。</summary>
    public bool TapCardForTemporaryMana(int playerId, CardInstance card, int amount)
    {
        if (card == null || amount <= 0) return false;
        if (card.ControllerId != playerId) return false;   // 只能横置自己控制的卡
        if (card.IsTapped) return false;                   // 已横置的卡不产生费用
        card.SetTapped(true);                              // SetTapped 发 TappedChanged，统一横置事件链
        GrantTemporaryMana(playerId, amount);
        GD.Print($"⚡ [PlayerManager] 玩家{playerId} 横置 {card.PlayerTemplate?.CardName ?? card.UID} → " +
                 $"临时费用 +{amount}（现有 {GetTemporaryMana(playerId)}）");
        return true;
    }

    /// <summary>重置步骤：解除所有资产卡横置（费用在回合开始恢复）</summary>
    public void UntapAssets(int playerId)
    {
        if (_zoneManager == null) return;
        foreach (var card in _zoneManager.GetZoneCards(CardZone.AssetZone, playerId))
            card.SetTapped(false);   // SetTapped 发 TappedChanged，统一横置/重置事件链
    }

    // ============================================================
    // 先手标志
    // ============================================================
    public void SetFirstPlayer(int playerId)
    {
        Player1.IsFirstPlayer = (playerId == 1);
        Player2.IsFirstPlayer = (playerId == 2);
        // playerId<=0：先手**未产生**（第0回合调度期间）→ 双方均无先手标志，日志同步避免"玩家0"误导
        GD.Print(playerId > 0 ? $"🏁 先手玩家设置为玩家{playerId}" : "🏁 先手玩家：未产生（第0回合调度中）");
    }

    public bool IsFirstPlayer(int playerId)
    {
        var player = GetPlayer(playerId);
        return player?.IsFirstPlayer ?? false;
    }

    // ============================================================
    // 胜利规则判定（2026-10-27 按规则书 15.6 重写）
    // ============================================================
    /// <summary>判断某玩家牌库（Deck）是否已空（无牌可抓）。仅作查询/展示用——
    /// 【2026-10-27】胜负判定**不再**读它：规则是"**需要抓牌而无法抓**"才判负，不是"牌库空即判负"。</summary>
    public bool IsDeckEmpty(int playerId)
        => _zoneManager != null && _zoneManager.GetZoneCards(CardZone.Deck, playerId).Count == 0;

    /// <summary>
    /// 判定当前是否满足游戏结束条件，返回获胜玩家 ID（1 或 2）；**0 = 没有胜者**（未满足 / 同分继续）。
    ///
    /// 规则（15.5 / 15.6 / 1.2）：
    ///  · 某玩家总分 **≥ 8 且高于对手** ⇒ 该玩家立即获胜；
    ///  · 双方同时达标且**不同分** ⇒ 总分更高者立即获胜；
    ///  · 双方同时达标且**同分** ⇒ **继续游戏**（不是平局、不是先手胜），直到按规则能分出胜负为止。
    ///    继续游戏后任一方再得分 ⇒ 分数区变动会再次调用本方法 ⇒ 立刻判出胜者。
    ///
    /// 【2026-10-27 与旧实现的三处差异】
    ///  ① 删掉"同分 → 先手胜"那个私有出口（旧实现为"双方同分即判先手赢"）：规则要求继续游戏；
    ///    "结束不了"的担忧已由 ②（抓牌失败判负）兜住——对局总能通过"谁抓不到牌"收场。
    ///  ② 删掉"任一方牌库空即判该方负"分支：牌库空只是**允许**判负的条件，真正的判负时点是
    ///    "**需要抓牌却抓不到**"（`NoteDrawFailure` → `ResolveDrawFailures`，唯一收口在抓牌动作里）。
    ///  ③ 平局是**结果**而不是"无胜者"：双方同时抓牌失败且同分时 `TriggerGameOver(0)`（见 `ResolveDrawFailures`）。
    ///
    /// 计分时点（15.5）：赢取动作执行完毕（原子结束后）立即计入总分；分数区任何变动都触发本检查
    /// （唯一调用点 `TurnManager.OnCardMovedForVictoryCheck`，卡进/离开分数区都会调用）。
    /// </summary>
    public int CheckGameOver()
    {
        for (int playerId = 1; playerId <= 2; playerId++)
        {
            var council = _zoneManager?.GetZoneCards(CardZone.CouncilZone, playerId).Find(c => c.CouncilTemplate != null)?.CouncilTemplate;
            if (council?.DestroyMarksToWin > 0 && GetScoreZoneDestroyMarks(playerId) >= council.DestroyMarksToWin)
            {
                TriggerGameOver(playerId);
                return playerId;
            }
        }
        int s1 = GetScoreTotal(1);
        int s2 = GetScoreTotal(2);
        // 【DQ012】门槛**逐玩家**取（诚实反映"你获胜所需的分数减少 N"这类卡文），基准仍是 8。
        int t1 = GetVictoryThreshold(1);
        int t2 = GetVictoryThreshold(2);
        bool win1 = s1 >= t1;
        bool win2 = s2 >= t2;

        // 双方同时达标：先比分数；同分则按规则**继续游戏**（15.6「双方同时达标且同分 ⇒ 继续游戏」）
        if (win1 && win2)
        {
            if (s1 > s2) { GD.Print($"🏁 [胜利] 双方达标，玩家1 总分更高 {s1}>{s2} → 玩家1 获胜"); TriggerGameOver(1); return 1; }
            if (s2 > s1) { GD.Print($"🏁 [胜利] 双方达标，玩家2 总分更高 {s2}>{s1} → 玩家2 获胜"); TriggerGameOver(2); return 2; }
            GD.Print($"⚖️ [胜利] 双方均达标且总分相等 {s1}={s2} → **继续游戏**（不判胜；任一方再得分即立刻判胜）");
            return 0;
        }

        if (win1) { GD.Print($"🏁 [胜利] 玩家1 总分达标 {s1}≥{t1} → 玩家1 获胜"); TriggerGameOver(1); return 1; }
        if (win2) { GD.Print($"🏁 [胜利] 玩家2 总分达标 {s2}≥{t2} → 玩家2 获胜"); TriggerGameOver(2); return 2; }
        return 0;
    }

    // ============================================================
    // 【2026-10-27·规则 15.6】**抓牌失败判负**（唯一收口）
    // ============================================================
    /// <summary>
    /// 本次"抓牌批次"内抓牌失败的玩家（1/2）。批次的意义＝把"双方同时需要抓牌"看成一个判定单元：
    /// 抓牌步骤（双方各抓 1 张）、"每位玩家各抓 N 张"类效果都必须在**同一批次**里记完失败，
    /// 才能按规则比分数（见 `ResolveDrawFailures`）。
    /// </summary>
    private readonly HashSet<int> _pendingDrawFailures = new HashSet<int>();

    /// <summary>批次嵌套深度（0 ＝不在批次内）。</summary>
    private int _drawBatchDepth;

    /// <summary>由抓牌失败判定终局时，保存该批次的失败席位。其余胜负原因没有此记录。</summary>
    internal (bool Seat1, bool Seat2)? TerminalDrawFailures { get; private set; }

    /// <summary>进入一个"抓牌批次"：批次内各次抓牌的失败只记录，不立刻判负。</summary>
    public void BeginDrawBatch() => _drawBatchDepth++;

    /// <summary>结束一个"抓牌批次"：最外层结束时统一判定（见 `ResolveDrawFailures`）。</summary>
    public void EndDrawBatch()
    {
        if (_drawBatchDepth > 0) _drawBatchDepth--;
        if (_drawBatchDepth == 0) ResolveDrawFailures();
    }

    /// <summary>
    /// 【抓牌失败的登记点】某玩家"需要抓牌但牌库已空"。
    /// `TurnManager.DrawCardsForPlayer` / `DrawFromBottomForPlayer` 在循环里取不到牌时调用本方法——
    /// **部分抓牌失败也算失败**（牌库只剩 2 张却要抓 3 张：拿到 2 张、第 3 张抓不到 ⇒ 该玩家负）。
    /// 不在批次内 ⇒ 立即判定；在批次内 ⇒ 累积到 `EndDrawBatch` 统一判定（双方同时失败要比分数）。
    /// </summary>
    public void NoteDrawFailure(int playerId)
    {
        if (playerId != 1 && playerId != 2) return;
        if (_isGameOver) return;
        _pendingDrawFailures.Add(playerId);
        GD.Print($"📕 [抓牌失败] 玩家{playerId} 需要抓牌但牌库已空（待批次结束判定）");
        if (_drawBatchDepth == 0) ResolveDrawFailures();
    }

    /// <summary>
    /// 结算已登记的抓牌失败：
    ///  · **只有一方**失败 ⇒ 该玩家**立即失败**（对手获胜）——规则 15.6「看'谁无法抓牌'，
    ///    即使抽牌由对手效果引起」；
    ///  · **双方同时**失败 ⇒ 按总分比：**分数高者获胜**；分数依然相同 ⇒ **平局**（`TriggerGameOver(0)`）。
    /// </summary>
    public void ResolveDrawFailures()
    {
        if (_pendingDrawFailures.Count == 0) return;
        bool f1 = _pendingDrawFailures.Contains(1);
        bool f2 = _pendingDrawFailures.Contains(2);
        _pendingDrawFailures.Clear();
        if (_isGameOver) return;

        // 【15.6·分数优先】"同时满足分数胜利与抓牌失败"时按分数判：
        // 抓牌失败不覆盖已经成立的总分胜（如某人 8 分领先时把牌库抓空，仍是总分胜者）。
        if (CheckGameOver() != 0) return;

        TerminalDrawFailures = (f1, f2);
        if (f1 && f2)
        {
            int s1 = GetScoreTotal(1);
            int s2 = GetScoreTotal(2);
            if (s1 > s2) { GD.Print($"🏁 [胜利] 双方同时无法抓牌，玩家1 分数更高 {s1}>{s2} → 玩家1 获胜"); TriggerGameOver(1); return; }
            if (s2 > s1) { GD.Print($"🏁 [胜利] 双方同时无法抓牌，玩家2 分数更高 {s2}>{s1} → 玩家2 获胜"); TriggerGameOver(2); return; }
            GD.Print($"🏁 [胜利] 双方同时无法抓牌且总分相等 {s1}={s2} → **平局**");
            TriggerGameOver(0);
            return;
        }

        int loser = f1 ? 1 : 2;
        GD.Print($"🏁 [胜利] 玩家{loser} 需要抓牌但牌库已空 → 玩家{(loser == 1 ? 2 : 1)} 获胜");
        TriggerGameOver(loser == 1 ? 2 : 1);
    }

    /// <summary>
    /// 触发游戏结束并广播胜利事件（不经由堆叠，立即结算）。
    /// 幂等：已结束时直接 return，避免重复结算。
    /// `winnerId`：1／2 ＝ 该玩家获胜；**0 ＝ 平局**（双方同时抓牌失败且同分，见 `ResolveDrawFailures`）。
    /// 行为：丢弃未结算堆叠效果（StackManager.ClearAll），置 _isGameOver，Invoke OnGameOver(winnerId)。
    /// </summary>
    public void TriggerGameOver(int winnerId)
    {
        if (_isGameOver)
        {
            GD.Print($"⚠️ [胜利] 游戏已结束，忽略重复 TriggerGameOver({winnerId})");
            return;
        }
        _isGameOver = true;
        // 丢弃未结算堆叠效果（分数达标/牌库耗尽/投降/平局均不经过堆叠即时结算）
        if (_stackManager != null) _stackManager.ClearAll();
        GD.Print(winnerId == 1 || winnerId == 2
            ? $"🏁 [胜利] 游戏结束，获胜玩家 = 玩家{winnerId}（未结算堆叠效果已丢弃）"
            : $"🏁 [胜利] 游戏结束，**平局**（未结算堆叠效果已丢弃）");
        OnGameOver?.Invoke(winnerId);
    }

    /// <summary>玩家投降：直接判该玩家失败（对手获胜）。仅 UI 投降按钮调用。</summary>
    public void Concede(int loserId)
    {
        if (_isGameOver) return;
        int winner = loserId == 1 ? 2 : 1;
        GD.Print($"🏳️ [胜利] 玩家{loserId} 投降 → 玩家{winner} 获胜");
        TriggerGameOver(winner);
    }

    /// <summary>注入 StackManager 引用，供 TriggerGameOver 丢弃未结算效果（避免硬依赖构造顺序）</summary>
    public void SetStackManager(StackManager stackManager) => _stackManager = stackManager;

    // ============================================================
    // C/S 化·第二批：客户端投影恢复（仅联网重连/投影重建调用，对单机零影响）
    // AvailableMana 为派生值（由 ZoneManager 资产区实时计算），客户端重建资产区后自动正确，无需写回；
    // 这里只恢复无法派生的状态：先手标志、游戏是否结束、基础行动次数。
    // ============================================================
    /// <summary>从服务端玩家快照恢复客户端投影的玩家运行时状态（不触发 OnGameOver 事件，纯数据覆盖）。
    /// 注意：先手标志不在此恢复——它由 TurnManager.FirstPlayerId 派生，launcher 会在恢复 TurnManager 后
    /// 调用 SetFirstPlayer(firstPlayerId) 统一设置，避免此处读取不可靠的快照字段。</summary>
    public void ApplySnapshot(System.Collections.Generic.List<Script.Net.PlayerSnapshot> players)
    {
        if (players == null || players.Count == 0) return;
        _projectedDeployCovertBlocked.Clear();
        // 【2026-11-05】基础行动次数同样"全量赋值"：每份快照都带双方条目，
        // 先清空再按快照写回，避免上一份/上一局的旧次数漏到本份（与 DeployCovertBlocked 同处理）。
        _projectedBasicActionCharges.Clear();
        // 【2026-10-19 修复·跨局残留】结束标志必须**按快照权威赋值**，不能只置 true：
        // 服务端每份快照都写双方条目（`TurnManager.ToSnapshot`：`IsGameOver = pm.IsGameOver` 是全局值），
        // 而联机客户端单进程复用同一个 PlayerManager（`ClientSession._match` 懒创建、只有 Dispose 才置空）。
        // 旧写法「if (p.IsGameOver) _isGameOver = true」只置不清 ⇒ 第一局结束后回房间再开第二局，
        // 该标志永远为 true，`TurnManager.CanPlayFromGraveyardNow` 恒以外「对局已结束」拒绝墓地行动，
        // 表现为 JC085 复生行尸在 hover 面板里双击毫无反应、连绿框都不亮。
        bool anyGameOver = false;
        foreach (var p in players)
        {
            if (p == null) continue;
            var data = GetPlayer(p.PlayerId);
            if (p.IsGameOver) anyGameOver = true;
            if (data == null) continue;
            // 【P1】全局封锁秘密派遣（JC068-B）：服务端权威态随快照投影到客户端，
            // 供客户端派遣门禁（DeployCovertEligibility）与服务端同解。
            if (p.DeployCovertBlocked) _projectedDeployCovertBlocked.Add(p.PlayerId);
            // 【2026-11-05】基础行动剩余次数（快照未携带时值为 -1 ⇒ 不写入，查询侧按"有次数"保守处理）
            if (p.DeployCovertCount >= 0 && p.EstablishAssetCount >= 0)
                _projectedBasicActionCharges[p.PlayerId] =
                    (Mathf.Max(p.DeployCovertCount, 0), Mathf.Max(p.EstablishAssetCount, 0));
            // 【2026-10-30】临时费用池随快照投影：客户端没有横置产费的服务端事件，
            // 只能靠快照拿到"步骤结束时清空/被支付掉"的权威值（否则费用池标签永远显示旧值）。
            // 0 时移除键，避免字典长期留下无效条目。
            if (p.TemporaryMana > 0) _temporaryMana[p.PlayerId] = p.TemporaryMana;
            else _temporaryMana.Remove(p.PlayerId);
        }
        _isGameOver = anyGameOver;   // 全量赋值：新一局的快照会把上一局的 true 清回 false
    }

    // ============================================================
    // 【P1】客户端投影的"全局封锁秘密派遣"态（JC068-B）
    // 服务端权威在 EffectEngine 的封锁表（持续效果注册表）；客户端无该引擎，只能读快照投影值。
    // 命名带 Projected 以免与服务端权威查询混淆。
    // ============================================================
    private readonly System.Collections.Generic.HashSet<int> _projectedDeployCovertBlocked
        = new System.Collections.Generic.HashSet<int>();

    /// <summary>该玩家（按快照投影）当前是否被封锁秘密派遣。快照未携带/未收到时为 false。</summary>
    public bool IsDeployCovertBlockedProjected(int playerId) => _projectedDeployCovertBlocked.Contains(playerId);

    // ============================================================
    // 【2026-11-05】基础行动剩余次数的客户端投影（建立资产 / 派遣暗藏）
    // ------------------------------------------------------------
    // 为什么必须投影：次数是**服务端步骤状态**（`ConsumeEstablishAsset` / `ConsumeDeployCovert` 只在服务端执行），
    // 客户端复现不出来。而"智能让过"要把两个基础行动算作可操作内容——若不知道次数，
    // 就只能一律算"还有次数"，于是行动步骤里手上有牌就永远不让过（功能失效）。
    // 命名带 Projected 以与服务端权威查询 `HasXxxCharge` 区分；**未收到投影 ⇒ 按"有次数"**（保守）。
    // ============================================================
    private readonly System.Collections.Generic.Dictionary<int, (int Covert, int Establish)> _projectedBasicActionCharges
        = new System.Collections.Generic.Dictionary<int, (int Covert, int Establish)>();

    /// <summary>【测试/初始化】直接写投影次数（不经过快照）。</summary>
    public void SetProjectedBasicActionCharges(int playerId, int deployCovertCount, int establishAssetCount)
        => _projectedBasicActionCharges[playerId] = (deployCovertCount, establishAssetCount);

    /// <summary>该玩家是否还有派遣暗藏次数（投影态）。未收到投影 ⇒ true（保守：不许跳过还没用完的次数）。</summary>
    public bool HasDeployCovertChargeProjected(int playerId)
        => !_projectedBasicActionCharges.TryGetValue(playerId, out var v) || v.Covert > 0;

    /// <summary>该玩家是否还有建立资产次数（投影态）。未收到投影 ⇒ true（同上）。</summary>
    public bool HasEstablishAssetChargeProjected(int playerId)
        => !_projectedBasicActionCharges.TryGetValue(playerId, out var v) || v.Establish > 0;
}

