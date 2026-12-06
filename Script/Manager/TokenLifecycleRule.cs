using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【Token 生命周期·唯一判据·2026-11-24】指示物（Token）一旦**实际离开其在场区位**就从游戏中消失，
    /// 不进入目的区（手牌 / 墓地 / 牌库 / 资产区 / 计分区 / 秘社区）。
    ///
    /// 为什么单独成类：
    ///  · 用户反馈 JZ053「生成行尸被回手后仍留在手里」——指示物回手＝进入目的区，规则上应当消失；
    ///  · 这不是某一族的特例，而是**所有** Token（角色 Token / 附属 Token / 纯标志 Token）的共享契约，
    ///    因此判据与"哪些迁移算离场"必须只有一份，放在唯一的迁移出口（`ZoneManager`）里消费；
    ///  · 卡文未另有限定时，Token 仍可被正常选为目标（"选一个角色"照常选中角色 Token），
    ///    离场去向由本规则裁决——**不在选目标侧加过滤**（那样会让"牺牲/消灭指示物"类效果无对象）。
    ///
    /// 身份判据（为什么不能只看 `CardCategory.Token`）：
    ///  · `TK001`–`TK013` 里 `TK007`（先手标志）与 `TK011`（修格斯的邪侵区）的 `CategoryFlag` 是 **0**
    ///    （它们不是角色也不是附属，只是带效果的标志），用类别位判会把这两张漏成"普通卡"；
    ///  · 反向也安全：`TK` 是**指示物专用编号段**，玩家卡没有任何 `TK` 前缀的 UID
    ///    （`DeckSearchFilter` 的卡池扫描同样以 `Cards/Data/PlayerCards/TK/` 为指示物目录）。
    ///    故判据取「UID 前缀 `TK` **或** 类别位含 `Token`」的并集：前者覆盖两张 `CategoryFlag=0` 的标志，
    ///    后者覆盖将来若把某个非 `TK` 模板声明成指示物的情形。
    ///
    /// 不在本规则范围内（已由既有机制覆盖，别在这里重复实现）：
    ///  · **卡上的计数型指示物**（`CardInstance.Counters` 里的"黑刀/毁灭标志"等）——它们不是独立实例，
    ///    跟随宿主卡；宿主离场/翻面时 `BumpVersion → ClearCountersOnVersionChange` 已按 `VersionId` 清空；
    ///  · **地区级指示物**（`AreaManager` 的毁灭标志 / 遏制标记）——属于地区对象，不属于任何卡实例，
    ///    卡离场不影响地区状态（毁灭标志还必须随卡进计分区算分，见 `DestroyMarkName`）。
    /// </summary>
    public static class TokenLifecycleRule
    {
        /// <summary>指示物模板的 UID 前缀（`Cards/Data/PlayerCards/TK/`，`TK001_xingshi` … `TK013_yelang`）。</summary>
        public const string TokenUidPrefix = "TK";

        /// <summary>
        /// 该实例是否是指示物。取"当前模板 **或** 基础模板"两者之一的判定结果——
        /// 形态覆盖（`ApplyFormOverride` / 转变）不应把指示物"洗成"普通卡（反之亦然）。
        /// </summary>
        public static bool IsToken(CardInstance card)
        {
            if (card == null) return false;
            if (IsTokenTemplate(card.PlayerTemplate)) return true;
            // 形态覆盖（`ApplyFormOverride`/转变）只换 `Template`，基础模板仍是同一张卡 ⇒ 两边都判。
            return !ReferenceEquals(card.BaseTemplate, card.PlayerTemplate)
                   && IsTokenTemplate(card.BaseTemplate as Script.Data.Cards.PlayerCardData);
        }

        /// <summary>
        /// 模板级判据：UID 前缀 `TK`，或模板资源**确实位于指示物目录** `Cards/Data/PlayerCards/TK/`。
        ///
        /// 为什么**不**把 `CardCategory.Token` 位当身份：
        ///  · 必要条件不成立——`TK007`（先手标志）/`TK011`（修格斯的邪侵区）的 `CategoryFlag` 是 **0**，
        ///    只看位会把这两张漏成普通卡；
        ///  · 充分条件也不成立——`Token` 位在既有代码/夹具里被当作"杂项类别"借用
        ///    （`Cq014GraveCastNp75Tests.FundRed` 用它造"红资产"、`Cq014AreaAllocNp79Tests` 造"遗留指示物"），
        ///    位一亮就"离场即消失"会把这些**普通卡**错误地清掉。
        /// 故身份口径＝**指示物目录**（真实登记处）＋ UID 前缀（内存构造的模板没有 `ResourcePath`，
        /// 但 `TK` 是保留编号段，玩家卡没有 `TK` 前缀的 UID）。
        /// </summary>
        public static bool IsTokenTemplate(Script.Data.Cards.PlayerCardData tmpl)
        {
            if (tmpl == null) return false;
            // 用 Ordinal：卡号是 ASCII，Web 上 `ToLower`/区域性比较会走 ICU（红线）。
            if (!string.IsNullOrEmpty(tmpl.UID)
                && tmpl.UID.StartsWith(TokenUidPrefix, System.StringComparison.Ordinal)) return true;
            string path = tmpl.ResourcePath ?? "";
            return path.Contains("/PlayerCards/TK/");
        }

        /// <summary>
        /// 【2026-11-25 用户口径】**版本号一变，该指示物就消失**（含翻面、转变、被封印、结附、场内换区）。
        ///
        /// 与 <see cref="ShouldVanishOnMove"/> 的分工：
        ///  · 那个判"这一次迁移的**目的区**算不算离场"，在 `MoveTo*` 首行拦截（不让它进目的区）；
        ///  · 这个判"**版本号变化前**它在不在场上"，挂在 `CardInstance.AdvanceVersion` 的唯一钩子上，
        ///    专门覆盖"不换区也变版号"的路径（翻面 / 转变）——旧版只接迁区，翻面后指示物仍留在场上（实测）。
        /// 判据基准是 `ZoneBeforeVersionChange`（迁移前/翻面前写入），不能用 `CurrentZone`：
        /// 迁区时它已经是目的区，会把"刚被放到场上的指示物"误判成"在场变版号"而当场消失。
        /// </summary>
        public static bool ShouldVanishOnVersionChange(CardInstance card)
            => card != null && IsToken(card)
               && card.ZoneBeforeVersionChange is { } before && IsOnField(before);

        /// <summary>
        /// 该区位算不算"在场上"（Token 的合法存在位置）。
        /// 封印区也计入：被封印的指示物**压在**某张场上卡/地区下面，并没有离场。
        /// （⚠ 但"被封印"本身会刷版本号 ⇒ 用户 2026-11-25 口径下它会消失：
        /// 该情形由 `TurnManager.SealCard` 在建立封印关系**之前**拦下，见 `VanishToken` 的调用点。）
        /// </summary>
        public static bool IsOnField(CardZone zone)
            => zone == CardZone.AreaZone || zone == CardZone.AttachedZone || zone == CardZone.SealedZone;

        /// <summary>
        /// 这次迁移是否让该 Token **实际离场**（⇒ 改为移出游戏）。
        ///
        /// 判据：目标区不是"在场区位"（争夺区/附属区/封印区）也不是"移出游戏"本身，就当作离场。
        ///  · 争夺区 ↔ 争夺区（机动/夺控换边）、附属区 ↔ 争夺区（形态迁移）、争夺区 → 封印区 都**不算**离场；
        ///  · 目标已是 `Exiled`（正在消失）时返回 false，避免 `MoveToExiled` 自指递归；
        ///  · **不要求"来源必须在场"**：已经在 `Exiled` 的实例再次被移动（重复回包、迟到效果、旧存档）
        ///    也必须留在 `Exiled`，绝不因为"它已经不在场"就让它重新进手牌/牌库/墓地。
        /// </summary>
        public static bool ShouldVanishOnMove(CardInstance card, CardZone target)
        {
            if (card == null) return false;
            if (target == CardZone.Exiled) return false;
            if (IsOnField(target)) return false;
            return IsToken(card);
        }
    }
}
