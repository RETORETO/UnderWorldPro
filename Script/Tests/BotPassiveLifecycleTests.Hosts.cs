using System.Linq;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotPassiveLifecycleTests
    {
        // 每份附属独立贡献数值。布尔词条和类别须保留到最后一份来源离场。
        private static void CheckHost(string uid, int defense = 0, string icons = "", int trauma = 0,
            string keywords = "", string category = null, int kill = 0, int actions = 0,
            int deaths = 0, string mark = null, int guard = 0)
        {
            var g = JzWmFixture.Game();
            var host = Field(g, Probe("host", "人类", "吸血鬼"));
            var neighbor = Field(g, Probe("neighbor", "人类", "吸血鬼"));
            var template = Load(uid[..2], uid);
            CardInstance Add()
            {
                var piece = g.CardManager.CreateCardInstance(template, 1);
                g.ZoneManager.AttachAndRegister(piece, host);
                Assert.AreEqual(host.UID, piece.AttachedTo?.UID);
                return piece;
            }
            void Expect(int n) => Stable(g, () =>
            {
                foreach (var h in new[] {host, neighbor})
                {
                    int count = h == host ? n : 0;
                    foreach (var kw in keywords.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
                        Assert.AreEqual(count > 0, h.HasActiveKeyword(kw), kw);
                    Assert.AreEqual(count * guard, h.GetAttribute("护卫"), "护卫");
                    if (mark != null) continue; // 同牌的常驻部分由独立用例核对
                    Assert.AreEqual(20 + count * defense, h.CurrentDefense, "防御");
                    Assert.AreEqual(count * trauma, h.GetAttribute("创伤"), "创伤");
                    Assert.AreEqual(count * kill, h.GetAttribute("杀伤"), "杀伤");
                    foreach (var name in new[] { "黑刀", "白刀", "黑星", "白星", "黑眼", "白眼" })
                        Assert.AreEqual(count * icons.Split(' ').Count(k => k == name), Icons(h, name), name);
                    if (category != null) Assert.AreEqual(count > 0, h.HasSubCategory(category), category);
                    if (actions != 0) Assert.AreEqual(count * actions, g.EffectEngine.GetGrantedAbilities(h).Count, "行动");
                    if (deaths != 0) Assert.AreEqual(count * deaths, g.EffectEngine.GetGrantedDeathTriggers(h).Count, "死亡触发");
                }
            });
            Expect(0);
            var a = Add();
            if (mark != null)
            {
                Expect(0);
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, mark, 1);
            }
            Expect(1);
            if (!string.IsNullOrWhiteSpace(template.UniqueField))
            {
                g.ZoneManager.MoveToHand(a, 1);
                Expect(0);
                g.ZoneManager.AttachAndRegister(a, host);
                Expect(1);
                g.ZoneManager.MoveToGraveyard(a, 1);
                Expect(0);
                return;
            }
            var b = Add();
            Expect(2);
            g.ZoneManager.MoveToHand(a, 1);
            Expect(1);
            if (mark != null)
            {
                CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, mark);
                Expect(0);
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, mark, 1);
                Expect(1);
            }
            g.ZoneManager.MoveToGraveyard(b, 1);
            Expect(0);
        }

        public void TestGrant_BH006_2_GrantHostZhiMou() => CheckHost("BH006_shuijingqiu", keywords: "智谋");
        public void TestGrant_BH013_1_GrantHostBladeDefenseWeiMing() => CheckHost("BH013_xingyedejueyi", 2, "黑刀", keywords: "威名");
        public void TestGrant_BH014_2_HostPowerDefenseRenownHunter() => CheckHost("BH014_budongmingwangwenshen", 1, "黑星", keywords: "威名", category: "猎手");
        public void TestGrant_BQ022_2_GrantHostBlade() => CheckHost("BQ022_hejinzhihu", 0, "黑刀");
        public void TestGrant_BQ040_1_GrantHostDefenseAndBlade() => CheckHost("BQ040_xianxue", 1, "黑刀");
        public void TestGrant_BQ110_2_GrantHostBladeWhiteStarTrauma1() => CheckHost("BQ110_M16buqiang", 0, "黑刀 白星", trauma: 1);
        public void TestGrant_BQ111_2_GrantHostDefenseAndDeathTrigger() => CheckHost("BQ111_shenghuafangdumianju", 1, deaths: 1);
        public void TestGrant_CQ015_2_GrantBladesAndAbility() => CheckHost("CQ015_yuantuabishuangjian", 0, "黑刀 黑刀", trauma: 2, actions: 1);
        public void TestGrant_CQ023_2_GrantToHost() => CheckHost("CQ023_duangangjian", 1, "黑刀 黑星", keywords: "领袖");
        public void TestGrant_CQ038_2_GrantToHost() => CheckHost("CQ038_tianzhicongyun", 0, "黑刀 黑星", keywords: "声望");
        public void TestGrant_JC019_1_GrantBlackBladeAndAbility() => CheckHost("JC019_mierdundezhenmoqiang", 0, "黑刀", actions: 1);
        public void TestGrant_JC073_A_GrantWhiteEyeAndBarrierToHost() => CheckHost("JC073_suzubumengwang", 0, "白眼", keywords: "屏障");
        public void TestGrant_JC082_A_LendGrantWhiteEye() => CheckHost("JC082_suoyazhishu", 0, "白眼");
        public void TestGrant_JC089_A_CursedHostGrants() => CheckHost("JC089_duxuezuzhou", -1, "白刀 黑刀", keywords: "威名");
        public void TestGrant_JC116_B_GrantBlackBladeToHost() => CheckHost("JC116_keertejumangzuolun", 0, "黑刀");
        public void TestGrant_JZ021_1_GrantFairySubCategory() => CheckHost("JZ021_xianzizhiyiciqing", category: "仙灵");
        public void TestGrant_JZ039_1_GrantToHost() => CheckHost("JZ039_emociqing", 0, "黑刀", category: "恶魔", kill: 1);
        public void TestGrant_LC025_2_GrantBlackBladeAndTrauma() => CheckHost("LC025_baiyinbishou", 0, "黑刀", trauma: 1);
        public void TestGrant_WM020_1_HostIconsAndDefense() => CheckHost("WM020_aodexiusiExingwaiguge", 1, "黑刀 黑刀");
        public void TestGrant_WM020_2_HostManeuverIfSecret() => CheckHost("WM020_aodexiusiExingwaiguge", keywords: "机动", mark: "隐秘");
        public void TestGrant_WM020_3_HostGuardIfExposed() => CheckHost("WM020_aodexiusiExingwaiguge", guard: 2, mark: "暴露");
        public void TestGrant_XG012_2_HostManeuver() => CheckHost("XG012_shouxingbianhua", keywords: "机动", mark: "隐秘");
        public void TestGrant_WM038_1_HostGainsCultist() => CheckHost("WM038_xintulaoyin", category: "邪教徒");
        public void TestGrant_WM064_2_HostGrants() => CheckHost("WM064_jumangwenshen", 2, "黑眼 黑刀 黑刀 黑星", keywords: "领袖 声望", category: "罪犯");
        public void TestGrant_XG012_2_HostIconsAndBat() => CheckHost("XG012_shouxingbianhua", 0, "白刀 黑刀", category: "蝙蝠");
        public void TestGrant_XQ014_A_GrantHostDefenseAndBlade() => CheckHost("XQ014_xianxue", 1, "黑刀");
        public void TestGrant_XQ047_2_GrantHostDefense() => CheckHost("XQ047_fangdanzhanshubeixin", 1);
    }
}
