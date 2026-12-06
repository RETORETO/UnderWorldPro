using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【NP61·2026-11-18】**视作操控的虚拟附属**（用户裁定：不在场）。
    ///
    /// 卡文出处：CQ039 超元域「持续：若超元域在本方计分区内，则视作你操控一个具有互联网/媒体子类别的附属」。
    ///
    /// 🔴 什么是"不在场"（用户 2026-11-18 原话：「CQ039 不在场，视作操控一个互联网/媒体附属**只是**可以和
    /// WM006 互动的效果，WM006 在场的时候持续效果会因为 CQ039 数值增加」）：
    ///  · **没有卡实例**——不创建、不占据任何地区、不进争夺区；
    ///  · **不可被交互**——不能被指定为目标、不能被消灭/移动/横置/封印、不能提供战力/势力/图标/防御；
    ///  · **不计入实体统计**——`计数:区域:争夺区:角色:…` 之类"按区域的实体计数"看不见它；
    ///  · **只对"你操控的某类对象数量"贡献 1**——即 `计数:操控:…`（`ControlledPermanentCountRule`）。
    ///
    /// 为什么必须分开：若把它做成真实附属卡实例，凡是"你操控的附属"的判据（目标合法性、`IsOnField`、
    /// 势力统计、消灭时点）都会把它算进去，于是超元域在计分区里却能被"消灭一个附属"打掉——
    /// 那是规则上不存在的对象。反之若完全不实现，WM006 的 X 又少 1。
    ///
    /// 判定唯一收口：本类 `IsActive`。声明在 `EffectData.VirtualAttachmentSubCategories`
    /// （空＝不启用）＋ `VirtualAttachmentZone`（缺省 `计分区`）。
    /// </summary>
    public static class VirtualAttachments
    {
        /// <summary>计分区（缺省生效区域）。</summary>
        public const string ZoneScore = "计分区";
        /// <summary>资产区。</summary>
        public const string ZoneAsset = "资产区";
        /// <summary>争夺区。</summary>
        public const string ZoneArea = "争夺区";

        /// <summary>
        /// 区域名 → `CardZone`。只登记三种（卡文里出现过的写法），其余 fail-closed：
        /// 猜错区域会让"在计分区时"的条件永远不成立（或恒成立），比直接不实现更难查。
        /// </summary>
        public static bool TryParseZone(string name, out CardZone zone)
        {
            switch ((name ?? "").Trim())
            {
                case ZoneScore: zone = CardZone.ScoreZone; return true;
                case ZoneAsset: zone = CardZone.AssetZone; return true;
                case ZoneArea: zone = CardZone.AreaZone; return true;
                default: zone = CardZone.ScoreZone; return false;
            }
        }

        /// <summary>
        /// 该卡当前是否**作为虚拟附属生效**（区域匹配 ＋ 控制者有效 ＋ 子类别非空）。
        /// `subCategories` 输出声明串（逗号＝同一虚拟附属同时具有的子类别）。
        /// </summary>
        public static bool IsActive(CardInstance card, out string subCategories)
        {
            subCategories = null;
            if (card == null || card.IsDying) return false;
            if (card.ControllerId is not (1 or 2)) return false;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null || tmpl.EffectDataList == null) return false;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || string.IsNullOrWhiteSpace(e.VirtualAttachmentSubCategories)) continue;
                if (!TryParseZone(e.VirtualAttachmentZone, out var want)) continue;
                if (card.CurrentZone != want) continue;
                subCategories = e.VirtualAttachmentSubCategories;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 某玩家名下、子类别命中 `subs`（空＝不限）的虚拟附属数量。
        /// **每个生效的虚拟附属只计 1 次**——即使它同时具有"互联网"和"媒体"两个子类别
        /// （否则"具有互联网/媒体的附属数量"会变成 2，WM006 的 X 直接翻倍）。
        ///
        /// 🔴 扫描范围＝三个**候选区域**（计分/资产/争夺），区域前提由 `IsActive` 按声明逐条判定。
        /// 早期写法直接扫 `ScoreZone`，那会让 `VirtualAttachmentZone` 变成装饰（声明"资产区"也不生效）——
        /// 而且"区域检查"与"扫描范围"耦合后会形成双层守卫：摘掉 `IsActive` 里的区域判定**不转红**，
        /// 因为上层压根没把别处的卡送进来。缺陷形态必须能被一次改动复现，守卫才是有意义的。
        /// </summary>
        public static int CountFor(ZoneManager zm, int playerId, string[] subs, CardInstance exclude)
        {
            if (zm == null || playerId is not (1 or 2)) return 0;
            int n = 0;
            foreach (var zone in CandidateZones)
            {
                foreach (var c in zm.GetZoneCards(zone, playerId))
                {
                    if (c == null || ReferenceEquals(c, exclude)) continue;
                    if (!IsActive(c, out string declared)) continue;
                    if (subs != null && subs.Length > 0 && !MatchesAny(declared, subs)) continue;
                    n++;
                }
            }
            return n;
        }

        /// <summary>可能承载虚拟附属的区域（`VirtualAttachmentZone` 只允许这三种）。</summary>
        private static readonly CardZone[] CandidateZones =
        {
            CardZone.ScoreZone, CardZone.AssetZone, CardZone.AreaZone,
        };

        /// <summary>声明串（逗号分隔）是否与 `subs` 有交集（任一同名即命中）。</summary>
        public static bool MatchesAny(string declared, string[] subs)
        {
            if (string.IsNullOrWhiteSpace(declared) || subs == null || subs.Length == 0) return false;
            foreach (var part in declared.Split(','))
            {
                string s = part.Trim();
                if (s.Length == 0) continue;
                foreach (var want in subs)
                    if (string.Equals(s, want, System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 调试/日志用：列出某玩家当前生效的虚拟附属（`卡名(子类别)`）。
        /// </summary>
        public static List<string> Describe(ZoneManager zm, int playerId)
        {
            var res = new List<string>();
            if (zm == null || playerId is not (1 or 2)) return res;
            foreach (var zone in CandidateZones)
            {
                foreach (var c in zm.GetZoneCards(zone, playerId))
                {
                    if (!IsActive(c, out string declared)) continue;
                    res.Add($"{(c.PlayerTemplate as PlayerCardData)?.CardName ?? c.UID}({declared})");
                }
            }
            return res;
        }
    }
}
