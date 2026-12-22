using System.Collections.Generic;
using System.Linq;

namespace Script.IO
{
    // 服务端只消费 Rivals / Merge（账号挑战进度合并），这一半保持零客户端依赖，
    // 便于随 Script/IO 整体进入服务端发布包。
    // 客户端存档、UI 与网络同步逻辑在 Script/UI/SoloChallengeClient.cs（不进服务端包）。
    internal static partial class SoloChallenge
    {
        internal sealed partial record Rival(string Id, string Name, string Art)
        {
            internal BotDeckCatalog.Profile Deck => BotDeckCatalog.Profiles.First(p => p.Id == Id);
        }

        internal static readonly Rival[] Rivals =
        {
            new("red-black-modern", "现代红黑鸣钟 BOT", "JC/JC119_shoumiren"),
            new("white-anglican", "圣公会 BOT", "XQ/XQ031_molandazhujiao"),
            new("yellow-white-spells", "黄白法术 BOT", "XG/XG001_yinyaotanqiuzhe"),
            new("green-black-renown", "绿黑速攻 BOT", "BH/BH007_quanjishou"),
            new("blue-black-throne", "蓝黑王座会 BOT", "JC/JC030_juxingbianfu"),
            new("bell-mages", "红黄鸣钟 BOT", "XQ/XQ005_tianhuodejieliewa"),
            new("radio-luoteren", "午夜电台 BOT", "WM/WM095_wuyediantai"),
            new("revival", "黑白复活 BOT", "BQ/BQ059_yierjizhandoujiqun"),
            new("red-black-bell", "早期红黑鸣钟 BOT", "JC/JC045_zhongbaijisi"),
        };

        // 每套卡组独立记录已通过的最高难度，0 未通关，1 简单，2 普通，3 困难。
        internal static bool Merge(ref Dictionary<string, int> target, Dictionary<string, int> incoming)
        {
            if (incoming == null) return false;
            bool changed = false;
            foreach (var bot in Rivals)
            {
                int n = incoming.GetValueOrDefault(bot.Id);
                if (n < 1 || n > 3 || n <= (target?.GetValueOrDefault(bot.Id) ?? 0)) continue;
                target ??= new();
                target[bot.Id] = n;
                changed = true;
            }
            return changed;
        }
    }
}
