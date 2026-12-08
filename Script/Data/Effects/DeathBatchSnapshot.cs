using System.Collections.Generic;
using Script.Game.Entities;

namespace Script.Data.Effects
{
    /// <summary>【SYS-01 补项·2026-11-24】批内一张卡"离场前"的监听资格事实（见 <see cref="DeathBatchSnapshot"/>）。</summary>
    public sealed class DeathBatchListenerFacts
    {
        public CardInstance Card;

        /// <summary>批次开始那一刻所在的区域（生效区判定的基准）。</summary>
        public Enums.CardZone Zone;

        /// <summary>批次开始那一刻所在的地区 UID（"本地区"类门禁的基准）。</summary>
        public string AreaUid;

        public int ControllerId;
        public bool IsTapped;
        public bool IsCovert;
        public IReadOnlyList<EffectData> GrantedDeathTriggers;
    }

    /// <summary>
    /// 【SYS-01 补项·2026-11-24】"一组同时死亡"的**离场前事实快照**。
    ///
    /// 为什么需要（缺陷）：一次群体伤害/群体消灭里死亡是**同时**发生的，但实现是逐张结算——
    /// 先结算的卡先离场（`ZoneManager` 摘区、`ResetToBaseState` 清运行期状态），
    /// 而死亡触发的收集按**实时**场上状态扫描监听者 ⇒ 稍后广播的死亡事件看不到已经离场的监听者
    /// （角色默认生效区＝争夺区，此刻它在墓地）⇒ **收集结果取决于冲刷顺序**，
    /// "另一个角色死亡时…"类监听在同批死亡时随机丢条。
    ///
    /// 契约（《卡文落地十问》§10.2 末段）：同批同时死亡使用**同一离场前状态**判定监听资格与事件条件；
    /// 同批也会死亡的来源**保有该批原本有效的监听资格**。
    ///
    /// 做法：`CardManager.BeginDeathBatch` 在最外层开批时抓一份全场事实，逐条死亡事件随
    /// `TriggerContext` 带下去，收集侧对**非事件主体**的候选卡优先用这份事实判生效区/横置/暗藏/控制者。
    /// 只读快照，**不改变任何离场时机**（牺牲后立刻读墓地的那类原语如 JZ035 逐字不变）。
    /// </summary>
    public sealed class DeathBatchSnapshot
    {
        private readonly Dictionary<CardInstance, DeathBatchListenerFacts> _facts;
        private readonly System.Func<CardInstance, IReadOnlyList<EffectData>> _grantedDeathTriggers;
        public IReadOnlyList<(int ControllerId, string Filter)> ExtraDeathTriggerProviders { get; }

        public DeathBatchSnapshot(IEnumerable<CardInstance> cards,
            IEnumerable<(int ControllerId, string Filter)> extraDeathTriggerProviders = null,
            System.Func<CardInstance, IReadOnlyList<EffectData>> grantedDeathTriggers = null)
        {
            _grantedDeathTriggers = grantedDeathTriggers;
            ExtraDeathTriggerProviders = extraDeathTriggerProviders == null
                ? System.Array.Empty<(int, string)>()
                : new List<(int, string)>(extraDeathTriggerProviders).AsReadOnly();
            _facts = new Dictionary<CardInstance, DeathBatchListenerFacts>();
            if (cards == null) return;
            foreach (var card in cards)
            {
                if (card == null || _facts.ContainsKey(card)) continue;
                _facts[card] = Capture(card);
            }
        }

        /// <summary>抓一张卡的"离场前事实"（两个入口共用，避免两处字段清单分叉）。</summary>
        private DeathBatchListenerFacts Capture(CardInstance card) => new DeathBatchListenerFacts
        {
            Card = card,
            Zone = card.CurrentZone,
            AreaUid = card.ZoneDetailId ?? "",
            ControllerId = card.EffectiveControllerId,
            IsTapped = card.IsTapped,
            IsCovert = card.IsCovert,
            GrantedDeathTriggers = _grantedDeathTriggers?.Invoke(card),
        };

        /// <summary>批次开始那一刻的卡数（诊断用）。</summary>
        public int Count => _facts.Count;

        /// <summary>取该卡的离场前事实；不在本批快照内（批次开始后才进场/建出的卡）返回 null。</summary>
        public DeathBatchListenerFacts For(CardInstance card)
            => card != null && _facts.TryGetValue(card, out var facts) ? facts : null;

        /// <summary>
        /// 【2026-11-25】把快照里**还没有**的卡补进来（已有条目一律不动）。
        ///
        /// 用途：一次原子操作内可能嵌套多个死亡批次，而"离场前状态"只能有一份 —— 先到的那份是
        /// "本组第一次死亡之前"的场面，必须保留；内层批次只能补充在其之后才出现的新卡
        /// （如批次开始前刚生成的指示物），不能把已有条目刷成更晚的场面。
        /// </summary>
        public void AddMissing(IEnumerable<CardInstance> cards)
        {
            if (cards == null) return;
            foreach (var card in cards)
            {
                if (card == null || _facts.ContainsKey(card)) continue;
                _facts[card] = Capture(card);
            }
        }

        public static DeathBatchSnapshot Capture(IEnumerable<CardInstance> cards,
            IEnumerable<(int ControllerId, string Filter)> extraDeathTriggerProviders = null,
            System.Func<CardInstance, IReadOnlyList<EffectData>> grantedDeathTriggers = null)
            => new DeathBatchSnapshot(cards, extraDeathTriggerProviders, grantedDeathTriggers);
    }
}
