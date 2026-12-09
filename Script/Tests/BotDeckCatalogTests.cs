using System.Collections.Generic;
using System.Linq;
using Script.IO;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotDeckCatalogTests : TestRunner
    {
        public void TestRosterDecksPassRoomValidation()
        {
            var validator = new GameDeckValidator();
            var ids = new HashSet<string>();
            var decks = new HashSet<string>();

            Assert.AreEqual(11, BotDeckCatalog.Profiles.Count, "上游 10 套公开 BOT 卡组和电台测试卡组");
            foreach (var profile in BotDeckCatalog.Profiles)
            {
                Assert.IsTrue(ids.Add(profile.Id), $"重复 BOT ID：{profile.Id}");
                Assert.IsTrue(decks.Add(profile.DeckPath), $"重复卡组：{profile.DeckPath}");
                Assert.AreEqual(profile.Id, BotDeckCatalog.ProfileIdOf(profile.DeckPath), profile.Name);

                var source = DeckListLoader.Load(profile.DeckPath);
                Assert.IsNotNull(source, profile.DeckPath);
                string json = DeckListLoader.ToJsonText(source);
                Assert.IsTrue(validator.Validate(json, null, out var deck, out var name, out var count, out var error),
                    $"{profile.Name}：{error}");
                Assert.AreEqual(profile.Name, name, "房间可按卡组名恢复下拉框选中项");
                Assert.AreEqual(50, count, profile.Name);
                Assert.AreEqual(1, deck.TotalCouncilCount, profile.Name);
            }
        }

        public void TestSpecialDeckChoicesArePreserved()
        {
            var anglican = DeckListLoader.Load(BotDeckCatalog.DefaultDeckPath);
            Assert.AreEqual("res://Cards/Data/CouncilCards/LC/MSLC04_shenggonghui.tres", anglican.Councils[0].TemplatePath,
                "圣公会使用上游的洛城秘社");
            var shoggoth = DeckListLoader.Load("res://Decks/锁定修格斯 BOT.json");
            Assert.AreEqual("res://Cards/Data/PlayerCards/BQ/BQ045_zhuizongzhehekate.tres", shoggoth.CoreCharacterPath,
                "修格斯核心角色独立于主牌组");
            var blueDragon = DeckListLoader.Load("res://Decks/纯蓝龙之欢宴 BOT.json");
            Assert.AreEqual(5, blueDragon.Cards.Single(card => card.TemplatePath.Contains("/BQ040_")).Copies,
                "龙之欢宴保留五张鲜血");
            var baku = DeckListLoader.Load("res://Decks/黄紫貘组 BOT.json");
            Assert.AreEqual(5, baku.Cards.Single(card => card.TemplatePath.Contains("/BQ009_")).Copies,
                "貘组保留五张精神锚点");
        }
    }
}
