using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【隐秘 / 暴露标志】秘社标志的**唯一收口**（用户 2026-10-31 口径 + 规则书 12.3）。
    ///
    /// 这两个标志是**秘社卡上的计数器**（`CardInstance.Counters["隐秘"]` / `["暴露"]`），不是地区势力标志：
    ///  · **隐秘标志**：本方秘社每有 1 个 ⇒ 本方**手牌上限 +1**；
    ///  · **暴露标志**：本方秘社每有 1 个 ⇒ 本方**手牌上限 −1**（下限 0）；
    ///  · **互斥**：同一秘社上二者不能共存——放置时**立即等量抵消**（放 1 隐秘抵掉 1 暴露，反之亦然）。
    ///    抵消 ≠ 转换："移除一种标志"不等于"放置另一种标志"，只是数量相减（规则书 12.3）。
    ///
    /// 卡文写法：`【隐秘】` / `【暴露】` 写在卡面前缀位，表示"本方秘社上有该标志时该关键词/效果才生效"
    /// （例：BH016 `【隐秘】屏障`）。条件判定走 `EffectData.PrereqSpec = { Kind = CouncilMark }`，
    /// 由 `EffectEngine.EvaluatePrereq` 读本类，**不要**各自去数 `Counters`。
    ///
    /// 为什么要收口：`PlaceCounter` 若直接 `CM.AddCounter`，会绕过"等量抵消"，
    /// 出现同一秘社既有隐秘又有暴露（手牌上限相互抵消但卡文条件同时成立）的错误状态。
    /// </summary>
    public static class CouncilMarks
    {
        /// <summary>隐秘标志的计数器名（卡文 `【隐秘】`）。</summary>
        public const string Secret = "隐秘";

        /// <summary>暴露标志的计数器名（卡文 `【暴露】`）。</summary>
        public const string Exposed = "暴露";
        public const string Runaway = "失控标志";

        /// <summary>该计数器名是否属于秘社双标志（决定要不要走本类的抵消口径）。</summary>
        public static bool IsCouncilMark(string mark)
            => mark == Secret || mark == Exposed;

        /// <summary>取某玩家的秘社实例（每方恒为 1 张；未就位 → null）。</summary>
        public static CardInstance GetCouncil(ZoneManager zm, int playerId)
        {
            if (zm == null || playerId <= 0) return null;
            var list = zm.GetZoneCards(CardZone.CouncilZone, playerId);
            return list != null && list.Count > 0 ? list[0] : null;
        }

        /// <summary>
        /// 【JZ015·2026-11-27】该玩家秘社的**当前牌名**是否等于 `name`（无秘社/未命中 → false）。
        ///
        /// 为什么单独收口：卡文「若你的秘社为**盛夏王廷**」写的是**牌名**，而 `CouncilOrganization`
        /// （`PrereqKind.CouncilOrganization` 与谓词「秘社组织」）比的是**组织名**（这两张面都是「仙灵」）。
        /// 把牌名喂给组织名口径 ⇒ 永不命中，且是**静默失效**（前提判不满足、触发条件恒假），
        /// 旧用例还把错误入口断言成"正确契约"（JZ015 实测：减费与死亡抓牌两条都不生效）。
        ///
        /// 选面：`CouncilTemplate` 取的是实例的**当前有效模板**（`CardInstance.Template`＝转变面优先），
        /// 故盛夏面写「盛夏王廷」、转面后自动变成「凛冬王廷」——不需要额外判 `IsTransformed`。
        /// 换秘社/回退时 `ReevaluatePrereqs` 全量重算，持续费用修正跟着撤销／重登。
        ///
        /// 遍历全部秘社而不是只取 `[0]`：与 `CountFor` 同一个理由——换秘社的短暂状态下秘社区可能有
        /// 多张，只读 `[0]` 会让"牌名在另一张上"被漏读（表现为换面瞬间减费时灵时不灵）。
        /// </summary>
        public static bool HasCouncilNamed(ZoneManager zm, int playerId, string name)
        {
            if (zm == null || playerId <= 0 || string.IsNullOrWhiteSpace(name)) return false;
            var list = zm.GetZoneCards(CardZone.CouncilZone, playerId);
            if (list == null) return false;
            foreach (var c in list)
            {
                if (c == null || c.IsDying) continue;
                if (string.Equals(c.CouncilTemplate?.CardName, name, System.StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>该玩家**当前面**秘社的牌名（多张时取第一张非死亡；无秘社 → null）。日志/诊断用。</summary>
        public static string CurrentCouncilName(ZoneManager zm, int playerId)
        {
            if (zm == null || playerId <= 0) return null;
            var list = zm.GetZoneCards(CardZone.CouncilZone, playerId);
            if (list == null) return null;
            foreach (var c in list)
            {
                if (c == null || c.IsDying) continue;
                return c.CouncilTemplate?.CardName;
            }
            return null;
        }

        /// <summary>
        /// 某玩家**全部秘社**上某标志的数量（秘社未就位 → 0）。
        ///
        /// 规则上每方恒为 1 张秘社，本应是"读自己那张"；但换秘社/重开局的短暂状态下秘社区可能同时存在
        /// 多张（`ReevaluateCouncilStaticGrants` 已按多张处理），故这里**求和**而不是只取 `[0]`：
        /// 取 `[0]` 会让"标志放在另一张上"被漏读，表现为手牌上限/【隐秘】条件时灵时不灵。
        /// </summary>
        public static int CountFor(ZoneManager zm, int playerId, string mark)
        {
            if (zm == null || playerId <= 0 || string.IsNullOrEmpty(mark)) return 0;
            var list = zm.GetZoneCards(CardZone.CouncilZone, playerId);
            if (list == null) return 0;
            int sum = 0;
            foreach (var c in list) sum += CountOn(c, mark);
            return sum;
        }

        public static bool MeetsPrerequisite(ZoneManager zones, int playerId, string mark, int amount)
        {
            mark = string.IsNullOrWhiteSpace(mark) ? Secret : mark.Trim();
            return IsCouncilMark(mark) && CountFor(zones, playerId, mark) >= (amount > 0 ? amount : 1);
        }

        /// <summary>某张秘社卡上某标志的数量。</summary>
        public static int CountOn(CardInstance council, string mark)
        {
            if (council?.Counters == null || string.IsNullOrEmpty(mark)) return 0;
            return council.Counters.TryGetValue(mark, out int n) && n > 0 ? n : 0;
        }

        /// <summary>普通秘社标志的剩余容量。隐秘和暴露沿用抵消规则。</summary>
        public static int RemainingCounterCapacity(CardInstance council, string mark)
        {
            if (council == null) return 0;
            if (!string.IsNullOrEmpty(mark) && !IsCouncilMark(mark)
                && council.CouncilTemplate?.CounterLimits.TryGetValue(mark, out int limit) == true)
                return System.Math.Max(0, limit - CountOn(council, mark));
            return int.MaxValue;
        }

        /// <summary>该玩家的**手牌上限修正**＝隐秘数 − 暴露数（可负）。</summary>
        public static int HandLimitDelta(ZoneManager zm, int playerId)
            => CountFor(zm, playerId, Secret) - CountFor(zm, playerId, Exposed);

        /// <summary>
        /// 【隐秘等级】（用户 2026-10-31 口径）＝**隐秘标志数 − 暴露标志数**，**可以是负数**。
        ///
        /// 卡文形态恒为比较式「若你的隐秘等级**高于**敌方玩家…」（8 张：CQ002/CQ024/CQ033/XG004/XG023/
        /// XG033/XG038/XG040），故判定入口是 <see cref="SecretLevelHigher"/>，不要各自去数标志。
        ///
        /// 与 <see cref="HandLimitDelta"/> 数值相同、**语义不同**：手牌上限是"修正后下限 0"的规则量，
        /// 隐秘等级是可负的比较量。此处故意分成两个入口，避免以后手牌上限补别的修正时把等级一起改掉。
        /// </summary>
        public static int SecretLevel(ZoneManager zm, int playerId)
            => CountFor(zm, playerId, Secret) - CountFor(zm, playerId, Exposed);

        /// <summary>该玩家的隐秘等级是否**严格高于**对手（相等 ⇒ 不满足，卡文是"高于"）。</summary>
        public static bool SecretLevelHigher(ZoneManager zm, int playerId)
        {
            if (playerId <= 0) return false;
            int opponent = playerId == 1 ? 2 : 1;
            return SecretLevel(zm, playerId) > SecretLevel(zm, opponent);
        }

        /// <summary>
        /// 在**该玩家的秘社**上放置 `amount` 个 `mark`，并按"隐秘/暴露互斥"**等量抵消**对方标志。
        ///
        /// 返回实际净增的数量（被完全抵消时 = 0）。`amount &lt;= 0` 直接返回 0。
        /// ⚠ 计数器增减各自走 `CardManager.AddCounter` / `RemoveCounter`（它们负责重判持续授予与广播
        /// `OnMarkerPlaced`）——**不要**在这里直接改 `Counters` 字典，否则【隐秘】类条件关键词不会刷新。
        /// </summary>
        public static int Add(ZoneManager zm, CardManager cm, int playerId, string mark, int amount = 1)
        {
            if (cm == null || amount <= 0 || !IsCouncilMark(mark)) return 0;
            var council = GetCouncil(zm, playerId);
            if (council == null)
            {
                Godot.GD.Print($"[CouncilMarks] ⚠ 玩家{playerId} 秘社未就位 → 放弃放置「{mark}」×{amount}");
                return 0;
            }
            return Add(council, cm, mark, amount);
        }

        /// <summary>
        /// 在**指定秘社实例**上放置（`PlaceCounter` 走这条：效果已经选定了落点实例，
        /// 不能再经"玩家 → 秘社"的反查——反查取 `[0]`，多张秘社并存时会落到另一张上，
        /// 表现为"开局效果放完标志、验的那张实例上没有"）。
        /// </summary>
        public static int Add(CardInstance council, CardManager cm, string mark, int amount = 1)
        {
            if (cm == null || council == null || amount <= 0 || !IsCouncilMark(mark)) return 0;

            string opposite = mark == Secret ? Exposed : Secret;
            int offset = System.Math.Min(amount, CountOn(council, opposite));
            if (offset > 0)
            {
                cm.RemoveCounter(council, opposite, offset);
                Godot.GD.Print($"[CouncilMarks] {council.PlayerTemplate?.CardName}：「{opposite}」−{offset}（与「{mark}」等量抵消）");
            }
            int net = amount - offset;
            if (net > 0) cm.AddCounter(council, mark, net);
            Godot.GD.Print($"[CouncilMarks] {council.PlayerTemplate?.CardName}：「{mark}」净 +{net}（抵消 {offset}）" +
                           $" ⇒ 隐秘={CountOn(council, Secret)} 暴露={CountOn(council, Exposed)}");
            return net;
        }

        /// <summary>
        /// 【地区卡批次2·2026-11·DQ019 梦之回廊】**移除**秘社上的标志（与 <see cref="Add"/> 对称）。
        ///
        /// 卡文："赢取触发：移除**所有秘社**上的【暴露】和【隐秘】标志。"
        /// ⚠ 与 `Add` 的关键差异：移除**不**做"隐秘↔暴露等量抵消"——抵消是"放置时把对方打回去"的规则，
        /// 移除就是纯粹减少，不该反过来给对方加标志。故这里直接走 `CardManager.RemoveCounter`
        /// （唯一收口：负责重判持续授予与广播）。
        ///
        /// `amount &lt; 0` 或非法标志 → 0；`amount` 超过实际持有 → 只移除实际有的（返回实际移除数）。
        /// </summary>
        public static int Remove(ZoneManager zm, CardManager cm, int playerId, string mark, int amount = int.MaxValue)
        {
            if (cm == null || amount <= 0 || !IsCouncilMark(mark)) return 0;
            var council = GetCouncil(zm, playerId);
            if (council == null)
            {
                Godot.GD.Print($"[CouncilMarks] ⚠ 玩家{playerId} 秘社未就位 → 放弃移除「{mark}」×{amount}");
                return 0;
            }
            return Remove(council, cm, mark, amount);
        }

        /// <summary>在**指定秘社实例**上移除标志（效果已选定落点实例时走这条）。返回实际移除数。</summary>
        public static int Remove(CardInstance council, CardManager cm, string mark, int amount = int.MaxValue)
        {
            if (cm == null || council == null || amount <= 0 || !IsCouncilMark(mark)) return 0;
            int have = CountOn(council, mark);
            int actual = System.Math.Min(amount, have);
            if (actual <= 0)
            {
                Godot.GD.Print($"[CouncilMarks] {council.PlayerTemplate?.CardName}：没有「{mark}」可移除（现有 0）");
                return 0;
            }
            cm.RemoveCounter(council, mark, actual);
            Godot.GD.Print($"[CouncilMarks] {council.PlayerTemplate?.CardName}：「{mark}」−{actual}" +
                           $" ⇒ 隐秘={CountOn(council, Secret)} 暴露={CountOn(council, Exposed)}");
            return actual;
        }
    }
}
