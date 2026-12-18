using System;
using System.Collections.Generic;

namespace Script.IO
{
    /// <summary>内置 BOT 名称和对应的策略、卡组。</summary>
    public static class BotDeckCatalog
    {
        public sealed record Profile(string Id, string Name)
        {
            public string DeckPath => DeckCatalog.DeckDir + "/" + Name + ".json";
        }

        private const string DefaultBotName = "圣公会 BOT";
        public const string DefaultDeckPath = DeckCatalog.DeckDir + "/" + DefaultBotName + ".json";

        // 上游 BOT_PROFILES 的显示顺序，电台是另附的测试卡组。
        public static IReadOnlyList<Profile> Profiles { get; } = Array.AsReadOnly(new Profile[]
        {
            new("white-anglican", DefaultBotName),
            new("green-black-renown", "绿黑速攻 BOT"),
            new("yellow-white-spells", "黄白法术 BOT"),
            new("blue-dragon-feast", "纯蓝龙之欢宴 BOT"),
            new("shoggoth-locking", "锁定修格斯 BOT"),
            new("red-monastery", "纯红隐修会 BOT"),
            new("purple-matriarch", "纯紫主母 BOT"),
            new("black-purple-criminals", "黑紫罪犯 BOT"),
            new("yellow-purple-baku", "黄紫貘组 BOT"),
            new("grey-white-exposure", "灰白暴露 BOT"),
            new("rumor-radio", "黑黄紫电台 BOT"),
            new("red-black-bell", "红黑鸣钟教派（早期）"),
        });

        public static string ProfileIdOf(string deckPath)
        {
            foreach (var profile in Profiles)
            {
                if (string.Equals(profile.DeckPath, deckPath, StringComparison.Ordinal)) return profile.Id;
            }
            if (string.Equals(deckPath, DeckCatalog.DeckDir + "/圣公会BOT.json", StringComparison.Ordinal))
                return Profiles[0].Id;
            return null;
        }
    }
}
