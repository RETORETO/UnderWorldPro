using System.Collections.Generic;
using Godot;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【卡池结构化检索 · 2026-10-17】DeckFilterModel 匹配语义 + 索引一致性回归。
    ///
    /// 锁定用户拍板的四条语义，防止后续改动悄悄改行为：
    ///   ① 7 属性 = ≥（Defense == -1 的卡天然被任何非负阈值排除）；
    ///   ② 忠诚 = AND 组合且点数 ≥ 输入值；
    ///   ③ 类别 = 位掩码**按位包含**（选"角色"要能命中 `角色|附属` 复合卡）；
    ///   ④ 魔法领域 = 集合包含（空列表 = 无领域）。
    /// 另加两条真实索引一致性用例（条数、以及若干条件的确切命中数），
    /// 索引缺失时会明确失败并提示重跑 CardIndexRunner（构建期必生成、且已入仓库）。
    /// </summary>
    public class DeckFilterTests : TestRunner
    {
        // ==================== 语义单元用例（合成数据，不依赖文件） ====================

        public void TestCategoryBitmaskContains()
        {
            var plain = Entry(cat: (int)CardCategory.Character);                                  // 1 角色
            var combo = Entry(cat: (int)CardCategory.Character | (int)CardCategory.Attachment);   // 5 角色|附属
            var sorcery = Entry(cat: (int)CardCategory.Sorcery);                                  // 2 事务

            var mChar = new DeckFilterModel { CategoryMask = (int)CardCategory.Character };
            var mAtt = new DeckFilterModel { CategoryMask = (int)CardCategory.Attachment };
            var mSor = new DeckFilterModel { CategoryMask = (int)CardCategory.Sorcery };
            Prep(mChar, mAtt, mSor);

            Assert.IsTrue(mChar.Matches(plain), "纯角色应命中『角色』");
            Assert.IsTrue(mChar.Matches(combo), "角色|附属 复合卡也应命中『角色』（按位包含）");
            Assert.IsFalse(mChar.Matches(sorcery), "事务卡不应命中『角色』");
            Assert.IsTrue(mAtt.Matches(combo), "角色|附属 复合卡应命中『附属』");
            Assert.IsFalse(mAtt.Matches(plain), "纯角色不应命中『附属』");
            Assert.IsTrue(mSor.Matches(sorcery), "事务卡应命中『事务』");
        }

        public void TestAttributeGreaterOrEqual()
        {
            var e = Entry(inv: 3, str: 2, pow: 1, def: -1, fsInv: 0, fsStr: 0, fsPow: 0);

            var ge3 = new DeckFilterModel(); ge3.MinAttr[DeckFilterModel.AttrInvestigation] = 3;
            var ge2 = new DeckFilterModel(); ge2.MinAttr[DeckFilterModel.AttrInvestigation] = 2;
            var ge4 = new DeckFilterModel(); ge4.MinAttr[DeckFilterModel.AttrInvestigation] = 4;
            Prep(ge3, ge2, ge4);

            Assert.IsTrue(ge3.Matches(e), "调查=3 应满足 ≥3");
            Assert.IsTrue(ge2.Matches(e), "调查=3 应满足 ≥2");
            Assert.IsFalse(ge4.Matches(e), "调查=3 不应满足 ≥4");

            // 防御 -1（无防御）必须被任何非负阈值排除
            var def0 = new DeckFilterModel(); def0.MinAttr[DeckFilterModel.AttrDefense] = 0;
            Prep(def0);
            Assert.IsFalse(def0.Matches(e), "Defense=-1（无防御）不应满足 ≥0");
        }

        public void TestMagicDomainFilter()
        {
            var star = Entry(domains: new List<int> { (int)MagicDomain.Star });
            var none = Entry(domains: new List<int>());

            var fStar = new DeckFilterModel { DomainFilter = (int)MagicDomain.Star };
            var fMind = new DeckFilterModel { DomainFilter = (int)MagicDomain.Mind };
            var fNone = new DeckFilterModel { DomainFilter = DeckFilterModel.DomainNone };
            var fAny = new DeckFilterModel { DomainFilter = DeckFilterModel.DomainAny };
            Prep(fStar, fMind, fNone, fAny);

            Assert.IsTrue(fStar.Matches(star), "星空卡应命中『星空』");
            Assert.IsFalse(fMind.Matches(star), "星空卡不应命中『心灵』");
            Assert.IsTrue(fNone.Matches(none), "无领域卡应命中『无领域』");
            Assert.IsFalse(fStar.Matches(none), "无领域卡不应命中『星空』");
            Assert.IsTrue(fAny.Matches(none), "『不限』应命中任何卡");
            Assert.IsTrue(fAny.Matches(star), "『不限』应命中任何卡");
        }

        public void TestLoyaltyAndSemantics()
        {
            var e = Entry(
                colorLoyalties: new List<LoyaltyEntry>
                {
                    new LoyaltyEntry { Value = (int)CardColor.Yellow, Amount = 2 },
                    new LoyaltyEntry { Value = (int)CardColor.Blue, Amount = 1 },
                },
                domainLoyalties: new List<LoyaltyEntry>
                {
                    new LoyaltyEntry { Value = (int)MagicDomain.Star, Amount = 1 },
                });

            var y2 = Cond(true, (int)CardColor.Yellow, 2);
            var y1 = Cond(true, (int)CardColor.Yellow, 1);
            var y3 = Cond(true, (int)CardColor.Yellow, 3);
            var b1 = Cond(true, (int)CardColor.Blue, 1);
            var mind1 = Cond(true, (int)CardColor.Brown, 1);   // 卡没有棕忠诚
            var domeStar1 = Cond(false, (int)MagicDomain.Star, 1);
            var domeNone = Cond(false, (int)MagicDomain.Blood, 1);

            var mSingle = new DeckFilterModel(); mSingle.Loyalties.Add(y2);
            var mGe = new DeckFilterModel(); mGe.Loyalties.Add(y1);
            var mTooHigh = new DeckFilterModel(); mTooHigh.Loyalties.Add(y3);
            var mAbsent = new DeckFilterModel(); mAbsent.Loyalties.Add(mind1);
            var mAnd = new DeckFilterModel(); mAnd.Loyalties.Add(y1); mAnd.Loyalties.Add(b1);
            var mAndFail = new DeckFilterModel(); mAndFail.Loyalties.Add(y1); mAndFail.Loyalties.Add(domeNone);
            var mDomain = new DeckFilterModel(); mDomain.Loyalties.Add(domeStar1);
            Prep(mSingle, mGe, mTooHigh, mAbsent, mAnd, mAndFail, mDomain);

            Assert.IsTrue(mSingle.Matches(e), "黄忠诚 2 应满足 黄≥2");
            Assert.IsTrue(mGe.Matches(e), "黄忠诚 2 应满足 黄≥1（≥ 语义）");
            Assert.IsFalse(mTooHigh.Matches(e), "黄忠诚 2 不应满足 黄≥3");
            Assert.IsFalse(mAbsent.Matches(e), "卡没有棕忠诚 → 不应命中");
            Assert.IsTrue(mAnd.Matches(e), "黄≥1 且 蓝≥1 → 应命中（AND）");
            Assert.IsFalse(mAndFail.Matches(e), "黄≥1 且 鲜血≥1 → 卡无鲜血忠诚，不应命中");
            Assert.IsTrue(mDomain.Matches(e), "领域忠诚 星空≥1 → 应命中");
        }

        public void TestTextAndUniqueFilters()
        {
            var e = Entry(
                name: "力场法师",
                subName: "变体甲",
                subCats: new List<string> { "人类", "法师" },
                unique: "帷幕守望");

            Assert.IsTrue(new DeckFilterModel { NameQuery = "法师" }.PrepAndMatches(e), "卡名子串应命中");
            Assert.IsFalse(new DeckFilterModel { NameQuery = "猫头鹰" }.PrepAndMatches(e), "卡名不匹配不应命中");
            Assert.IsTrue(new DeckFilterModel { SubCardNameQuery = "变体" }.PrepAndMatches(e), "副卡名子串应命中");
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "法师" }.PrepAndMatches(e), "子类别任一命中即可");
            Assert.IsFalse(new DeckFilterModel { SubCategoryQuery = "吸血鬼" }.PrepAndMatches(e), "不在子类别里不应命中");
            Assert.IsTrue(new DeckFilterModel { UniqueOnly = true }.PrepAndMatches(e), "有 UniqueField → 独有卡应命中");

            var notUnique = Entry(name: "某普通卡");
            Assert.IsFalse(new DeckFilterModel { UniqueOnly = true }.PrepAndMatches(notUnique),
                "UniqueField 为空 → 独有卡筛选不应命中");
        }

        /// <summary>
        /// 【2026-11-20 用户口径】卡名 / 副卡名 / 子类别支持多个词（空格或 `/` 分隔），语义为 **AND**：
        /// 「人类/法师」＝同时具备人类与法师；「法师/人类」完全等效；「范 顿」＝卡名同时含这两个字。
        /// 负例必须展示"少一个词就不命中"（防"先切后筛"只取第一个词也过）。
        /// </summary>
        public void TestMultiTokenTextFilters()
        {
            var e = Entry(
                name: "力场法师",
                subName: "变体甲",
                subCats: new List<string> { "人类", "法师" });

            // ① 卡名：空格分隔，两字都在 ⇒ 命中；少一个 ⇒ 不命中
            Assert.IsTrue(new DeckFilterModel { NameQuery = "力 法" }.PrepAndMatches(e),
                "卡名「力 法」应命中（同时含这两个字）");
            Assert.IsTrue(new DeckFilterModel { NameQuery = "法师 力场" }.PrepAndMatches(e),
                "卡名词序无关（法师 力场 也应命中）");
            Assert.IsFalse(new DeckFilterModel { NameQuery = "力 猫" }.PrepAndMatches(e),
                "卡名缺其中一字不应命中（不能只按第一个词筛）");

            // ② 副卡名：同一套 AND 语义
            Assert.IsTrue(new DeckFilterModel { SubCardNameQuery = "变 甲" }.PrepAndMatches(e),
                "副卡名「变 甲」应命中");
            Assert.IsFalse(new DeckFilterModel { SubCardNameQuery = "变 乙" }.PrepAndMatches(e),
                "副卡名缺一字不应命中");

            // ③ 子类别：`/` 与空格都算分隔符，且顺序无关
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "人类/法师" }.PrepAndMatches(e),
                "子类别「人类/法师」应命中（同时具备）");
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "法师/人类" }.PrepAndMatches(e),
                "子类别「法师/人类」与「人类/法师」等效");
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "人类 法师" }.PrepAndMatches(e),
                "空格分隔的多子类别同样生效");
            Assert.IsFalse(new DeckFilterModel { SubCategoryQuery = "人类/法师/吸血鬼" }.PrepAndMatches(e),
                "多出的「吸血鬼」不具备 ⇒ 整条不命中（AND 不得退化成 OR）");
            Assert.IsFalse(new DeckFilterModel { SubCategoryQuery = "人类/吸血鬼" }.PrepAndMatches(e),
                "只有人类没有吸血鬼 ⇒ 不命中");

            // ④ 单词查询保持原行为（子串匹配）
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "法" }.PrepAndMatches(e), "单字仍是子串匹配");
            Assert.IsTrue(new DeckFilterModel { NameQuery = "" }.PrepAndMatches(e), "空查询不启用该条件");
            Assert.IsTrue(new DeckFilterModel { SubCategoryQuery = "   " }.PrepAndMatches(e), "纯空格不启用该条件");
        }

        public void TestColorFilter()
        {
            var brown = Entry(colors: new List<int> { (int)CardColor.Brown });
            var multi = Entry(colors: new List<int> { (int)CardColor.Red, (int)CardColor.Blue });

            var mRed = new DeckFilterModel { ColorFilter = (int)CardColor.Red };
            var mBrown = new DeckFilterModel { ColorFilter = (int)CardColor.Brown };
            var mYellow = new DeckFilterModel { ColorFilter = (int)CardColor.Yellow };
            Prep(mRed, mBrown, mYellow);

            Assert.IsTrue(mRed.Matches(multi), "红/蓝 卡应命中『红』（颜色集合包含）");
            Assert.IsFalse(mRed.Matches(brown), "棕卡不应命中『红』");
            Assert.IsTrue(mBrown.Matches(brown), "棕卡应命中『棕』");
            Assert.IsFalse(mYellow.Matches(brown), "棕卡不应命中『黄』");
            Assert.IsTrue(new DeckFilterModel { ColorFilter = -1 }.PrepAndMatches(brown), "颜色不限时应命中任何卡");
        }

        public void TestOrganizationFilter()
        {
            var e = Entry(org: "帷幕守望");
            var empty = Entry(org: "");

            Assert.IsTrue(new DeckFilterModel { OrganizationQuery = "帷幕守望" }.PrepAndMatches(e), "组织精确匹配应命中");
            Assert.IsFalse(new DeckFilterModel { OrganizationQuery = "方碑序列" }.PrepAndMatches(e), "组织不同不应命中");
            Assert.IsFalse(new DeckFilterModel { OrganizationQuery = "帷幕" }.PrepAndMatches(e), "组织为精确匹配，前缀不应命中");
            Assert.IsTrue(new DeckFilterModel { OrganizationQuery = "" }.PrepAndMatches(empty), "组织不限时应命中空组织卡");
        }

        public void TestEmptyConditionsAreNoOp()
        {
            var m = new DeckFilterModel();
            m.PrepareForSearch();
            Assert.IsFalse(m.HasStructured, "全部条件为空时 HasStructured 应为 false");
            Assert.IsTrue(m.Matches(Entry()), "无条件应命中任意卡");
            Assert.IsTrue(m.MatchesUid(Entry()), "编号查询为空应视为命中（保持原行为）");
        }

        public void TestUidMatchesFileStem()
        {
            var e = Entry(stem: "jc001_tonglingmaotouying");
            var m = new DeckFilterModel { UidQuery = "jc001" };
            m.PrepareForSearch();
            Assert.IsTrue(m.MatchesUid(e), "编号子串应命中小写化的文件名");
            var m2 = new DeckFilterModel { UidQuery = "  JC  " };
            m2.PrepareForSearch();
            Assert.IsTrue(m2.MatchesUid(e), "编号查询应裁剪空白并 ASCII 折叠后匹配");
            var m3 = new DeckFilterModel { UidQuery = "bq" };
            m3.PrepareForSearch();
            Assert.IsFalse(m3.MatchesUid(e), "不匹配的编号不应命中");
        }

        /// <summary>
        /// 【2026-11-29 用户口径】顶部搜索框＝**全字段全文检索**：
        /// 卡号/卡名/副卡名/类别/领域/颜色/组织/子类别/效果文，任一处出现该词即命中；
        /// 空格分词、词间 AND（少一个词就不命中）；单字仍是子串匹配。
        /// </summary>
        public void TestKeywordQueryCoversAllFields()
        {
            var e = Entry(
                stem: "JC004_lichangfashi",
                name: "力场法师",
                subName: "变体甲",
                subCats: new List<string> { "人类", "法师" },
                cat: (int)CardCategory.Character,
                domains: new List<int> { (int)MagicDomain.Mind },
                colors: new List<int> { (int)CardColor.Yellow },
                org: "帷幕守望");
            e.EffectText = "不能被装备结附 持续：若你的资产区具有【心心】，则获得［白眼］。";

            // 逐字段：任一字段命中即算命中
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "jc004" }.PrepAndMatches(e), "卡号（文件名）应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "法师" }.PrepAndMatches(e), "卡名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "变体" }.PrepAndMatches(e), "副卡名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "角色" }.PrepAndMatches(e), "类别名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "心灵" }.PrepAndMatches(e), "领域名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "黄" }.PrepAndMatches(e), "颜色名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "帷幕" }.PrepAndMatches(e), "组织名应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "人类" }.PrepAndMatches(e), "子类别应命中");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "结附" }.PrepAndMatches(e), "效果文应命中");

            // 词间 AND：两个词都得有；少一个即不命中
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "jc004 结附" }.PrepAndMatches(e),
                "卡号 + 效果文关键字应命中（词间 AND）");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "结附 jc004" }.PrepAndMatches(e), "词序无关");
            Assert.IsFalse(new DeckFilterModel { KeywordQuery = "jc004 吸血鬼" }.PrepAndMatches(e),
                "缺其中一个词不应命中（AND 不得退化成 OR）");

            // 空 / 纯空格＝该条件不启用
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "" }.PrepAndMatches(e), "空关键字不启用该条件");
            Assert.IsTrue(new DeckFilterModel { KeywordQuery = "   " }.PrepAndMatches(e), "纯空格不启用该条件");
        }

        /// <summary>
        /// 【2026-11-29 用户口径】「卡包」过滤＝索引文件名前缀（`JC012_xx` 以 `JC` 开头）。
        /// 秘社编号（`MSJC…`）**不是** `JC` 开头，天然不会被「基础」误命中。
        /// </summary>
        public void TestPackPrefixFilter()
        {
            var jc = Entry(stem: "JC012_lichangfashi");
            var ms = Entry(stem: "MSJC012_aifuluode");

            var basic = new DeckFilterModel { PackPrefix = "JC" };
            var any = new DeckFilterModel { PackPrefix = "" };
            Prep(basic, any);

            Assert.IsTrue(basic.Matches(jc), "「基础（JC）」应命中 JC 包的卡");
            Assert.IsFalse(basic.Matches(ms), "「基础（JC）」不应命中秘社卡（编号以 MSJC 开头）");
            Assert.IsTrue(any.Matches(ms), "「不限」应命中任何卡");

            // 九个卡包前缀与显示名一一对应（`CardCode` 是唯一真源，下拉由此生成）
            Assert.AreEqual(9, Script.IO.CardCode.PackCodes.Length, "卡包前缀应有 9 个");
            Assert.AreEqual("基础", Script.IO.CardCode.PackNameOf("JC"), "JC → 基础");
            Assert.AreEqual("霸回", Script.IO.CardCode.PackNameOf("BH"), "BH → 霸回");
        }

        /// <summary>
        /// 【2026-12-01 用户口径】费用档位：每个真实费用各一档（无费用 → 0..9 → 19），默认全选不筛；
        /// 10~18 卡池没有该费用的卡，不设档；被 UI 宽度裁掉的档位既不展示也不参与筛选。
        /// </summary>
        public void TestCostSlotsFilter()
        {
            var c3 = Entry(); c3.Cost = 3;
            var c7 = Entry(); c7.Cost = 7;
            var c19 = Entry(); c19.Cost = 19;
            var c0 = Entry(); c0.Cost = 0;
            var cNeg = Entry(); cNeg.Cost = -1;
            var c12 = Entry(); c12.Cost = 12;   // 10~18：卡池无此费用

            // 档位表本身：无费用排最前、19 是唯一超高档、10~18 不设档
            Assert.AreEqual(12, DeckFilterModel.CostSlotCount, "档位数＝无费用 + 0..9 + 19");
            Assert.AreEqual(-1, DeckFilterModel.CostSlotValue(0), "第一档＝无费用");
            Assert.AreEqual(19, DeckFilterModel.CostSlotValue(DeckFilterModel.CostSlotCount - 1), "最后一档＝19");
            Assert.AreEqual(4, DeckFilterModel.CostSlotIndex(3), "费用 3 的档位下标");
            Assert.AreEqual(-1, DeckFilterModel.CostSlotIndex(10), "10 费无卡，不设档位");
            Assert.AreEqual("无费用", DeckFilterModel.CostSlotLabel(0), "第一档文案＝无费用");
            Assert.AreEqual("19", DeckFilterModel.CostSlotLabel(DeckFilterModel.CostSlotCount - 1), "最后一档文案＝19");

            var all = new DeckFilterModel();          // 默认全选
            all.PrepareForSearch();
            foreach (var e in new[] { c3, c7, c19, c0, cNeg, c12 })
                Assert.IsTrue(all.Matches(e), "默认全选时费用条件不启用，任何费用都应命中");

            var only3 = new DeckFilterModel();
            only3.SetAllCostSlots(false);
            only3.CostSlots[DeckFilterModel.CostSlotIndex(3)] = true;   // 费用 3
            only3.PrepareForSearch();
            Assert.IsTrue(only3.Matches(c3), "只选「3」应命中费用 3");
            Assert.IsFalse(only3.Matches(c7), "只选「3」不应命中费用 7");
            Assert.IsFalse(only3.Matches(c0), "只选「3」不应命中费用 0");
            Assert.IsFalse(only3.Matches(cNeg), "只选「3」不应命中无费用（-1）");

            var no3 = new DeckFilterModel();
            no3.CostSlots[DeckFilterModel.CostSlotIndex(3)] = false;    // 关掉「3」
            no3.PrepareForSearch();
            Assert.IsFalse(no3.Matches(c3), "关掉「3」应排除费用 3");
            Assert.IsTrue(no3.Matches(c7), "关掉「3」不影响其它档位");

            var onlyNoCost = new DeckFilterModel();
            onlyNoCost.SetAllCostSlots(false);
            onlyNoCost.CostSlots[0] = true;                              // 无费用（x 图元）
            onlyNoCost.PrepareForSearch();
            Assert.IsTrue(onlyNoCost.Matches(cNeg), "只选无费用档应命中 -1");
            Assert.IsFalse(onlyNoCost.Matches(c0), "无费用档不应命中 0 费");

            var onlyZero = new DeckFilterModel();
            onlyZero.SetAllCostSlots(false);
            onlyZero.CostSlots[DeckFilterModel.CostSlotIndex(0)] = true;
            onlyZero.PrepareForSearch();
            Assert.IsTrue(onlyZero.Matches(c0), "只选 0 费档应命中 0 费");
            Assert.IsFalse(onlyZero.Matches(cNeg), "0 费档不应命中无费用");

            var only19 = new DeckFilterModel();
            only19.SetAllCostSlots(false);
            only19.CostSlots[DeckFilterModel.CostSlotCount - 1] = true;
            only19.PrepareForSearch();
            Assert.IsTrue(only19.Matches(c19), "只选 19 费档应命中 19");
            Assert.IsFalse(only19.Matches(c7), "19 费档不再吞掉 7 费（旧「7+」口径已废）");

            // 界面放不下 ⇒ 从最高费用端裁档：裁掉的档位退出筛选（放行），展示的档位继续生效
            var trimmed = new DeckFilterModel();
            trimmed.SetAllCostSlots(false);
            trimmed.ActiveCostSlotCount = 5;   // 只剩 无费用/0/1/2/3
            trimmed.PrepareForSearch();
            Assert.IsFalse(trimmed.Matches(c3), "仍在展示的「3」档应继续生效");
            Assert.IsTrue(trimmed.Matches(c7), "被裁掉的「7」档不应再过滤（看不见就不能筛）");
            Assert.IsTrue(trimmed.Matches(c19), "被裁掉的最高档应放行");
            Assert.IsTrue(trimmed.Matches(c12), "10~18 无档位，恒放行");

            var m = new DeckFilterModel();
            m.InvertCostSlots();
            Assert.IsFalse(m.CostSlots[0], "反选后「无费用」应变为未选");
            m.SetAllCostSlots(true);
            Assert.IsTrue(m.AllCostSlotsSelected, "全选后应回到「不筛」状态");
        }

        // ==================== 真实索引一致性（需 Cards/card_index.json） ====================
        public void TestRealIndexLoadsAndCounts()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(),
                "卡池索引未加载成功：请确认 Cards/card_index.json 存在（重跑 res://Script/Tools/CardIndexRunner.cs 生成）");
            Assert.AreEqual(667, CardSearchIndex.Count, "索引条目数应为 667（玩家卡；2026-10-20 删掉误导出的 Cards/Data/PlayerCards/DQ/ 后由 698 降为 667）");

            // 抽查 JC004 力场法师：黄忠诚 2、类别=角色、有心灵领域
            DeckSearchIndexEntry jc004 = null;
            foreach (var c in CardSearchIndex.Cards)
                if (c.UID == "JC004_lichangfashi") { jc004 = c; break; }
            Assert.IsNotNull(jc004, "索引里应能找到 JC004_lichangfashi");
            Assert.AreEqual((int)CardCategory.Character, jc004.CategoryFlagValue, "JC004 类别应为角色");
            Assert.IsTrue(jc004.ColorLoyalties != null && jc004.ColorLoyalties.Count == 1, "JC004 应恰有 1 条颜色忠诚");
            Assert.AreEqual((int)CardColor.Yellow, jc004.ColorLoyalties[0].Value, "JC004 颜色忠诚应为黄");
            Assert.AreEqual(2, jc004.ColorLoyalties[0].Amount, "JC004 黄忠诚点数应为 2");
        }

        public void TestRealIndexFilterCounts()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引未加载成功（见上一条用例说明）");
            var cards = CardSearchIndex.Cards;

            // 类别位掩码"包含"的关键证据：
            //   角色 = 纯角色 368 + 角色|附属 复合 4 + 指示物角色 9 = 381
            //   附属 = 纯附属 140 + 角色|附属 复合 4 + 指示物附属 2 = 146
            // 历史 A：XQ030 阿瓦隆岛的迷雾 在 0c20771（批M）把 CategoryFlag 由 1 改正为 4（卡文「结附于本方秘社」
            //         ⇒ 是结附在秘社上的附属，不是角色）⇒ 角色 373→372、附属 143→144。
            // 历史 B：13baee77（LC 秘社批2）把 TK003 警察 的 CategoryFlag 由 0 改为 33（角色|指示物），
            //         但 Cards/card_index.json 那次没跟着重生成（GeneratedAt 停在 2026-11-08 00:10:38），
            //         直到 2026-11-11 Web 导出脚本（每次强制重建索引）才把这条改动带出来 ⇒ 角色回到 373、附属仍 144。
            // 历史 C：fb5ce7c7（2026-11-15 用户裁定「指示物的类别规定早已存在，模板卡不符合即为填入错误」）
            //         把 8 张指示物角色（TK001/004/005/006/008/009/010/013）由 0 补成 33、
            //         2 张指示物附属（TK002 黄昏界域 / TK012 网站，都是「结附于地区」）由 0 补成 36；
            //         TK007 先手标志 / TK011 修格斯的核心区 按裁定「暂缓」，保持 0。
            //         索引直到 2026-11-18 12:19 的 Web 导出才重建带出这 10 条 ⇒ 角色 373→381、附属 144→146
            //         （其余断言——无领域/星空/独有/人类/颜色/组织/编号——均未变，故只动这两处）。
            // ⚠ 索引是构建产物：只改 .tres 不重建索引 = 静默错数据。本用例再变红时，先比 .tres 的 CategoryFlag，
            //   别拿 git checkout 把索引退回去（那只是把偏差藏起来）。
            // 历史 D（2026-11-20）：LC030_Jluobocihaidiao 的 `.tres` 早写了 `UniqueField = "J·罗伯茨"`
            //   （卡名 =「J·罗伯茨，“海雕”」），但索引一直没带出来；本轮 Web 导出强制重建索引后补齐
            //   ⇒ 独有卡 31→32（其余断言未变）。判据以 `.tres` 为准，已核对。
            // 历史 E（2026-11-21）：远端 39aed1cb 把 UniqueField 回填到 180+ 张卡；本轮 Web 导出强制重建
            //   索引后独有卡 32→181。`.tres` 里非空 UniqueField 共 184 张，其中 3 张（ZHJZ065/ZHWM026/
            //   ZHWM048）和 DQ 等 70 张一样不在索引生成范围内，故守门按索引口径取 181（其余计数未变）。
            Assert.AreEqual(381, CountMatches(cards, new DeckFilterModel { CategoryMask = (int)CardCategory.Character }),
                "『角色』应命中 381 张（含 4 张角色|附属 复合卡 + 9 张 TK 角色|指示物）");
            Assert.AreEqual(146, CountMatches(cards, new DeckFilterModel { CategoryMask = (int)CardCategory.Attachment }),
                "『附属』应命中 146 张（含 4 张复合卡 + 2 张 TK 附属|指示物）");
            Assert.AreEqual(312, CountMatches(cards, new DeckFilterModel { DomainFilter = DeckFilterModel.DomainNone }),
                "『无领域』应为 312 张（删掉 27 张误导出的 DQ 地区卡后由 339 降为 312）");
            Assert.AreEqual(91, CountMatches(cards, new DeckFilterModel { DomainFilter = (int)MagicDomain.Star }),
                "『星空』应为 91 张（删掉误导出的 DQ 目录后由 92 降为 91）");
            Assert.AreEqual(181, CountMatches(cards, new DeckFilterModel { UniqueOnly = true }),
                "仅独有卡应为 181 张（索引口径；39aed1cb 回填后由 32 涨上来）");
            Assert.AreEqual(214, CountMatches(cards, new DeckFilterModel { SubCategoryQuery = "人类" }),
                "子类别含『人类』应为 214 张");
            Assert.AreEqual(72, CountMatches(cards, new DeckFilterModel { ColorFilter = (int)CardColor.Red }),
                "颜色『红』应为 72 张");
            Assert.AreEqual(123, CountMatches(cards, new DeckFilterModel { ColorFilter = (int)CardColor.Brown }),
                "颜色『棕』应为 123 张（删掉 31 张误导出的 DQ 卡后由 154 降为 123）");
            Assert.AreEqual(70, CountMatches(cards, new DeckFilterModel { OrganizationQuery = "帷幕守望" }),
                "组织『帷幕守望』应为 70 张");
        }

        /// <summary>编号搜索行为不变：含 jc 应为 135 张（等同改造前的文件名子串过滤）。</summary>
        public void TestRealIndexUidCount()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引未加载成功");
            var m = new DeckFilterModel { UidQuery = "jc" };
            m.PrepareForSearch();
            int n = 0;
            foreach (var c in CardSearchIndex.Cards)
                if (m.MatchesUid(c)) n++;
            Assert.AreEqual(135, n, "编号含 jc 应为 135 张（原按文件名搜索行为不变）");
        }

        public void TestImportedSubtitlesMatchResourcesExportsAndSearchIndex()
        {
            using var manifest = System.Text.Json.JsonDocument.Parse(
                FileAccess.GetFileAsString("res://Cards/subtitle_import.json"));
            using var exported = System.Text.Json.JsonDocument.Parse(
                FileAccess.GetFileAsString("res://Cards/card_templates.json"));
            var exports = new Dictionary<string, string>();
            foreach (var card in exported.RootElement.GetProperty("Templates").EnumerateArray())
                exports[card.GetProperty("UID").GetString()] = card.GetProperty("SubCardName").GetString();
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "副卡名检索需要已更新索引");
            int players = 0, areas = 0, councils = 0;
            foreach (var card in manifest.RootElement.GetProperty("imported").EnumerateArray())
            {
                string uid = card.GetProperty("uid").GetString();
                string subtitle = card.GetProperty("subtitle").GetString();
                var data = ResourceLoader.Load<Script.Data.Cards.BaseCardData>(
                    "res://" + card.GetProperty("path").GetString());
                Assert.IsNotNull(data, uid + " 资源加载");
                Assert.AreEqual(subtitle, data.SubCardName, uid + " 副卡名应完整保留");
                Assert.AreEqual(card.GetProperty("cardName").GetString(), data.CardName, uid + " 主卡名应保留");
                Assert.IsTrue(exports.ContainsKey(uid), uid + " 应进入模板导出");
                Assert.AreEqual(subtitle, exports[uid], uid + " 导出副卡名");
                if (data is Script.Data.Cards.AreaCardData) { areas++; continue; }
                if (data is Script.Data.Cards.CouncilCardData) { councils++; continue; }
                players++;
                // 转变面不进入构筑索引。
                if (uid.StartsWith("ZH", System.StringComparison.Ordinal)) continue;
                var entry = CardSearchIndex.Cards.Find(e => e.UID == uid);
                Assert.IsNotNull(entry, uid + " 应进入构筑索引");
                Assert.IsTrue(new DeckFilterModel { SubCardNameQuery = subtitle }.PrepAndMatches(entry),
                    uid + " 应能通过真实副卡名检索");
            }
            Assert.IsTrue(players > 0 && areas > 0 && councils > 0, "三类卡均应覆盖");
        }

        /// <summary>
        /// 【2026-11-29 用户口径】效果文必须真的进了索引（否则顶部搜索框搜效果文永远 0 结果）。
        /// 判据以 **`.tres` 的 `Effects`** 为准：JC001 的效果文里有「结附」二字，卡名里没有。
        /// ⚠ 本用例变红时先看 `Cards/card_index.json` 是不是没重建（`EffectText` 字段为空）。
        /// </summary>
        public void TestRealIndexEffectTextSearch()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引未加载成功");

            var jc001 = CardSearchIndex.Cards.Find(e => e.UID == "JC001_tonglingmaotouying");
            Assert.IsNotNull(jc001, "索引里应能找到 JC001");
            Assert.IsTrue(!string.IsNullOrEmpty(jc001.EffectText),
                "索引条目必须带 EffectText（空 ⇒ 索引是旧的，请重跑 CardIndexRunner）");

            var m = new DeckFilterModel { KeywordQuery = "结附" };
            m.PrepareForSearch();
            int n = 0;
            bool hitJc001 = false;
            foreach (var c in CardSearchIndex.Cards)
            {
                if (!m.Matches(c)) continue;
                n++;
                if (c.UID == "JC001_tonglingmaotouying") hitJc001 = true;
            }
            Assert.IsTrue(n > 0 && n < CardSearchIndex.Count, $"按效果文「结附」应命中一部分卡（实际 {n}）");
            Assert.IsTrue(hitJc001, "JC001 的效果文含「结附」，应被关键字搜索命中");
        }

        // ==================== 辅助 ====================

        private static int CountMatches(List<DeckSearchIndexEntry> cards, DeckFilterModel m)
        {
            m.PrepareForSearch();
            int n = 0;
            foreach (var c in cards)
                if (m.MatchesUid(c) && m.Matches(c)) n++;
            return n;
        }

        private static void Prep(params DeckFilterModel[] models)
        {
            foreach (var m in models) m.PrepareForSearch();
        }

        private static LoyaltyCond Cond(bool isColor, int value, int amount)
            => new LoyaltyCond { IsColor = isColor, Value = value, Amount = amount };

        /// <summary>构造一条已折叠（模拟 CardSearchIndex.Prepare 之后）的索引条目。</summary>
        private static DeckSearchIndexEntry Entry(
            string stem = "test_stem",
            string name = "",
            string subName = "",
            string unique = "",
            int cat = 0,
            List<string> subCats = null,
            List<int> domains = null,
            List<int> colors = null,
            string org = "",
            List<LoyaltyEntry> colorLoyalties = null,
            List<LoyaltyEntry> domainLoyalties = null,
            int inv = 0, int str = 0, int pow = 0, int def = -1,
            int fsInv = 0, int fsStr = 0, int fsPow = 0)
        {
            var e = new DeckSearchIndexEntry
            {
                FileStem = stem,
                CardName = name,
                SubCardName = subName,
                UniqueField = unique,
                CategoryFlagValue = cat,
                Organization = org,
                Colors = colors ?? new List<int>(),
                MagicDomains = domains ?? new List<int>(),
                ColorLoyalties = colorLoyalties ?? new List<LoyaltyEntry>(),
                DomainLoyalties = domainLoyalties ?? new List<LoyaltyEntry>(),
                Investigation = inv,
                Strength = str,
                Power = pow,
                Defense = def,
                FirstStrikeInvestigation = fsInv,
                FirstStrikeStrength = fsStr,
                FirstStrikePower = fsPow,
                SubCategories = subCats ?? new List<string>(),
                // 折叠字段与 CardSearchIndex.Prepare 保持一致
                FileStemFold = WebSafeText.ToLowerAscii(stem),
                NameFold = WebSafeText.ToLowerAscii(name ?? ""),
                SubCardNameFold = WebSafeText.ToLowerAscii(subName ?? ""),
                SubCategoriesFold = new List<string>(),
            };
            if (subCats != null)
                foreach (var s in subCats) e.SubCategoriesFold.Add(WebSafeText.ToLowerAscii(s));
            return e;
        }
    }

    /// <summary>测试小工具：一行内完成 PrepareForSearch + Matches。</summary>
    internal static class DeckFilterModelTestExt
    {
        public static bool PrepAndMatches(this DeckFilterModel m, DeckSearchIndexEntry e)
        {
            m.PrepareForSearch();
            return m.Matches(e);
        }
    }
}
