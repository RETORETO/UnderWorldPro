using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.IO;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【大厅/房间 · 卡组校验】服务端卡组校验实现。
    ///
    /// 校验内容：
    ///  1. 卡组 JSON 结构合法（`DeckListLoader.LoadFromText`）或 `deckId` 指向服务端本地卡组文件；
    ///  2. 条目非空（至少 1 张玩家卡）；
    ///  3. 每个模板路径都能解析到模板（`ResourceLoader.Load`，存在性检查）；
    ///  4. 秘社缺失时 `DeckListLoader` 已兜底补默认秘社（与单机一致）；
    ///  5. 【构筑规则 a】玩家卡组总张数 **≥ 50**；
    ///  6. 【构筑规则 c】**同名张数**（`DeckCopyLimit`，与客户端构筑界面共用）：同名牌合计 ≤ 3；
    ///     牌面带「唯一」⇒ 同名 ≤ 1；卡文声明"构筑时数量没有限制"的卡名（如 JC125）豁免；
    ///  7. 【构筑规则 b】若卡组携带的秘社声明了构筑限制（`CouncilCardData.Restrictions` 非空），
    ///     则展开后的玩家卡列表必须满足全部限制；不满足时把**具体限制文案**透出（fail 原因）。
    ///
    /// 触发时点：**点「准备」时**校验（不通过则准备不生效）；**点「开始对局」时复检**（不通过则不开始并取消该方准备）。
    /// </summary>
    public class GameDeckValidator : IDeckValidator
    {
        /// <summary>玩家卡组最小张数（构筑规则 a）。</summary>
        public const int MinDeckCardCount = 50;

        public bool Validate(string deckJson, string deckId,
            out DeckList deck, out string deckName, out int cardCount, out string error)
        {
            deck = null;
            deckName = null;
            cardCount = 0;
            error = null;

            // ⓪ 【2026-11-13】本方法会经 `CardTemplateLookup.LoadPlayerByPath` 摸到**整套卡组模板**，
            // 而那条链路带 `CardEffectFactory.EnsureEffects`。校验发生在**大厅选卡组**阶段，
            // 早于对局初始化 ⇒ 若此时效果构建器还没注册，模板会被误判"注入过"，开局后全库卡牌效果消失
            // （实测表现：已经测试通过的卡双击报「无可激活能力」）。与 `NetClientCardManager` 同一纪律：
            // 任何可能触发 EnsureEffects 的入口，自己先保证构建器已就位（幂等、几十微秒）。
            WebDiagnostics.Mark("deck.validate");
            Cards.Effects.AllEffects.RegisterAll();

            // ① 取卡组（客户端内联 JSON 优先；否则服务端本地路径）
            if (!string.IsNullOrWhiteSpace(deckJson))
            {
                deck = DeckListLoader.LoadFromText(deckJson, "client-inline");
                if (deck == null) { error = "卡组 JSON 无法解析"; return false; }
            }
            else if (!string.IsNullOrWhiteSpace(deckId))
            {
                deck = DeckListLoader.Load(deckId.Trim());
                if (deck == null) { error = $"服务端找不到卡组：{deckId}"; return false; }
            }
            else
            {
                error = "未提交卡组";
                return false;
            }

            // ② 条目非空
            if (deck.ExcludedTemplatePath != null)
            {
                error = $"指示物或转变面不能独立加入卡组：{deck.ExcludedTemplatePath}";
                return false;
            }
            if (deck.Cards == null || deck.Cards.Count == 0) { error = "卡组没有任何卡牌"; return false; }

            // ③ 模板存在性（基础校验：坏路径/不存在的卡直接判违规）+ 收集展开后的玩家卡模板
            var expanded = new List<PlayerCardData>();
            for (int i = 0; i < deck.Cards.Count; i++)
            {
                var entry = deck.Cards[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.TemplatePath))
                {
                    error = $"第 {i + 1} 条卡牌缺少模板路径";
                    return false;
                }
                if (entry.Copies <= 0) { error = $"第 {i + 1} 条卡牌份数非法（{entry.Copies}）"; return false; }
                // 【W-1】走统一入口：校验会连续摸完一整套卡组，裸 Load 很可能撞上"已被别处加载过"的同一资源
                var tmpl = Script.IO.CardTemplateLookup.LoadPlayerByPath(entry.TemplatePath);
                if (tmpl == null)
                {
                    error = $"卡牌模板不存在：{entry.TemplatePath}";
                    return false;
                }
                if (Script.Manager.TokenLifecycleRule.IsTokenTemplate(tmpl))
                {
                    error = $"指示物不能加入主牌组：{tmpl.CardName}";
                    return false;
                }
                // 按份数展开（构筑限制按"实际张数"统计，必须展开）
                for (int c = 0; c < entry.Copies; c++) expanded.Add(tmpl);
            }

            // 读取器已保留首张秘社，并在缺失时补默认。
            var councilEntry = deck.Councils[0];
            var councilTemplate = CardTemplateLookup.LoadCouncilByPath(councilEntry.TemplatePath);
            if (councilTemplate == null)
            {
                error = $"秘社模板不存在：{councilEntry.TemplatePath}";
                return false;
            }
            if (!councilTemplate.CanBeInitialCouncil)
            {
                error = $"{councilTemplate.CardName}不能作为初始秘社";
                return false;
            }
            var councilTemplates = new[] { councilTemplate };

            int totalCoreCount = expanded.RemoveAll(CoreDeckRule.IsCoreCharacter);
            cardCount = expanded.Count;
            if (!string.IsNullOrWhiteSpace(deck.CoreCharacterPath))
            {
                var core = CardTemplateLookup.LoadPlayerByPath(deck.CoreCharacterPath);
                if (!CoreDeckRule.IsCoreCharacter(core))
                {
                    error = "核心角色必须是副名为「修格斯」的角色牌";
                    return false;
                }
                totalCoreCount++;
            }
            error = CoreDeckRule.Validate(councilTemplate, totalCoreCount);
            if (error != null) return false;

            // ⑤ 构筑规则 a：卡组总张数 ≥ 50
            if (cardCount < MinDeckCardCount)
            {
                error = $"卡组张数不足：当前 {cardCount} 张，需 ≥ {MinDeckCardCount} 张";
                GD.Print($"[GameDeckValidator] 卡组违规（张数不足）：{cardCount} < {MinDeckCardCount}");
                return false;
            }

            // ⑥ 构筑规则 c：同名张数（每名 ≤3 / 唯一牌 ≤1 / 卡文或秘社声明"数量不限"的卡名豁免）
            //    与客户端构筑界面**共用** `DeckCopyLimit`（唯一实现），避免"界面只提示的量"与"这里拦的量"不一致。
            var copyFailures = Script.Data.Cards.DeckCopyLimit.Describe(expanded, councilTemplates);
            if (copyFailures.Count > 0)
            {
                error = "同名卡张数超出限制：" + string.Join("；", copyFailures);
                GD.Print($"[GameDeckValidator] 卡组违规（同名张数）：{error}");
                return false;
            }

            var cardRestrictions = Script.Data.Cards.CardCouncilRestriction.Describe(expanded, councilTemplates);
            if (cardRestrictions.Count > 0)
            {
                error = string.Join("；", cardRestrictions);
                return false;
            }

            // ⑦ 构筑规则 b：初始秘社的限制
            WebDiagnostics.Mark("deck.council", "uid=" + councilTemplate.UID + " count=" + cardCount);
            var failures = councilTemplate.ValidateDeckDetailed(expanded);
            if (failures.Count > 0)
            {
                error = $"不符合秘社「{councilTemplate.CardName}」的构筑限制：" + string.Join("；", failures);
                GD.Print($"[GameDeckValidator] 卡组违规（秘社构筑限制）：{error}");
                return false;
            }

            CoreDeckRule.MoveListedCoreToSlot(deck, councilTemplate);
            WebDiagnostics.Mark("deck.accepted");
            deckName = string.IsNullOrWhiteSpace(deck.DeckName) ? "未命名卡组" : deck.DeckName;
            GD.Print($"[GameDeckValidator] 卡组通过（{deckName}，卡 {cardCount} 张 / 秘社 {deck.TotalCouncilCount} 张）");
            return true;
        }
    }
}
