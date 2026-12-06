using Script.Game.Entities;

namespace Script.Data.Effects.Contracts
{
    /// <summary>锁定这条引用的**用途**：仅用于日志/契约登记，不参与匹配判定（匹配只认 UID＋版本）。</summary>
    public enum LockPurpose
    {
        /// <summary>未登记用途（旧数据/手工构造）。</summary>
        Unspecified = 0,
        /// <summary>效果来源卡（"本卡"/"自身"类延后动作的作用对象）。</summary>
        Source = 1,
        /// <summary>触发事件的上下文卡（死亡/离场/被消灭等事件里的那张卡）。</summary>
        ContextCard = 2,
        /// <summary>封印宿主（JC100/JC110 的"该角色"）。</summary>
        SealedHost = 3,
        /// <summary>结附宿主（附属卡的"受此结附的角色"）。</summary>
        AttachHost = 4,
        /// <summary>动作选定的目标卡。</summary>
        Target = 5,
    }

    /// <summary>锁定比对结果。`NoLock` 一律视为"旧数据/未声明"，调用方必须保持原有行为（fail-open）。</summary>
    public enum LockCheck
    {
        /// <summary>没有锁定（UID 为空或未设版本）——旧路径，按既有行为处理。</summary>
        NoLock = 0,
        /// <summary>身份与状态均未变 ⇒ 可以照常处理。</summary>
        Match = 1,
        /// <summary>UID 不符 ⇒ 这是**另一张卡**（同版本号也不行）。</summary>
        IdentityChanged = 2,
        /// <summary>UID 相符但版本号已变 ⇒ 同一张卡已换了身份/状态。</summary>
        VersionChanged = 3,
        /// <summary>按 UID 已经找不到实例（被销毁/换局）。</summary>
        NotFound = 4,
        /// <summary>锁定数据自相矛盾（有版本号但无 UID）⇒ 视为未锁定，交给旧路径。</summary>
        Malformed = 5,
    }

    /// <summary>
    /// 【S06·2026-11-14】**类型化卡引用锁**：把"某个动作要处理的**那一张卡**"在锁定时点固定下来
    /// （UID ＋ 选定版本 ＋ 用途 ＋ 锁定点），供入栈、跨选择挂起、续算各段携带，生效前再校验一次。
    ///
    /// 为什么不能只比版本号（既有 `EffectAction.RequireSourceVersionUnchanged` 的做法）：
    /// 版本号是**每张卡各自**的计数器，两个不同实例很容易撞到同一个值。只比版本号时，
    /// "旧条目 + 另一张恰好同版本的卡"会被判成"还是原来那张"，于是旧效果作用到新身份上。
    /// 本类把 UID 一起锁进去 —— UID 不符直接判 `IdentityChanged`。
    ///
    /// 为什么不能只比 UID：同名/同 UID 的卡被移出再移回（或翻面、换控制者）后 `VersionId` 会变，
    /// 那是规则意义上的"新身份"，旧动作不得再处理它 ⇒ `VersionChanged`。
    ///
    /// **兼容路径（明确）**：`Version &lt; 0`（旧数据/未声明版本）或 `Uid` 为空 ⇒ <see cref="LockCheck.NoLock"/>，
    /// 调用方必须走原有逻辑（不引入新的失败）。旧快照/旧存档读回来就是这种形态。
    /// </summary>
    public sealed class LockedCardRef
    {
        /// <summary>锁定时的卡实例 UID（空＝未锁定）。</summary>
        public string Uid { get; set; } = "";

        /// <summary>锁定时的 `CardInstance.VersionId`（-1＝未锁版本，比对时按"未锁定"处理）。</summary>
        public int Version { get; set; } = -1;

        /// <summary>引用用途（只用于日志与契约登记）。</summary>
        public LockPurpose Purpose { get; set; } = LockPurpose.Unspecified;

        /// <summary>锁定点：写明"在哪一步锁的"（如 `PushTriggerToStack` / `OnSealed`），排错用。</summary>
        public string LockPoint { get; set; } = "";

        /// <summary>是否真的锁住了（有 UID 才算）。</summary>
        public bool IsLocked => !string.IsNullOrEmpty(Uid);

        /// <summary>按实例锁定。`card == null` ⇒ 返回未锁定引用（**不**伪造 UID）。</summary>
        public static LockedCardRef Lock(CardInstance card, LockPurpose purpose, string lockPoint)
        {
            if (card == null) return Unlocked(purpose, lockPoint);
            return new LockedCardRef
            {
                Uid = card.UID ?? "",
                Version = card.VersionId,
                Purpose = purpose,
                LockPoint = lockPoint ?? "",
            };
        }

        /// <summary>显式的"未锁定"引用（旧数据/未声明）。</summary>
        public static LockedCardRef Unlocked(LockPurpose purpose, string lockPoint = "")
            => new LockedCardRef { Uid = "", Version = -1, Purpose = purpose, LockPoint = lockPoint ?? "" };

        /// <summary>拷贝：跨条目/跨挂起传递时必须拷贝，避免两条效果共享同一个可变对象。</summary>
        public LockedCardRef Clone()
            => new LockedCardRef { Uid = Uid ?? "", Version = Version, Purpose = Purpose, LockPoint = LockPoint ?? "" };

        /// <summary>比对当前实例。</summary>
        public LockCheck Check(CardInstance live)
        {
            if (!IsLocked) return LockCheck.NoLock;
            if (live == null) return LockCheck.NotFound;
            if (!string.Equals(live.UID ?? "", Uid, System.StringComparison.Ordinal))
                return LockCheck.IdentityChanged;
            if (Version < 0) return LockCheck.NoLock;   // 只锁了身份、没锁版本 ⇒ 按旧路径（不新增失败）
            if (live.VersionId != Version) return LockCheck.VersionChanged;
            return LockCheck.Match;
        }

        /// <summary>本次比对是否**必须放弃**处理（真正的身份失败，不含 `NoLock`）。</summary>
        public static bool Blocks(LockCheck check)
            => check == LockCheck.IdentityChanged
            || check == LockCheck.VersionChanged
            || check == LockCheck.NotFound;

        /// <summary>失败原因文案（日志用；`Match`/`NoLock` 返回空串）。</summary>
        public static string Describe(LockCheck check, LockedCardRef reference, CardInstance live)
        {
            switch (check)
            {
                case LockCheck.IdentityChanged:
                    return $"身份不符（锁定 {reference?.Uid} → 现 {live?.UID}）";
                case LockCheck.VersionChanged:
                    return $"版本已变（锁定 {reference?.Version} → 现 {live?.VersionId}）";
                case LockCheck.NotFound:
                    return $"锁定对象已不存在（{reference?.Uid}）";
                case LockCheck.Malformed:
                    return "锁定数据缺少 UID（按未锁定处理）";
                default:
                    return "";
            }
        }

        public override string ToString()
            => IsLocked
                ? $"LockedCardRef[{Purpose}] {Uid}@{Version}（{LockPoint}）"
                : $"LockedCardRef[{Purpose}] （未锁定）";
    }
}
