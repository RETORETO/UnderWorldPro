using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotPassiveLifecycleTests
    {
        // 卡文预期独立于运行中的 EffectData。区分卡面固有词条与区域内实际授予。
        private static void CheckGrant(string uid, string zone, string value, string mark = null)
        {
            var g = JzWmFixture.Game();
            if (uid.StartsWith("JZ018_"))
            {
                Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")));
                Assert.IsTrue(g.CardManager.TransformCard(CouncilMarks.GetCouncil(g.ZoneManager, 1)));
                Field(g, Probe("fairy", "仙灵"));
            }
            var c = g.CardManager.CreateCardInstance(Load(uid[..2], uid), 1);
            bool locked = value == "!CannotMoveWhileUnattached", blanks = uid.StartsWith("WM067_");
            var host = zone == "角色" ? Field(g, Probe("host", "人类")) : null;
            void Enter()
            {
                switch (zone)
                {
                    case "手牌": g.ZoneManager.MoveToHand(c, 1); break;
                    case "场上":
                        Assert.IsTrue(g.CardManager.MoveCardToArea(c, Area(g), 1), "离场时不拦截放置进场");
                        if (blanks) c.SetTapped(true);
                        break;
                    case "角色": g.ZoneManager.AttachAndRegister(c, host); break;
                    case "地区": g.ZoneManager.AttachAndRegister(c, null, Area(g)); break;
                    case "秘社": g.ZoneManager.AttachAndRegister(c, CouncilMarks.GetCouncil(g.ZoneManager, 1)); break;
                    default: throw new System.ArgumentException(zone);
                }
                Assert.AreEqual(zone == "场上" ? CardZone.AreaZone : zone == "手牌" ? CardZone.Hand :
                    CardZone.AttachedZone, c.CurrentZone, uid);
            }

            void Expect(bool on, string step) => Stable(g, () =>
            {
                string hint = $"{uid} {zone} {value} {step}";
                if (locked)
                {
                    Assert.AreEqual(on, c.IsExertingEffects, hint);
                    if (on)
                    {
                        string old = c.ZoneDetailId; // 混乱可能改变进场地
                        Assert.IsFalse(g.CardManager.MoveCardToArea(c, old == Area(g) ? Area(g, 1) : Area(g)), hint);
                        Assert.AreEqual(old, c.ZoneDetailId, hint);
                    }
                }
                else if (value.StartsWith("!"))
                    Assert.AreEqual(on, c.HasStaticFlag(System.Enum.Parse<StaticKind>(value[1..])), hint);
                else if (char.IsDigit(value[^1]))
                    Assert.AreEqual(on ? value[^1] - '0' : 0, c.GetAttribute(value[..^1]), hint);
                else
                {
                    Assert.AreEqual(on, c.GrantedKeywords.Contains(value), hint);
                    if (on) Assert.IsTrue(c.HasActiveKeyword(value), hint);
                }
            });

            Expect(false, "尚未进入");
            Enter();
            Expect(mark == null, "进入");
            if (mark != null)
            {
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, mark, 1);
                Expect(false, "仅对手有标志");
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, mark, 2);
                Expect(true, "本方两个标志");
                if (blanks)
                {
                    c.SetTapped(false);
                    Expect(false, "未横置时封锁隐秘");
                    c.SetTapped(true);
                    Expect(true, "横置解除封锁");
                }
                CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, mark, 1);
                Expect(true, "本方仍有一个");
                CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, mark);
                Expect(false, "移除最后一个");
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, mark, 1);
                Expect(true, "恢复");
            }
            // 回手也能让永恒附属离场，避免其移墓替代使测试没有真正离区。
            void Leave()
            {
                if (zone == "手牌") g.ZoneManager.MoveToGraveyard(c, 1);
                else g.ZoneManager.MoveToHand(c, 1);
                Assert.AreEqual(zone == "手牌" ? CardZone.Graveyard : CardZone.Hand, c.CurrentZone, uid);
            }
            Leave();
            Expect(false, "离区");
            Enter();
            Expect(true, "再入");
            Leave();
            Expect(false, "再次离区");
        }

        public void TestGrant_BH001_1a_ZhiMouKeyword() => CheckGrant("BH001_xunilangyouzhe", "场上", "智谋");
        public void TestGrant_BH002_1a_ZhiMouKeyword() => CheckGrant("BH002_tiancaimagelite", "场上", "智谋");
        public void TestGrant_BH007_1_Public() => CheckGrant("BH007_quanjishou", "手牌", "公开");
        public void TestGrant_BH007_2a_WeiMingKeyword() => CheckGrant("BH007_quanjishou", "场上", "威名");
        public void TestGrant_BH009_1_NonAsset() => CheckGrant("BH009_xianqinshiren", "手牌", "非资产");
        public void TestGrant_BH010_1a_WeiMingKeyword() => CheckGrant("BH010_moqidadang", "场上", "威名");
        public void TestGrant_BH011_1a_WeiMingKeyword() => CheckGrant("BH011_kuimilingnengzhe", "场上", "威名");
        public void TestGrant_BH016_1_SecretBarrier() => CheckGrant("BH016_duoluoshenfu", "场上", "屏障", "隐秘");
        public void TestGrant_BH018_1_Stealth() => CheckGrant("BH018_yihuaegui", "手牌", "隐匿");
        public void TestGrant_BH018_3_CannotBeEquipped() => CheckGrant("BH018_yihuaegui", "场上", "!CannotBeAttached");
        public void TestGrant_BH024_1_NonAssetIfExposed() => CheckGrant("BH024_yuguodeshijianliu", "手牌", "非资产", "暴露");
        public void TestGrant_BH029_1_Spirit() => CheckGrant("BH029_yitizhiyuanzu", "场上", "灵体");
        public void TestGrant_BH035_1_NonAssetIfExposed() => CheckGrant("BH035_kanhuhalahelindewudougan", "手牌", "非资产", "暴露");
        public void TestGrant_BH038_1_Famous() => CheckGrant("BH038_sangeyuanwang", "场上", "传闻");
        public void TestGrant_BH042_1a_RenownKeyword() => CheckGrant("BH042_weilianfufu", "场上", "声望");
        public void TestGrant_BH042_2_SecretWithdraw() => CheckGrant("BH042_weilianfufu", "场上", "撤回", "隐秘");
        public void TestGrant_BH043_1a_ZhiMouKeyword() => CheckGrant("BH043_diyage", "场上", "智谋");
        public void TestGrant_BH045_1_SecretWithdraw() => CheckGrant("BH045_zousichuan", "地区", "撤回", "隐秘");
        public void TestGrant_BH046_1_Spirit() => CheckGrant("BH046_sixushuimu", "场上", "灵体");
        public void TestGrant_BH047_1_Public() => CheckGrant("BH047_shimianzhenghuanzhehuzhuzu", "手牌", "公开");
        public void TestGrant_BH047_2_NonAsset() => CheckGrant("BH047_shimianzhenghuanzhehuzhuzu", "手牌", "非资产");
        public void TestGrant_BH048_1_NonAssetIfExposed() => CheckGrant("BH048_sangdiyamutunyiguai", "手牌", "非资产", "暴露");
        public void TestGrant_BH048_2_Spirit() => CheckGrant("BH048_sangdiyamutunyiguai", "场上", "灵体");
        public void TestGrant_BH049_1_NonAsset() => CheckGrant("BH049_mitulaozhe", "手牌", "非资产");
        public void TestGrant_BH052_1_SecretManeuver() => CheckGrant("BH052_toulanghuishuang", "场上", "机动", "隐秘");
        public void TestGrant_BH052_2_CannotBeEquipped() => CheckGrant("BH052_toulanghuishuang", "场上", "!CannotBeAttached");
        public void TestGrant_BH056_2_NonAsset() => CheckGrant("BH056_jiuchanjiegou", "手牌", "非资产");
        public void TestGrant_BH059_1_NonAsset() => CheckGrant("BH059_peideluodecangshenchu", "手牌", "非资产");
        public void TestGrant_BQ005_1_NonAsset() => CheckGrant("BQ005_duozhongmengjingmigong", "手牌", "非资产");
        public void TestGrant_BQ006_1_SecretSpirit() => CheckGrant("BQ006_mengjingsuzaoshi", "场上", "灵体", "隐秘");
        public void TestGrant_BQ007_1_Spirit() => CheckGrant("BQ007_saixiliya", "场上", "灵体");
        public void TestGrant_BQ008_1_LeaderWhileExposed() => CheckGrant("BQ008_feinandierhaliman", "场上", "领袖", "暴露");
        public void TestGrant_BQ008_2_NonAssetWhileExposed() => CheckGrant("BQ008_feinandierhaliman", "手牌", "非资产", "暴露");
        public void TestGrant_BQ008_3_Spirit() => CheckGrant("BQ008_feinandierhaliman", "场上", "灵体");
        public void TestGrant_BQ010_2_NonAssetIfExposed() => CheckGrant("BQ010_duxinshu", "手牌", "非资产", "暴露");
        public void TestGrant_BQ014_1_NonAsset() => CheckGrant("BQ014_xinlingtuopuxue", "手牌", "非资产");
        public void TestGrant_BQ015_2_NonAsset() => CheckGrant("BQ015_yuanjing", "手牌", "非资产");
        public void TestGrant_BQ015_3_Famous() => CheckGrant("BQ015_yuanjing", "场上", "传闻");
        public void TestGrant_BQ016_1a_Public() => CheckGrant("BQ016_shoukunxianzi", "手牌", "公开");
        public void TestGrant_BQ016_1b_CannotMove() => CheckGrant("BQ016_shoukunxianzi", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_BQ018_1_Spirit() => CheckGrant("BQ018_zhongxiahuanyan", "场上", "灵体");
        public void TestGrant_BQ018_2a_WeiMingKeyword() => CheckGrant("BQ018_zhongxiahuanyan", "场上", "威名");
        public void TestGrant_BQ019_1_NonAsset() => CheckGrant("BQ019_chaoyuejixian", "手牌", "非资产");
        public void TestGrant_BQ020_1_NonAssetIfExposed() => CheckGrant("BQ020_yexun", "手牌", "非资产", "暴露");
        public void TestGrant_BQ021_1_NonAsset() => CheckGrant("BQ021_huoquzhuangbei", "手牌", "非资产");
        public void TestGrant_BQ026_1_Public() => CheckGrant("BQ026_xixuebianfuqun", "手牌", "公开");
        public void TestGrant_BQ026_3_CannotBeEquipped() => CheckGrant("BQ026_xixuebianfuqun", "场上", "!CannotBeAttached");
        public void TestGrant_BQ028_1_CannotBeEquipped() => CheckGrant("BQ028_shuigoushuqunmitan", "场上", "!CannotBeAttached");
        public void TestGrant_BQ029_1a_ExposedNonAsset() => CheckGrant("BQ029_chilinjinwei", "手牌", "非资产", "暴露");
        public void TestGrant_BQ031_1a_ExposedNonAsset() => CheckGrant("BQ031_wuyuqianjun", "手牌", "非资产", "暴露");
        public void TestGrant_BQ032_1a_ExposedNonAsset() => CheckGrant("BQ032_yanhuisiyi", "手牌", "非资产", "暴露");
        public void TestGrant_BQ033_1_Spirit() => CheckGrant("BQ033_reyezhimeng", "场上", "灵体");
        public void TestGrant_BQ035_1a_ManeuverKeyword() => CheckGrant("BQ035_youmingqishi", "场上", "机动");
        public void TestGrant_BQ035_2a_WeiMingKeyword() => CheckGrant("BQ035_youmingqishi", "场上", "威名");
        public void TestGrant_BQ041_1_Withdraw() => CheckGrant("BQ041_huanyan", "地区", "撤回");
        public void TestGrant_BQ042_1_SecretSpirit() => CheckGrant("BQ042_maodunti", "场上", "灵体", "隐秘");
        public void TestGrant_BQ047_2a_Famous() => CheckGrant("BQ047_mieshimo", "场上", "传闻");
        public void TestGrant_BQ047_2b_KillOne() => CheckGrant("BQ047_mieshimo", "场上", "杀伤1");
        public void TestGrant_BQ050_2_NonAssetWhenExposed() => CheckGrant("BQ050_pohuaiyu", "手牌", "非资产", "暴露");
        public void TestGrant_BQ053_1_Public() => CheckGrant("BQ053_laokanshou", "手牌", "公开");
        public void TestGrant_BQ053_2_Guard1() => CheckGrant("BQ053_laokanshou", "场上", "护卫1");
        public void TestGrant_BQ055_1_Public() => CheckGrant("BQ055_yanjiuyuandaiweisi", "手牌", "公开");
        public void TestGrant_BQ057_1_Public() => CheckGrant("BQ057_pitegangsaleisi", "手牌", "公开");
        public void TestGrant_BQ057_2_Withdraw() => CheckGrant("BQ057_pitegangsaleisi", "场上", "撤回");
        public void TestGrant_BQ059_1_Public() => CheckGrant("BQ059_yierjizhandoujiqun", "手牌", "公开");
        public void TestGrant_BQ059_2_Kill4() => CheckGrant("BQ059_yierjizhandoujiqun", "场上", "杀伤4");
        public void TestGrant_BQ059_3_Guard4() => CheckGrant("BQ059_yierjizhandoujiqun", "场上", "护卫4");
        public void TestGrant_BQ069_1_CannotBeEquipped() => CheckGrant("BQ069_zhongxinliequan", "场上", "!CannotBeAttached");
        public void TestGrant_BQ069_2_Guard1() => CheckGrant("BQ069_zhongxinliequan", "场上", "护卫1");
        public void TestGrant_BQ070_1_Spirit() => CheckGrant("BQ070_mowendewujincangshu", "场上", "灵体");
        public void TestGrant_BQ071_1_Public() => CheckGrant("BQ071_laomaidekaoguxuejia", "手牌", "公开");
        public void TestGrant_BQ073_1_NonAssetIfExposed() => CheckGrant("BQ073_anning", "手牌", "非资产", "暴露");
        public void TestGrant_BQ074_1_NonAssetIfExposed() => CheckGrant("BQ074_binglitanjiu", "手牌", "非资产", "暴露");
        public void TestGrant_BQ077_1_CannotBeAttached() => CheckGrant("BQ077_jinhaishirenyu", "场上", "!CannotBeAttached");
        public void TestGrant_BQ078_1_ExposedPublic() => CheckGrant("BQ078_zhuanyeqingliyuan", "手牌", "公开", "暴露");
        public void TestGrant_BQ080_1_Public() => CheckGrant("BQ080_huishouzhuanyuan", "手牌", "公开");
        public void TestGrant_BQ080_2_Withdraw() => CheckGrant("BQ080_huishouzhuanyuan", "场上", "撤回");
        public void TestGrant_BQ082_1_ExposedPublic() => CheckGrant("BQ082_duyaozhuanjiasaibasidian", "手牌", "公开", "暴露");
        public void TestGrant_BQ084_1_NonAsset() => CheckGrant("BQ084_zhanlixiongling", "手牌", "非资产");
        public void TestGrant_BQ084_2_Spirit() => CheckGrant("BQ084_zhanlixiongling", "场上", "灵体");
        public void TestGrant_BQ086_1_Trauma1() => CheckGrant("BQ086_yajiadadesadijin", "场上", "创伤1");
        public void TestGrant_BQ087_1_LeaderIfExposed() => CheckGrant("BQ087_hequesehuangjinzhishe", "场上", "领袖", "暴露");
        public void TestGrant_BQ087_2_FamousIfHidden() => CheckGrant("BQ087_hequesehuangjinzhishe", "场上", "传闻", "隐秘");
        public void TestGrant_BQ089_1_NonAsset() => CheckGrant("BQ089_shenghuagaizaoshoushu", "手牌", "非资产");
        public void TestGrant_BQ090_1_NonAsset() => CheckGrant("BQ090_taotairuozhe", "手牌", "非资产");
        public void TestGrant_BQ094_1_NonAsset() => CheckGrant("BQ094_feigemabianliangshiyanshi", "手牌", "非资产");
        public void TestGrant_BQ096_1_SecretSpirit() => CheckGrant("BQ096_lieyanningfufeizhuola", "场上", "灵体", "隐秘");
        public void TestGrant_BQ097_1_NonAsset() => CheckGrant("BQ097_huibai", "手牌", "非资产");
        public void TestGrant_BQ097_2_SecretSpirit() => CheckGrant("BQ097_huibai", "场上", "灵体", "隐秘");
        public void TestGrant_BQ099_1_NonAsset() => CheckGrant("BQ099_younianbimengjushou", "手牌", "非资产");
        public void TestGrant_BQ099_2_Rumor() => CheckGrant("BQ099_younianbimengjushou", "场上", "传闻");
        public void TestGrant_BQ099_3_Confusion() => CheckGrant("BQ099_younianbimengjushou", "场上", "混乱");
        public void TestGrant_BQ100_1_Spirit() => CheckGrant("BQ100_wuyingongdian", "场上", "灵体");
        public void TestGrant_BQ102_1_Spirit() => CheckGrant("BQ102_xinliyinying", "场上", "灵体");
        public void TestGrant_BQ103_1_NonAsset() => CheckGrant("BQ103_xueyuanlang", "手牌", "非资产");
        public void TestGrant_BQ103_2_SecretManeuver() => CheckGrant("BQ103_xueyuanlang", "场上", "机动", "隐秘");
        public void TestGrant_BQ103_3_CannotBeAttached() => CheckGrant("BQ103_xueyuanlang", "场上", "!CannotBeAttached");
        public void TestGrant_BQ104_1_Public() => CheckGrant("BQ104_lietouguwen", "手牌", "公开");
        public void TestGrant_BQ105_1_NonAsset() => CheckGrant("BQ105_jingsuanshiaiwa", "手牌", "非资产");
        public void TestGrant_BQ105_2_Public() => CheckGrant("BQ105_jingsuanshiaiwa", "手牌", "公开");
        public void TestGrant_BQ106_1_NonAsset() => CheckGrant("BQ106_ruolayaluowenkedashi", "手牌", "非资产");
        public void TestGrant_BQ112_2_NonAsset() => CheckGrant("BQ112_bingfenggulingqin", "手牌", "非资产");
        public void TestGrant_BQ113_2_NonAsset() => CheckGrant("BQ113_chanwu", "手牌", "非资产");
        public void TestGrant_BQ114_2_NonAsset() => CheckGrant("BQ114_dongyuanshaosuo", "手牌", "非资产");
        public void TestGrant_BQ115_2_NonAsset() => CheckGrant("BQ115_shuimeizhenqu", "手牌", "非资产");
        public void TestGrant_BQ116_1_NonAsset() => CheckGrant("BQ116_liulangzhejujudi", "手牌", "非资产");
        public void TestGrant_CQ004_1_NonAsset() => CheckGrant("CQ004_jihuazhujiebowuxue", "手牌", "非资产");
        public void TestGrant_CQ006_1_NonAsset() => CheckGrant("CQ006_maibunvwang", "手牌", "非资产");
        public void TestGrant_CQ006_2_Leader() => CheckGrant("CQ006_maibunvwang", "场上", "领袖");
        public void TestGrant_CQ010_1_LeaderIfExposed() => CheckGrant("CQ010_zhusudelanapishentimu", "场上", "领袖", "暴露");
        public void TestGrant_CQ016_1_Public() => CheckGrant("CQ016_qianxianshiguan", "手牌", "公开");
        public void TestGrant_CQ017_1_Public() => CheckGrant("CQ017_shaolangzhongwei", "手牌", "公开");
        public void TestGrant_CQ017_2_Guard1() => CheckGrant("CQ017_shaolangzhongwei", "场上", "护卫1");
        public void TestGrant_CQ020_1_NonAsset() => CheckGrant("CQ020_huzhongfuren", "手牌", "非资产");
        public void TestGrant_CQ020_2_FamousIfSecret() => CheckGrant("CQ020_huzhongfuren", "场上", "传闻", "隐秘");
        public void TestGrant_CQ021_1_RenownIfSecret() => CheckGrant("CQ021_sheshengrengongtailang", "场上", "声望", "隐秘");
        public void TestGrant_CQ021_2_WeiMingIfSecret() => CheckGrant("CQ021_sheshengrengongtailang", "场上", "威名", "隐秘");
        public void TestGrant_CQ023_1_Barrier() => CheckGrant("CQ023_duangangjian", "角色", "屏障");
        public void TestGrant_CQ024_1_NonAsset() => CheckGrant("CQ024_kamen", "手牌", "非资产");
        public void TestGrant_CQ024_2_WithdrawIfSecret() => CheckGrant("CQ024_kamen", "场上", "撤回", "隐秘");
        public void TestGrant_CQ025_1_SpiritIfSecret() => CheckGrant("CQ025_changhu", "场上", "灵体", "隐秘");
        public void TestGrant_CQ026_1_NonAsset() => CheckGrant("CQ026_mutianshiliruier", "手牌", "非资产");
        public void TestGrant_CQ027_1_Confusion() => CheckGrant("CQ027_gugenlingzhu", "场上", "混乱");
        public void TestGrant_CQ027_2_CannotMove() => CheckGrant("CQ027_gugenlingzhu", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_CQ027_3_NonAssetIfExposed() => CheckGrant("CQ027_gugenlingzhu", "手牌", "非资产", "暴露");
        public void TestGrant_CQ029_1_RenownIfSecret() => CheckGrant("CQ029_yaosenglasipujing", "场上", "声望", "隐秘");
        public void TestGrant_CQ029_2_FamousIfSecret() => CheckGrant("CQ029_yaosenglasipujing", "场上", "传闻", "隐秘");
        public void TestGrant_CQ030_1_NonAsset() => CheckGrant("CQ030_fengkuangzhiyingshaqila", "手牌", "非资产");
        public void TestGrant_CQ030_2_Spirit() => CheckGrant("CQ030_fengkuangzhiyingshaqila", "场上", "灵体");
        public void TestGrant_CQ030_3_BarrierIfSecret() => CheckGrant("CQ030_fengkuangzhiyingshaqila", "场上", "屏障", "隐秘");
        public void TestGrant_CQ031_1_Confusion() => CheckGrant("CQ031_shishaguaike", "场上", "混乱");
        public void TestGrant_CQ032_1_Famous() => CheckGrant("CQ032_xunyoudeligelaituo", "场上", "传闻");
        public void TestGrant_CQ034_1_NonAsset() => CheckGrant("CQ034_lingnenghaitunjisen", "手牌", "非资产");
        public void TestGrant_CQ034_2_FamousIfSecret() => CheckGrant("CQ034_lingnenghaitunjisen", "场上", "传闻", "隐秘");
        public void TestGrant_CQ035_1_Public() => CheckGrant("CQ035_duogongnengrenxingzuozhanpingtai", "手牌", "公开");
        public void TestGrant_CQ035_2_NonAsset() => CheckGrant("CQ035_duogongnengrenxingzuozhanpingtai", "手牌", "非资产");
        public void TestGrant_CQ037_1_LeaderIfSecret() => CheckGrant("CQ037_nigulasileimeidashi", "场上", "领袖", "隐秘");
        public void TestGrant_CQ037_2_FamousIfSecret() => CheckGrant("CQ037_nigulasileimeidashi", "场上", "传闻", "隐秘");
        public void TestGrant_CQ038_1_NonAsset() => CheckGrant("CQ038_tianzhicongyun", "手牌", "非资产");
        public void TestGrant_JC001_A_CannotBeAttached() => CheckGrant("JC001_tonglingmaotouying", "场上", "!CannotBeAttached");
        public void TestGrant_JC011_A_Leader() => CheckGrant("JC011_demositinidamofashi", "场上", "领袖");
        public void TestGrant_JC011_B_Renown() => CheckGrant("JC011_demositinidamofashi", "场上", "声望");
        public void TestGrant_JC013_A_Spirit() => CheckGrant("JC013_mo", "场上", "灵体");
        public void TestGrant_JC013_B_CannotBeAttached() => CheckGrant("JC013_mo", "场上", "!CannotBeAttached");
        public void TestGrant_JC014_1_Public() => CheckGrant("JC014_gongluqishi", "手牌", "公开");
        public void TestGrant_JC016_A_Withdraw() => CheckGrant("JC016_zhixingbujingrui", "场上", "撤回");
        public void TestGrant_JC016_B_Kill1() => CheckGrant("JC016_zhixingbujingrui", "场上", "杀伤1");
        public void TestGrant_JC018_B0_WeiMingKeyword() => CheckGrant("JC018_morenchuanren", "场上", "威名");
        public void TestGrant_JC022_S_Spirit() => CheckGrant("JC022_yinluxianzi", "场上", "灵体");
        public void TestGrant_JC023_A_Leader() => CheckGrant("JC023_fanmierdun", "场上", "领袖");
        public void TestGrant_JC023_B0_WeiMingKeyword() => CheckGrant("JC023_fanmierdun", "场上", "威名");
        public void TestGrant_JC024_A_Leader() => CheckGrant("JC024_SPTdongshiju", "场上", "领袖");
        public void TestGrant_JC030_B_CannotBeAttached() => CheckGrant("JC030_juxingbianfu", "场上", "!CannotBeAttached");
        public void TestGrant_JC037_A_Leader() => CheckGrant("JC037_kelisidinaaifuluode", "场上", "领袖");
        public void TestGrant_JC038_A_Leader() => CheckGrant("JC038_lieenaifuluode", "场上", "领袖");
        public void TestGrant_JC046_A_Kill2() => CheckGrant("JC046_wumiantuluzhe", "场上", "杀伤2");
        public void TestGrant_JC051_A_Leader() => CheckGrant("JC051_nuoennagesita", "场上", "领袖");
        public void TestGrant_JC052_A_Leader() => CheckGrant("JC052_zhongyandeshikoudi", "场上", "领袖");
        public void TestGrant_JC056_A_Public() => CheckGrant("JC056_diqujingyuan", "手牌", "公开");
        public void TestGrant_JC059_0_Public() => CheckGrant("JC059_anquanbaoweibumen", "手牌", "公开");
        public void TestGrant_JC067_A_Leader() => CheckGrant("JC067_yuehanFnateli", "场上", "领袖");
        public void TestGrant_JC067_B_Public() => CheckGrant("JC067_yuehanFnateli", "手牌", "公开");
        public void TestGrant_JC067_C_Renown() => CheckGrant("JC067_yuehanFnateli", "场上", "声望");
        public void TestGrant_JC069_A_CannotBeAttached() => CheckGrant("JC069_jingquan", "场上", "!CannotBeAttached");
        public void TestGrant_JC070_0_Public() => CheckGrant("JC070_qianxinxiushi", "手牌", "公开");
        public void TestGrant_JC070_0_Renown() => CheckGrant("JC070_qianxinxiushi", "场上", "声望");
        public void TestGrant_JC072_A_Public() => CheckGrant("JC072_boxuedexianzhe", "手牌", "公开");
        public void TestGrant_JC075_1_Public() => CheckGrant("JC075_xuedijiuyuandui", "手牌", "公开");
        public void TestGrant_JC076_A_Renown() => CheckGrant("JC076_wudaosengren", "场上", "声望");
        public void TestGrant_JC077_A_Spirit() => CheckGrant("JC077_biyoushengling", "场上", "灵体");
        public void TestGrant_JC079_0_Public() => CheckGrant("JC079_shengying", "手牌", "公开");
        public void TestGrant_JC080_0_Public() => CheckGrant("JC080_kailagediyajiaoshou", "手牌", "公开");
        public void TestGrant_JC080_0_Renown() => CheckGrant("JC080_kailagediyajiaoshou", "场上", "声望");
        public void TestGrant_JC081_A_Spirit() => CheckGrant("JC081_yaluoer", "场上", "灵体");
        public void TestGrant_JC087_A_Withdraw() => CheckGrant("JC087_gelunidezousike", "场上", "撤回");
        public void TestGrant_JC095_A_Leader() => CheckGrant("JC095_tanggeluni", "场上", "领袖");
        public void TestGrant_JC095_B_Renown() => CheckGrant("JC095_tanggeluni", "场上", "声望");
        public void TestGrant_JC097_A_Stealth() => CheckGrant("JC097_asiwang", "手牌", "隐匿");
        public void TestGrant_JC098_0_Public() => CheckGrant("JC098_xianrufengkuangderenqun", "手牌", "公开");
        public void TestGrant_JC099_A_Spirit() => CheckGrant("JC099_paihuaideguihun", "场上", "灵体");
        public void TestGrant_JC100_A_Spirit() => CheckGrant("JC100_jianyahuanxiang", "场上", "灵体");
        public void TestGrant_JC105_S_Spirit() => CheckGrant("JC105_emenglingzhu", "场上", "灵体");
        public void TestGrant_JC110_A_Spirit() => CheckGrant("JC110_xianrendelvdi", "场上", "灵体");
        public void TestGrant_JC111_A_Spirit() => CheckGrant("JC111_hundunhudie", "场上", "灵体");
        public void TestGrant_JC111_B_CannotBeAttached() => CheckGrant("JC111_hundunhudie", "场上", "!CannotBeAttached");
        public void TestGrant_JC112_A_Public() => CheckGrant("JC112_heimao", "手牌", "公开");
        public void TestGrant_JC112_B_CannotBeAttached() => CheckGrant("JC112_heimao", "场上", "!CannotBeAttached");
        public void TestGrant_JC113_B_Spirit() => CheckGrant("JC113_wuxingdaodanjing", "场上", "灵体");
        public void TestGrant_JC116_A_Withdraw() => CheckGrant("JC116_keertejumangzuolun", "角色", "撤回");
        public void TestGrant_JC121_0_Public() => CheckGrant("JC121_kongmingyushou", "手牌", "公开");
        public void TestGrant_JC121_A_Spirit() => CheckGrant("JC121_kongmingyushou", "角色", "灵体");
        public void TestGrant_JZ003_K_CannotBeAttached() => CheckGrant("JZ003_xuexiaoxinshi", "场上", "!CannotBeAttached");
        public void TestGrant_JZ008_1_Barrier() => CheckGrant("JZ008_xingyunxinren", "场上", "屏障");
        public void TestGrant_JZ009_1_Leader() => CheckGrant("JZ009_zhihuiguanxieergaiyousun", "场上", "领袖");
        public void TestGrant_JZ012_1_LingTi() => CheckGrant("JZ012_tiexinlvban", "场上", "灵体");
        public void TestGrant_JZ015_K_Leader() => CheckGrant("JZ015_xianwangaobolong", "场上", "领袖");
        public void TestGrant_JZ015_K_Spirit() => CheckGrant("JZ015_xianwangaobolong", "场上", "灵体");
        public void TestGrant_JZ016_1_Leader() => CheckGrant("JZ016_xianhoutaitanniya", "场上", "领袖");
        public void TestGrant_JZ016_2_Spirit() => CheckGrant("JZ016_xianhoutaitanniya", "场上", "灵体");
        public void TestGrant_JZ017_1_Untargetable() => CheckGrant("JZ017_yuehuadujiaoshou", "场上", "不能被指定为目标");
        public void TestGrant_JZ018_A_Barrier() => CheckGrant("JZ018_dongjiangjun", "场上", "屏障");
        public void TestGrant_JZ026_1_Stealth() => CheckGrant("JZ026_xiuzhongduwu", "手牌", "隐匿");
        public void TestGrant_JZ026_2_CannotBeAttached() => CheckGrant("JZ026_xiuzhongduwu", "场上", "!CannotBeAttached");
        public void TestGrant_JZ028_1_Leader() => CheckGrant("JZ028_huowateaifuluode", "场上", "领袖");
        public void TestGrant_JZ029_1_NonAsset() => CheckGrant("JZ029_ruichijinghuan", "手牌", "非资产");
        public void TestGrant_JZ030_2_PublicKeyword() => CheckGrant("JZ030_moshilunzhe", "手牌", "公开");
        public void TestGrant_JZ034_K_Leader() => CheckGrant("JZ034_zhujiyizipapaluote", "场上", "领袖");
        public void TestGrant_JZ043_K_Public() => CheckGrant("JZ043_wuzhuangshimin", "手牌", "公开");
        public void TestGrant_JZ044_K_Public() => CheckGrant("JZ044_luoshanjixunjing", "手牌", "公开");
        public void TestGrant_JZ044_K_Guard1() => CheckGrant("JZ044_luoshanjixunjing", "场上", "护卫1");
        public void TestGrant_JZ045_K_Public() => CheckGrant("JZ045_jingyongzhishengji", "手牌", "公开");
        public void TestGrant_JZ047_1_Public() => CheckGrant("JZ047_leiniao", "手牌", "公开");
        public void TestGrant_JZ047_3_Barrier() => CheckGrant("JZ047_leiniao", "场上", "屏障");
        public void TestGrant_JZ047_4_NonAsset() => CheckGrant("JZ047_leiniao", "手牌", "非资产");
        public void TestGrant_JZ047_5_CannotBeAttached() => CheckGrant("JZ047_leiniao", "场上", "!CannotBeAttached");
        public void TestGrant_JZ049_1_Slow() => CheckGrant("JZ049_panshanxingshi", "场上", "迟缓");
        public void TestGrant_JZ052_1_Leader() => CheckGrant("JZ052_daweiqiermaihamude", "场上", "领袖");
        public void TestGrant_JZ058_1_LingTi() => CheckGrant("JZ058_emengcanxiang", "场上", "灵体");
        public void TestGrant_JZ062_1_CannotMove() => CheckGrant("JZ062_huanjingzhijian", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_JZ064_1_Spirit() => CheckGrant("JZ064_youlingjing", "场上", "灵体");
        public void TestGrant_JZ066_1_Barrier() => CheckGrant("JZ066_chenmiandehailatemiwosen", "场上", "屏障");
        public void TestGrant_JZ068_1_Stealth() => CheckGrant("JZ068_qianxingfujizhe", "手牌", "隐匿");
        public void TestGrant_JZ068_2_NonAsset() => CheckGrant("JZ068_qianxingfujizhe", "手牌", "非资产");
        public void TestGrant_JZ069_1_Public() => CheckGrant("JZ069_shikongderenchao", "手牌", "公开");
        public void TestGrant_JZ069_2_NonAsset() => CheckGrant("JZ069_shikongderenchao", "手牌", "非资产");
        public void TestGrant_JZ072_1_Public() => CheckGrant("JZ072_daoheshenshetongzi", "手牌", "公开");
        public void TestGrant_JZ072_2_CannotMove() => CheckGrant("JZ072_daoheshenshetongzi", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_JZ072_3_Guard1() => CheckGrant("JZ072_daoheshenshetongzi", "地区", "护卫1");
        public void TestGrant_JZ073_A_Public() => CheckGrant("JZ073_daozushen", "手牌", "公开");
        public void TestGrant_JZ073_B_CannotMove() => CheckGrant("JZ073_daozushen", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_LC002_1a_WeiMingKeyword() => CheckGrant("LC002_chenganguohuangque", "场上", "威名");
        public void TestGrant_LC002_2_Stealth() => CheckGrant("LC002_chenganguohuangque", "手牌", "隐匿");
        public void TestGrant_LC003_0_Withdraw() => CheckGrant("LC003_xidakelunzeduya", "场上", "撤回");
        public void TestGrant_LC004_1_Leader() => CheckGrant("LC004_kadelandawang", "场上", "领袖");
        public void TestGrant_LC004_1_Confusion() => CheckGrant("LC004_kadelandawang", "场上", "混乱");
        public void TestGrant_LC005_0_Public() => CheckGrant("LC005_jiaotangzhishi", "手牌", "公开");
        public void TestGrant_LC005_0_RenownKeyword() => CheckGrant("LC005_jiaotangzhishi", "场上", "声望");
        public void TestGrant_LC007_1_LingTi() => CheckGrant("LC007_xianrenhunpo", "场上", "灵体");
        public void TestGrant_LC007_2_Guard1() => CheckGrant("LC007_xianrenhunpo", "场上", "护卫1");
        public void TestGrant_LC014_1_LingTi() => CheckGrant("LC014_midalun", "场上", "灵体");
        public void TestGrant_LC014_2_Barrier() => CheckGrant("LC014_midalun", "场上", "屏障");
        public void TestGrant_LC015_2_Barrier() => CheckGrant("LC015_lianyueheyi", "秘社", "屏障");
        public void TestGrant_LC016_1_Trauma1() => CheckGrant("LC016_jiangyue", "场上", "创伤2");
        public void TestGrant_LC017_0_Barrier() => CheckGrant("LC017_jianglian", "场上", "屏障");
        public void TestGrant_LC019_0_Public() => CheckGrant("LC019_waikeyisheng", "手牌", "公开");
        public void TestGrant_LC021_0_Public() => CheckGrant("LC021_chenzhidebaobiao", "手牌", "公开");
        public void TestGrant_LC021_1_Guard1() => CheckGrant("LC021_chenzhidebaobiao", "场上", "护卫1");
        public void TestGrant_LC022_0_Public() => CheckGrant("LC022_tuiyijunren", "手牌", "公开");
        public void TestGrant_LC022_1_Guard1() => CheckGrant("LC022_tuiyijunren", "场上", "护卫1");
        public void TestGrant_LC027_0_NonAsset() => CheckGrant("LC027_juji", "手牌", "非资产");
        public void TestGrant_LC028_0_NonAsset() => CheckGrant("LC028_xingxun", "手牌", "非资产");
        public void TestGrant_LC030_1_Guard2() => CheckGrant("LC030_Jluobocihaidiao", "场上", "护卫2");
        public void TestGrant_WM001_3_Public() => CheckGrant("WM001_cuxinxuesheng", "手牌", "公开");
        public void TestGrant_WM002_1_StealthWhenExposed() => CheckGrant("WM002_lianhuiguanchayuan", "手牌", "隐匿", "暴露");
        public void TestGrant_WM002_2_Withdraw() => CheckGrant("WM002_lianhuiguanchayuan", "场上", "撤回");
        public void TestGrant_WM003_1_PublicWhenExposed() => CheckGrant("WM003_qianjimiaoli", "手牌", "公开", "暴露");
        public void TestGrant_WM005_2_GuardIfExposed() => CheckGrant("WM005_jiangongshijie", "场上", "护卫2", "暴露");
        public void TestGrant_JC121_D_CannotMoveWhileUnattached() => CheckGrant("JC121_kongmingyushou", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_WM006_1_Leader() => CheckGrant("WM006_alansituomanv30", "场上", "领袖");
        public void TestGrant_WM006_2_FamousIfSecret() => CheckGrant("WM006_alansituomanv30", "场上", "传闻", "隐秘");
        public void TestGrant_WM008_1_NonAsset() => CheckGrant("WM008_niuqumingyun", "手牌", "非资产");
        public void TestGrant_WM009_2_NonAsset() => CheckGrant("WM009_chenguichen", "手牌", "非资产");
        public void TestGrant_WM010_1_NonAsset() => CheckGrant("WM010_jihuasaergongzhidi", "手牌", "非资产");
        public void TestGrant_WM011_1_Slow() => CheckGrant("WM011_yataiqutouzibuzhuguan", "场上", "迟缓");
        public void TestGrant_WM012_1_Famous() => CheckGrant("WM012_haoyuegezhe", "场上", "传闻");
        public void TestGrant_WM013_1_Public() => CheckGrant("WM013_zhihuichejiubao", "手牌", "公开");
        public void TestGrant_WM016_2_FamousIfSecret() => CheckGrant("WM016_genzong", "场上", "传闻", "隐秘");
        public void TestGrant_WM017_1_Famous() => CheckGrant("WM017_peng", "场上", "传闻");
        public void TestGrant_WM023_1_ExposedPublic() => CheckGrant("WM023_jinzhidezhenzhu", "场上", "公开", "暴露");
        public void TestGrant_WM023_2_Slow() => CheckGrant("WM023_jinzhidezhenzhu", "场上", "迟缓");
        public void TestGrant_WM025_1_Leader() => CheckGrant("WM025_angelamanniu", "场上", "领袖");
        public void TestGrant_WM025_2_BarrierIfSecret() => CheckGrant("WM025_angelamanniu", "场上", "屏障", "隐秘");
        public void TestGrant_WM029_1_Public() => CheckGrant("WM029_beixiepodezhengyao", "手牌", "公开");
        public void TestGrant_WM031_1_Trauma1() => CheckGrant("WM031_lingnveemo", "场上", "创伤1");
        public void TestGrant_WM031_2_ConfusionIfExposed() => CheckGrant("WM031_lingnveemo", "场上", "混乱", "暴露");
        public void TestGrant_WM033_2_FamousIfSecret() => CheckGrant("WM033_zhonglouguaike", "场上", "传闻", "隐秘");
        public void TestGrant_WM034_1_Leader() => CheckGrant("WM034_xiaoshidewuerde", "场上", "领袖");
        public void TestGrant_WM035_1_Leader() => CheckGrant("WM035_andongnibuluoke", "场上", "领袖");
        public void TestGrant_WM036_3_NonAsset() => CheckGrant("WM036_jinguijin", "手牌", "非资产");
        public void TestGrant_WM040_1_ExposedPublic() => CheckGrant("WM040_xinlishenchaweiyuan", "手牌", "公开", "暴露");
        public void TestGrant_WM041_1_Leader() => CheckGrant("WM041_aerfaxiansheng", "场上", "领袖");
        public void TestGrant_WM041_2_RenownIfExposed() => CheckGrant("WM041_aerfaxiansheng", "场上", "声望", "暴露");
        public void TestGrant_WM042_1_Famous() => CheckGrant("WM042_xinwenguankong", "场上", "传闻");
        public void TestGrant_WM049_1_ExposedPublic() => CheckGrant("WM049_dengtakanhuren", "场上", "公开", "暴露");
        public void TestGrant_WM050_1_PublicIfExposed() => CheckGrant("WM050_gaowenkaersen", "手牌", "公开", "暴露");
        public void TestGrant_WM050_2_FamousIfSecret() => CheckGrant("WM050_gaowenkaersen", "场上", "传闻", "隐秘");
        public void TestGrant_WM051_1_NonAsset() => CheckGrant("WM051_menghuanpaoying", "手牌", "非资产");
        public void TestGrant_WM053_2_NonAsset() => CheckGrant("WM053_xueshujiaoliuhuiyi", "手牌", "非资产");
        public void TestGrant_WM059_1_Kill1() => CheckGrant("WM059_yuyetufu", "场上", "杀伤1");
        public void TestGrant_WM060_1_ExposedPublic() => CheckGrant("WM060_duoqingdaliya", "手牌", "公开", "暴露");
        public void TestGrant_WM061_3_NonAsset() => CheckGrant("WM061_tuguitu", "手牌", "非资产");
        public void TestGrant_WM067_1_SecretTrauma1() => CheckGrant("WM067_jianmingtubianti", "场上", "创伤1", "隐秘");
        public void TestGrant_WM069_K_Spirit() => CheckGrant("WM069_rudongdezaihuo", "场上", "灵体");
        public void TestGrant_WM070_1_Confusion() => CheckGrant("WM070_siqi", "场上", "混乱");
        public void TestGrant_WM071_1_Leader() => CheckGrant("WM071_beilandanna", "场上", "领袖");
        public void TestGrant_WM071_1b_Confusion() => CheckGrant("WM071_beilandanna", "场上", "混乱");
        public void TestGrant_WM071_2_ManeuverIfSecret() => CheckGrant("WM071_beilandanna", "场上", "机动", "隐秘");
        public void TestGrant_WM072_1_NonAsset() => CheckGrant("WM072_xushifanzhuan", "手牌", "非资产");
        public void TestGrant_WM073_1_FamousIfSecret() => CheckGrant("WM073_shenyuandehuhuan", "场上", "传闻", "隐秘");
        public void TestGrant_WM075_2_NonAsset() => CheckGrant("WM075_diliugan", "手牌", "非资产");
        public void TestGrant_WM075_3_Famous() => CheckGrant("WM075_diliugan", "角色", "传闻");
        public void TestGrant_WM078_1_CannotBeAttached() => CheckGrant("WM078_mixueliequan", "场上", "!CannotBeAttached");
        public void TestGrant_WM078_1b_Trauma2() => CheckGrant("WM078_mixueliequan", "场上", "创伤2");
        public void TestGrant_WM079_1_Confusion() => CheckGrant("WM079_zhangjiao", "场上", "混乱");
        public void TestGrant_WM080_1_Slow() => CheckGrant("WM080_miyagelei", "场上", "迟缓");
        public void TestGrant_WM081_1_Spirit() => CheckGrant("WM081_jingzhongligui", "场上", "灵体");
        public void TestGrant_WM081_1_CannotMove() => CheckGrant("WM081_jingzhongligui", "场上", "!CannotMoveWhileUnattached");
        public void TestGrant_WM082_1b_Famous() => CheckGrant("WM082_luodandemilu", "场上", "传闻");
        public void TestGrant_WM082_1c_CannotBeAttached() => CheckGrant("WM082_luodandemilu", "场上", "!CannotBeAttached");
        public void TestGrant_WM083_1_NonAsset() => CheckGrant("WM083_yinmiduikang", "手牌", "非资产");
        public void TestGrant_WM087_1_NonAsset() => CheckGrant("WM087_gaoyangzhixue", "手牌", "非资产");
        public void TestGrant_WM088_1_NonAsset() => CheckGrant("WM088_xianchangdiaocha", "手牌", "非资产");
        public void TestGrant_WM089_1_NonAsset() => CheckGrant("WM089_weijiezhimi", "手牌", "非资产");
        public void TestGrant_WM089_2_Famous() => CheckGrant("WM089_weijiezhimi", "场上", "传闻");
        public void TestGrant_WM090_1_NonAsset() => CheckGrant("WM090_chayezhanbufa", "手牌", "非资产");
        public void TestGrant_WM095_1_Famous() => CheckGrant("WM095_wuyediantai", "秘社", "传闻");
        public void TestGrant_XG002_1_LeaderIfExposed() => CheckGrant("XG002_wuxiadesuofeiya", "场上", "领袖", "暴露");
        public void TestGrant_XG003_1_NonAsset() => CheckGrant("XG003_aliadeniedemozhou", "手牌", "非资产");
        public void TestGrant_XG004_1_NonAsset() => CheckGrant("XG004_zhanduanyinguo", "手牌", "非资产");
        public void TestGrant_XG006_1_NonAsset() => CheckGrant("XG006_cioushicanpianyiwu", "手牌", "非资产", "暴露");
        public void TestGrant_XG011_1_SpiritIfSecret() => CheckGrant("XG011_yinhunshushi", "场上", "灵体", "隐秘");
        public void TestGrant_XG014_1_Confusion() => CheckGrant("XG014_xiumiezhe", "场上", "混乱");
        public void TestGrant_XG014_2_SpiritIfSecret() => CheckGrant("XG014_xiumiezhe", "场上", "灵体", "隐秘");
        public void TestGrant_XG015_1_Confusion() => CheckGrant("XG015_wuyonghaiguai", "场上", "混乱");
        public void TestGrant_XG015_2_NoEquipment() => CheckGrant("XG015_wuyonghaiguai", "场上", "!CannotBeAttached");
        public void TestGrant_XG016_1_LeaderIfExposed() => CheckGrant("XG016_jishirendaisenpazuo", "场上", "领袖", "暴露");
        public void TestGrant_XG017_1_Public() => CheckGrant("XG017_zhuanjiayantaohui", "手牌", "公开");
        public void TestGrant_XG017_2_Renown() => CheckGrant("XG017_zhuanjiayantaohui", "场上", "声望", "暴露");
        public void TestGrant_XG018_1_ManeuverIfExposed() => CheckGrant("XG018_oumigaxiaojie", "场上", "机动", "暴露");
        public void TestGrant_XG019_1_NonAsset() => CheckGrant("XG019_qianghuotanpan", "手牌", "非资产");
        public void TestGrant_XG020_1_NonAsset() => CheckGrant("XG020_jinling", "手牌", "非资产");
        public void TestGrant_XG022_1_Slow() => CheckGrant("XG022_matutapadukeni", "场上", "迟缓");
        public void TestGrant_XG022_2_Renown() => CheckGrant("XG022_matutapadukeni", "场上", "声望");
        public void TestGrant_XG023_1_NonAsset() => CheckGrant("XG023_abaiduosidewange", "手牌", "非资产", "暴露");
        public void TestGrant_XG025_1_Spirit() => CheckGrant("XG025_changgui", "场上", "灵体");
        public void TestGrant_XG026_1_Guard() => CheckGrant("XG026_kanchangdashou", "场上", "护卫1", "隐秘");
        public void TestGrant_XG027_1_Spirit() => CheckGrant("XG027_hanlangdeyuanling", "场上", "灵体");
        public void TestGrant_XG029_1_Spirit() => CheckGrant("XG029_xiriyinying", "场上", "灵体");
        public void TestGrant_XG031_1_Spirit() => CheckGrant("XG031_mizhicuimilakuiya", "场上", "灵体");
        public void TestGrant_XG031_2_Confusion() => CheckGrant("XG031_mizhicuimilakuiya", "场上", "混乱");
        public void TestGrant_XG031_3_WithdrawIfSecret() => CheckGrant("XG031_mizhicuimilakuiya", "场上", "撤回", "隐秘");
        public void TestGrant_XG034_1_NonAssetIfExposed() => CheckGrant("XG034_xuezhongyunsheng", "手牌", "非资产", "暴露");
        public void TestGrant_XG036_1_Public() => CheckGrant("XG036_baoliudilieren", "手牌", "公开");
        public void TestGrant_XG036_2_NonAsset() => CheckGrant("XG036_baoliudilieren", "手牌", "非资产");
        public void TestGrant_XG037_2_NonAsset() => CheckGrant("XG037_meizhimixieer", "手牌", "非资产");
        public void TestGrant_XG038_2_Withdraw() => CheckGrant("XG038_mianyinmaogaoxing", "场上", "撤回", "隐秘");
        public void TestGrant_XG038_3_NoEquipment() => CheckGrant("XG038_mianyinmaogaoxing", "场上", "!CannotBeAttached");
        public void TestGrant_XG039_1_RenownIfSecret() => CheckGrant("XG039_zhuchanggeshou", "场上", "声望", "隐秘");
        public void TestGrant_XG042_1_NonAsset() => CheckGrant("XG042_lianhuanbaozha", "手牌", "非资产", "暴露");
        public void TestGrant_XG043_1_NonAssetIfExposed() => CheckGrant("XG043_anyemimou", "手牌", "非资产", "暴露");
        public void TestGrant_XG044_2_Guard() => CheckGrant("XG044_jielei", "地区", "护卫2");
        public void TestGrant_XG047_1_Withdraw() => CheckGrant("XG047_shishuizhenghouqun", "地区", "撤回");
        public void TestGrant_XG048_1_FamousIfSecret() => CheckGrant("XG048_tielongquanjisaichang", "秘社", "传闻", "隐秘");
        public void TestGrant_XG048_2_NonAssetIfExposed() => CheckGrant("XG048_tielongquanjisaichang", "手牌", "非资产", "暴露");
        public void TestGrant_XQ005_0_Leader() => CheckGrant("XQ005_tianhuodejieliewa", "场上", "领袖");
        public void TestGrant_XQ006_A_Leader() => CheckGrant("XQ006_rumengdefeinandier", "场上", "领袖");
        public void TestGrant_XQ006_B_Spirit() => CheckGrant("XQ006_rumengdefeinandier", "场上", "灵体");
        public void TestGrant_XQ010_A_Withdraw() => CheckGrant("XQ010_xiewukexing", "场上", "撤回");
        public void TestGrant_XQ011_A_Withdraw() => CheckGrant("XQ011_yilishabaizhigengniao", "场上", "撤回");
        public void TestGrant_XQ011_B_Kill1() => CheckGrant("XQ011_yilishabaizhigengniao", "场上", "杀伤1");
        public void TestGrant_XQ016_0_Public() => CheckGrant("XQ016_fawubulvshituan", "手牌", "公开");
        public void TestGrant_XQ019_A_Spirit() => CheckGrant("XQ019_shanglihuashen", "场上", "灵体");
        public void TestGrant_XQ019_A_Kill3() => CheckGrant("XQ019_shanglihuashen", "场上", "杀伤3");
        public void TestGrant_XQ022_A_Public() => CheckGrant("XQ022_zhouyiyuanbeilunxiensi", "手牌", "公开");
        public void TestGrant_XQ023_0_Public() => CheckGrant("XQ023_jinshendebanshiyuan", "手牌", "公开");
        public void TestGrant_XQ023_0_Withdraw() => CheckGrant("XQ023_jinshendebanshiyuan", "场上", "撤回");
        public void TestGrant_XQ024_0_Public() => CheckGrant("XQ024_fangbaojingcha", "手牌", "公开");
        public void TestGrant_XQ031_0_Leader() => CheckGrant("XQ031_molandazhujiao", "场上", "领袖");
        public void TestGrant_XQ031_0_Public() => CheckGrant("XQ031_molandazhujiao", "手牌", "公开");
        public void TestGrant_XQ031_0_RenownKeyword() => CheckGrant("XQ031_molandazhujiao", "场上", "声望");
        public void TestGrant_XQ041_A_Spirit() => CheckGrant("XQ041_qidizhimeng", "场上", "灵体");
        public void TestGrant_XQ042_A_Withdraw() => CheckGrant("XQ042_huanhua", "地区", "撤回");
        public void TestGrant_XQ046_0_Public() => CheckGrant("XQ046_wumingshiti", "手牌", "公开");
        public void TestGrant_XQ048_0_Public() => CheckGrant("XQ048_jietouyanshuojia", "手牌", "公开");
        public void TestGrant_XQ048_0_RenownKeyword() => CheckGrant("XQ048_jietouyanshuojia", "场上", "声望");
        public void TestGrant_XQ051_0_Public() => CheckGrant("XQ051_kaitelinnvshi", "手牌", "公开");
        public void TestGrant_XQ051_0_RenownKeyword() => CheckGrant("XQ051_kaitelinnvshi", "场上", "声望");
    }
}
