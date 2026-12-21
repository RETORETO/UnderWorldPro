import unittest
from bot_district_batch import summarize
from bot_district_summary import sign_p, breakdown
from bot_district_tenure import sources
from bot_timing_study import ThreatBook


class BatchTests(unittest.TestCase):
    def test_selection_not_starts(self):
        row=dict(seed=123,family="draw",kind="ability",gain=1,handDelta=1,
                 marks=[[0,0],[1,0]],owners=[None,None],observations=[{},{}])
        report=summarize([row],[dict(seed=456)],100)
        self.assertEqual((report["valid"],report["excluded"]),(1,1))
        self.assertEqual(breakdown([row])["unchanged"],0)
        with self.assertRaises(ValueError):
            summarize([row,row],[],100)

    def test_sign(self):
        self.assertIsNone(sign_p(0,0))
        self.assertEqual(sign_p(1,1),1)
        self.assertEqual(sign_p(3,0),.25)
        self.assertEqual(sign_p(0,3),.25)

    def test_covert_is_not_current_engine(self):
        book=ThreatBook()
        body=dict(id="a",loc="r",flags=[6,0,1,0,1,0],code="LC011",stats=[4,2,0,0,2,0,0,0])
        f=dict(cards=[body,dict(body,id="b",flags=[6,0,-1,1,1,0],code=None,stats=None)])
        self.assertEqual(sources(f,"r","x",book),[])
        self.assertEqual(sources(f,"r","x",book,True),["LC011"])

