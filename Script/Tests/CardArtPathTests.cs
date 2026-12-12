using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Game.Entities;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【卡图路径唯一真源 · 2026-10-20】`CardArtPath` 的回归契约。
    ///
    /// 背景（用户实测两起"看不到卡图"）：
    ///  · 秘社卡没有 `PlayerTemplate` ⇒ 任何"取 PlayerTemplate.UID 再拼路径"的链路对秘社卡恒为 null；
    ///  · 秘社卡图归档在 `Image/CouncilCards/JC/`，而秘社卡 UID 前缀是 `MSJC` ⇒
    ///    按前缀拼会得到不存在的 `CouncilCards/MSJC/...`，运行时直接 `Resource file not found`。
    /// 本文件把"秘社走卡表 `CardImagePath`、只有 UID 时退回 `JC` 目录、玩家卡仍按 UID 前缀"
    /// 三条口径钉死，并保证回退路径**真的存在于磁盘**（避免再写出一条取不到图的路径）。
    /// </summary>
    public class CardArtPathTests : TestRunner
    {
        private const string CouncilTres = "res://Cards/Data/CouncilCards/JC/MSJC016_songwangzhe.tres";
        private const string CouncilImg = "res://Cards/Image/CouncilCards/JC/MSJC016_songwangzhe.webp";

        public void TestPublicCovertUsesPackagedBackOnly()
        {
            Assert.IsTrue(ResourceLoader.Exists(CardArtPath.CardBack));
            Assert.AreEqual(CardArtPath.CardBack, CardArtPath.ForPlayer("__public_covert"));
            Assert.AreEqual(CardArtPath.CardBack, CardUI.ResolveCardImagePath("__public_covert"));
        }

        /// <summary>有模板对象时，秘社卡图必须取卡表里写死的 `CardImagePath`（唯一真源）。</summary>
        public void TestCouncilUsesCardImagePath()
        {
            var data = ResourceLoader.Load<CouncilCardData>(CouncilTres);
            Assert.IsNotNull(data, "秘社卡 .tres 必须可加载（MSJC016）");
            Assert.AreEqual(data.CardImagePath, CardArtPath.ForCouncil(data, data.UID),
                "有模板时必须直接用 CardImagePath，不得自行拼目录");
            Assert.AreEqual(CouncilImg, data.CardImagePath, "MSJC016 卡图路径应与卡表一致");
            Assert.IsTrue(ResourceLoader.Exists(data.CardImagePath), "卡表写的卡图必须真实存在");
        }

        /// <summary>只有 UID（联机快照老版本）时，目录必须是 `JC` —— 不能用 UID 前缀 `MSJC`。</summary>
        public void TestCouncilFallbackFolderIsJc()
        {
            string path = CardArtPath.ForCouncil(null, "MSJC016_songwangzhe");
            Assert.AreEqual(CouncilImg, path,
                "秘社卡 UID 前缀是 MSJC，但卡图目录是 JC —— 回退必须用 JC");
            Assert.IsTrue(ResourceLoader.Exists(path), "回退拼出的路径必须真实存在，否则等于没修");
        }

        /// <summary>空 UID 不得拼出 `...//.webp` 这种垃圾路径。</summary>
        public void TestEmptyUidReturnsNull()
        {
            Assert.IsNull(CardArtPath.ForCouncil(null, ""), "秘社：无模板且无 UID 应返回 null");
            Assert.IsNull(CardArtPath.ForPlayer(""), "玩家：空 UID 应返回 null");
            Assert.IsNull(CardArtPath.ForInstance(null), "实例为 null 应返回 null（客户端投影缺失时不得抛异常）");
        }

        /// <summary>玩家卡仍是"UID 前缀目录"约定（不能因为这次改动被换掉）。</summary>
        public void TestPlayerUsesUidPrefix()
        {
            Assert.AreEqual("res://Cards/Image/PlayerCards/JC/JC068_agus.webp",
                CardArtPath.ForPlayer("JC068_agus"), "玩家卡仍按 UID 开头字母作目录（扩展名 A-1 起为 .webp）");
        }

        /// <summary>卡实例：秘社优先于玩家（秘社实例的 `PlayerTemplate` 恒为 null，这里靠 `CouncilTemplate`）。</summary>
        public void TestInstancePrefersCouncilTemplate()
        {
            var data = ResourceLoader.Load<CouncilCardData>(CouncilTres);
            var inst = new CardInstance(data, "inst_148");
            Assert.AreEqual(CouncilImg, CardArtPath.ForInstance(inst),
                "秘社实例必须取 CouncilTemplate.CardImagePath");
            Assert.IsTrue(ResourceLoader.Exists(CardArtPath.ForInstance(inst)), "算出的路径必须真实存在");
        }

        /// <summary>联机快照必须携带 `SourceArtPath` 并能往返（服务端唯一能给出精确路径的地方）。</summary>
        public void TestSnapshotCarriesSourceArtPath()
        {
            var snap = new GameSnapshot
            {
                Stack = new List<StackEntrySnap>
                {
                    new StackEntrySnap
                    {
                        OwnerId = 1,
                        EffectText = "秘社效果",
                        IsCard = false,
                        SourceIsCouncil = true,
                        SourceTemplateUid = "MSJC016_songwangzhe",
                        SourceArtPath = CouncilImg,
                    },
                },
            };

            var back = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(snap));
            Assert.IsNotNull(back?.Stack, "快照往返不得丢失堆叠");
            Assert.AreEqual(CouncilImg, back.Stack[0].SourceArtPath,
                "SourceArtPath 必须随快照往返（客户端据此显示秘社来源卡图）");
            Assert.IsTrue(back.Stack[0].SourceIsCouncil, "SourceIsCouncil 一并保留");
        }

        /// <summary>
        /// 【2026-11-11·地区赢取触发卡图】只有地区卡**模板 UID** 时也要能算出卡图路径，
        /// 且必须真的存在于磁盘（避免写出"看着对、其实取不到图"的路径）。
        /// 负例：玩家卡 / 秘社卡 / 实例 UID / 空值一律不得被拼进地区目录。
        /// </summary>
        public void TestAreaUidFallbackIsReal()
        {
            const string areaUid = "DQ001_chenmodefeixu";
            string path = CardArtPath.ForAreaUid(areaUid);
            Assert.AreEqual("res://Cards/Image/AreaCards/DQ001_chenmodefeixu.webp", path,
                "地区卡图文件名恒＝模板 UID");
            Assert.IsTrue(ResourceLoader.Exists(path), "按 UID 拼出的地区卡图必须真实存在");

            Assert.IsNull(CardArtPath.ForAreaUid("JC068_agus"), "玩家卡 UID 不得落到地区目录");
            Assert.IsNull(CardArtPath.ForAreaUid("MSJC016_songwangzhe"), "秘社卡 UID 不得落到地区目录");
            Assert.IsNull(CardArtPath.ForAreaUid("inst_148"), "实例 UID 不得落到地区目录");
            Assert.IsNull(CardArtPath.ForAreaUid(""), "空 UID 应返回 null");
            Assert.IsNull(CardArtPath.ForAreaUid(null), "null UID 应返回 null");
        }

        /// <summary>
        /// 【2026-11-11】地区卡三条入口（`ForArea` / `ForTemplate` / `ForInstance`）必须都取
        /// 卡表 `CardImagePath`，且路径真实存在 —— 排序窗 / 堆叠区 / 悬浮预览共用同一真源。
        /// </summary>
        public void TestAreaTemplateAndInstanceUseCardImagePath()
        {
            const string tres = "res://Cards/Data/AreaCards/DQ001_chenmodefeixu.tres";
            const string img = "res://Cards/Image/AreaCards/DQ001_chenmodefeixu.webp";
            var data = ResourceLoader.Load<AreaCardData>(tres);
            Assert.IsNotNull(data, "DQ001 .tres 必须可加载");
            Assert.AreEqual(img, data.CardImagePath, "地区卡图唯一真源＝卡表 CardImagePath");
            Assert.IsTrue(ResourceLoader.Exists(img), "卡表写的地区卡图必须真实存在");

            Assert.AreEqual(img, CardArtPath.ForArea(data), "ForArea 必须直接取卡表路径");
            Assert.AreEqual(img, CardArtPath.ForTemplate(data, null), "ForTemplate 必须认 AreaCardData");
            var inst = new CardInstance(data, "inst_42");
            Assert.AreEqual(img, CardArtPath.ForInstance(inst), "地区卡实例必须取 AreaTemplate.CardImagePath");
        }
    }
}
