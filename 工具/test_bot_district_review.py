import unittest

from BOT地区与资产复盘 import metrics


class DistrictReviewTests(unittest.TestCase):
    def test_seat_and_actual_score(self):
        match = dict(Result=dict(Winner=2, Turn=7, Score1=6, Score2=8), ActionDecisions=[], ScoreTraces=[])
        log = """
[AreaManager] 地区 inst_11 赢取结算完成，P1 获得 4 分
[AreaManager] 地区 inst_12 赢取结算完成，P2 获得 3 分
[AreaManager] 地区 inst_13 赢取结算完成，P2 获得 4 分
[PlayerManager] 玩家2 获得 1 点临时费用（当前 1）
玩家2 支付：先花临时费用 1 点（剩余临时费用 0）
[PlayerManager] 玩家1 步骤结束 → 清除临时费用 1 点
"""
        counts = metrics(match, 2, log)
        self.assertEqual((1, 7, 8, 1, 1), tuple(counts[k] for k in
                         ("Wins", "OwnPoints", "Score", "OwnHigh", "RivalHigh")))
        self.assertEqual((1, 1, 0), tuple(counts[k] for k in ("Generated", "Spent", "Expired")))

    def test_only_executed_assets_once(self):
        match = dict(Result=dict(Winner=1, Turn=8, Score1=8, Score2=7), ActionDecisions=[
            dict(Seat=1, Turn=3, SelectedKey="asset:a", SelectedKind="EstablishAsset"),
            dict(Seat=2, Turn=3, SelectedKey="asset:c", SelectedKind="EstablishAsset"),
            dict(Seat=1, Turn=5, SelectedKey="asset:b", SelectedKind="EstablishAsset")],
            ScoreTraces=[dict(DecisionIndex=i, Key="asset:" + key, TemplateUid=card)
                         for i, key, card in [(0, "a", "JC089_curse"), (0, "a", "JC089_curse"),
                                              (0, "b", "JC091_murder"), (1, "c", "JC091_murder"),
                                              (2, "b", "JC091_murder")]])
        counts = metrics(match, 1, "")
        self.assertEqual((1, 1, 1, 1), tuple(counts[k] for k in
                         ("OpeningAssets", "EstablishAsset.JC089", "EstablishAsset.JC091", "LateAsset.JC091")))
