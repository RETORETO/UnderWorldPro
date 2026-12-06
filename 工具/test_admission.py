"""Incremental admission gate regression tests; only temporary repositories are mutated."""
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from types import SimpleNamespace


class AdmissionTests(unittest.TestCase):
    def setUp(self):
        spec = importlib.util.spec_from_file_location('admission', Path(__file__).with_name('新增工作门禁.py'))
        self.gate = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.gate)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.git('init', '-q')
        self.git('config', 'user.email', 'fixture@example.invalid')
        self.git('config', 'user.name', 'fixture')
        self.write('初始.txt', 'base')
        self.git('add', '.')
        self.git('commit', '-qm', 'base')
        self.base = self.git('rev-parse', 'HEAD').strip()

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root).decode('utf-8')

    def write(self, path, content):
        p = self.root / path
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(content, encoding='utf-8')

    def test_untracked_and_committed_chinese_files_are_discovered(self):
        self.write('Cards/Effects/陌生名字.cs', 'new')
        self.write('已经提交.txt', 'committed')
        self.git('add', '已经提交.txt')
        self.git('commit', '-qm', 'work')
        found = self.gate.changed_files(self.root, self.base)
        self.assertIn('Cards/Effects/陌生名字.cs', found)
        self.assertIn('已经提交.txt', found)

    def test_rename_keeps_both_sides(self):
        self.git('mv', '初始.txt', '改名.txt')
        self.assertEqual({'初始.txt', '改名.txt'}, set(self.gate.changed_files(self.root, self.base)))

    def test_activation_baseline_catches_new_units_even_when_task_base_is_head(self):
        old = {'nodes': [self.node('JC001', 'Effects/A')]}
        now = {'nodes': [self.node('JC001', 'Effects/A'), self.node('LC001', 'Effects/B')]}
        required, removed = self.gate.unit_delta(old, now)
        self.assertEqual({'LC001@Effects/B'}, required)
        self.assertEqual(set(), removed)

    @staticmethod
    def node(card, path, fp='same', kind='ability'):
        return {'cardUid': card, 'nodePath': path, 'nodeId': card+'@'+path,
                'kind': kind, 'fingerprint': fp, 'resourcePath': 'res://Cards/Data/'+card+'.tres'}

    def test_changed_old_ability_does_not_require_untouched_ability(self):
        old = {'nodes': [self.node('JC001', 'Effects/A'), self.node('JC001', 'Effects/B')]}
        now = {'nodes': [self.node('JC001', 'Effects/A', 'changed'), self.node('JC001', 'Effects/B')]}
        self.assertEqual({'JC001@Effects/A'}, self.gate.unit_delta(old, now)[0])

    def test_child_action_delta_requires_parent_cover_unit(self):
        old = {'nodes': [self.node('JC001', 'Effects/A'), self.node('JC001', 'Effects/A/Actions/0', kind='action')]}
        now = {'nodes': [self.node('JC001', 'Effects/A'), self.node('JC001', 'Effects/A/Actions/0', 'changed', 'action')]}
        self.assertEqual({'JC001@Effects/A'}, self.gate.unit_delta(old, now)[0])

    def test_first_registration_requires_managed_card_even_with_node_coverage(self):
        card = self.node('JC001', 'Effects/A')
        card['registered'] = True
        index = {'nodes': [card]}
        scope = {'nodes': [{'cardUid': 'JC001', 'nodePath': 'Effects/A'}]}
        self.assertEqual(['NewCardManagedMissing:JC001'],
                         self.gate.new_card_scope_errors({'nodes': []}, index, scope))
        scope['cards'] = [{'cardUid': 'JC001', 'status': 'Managed'}]
        self.assertEqual([], self.gate.new_card_scope_errors({'nodes': []}, index, scope))
        self.assertEqual([], self.gate.new_card_scope_errors(index, index, {'nodes': scope['nodes']}))

    def test_scope_cannot_drop_managed_card_or_rewrite_activation(self):
        old = {'admission': {'activationCommit': 'a'*40}, 'cards': [{'cardUid': 'JC001', 'status': 'Managed'}]}
        new = {'admission': {'activationCommit': 'b'*40}, 'cards': [{'cardUid': 'JC001', 'status': 'Pending'}]}
        errors = self.gate.scope_regressions(old, new)
        self.assertGreaterEqual(len(errors), 2)

    def test_bindings_and_export_only_do_not_prove_scenarios(self):
        self.assertTrue(self.gate.missing_evidence({'SCN-A'}, []))
        self.assertTrue(self.gate.missing_evidence({'SCN-A'}, [{'kind': 'export', 'scenarios': [{'scenarioId':'SCN-A','status':'Passed'}]}]))

    def test_effect_profiles_block_missing_fields_unbound_profiles_and_wrong_effect(self):
        card = 'LC999'
        definitions = {
            'TURN_INSTANCE_LIMIT': ('CharacterActivated', ['MaxUsesPerTurn=1']),
            'DESTROYED_AREA_FAME': ('Continuous', ['PrereqKind=SelfAreaDestroyed', 'GrantsFame']),
            'AREA_ARRIVAL_REVEAL': ('EnterTriggerOther', []),
        }
        printed = {'cardUid': card, 'source': 'player', 'kind': 'card',
                   'nodePath': 'Cards/Cost', 'fields': ['PrintedProfile=' + p for p in definitions]}
        nodes = [printed]
        expected = []
        for profile, (timing, fields) in definitions.items():
            path = 'Effects/' + profile
            scenario = 'SCN-' + card + '-' + profile
            nodes.append({'cardUid': card, 'source': 'player', 'kind': 'ability',
                          'effectId': profile, 'nodePath': path, 'timing': timing,
                          'fields': ['EffectProfile=' + profile, *fields]})
            expected.append({'cardUid': card, 'expectationId': 'EXP-' + profile,
                             'effectId': profile, 'nodePath': path, 'decisionStatus': 'Confirmed',
                             'admissionProfiles': {profile: scenario}, 'requiredScenarios': [scenario]})
        index = {'nodes': nodes}
        expectations = {'expectations': expected}
        self.assertEqual([], self.gate.check_effect_profiles(index, expectations, {card}))
        bindings = [{'scenarioId': p['requiredScenarios'][0], 'admissionProfile': key}
                    for key, p in zip(definitions, expected)]
        self.assertEqual([], self.gate.check_effect_profiles(index, expectations, {card}, bindings))
        bindings[2].pop('admissionProfile')
        errors = self.gate.check_effect_profiles(index, expectations, {card}, bindings)
        self.assertEqual(['AdmissionProfileScenarioPurposeMismatch:SCN-LC999-AREA_ARRIVAL_REVEAL:AREA_ARRIVAL_REVEAL'], errors)
        nodes[3]['fields'].clear()  # Like LC002: no duplicate CardText on EffectData.
        self.assertEqual([], self.gate.check_effect_profiles(index, expectations, {card}))

        nodes[3]['fields'].append('EffectProfile=AREA_ARRIVAL_REVEAL')
        nodes[3]['timing'] = 'OnCardDied'
        errors = self.gate.check_effect_profiles(index, expectations, {card})
        self.assertTrue(any(e.startswith('AdmissionProfileArrivalMismatch:') for e in errors), errors)
        nodes[3]['timing'] = 'EnterTriggerOther'

        nodes[1]['fields'].remove('MaxUsesPerTurn=1')
        nodes[2]['fields'].remove('PrereqKind=SelfAreaDestroyed')
        expected[2]['requiredScenarios'] = []
        errors = self.gate.check_effect_profiles(index, expectations, {card})
        for code in ('AdmissionProfileLimitMismatch', 'AdmissionProfileGrantMismatch',
                     'InvalidAdmissionProfileScenario', 'AdmissionProfileScenarioMissing'):
            self.assertTrue(any(e.startswith(code + ':') for e in errors), errors)
        # 【SYS-07·2026-11-24】"卡文要求次数但声明漏填"必须**定位到能力**（卡@节点路径:档案），
        # 只报一个档案名等于让人自己翻整张卡；也不得把定位落到"整张卡"或空泛指。
        self.assertIn('AdmissionProfileLimitMismatch:LC999@Effects/TURN_INSTANCE_LIMIT:TURN_INSTANCE_LIMIT',
                      errors)

        expected[2]['requiredScenarios'] = ['SCN-LC999-AREA_ARRIVAL_REVEAL']
        expected[2]['nodePath'] = 'Effects/UnrelatedSibling'
        errors = self.gate.check_effect_profiles(index, expectations, {card})
        self.assertTrue(any(e.startswith('AdmissionProfileEffectMissing:') for e in errors), errors)

        nodes.pop()
        errors = self.gate.check_effect_profiles(index, expectations, {card})
        self.assertIn('AdmissionProfileAbilityMismatch:LC999:AREA_ARRIVAL_REVEAL:printed=1:declared=0', errors)
        self.assertEqual([], self.gate.check_effect_profiles(index, expectations, {'LC998'}))

        # 【JZ-A01·2026-11-24】门禁负例②：**声明了"来源区打出"许可却没有承诺** ⇒
        # 必须定位到**具体能力**（`卡@节点路径:档案`）。这是"非手牌许可的 UI 场景"缺失时的唯一可读线索：
        # 只报整卡名，等于让人自己翻这张卡的所有能力；只报档案名，则连是哪张卡都不知道。
        zone_nodes = [printed,
                      {'cardUid': card, 'source': 'player', 'kind': 'ability',
                       'effectId': 'JZ999_PlayFromGrave', 'nodePath': 'Effects/JZ999_PlayFromGrave',
                       'timing': 'Continuous', 'fields': ['EffectProfile=SOURCE_ZONE_PLAY']}]
        zone_errors = self.gate.check_effect_profiles(
            {'nodes': zone_nodes}, {'expectations': []}, {card})
        self.assertIn(
            'AdmissionProfileScenarioMissing:LC999@Effects/JZ999_PlayFromGrave:SOURCE_ZONE_PLAY',
            zone_errors)

        # 【JZ-A01·2026-11-24】门禁正负例③：印刷「墓地行动」不走 EffectData，而是 `cardRule`
        # 节点（`PlayerCardData.PlayableFromGraveyard`，JC085 是唯一实例）。它属于**原生非手牌打出
        # 声明**，卡文里那句「你可以从墓地中打出…就如同其在你手上一样」必须与它对上；
        # 少了这条，JC085 会长期误报 `printed=1:declared=0`（真缺口与误报混在一起）。
        grave_printed = {'cardUid': card, 'source': 'player', 'kind': 'card',
                         'nodePath': 'Cards/Cost', 'fields': ['PrintedProfile=SOURCE_ZONE_PLAY']}
        grave_nodes = [grave_printed,
                       {'cardUid': card, 'source': 'player', 'kind': 'cardRule',
                        'nodePath': 'Cards/PlayableFromGraveyard', 'fields': []}]
        self.assertEqual([], self.gate.check_effect_profiles(
            {'nodes': grave_nodes}, {'expectations': []}, {card}))
        grave_nodes.pop()   # 只剩卡文、没有任何实现声明 ⇒ 仍然必须报（不许变成豁免）
        self.assertIn(
            'AdmissionProfileAbilityMismatch:LC999:SOURCE_ZONE_PLAY:printed=1:declared=0',
            self.gate.check_effect_profiles({'nodes': grave_nodes}, {'expectations': []}, {card}))

    def test_partial_global_coverage_can_satisfy_exact_required_set(self):
        report = {'kind': 'test', 'scenarios': [{'scenarioId':'SCN-A','status':'Passed'}, {'scenarioId':'SCN-B','status':'NotRun'}]}
        self.assertEqual([], self.gate.missing_evidence({'SCN-A'}, [report]))
        self.assertTrue(self.gate.missing_evidence({'SCN-A','SCN-B'}, [report]))

    def test_unknown_source_cannot_be_accepted_as_zero_impact(self):
        cards, contracts, unknown = self.gate.map_files(['Script/Manager/Unmapped.cs'], {'nodes': []}, {'fileContracts':{}})
        self.assertEqual(['Script/Manager/Unmapped.cs'], unknown)

    def test_generated_uid_sidecars_follow_input_fingerprint_policy(self):
        cards,contracts,unknown=self.gate.map_files(
            ['Script/Data/Effects/Contracts/AdmissionValidator.cs.uid','Cards/Effects/generated.cs.uid'],
            {'nodes':[]},{'fileContracts':{}})
        self.assertEqual((set(),set(),[]),(cards,contracts,unknown))

    def test_only_image_path_can_be_exempt_but_faq_cannot(self):
        path = 'Cards/Data/PlayerCards/LC/LC001_card.tres'
        self.write(path, '[resource]\nCardImagePath = "res://Cards/Image/a.png"\nEffects = ["rule"]\n')
        self.git('add', '.')
        self.git('commit', '-qm', 'resource')
        base = self.git('rev-parse', 'HEAD').strip()
        self.write(path, '[resource]\nCardImagePath = "res://Cards/Image/b.png"\nEffects = ["rule"]\n')
        self.assertTrue(self.gate.only_cosmetic_resource_change(self.root, base, path))
        self.write(path, '[resource]\nCardImagePath = "res://Cards/Image/b.png"\nEffects = ["FAQ: changed"]\n')
        self.assertFalse(self.gate.only_cosmetic_resource_change(self.root, base, path))

    def test_removed_action_requires_surviving_parent(self):
        before = {'nodes':[self.node('JC001','Effects/A'), self.node('JC001','Effects/A/Actions/0',kind='action')]}
        current = {'nodes':[self.node('JC001','Effects/A')]}
        self.assertEqual({'JC001@Effects/A'}, self.gate.unit_delta(before,current)[0])

    def test_new_promise_keeps_legacy_sibling_pending(self):
        now = {'expectations':[{'expectationId':'EXP-LC001-A','cardUid':'LC001'}]}
        index = {'nodes':[self.node('LC001','Effects/A'),self.node('LC001','Effects/B')]}
        facts = {'LC001@Effects/A':{'ExpectationIds':['EXP-LC001-A']},'LC001@Effects/B':{'ExpectationIds':[]}}
        self.assertEqual({'LC001@Effects/A'},self.gate.changed_expectation_units({},now,index,facts))

    def test_actual_owner_maps_multi_card_nonstandard_script(self):
        files = ['Cards/Effects/Shared/Bundled.cs']
        owners = {files[0]:{'LC001','JZ001'}}
        cards, _, unknown = self.gate.map_files(files, {'nodes':[]}, {'fileContracts':{}}, owners)
        self.assertEqual({'LC001','JZ001'},cards)
        self.assertEqual([],unknown)

    def test_package_registration_maps_exported_delegate_calls(self):
        package = 'Cards/Effects/PlayerCards/XG/XGEffects.cs'
        self.write(package, '''public static class XGEffects
{
    public static void RegisterAll()
    {
        XG004_Effects.Register();
        XG035_Effects.Register();
        // XG048_Effects.Register();
    }
}
''')
        index = {'registrationOwners': {
            'XG004': 'Cards.Player.XG004_Effects',
            'XG035': 'Cards.Player.XG035_Effects',
            'XG048': 'Cards.Player.XG048_Effects',
        }}
        owners = self.gate.registration_files(self.root, index)
        cards, _, unknown = self.gate.map_files([package], index, {'fileContracts': {}}, owners)
        self.assertEqual({'XG004', 'XG035'}, cards)
        self.assertEqual([], unknown)

    def test_council_script_mapping_reads_root_resource_binding(self):
        resource = 'Cards/Data/CouncilCards/LC/MSLC04_council.tres'
        main_script = 'Cards/Script/CouncilCards/LC/ActualOwner.cs'
        nested_script = 'Cards/Script/CouncilCards/LC/NestedResource.cs'
        self.write(resource, f'''[gd_resource type="Resource" format=3]
[ext_resource type="Script" path="res://{nested_script}" id="nested"]
[ext_resource type="Script" path="res://{main_script}" id="council"]
[sub_resource type="Resource" id="restriction"]
script = ExtResource("nested")
[resource]
script = ExtResource("council")
''')
        index = {'nodes': [{'cardUid': 'MSLC04', 'source': 'council', 'resourcePath': 'res://' + resource}]}
        owners = self.gate.registration_files(self.root, index)
        cards, _, unknown = self.gate.map_files([main_script, nested_script], index, {'fileContracts': {}}, owners)
        self.assertEqual({'MSLC04'}, cards)
        self.assertEqual([nested_script], unknown)

    def test_unknown_card_resource_format_does_not_silently_pass(self):
        _, _, unknown = self.gate.map_files(['Cards/Other/new.gd'], {'nodes':[]}, {'fileContracts':{}})
        self.assertEqual(['Cards/Other/new.gd'],unknown)

    def test_incremental_scope_cannot_be_deleted(self):
        old={'nodes':[{'cardUid':'LC001','nodePath':'Effects/A'}]}
        self.assertTrue(self.gate.scope_regressions(old,{}))
        self.assertEqual([],self.gate.scope_regressions(old,{'cards':[{'cardUid':'LC001','status':'Managed'}]}))

    def test_invalid_baseline_fails_instead_of_falling_back_to_head(self):
        with self.assertRaises(ValueError):
            self.gate.commit(self.root,'not-a-real-baseline')

    def test_fatal_validator_exit_revokes_previous_completed_report(self):
        self.git('tag','codex/admission-activation',self.base)
        self.write('规则/受管范围.json',json.dumps({'admission':{'activationCommit':self.base},'cards':[]}))
        self.write('logs/admission.json','{"completed":true}')
        target=self.root/'logs/admission.json'
        def rejected(*_):
            raise SystemExit(1)
        api=SimpleNamespace(ROOT=self.root,RULES=self.root/'规则',LOGS=self.root/'logs',
            fingerprint_map=lambda:{'input':'digest'},inputs_digest=lambda _:'digest',
            git_head=lambda:self.base,load_binding=rejected,out=lambda _:None)
        args=SimpleNamespace(base=self.base,phase='evidence',run=[],json=str(target))
        code=self.gate.command(api,args)
        self.assertNotEqual(0,code)
        self.assertFalse(json.loads(target.read_text(encoding='utf-8'))['completed'])

    def test_baseline_cache_identity_includes_current_observer_protocol(self):
        path='Script/Tests/RuleManagement/AbilityNodeExporter.cs'
        self.write(path,'protocol-v1')
        api=SimpleNamespace(ROOT=self.root,LOGS=self.root/'logs')
        first=self.gate.baseline_cache(api,self.base)
        self.write(path,'protocol-v2')
        second=self.gate.baseline_cache(api,self.base)
        self.assertNotEqual(first,second,'新观察协议不能复用旧基线索引，误判历史节点为新增')

    def baseline_fixture(self):
        self.write('Script/Tests/RuleManagement/AbilityNodeExporter.cs', 'baseline-observer')
        self.write('Script/Tests/TestsRunner.cs', '            return runners;')
        self.write('Script/Tests/RuleManagement/RuleManagementExportTests.cs', 'original-assertions')
        self.write('规则/卡片验收承诺.json', '{"expectations":[]}')
        self.write('production.cs', 'baseline-game')
        self.write('GodotPath.txt', 'fixture')
        self.git('add', '.')
        self.git('commit', '-qm', 'baseline exporter')
        sha = self.git('rev-parse', 'HEAD').strip()
        self.write('Script/Tests/RuleManagement/AbilityNodeExporter.cs', 'current-observer')
        self.write('规则/卡片验收承诺.json', '{"expectations":["CURRENT-MUST-NOT-BE-COPIED"]}')
        self.write('production.cs', 'current-game')
        api = SimpleNamespace(ROOT=self.root, LOGS=self.root/'logs', GEN=self.root/'generated',
            CASE_PASSED='passed', report_method_index=lambda r, _: (
                {(s['name'], m['name']):m['status'] for s in r['suites'] for m in s['methods']}, []))
        return api, sha

    def baseline_build(self, sha, calls, *, fail=None, omit_observer_artifacts=False, native_gaps=None,
                       extra_native_failure=False):
        original_run = subprocess.run
        def run(cmd, *args, **kwargs):
            if '工具/build-and-test.sh' not in cmd:
                return original_run(cmd, *args, **kwargs)
            root = Path(kwargs['cwd'])
            native = len(calls) == 0
            role = 'native' if native else 'observer'
            calls.append(list(cmd))
            self.assertEqual('baseline-game', (root/'production.cs').read_text())
            self.assertEqual('{"expectations":[]}', (root/'规则/卡片验收承诺.json').read_text())
            self.assertEqual('baseline-observer' if native else 'current-observer',
                (root/'Script/Tests/RuleManagement/AbilityNodeExporter.cs').read_text())
            self.assertEqual('original-assertions',
                (root/'Script/Tests/RuleManagement/RuleManagementExportTests.cs').read_text())
            self.assertEqual('--only=RuleManagementExportTests' if native else
                '--only=BaselineObservationTests', cmd[-1])
            if not native:
                self.assertIn('new BaselineObservationTests()', (root/'Script/Tests/TestsRunner.cs').read_text())
                self.assertIn('new RuleManagementExportTests().TestExport_产物落盘且排序稳定()',
                    (root/'Script/Tests/BaselineObservationTests.cs').read_text(encoding='utf-8'))
            name = cmd[2]
            logs = root/'logs'; logs.mkdir(exist_ok=True)
            failed = fail == role
            method = 'TestValidation_真实输入零违规' if native else 'TestObserveBaselineObjects'
            suite = 'RuleManagementExportTests' if native else 'BaselineObservationTests'
            methods = [{'name':method, 'status':'fail' if failed else 'passed'}]
            if native:
                methods.append({'name':self.gate.BASELINE_WRITER, 'status':'passed'})
                if extra_native_failure:
                    methods.append({'name':'TestOtherNativeFailure', 'status':'fail'})
            report = {'status':'completed', 'casesFailed':int(failed), 'engineErrors':0,
                'suites':[{'name':suite, 'methods':methods}]}
            self.gate.write(logs/(name+'.json'), report)
            self.gate.write(logs/(name+'.run.json'), {'commit':sha, 'complete':True,
                'exitCode':int(failed), 'drift':[],
                'reportSha256':self.gate.digest(logs/(name+'.json'))})
            (logs/(name+'.txt')).write_text(role+' diagnostic', encoding='utf-8')
            if native or not omit_observer_artifacts:
                gen = root/'generated'; gen.mkdir(exist_ok=True)
                nodes = [self.node('JC001','Effects/A')]
                if not native:
                    nodes.append(self.node('JC001','Cards/UniqueField',kind='cardRule'))
                self.gate.write(gen/'card-abilities.json', {'nodes':nodes, 'failures':[]})
                self.gate.write(gen/'contract-consumers.json', {'contracts':[]})
                self.gate.write(gen/'validation.json', {'coverageViolations':(native_gaps or []) if native else
                    [{'recordId':'JC001', 'message':'UniqueField requires a new promise'}]})
            return SimpleNamespace(returncode=int(failed))
        return run

    def test_baseline_native_validation_then_observer_facts_preserve_old_promises(self):
        api, sha = self.baseline_fixture(); calls=[]
        with patch.object(self.gate.subprocess, 'run', side_effect=self.baseline_build(sha,calls)), \
                patch.object(self.gate, 'bash_executable', return_value='fixture-bash'):
            index = self.gate.baseline_export(api, sha)
        self.assertEqual(2,len(calls))
        self.assertIn('JC001@Cards/UniqueField', self.gate.units(index))
        cache = self.gate.baseline_cache(api,sha)
        self.assertEqual([],self.gate.read(cache/'native-validation.json')['coverageViolations'])
        self.assertTrue(self.gate.read(cache/'observer-validation.json')['coverageViolations'])
        self.assertEqual('baseline-observation',self.gate.read(cache/'manifest.json')['kind'])
        self.assertEqual('{"expectations":["CURRENT-MUST-NOT-BE-COPIED"]}',
                         (self.root/'规则/卡片验收承诺.json').read_text())

    def test_baseline_native_or_observer_failure_is_persisted_and_never_cached(self):
        for role in ['native','observer']:
            with self.subTest(role=role):
                api,sha=self.baseline_fixture(); calls=[]
                with patch.object(self.gate.subprocess,'run',side_effect=self.baseline_build(sha,calls,fail=role)), \
                        patch.object(self.gate,'bash_executable',return_value='fixture-bash'):
                    with self.assertRaisesRegex(ValueError,'BaselineExportUnsupported'):
                        self.gate.baseline_export(api,sha)
                self.assertFalse((self.gate.baseline_cache(api,sha)/'manifest.json').exists())
                failures=list((api.LOGS/'admission-baseline-failures'/sha).glob('*/failure.json'))
                self.assertTrue(failures)
                saved=self.gate.read(failures[-1]); self.assertFalse(saved['completed'])
                self.assertTrue(any(n.endswith('.txt') for n in saved['files']))

    def test_baseline_observer_cannot_reuse_native_artifacts_when_writer_does_nothing(self):
        api,sha=self.baseline_fixture();calls=[]
        with patch.object(self.gate.subprocess,'run',side_effect=self.baseline_build(
                sha,calls,omit_observer_artifacts=True)), \
                patch.object(self.gate,'bash_executable',return_value='fixture-bash'):
            with self.assertRaises((ValueError,FileNotFoundError)):
                self.gate.baseline_export(api,sha)
        self.assertFalse((self.gate.baseline_cache(api,sha)/'manifest.json').exists())

    def test_native_unique_repair_preserves_failure_and_requires_same_nodes_on_cache_reuse(self):
        api, sha = self.baseline_fixture()
        calls = []
        gap = {'recordId':'JC001', 'field':'expectations',
               'location':'规则/卡片验收承诺.json#coverage',
               'message':'节点 Cards/UniqueField（cardRule，能力 UniqueField）没有任何承诺覆盖'}
        repaired = {'JC001@Cards/UniqueField'}
        with (
            patch.object(self.gate.subprocess, 'run', side_effect=self.baseline_build(
                sha, calls, fail='native', native_gaps=[gap])),
            patch.object(self.gate, 'bash_executable', return_value='fixture-bash'),
        ):
            with self.assertRaisesRegex(ValueError, 'BaselineExportUnsupported'):
                self.gate.baseline_export(api, sha, {'JC002@Cards/UniqueField'})
            calls.clear()
            index = self.gate.baseline_export(api, sha, repaired)
        self.assertIn('JC001@Cards/UniqueField', self.gate.units(index))
        cache = self.gate.baseline_cache(api, sha)
        self.assertEqual([gap], self.gate.read(cache/'native-validation.json')['coverageViolations'])
        self.assertEqual(1, self.gate.read(cache/'admission-baseline-native.run.json')['exitCode'])
        self.assertEqual(sorted(repaired), self.gate.read(cache/'manifest.json')['nativeCoverageRepairs'])
        with self.assertRaisesRegex(ValueError, 'BaselineCoverageRepairsMissing'):
            self.gate.baseline_export(api, sha)
        self.assertEqual(index, self.gate.baseline_export(api, sha, repaired))

    def test_native_unique_repair_cannot_hide_failure_in_another_method(self):
        api, sha = self.baseline_fixture()
        calls = []
        gap = {'recordId':'JC001', 'field':'expectations',
               'location':'规则/卡片验收承诺.json#coverage',
               'message':'节点 Cards/UniqueField（cardRule，能力 UniqueField）没有任何承诺覆盖'}
        with (
            patch.object(self.gate.subprocess, 'run', side_effect=self.baseline_build(
                sha, calls, fail='native', native_gaps=[gap], extra_native_failure=True)),
            patch.object(self.gate, 'bash_executable', return_value='fixture-bash'),
        ):
            with self.assertRaisesRegex(ValueError, 'BaselineExportUntrusted'):
                self.gate.baseline_export(api, sha, {'JC001@Cards/UniqueField'})
        self.assertEqual(1, len(calls))

    def test_baseline_requires_both_native_validation_and_real_artifact_writer(self):
        for missing in ['TestValidation_真实输入零违规', self.gate.BASELINE_WRITER]:
            with self.subTest(missing=missing):
                api,sha=self.baseline_fixture();calls=[]
                build=self.baseline_build(sha,calls)
                def omit(cmd,*args,**kwargs):
                    result=build(cmd,*args,**kwargs)
                    if '工具/build-and-test.sh' in cmd:
                        logs=Path(kwargs['cwd'])/'logs';name=cmd[2]
                        report=self.gate.read(logs/(name+'.json'))
                        report['suites'][0]['methods']=[m for m in report['suites'][0]['methods'] if m['name']!=missing]
                        self.gate.write(logs/(name+'.json'),report)
                        binding=self.gate.read(logs/(name+'.run.json'))
                        binding['reportSha256']=self.gate.digest(logs/(name+'.json'))
                        self.gate.write(logs/(name+'.run.json'),binding)
                    return result
                with patch.object(self.gate.subprocess,'run',side_effect=omit), \
                        patch.object(self.gate,'bash_executable',return_value='fixture-bash'):
                    with self.assertRaisesRegex(ValueError,'BaselineNativeValidationMissing'):
                        self.gate.baseline_export(api,sha)
                self.assertEqual(1,len(calls))

    def test_baseline_cached_diagnostics_cannot_be_rewritten_as_zero_violations(self):
        api,sha=self.baseline_fixture();calls=[]
        with patch.object(self.gate.subprocess,'run',side_effect=self.baseline_build(sha,calls)), \
                patch.object(self.gate,'bash_executable',return_value='fixture-bash'):
            self.gate.baseline_export(api,sha)
        cache=self.gate.baseline_cache(api,sha)
        self.gate.write(cache/'observer-validation.json',{'coverageViolations':[]})
        with self.assertRaisesRegex(ValueError,'BaselineCacheInvalid'):
            self.gate.baseline_export(api,sha)

    def test_card_ruling_does_not_import_unrelated_legacy_cards(self):
        old={'rulings':[{'rulingId':'R01','scope':{'kind':'Card','cardUid':'JC001'},'decision':'unchanged'}]}
        now={'rulings':old['rulings']+[{'rulingId':'R10','scope':{'kind':'Card','cardUid':'XQ033'}}]}
        self.assertEqual({'XQ033'},self.gate.ruling_affected_cards(old,now,{'nodes':[]}))

    def test_ruling_scope_move_requires_old_and_new_card(self):
        old={'rulings':[{'rulingId':'R10','scope':{'kind':'Card','cardUid':'JC001'}}]}
        now={'rulings':[{'rulingId':'R10','scope':{'kind':'Card','cardUid':'XQ033'}}]}
        self.assertEqual({'JC001','XQ033'},self.gate.ruling_affected_cards(old,now,{'nodes':[]}))

    def test_shared_or_unresolved_ruling_keeps_conservative_scope(self):
        for scope in [{'kind':'Global','affectedCards':['XQ033']},{'kind':'Card'},{'kind':'Effect','effectId':'unknown'}]:
            self.assertIsNone(self.gate.ruling_affected_cards({}, {'rulings':[{'rulingId':'R10','scope':scope}]},{'nodes':[]}))

    def test_removed_and_effect_rulings_use_machine_identity(self):
        old={'rulings':[{'rulingId':'R10','scope':{'kind':'Card','cardUid':'XQ033'}}]}
        self.assertEqual({'XQ033'},self.gate.ruling_affected_cards(old,{}, {'nodes':[]}))
        now={'rulings':[{'rulingId':'R11','scope':{'kind':'Effect','effectId':'XQ001_A'}}]}
        idx={'nodes':[{'cardUid':'XQ001','effectId':'XQ001_A'}]}
        self.assertEqual({'XQ001'},self.gate.ruling_affected_cards({},now,idx))


if __name__ == '__main__':
    unittest.main()
