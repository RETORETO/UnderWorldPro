"""Git facts and admission orchestration; semantic coverage is exported by C#.

No third-party packages. Cached baseline exports are produced in detached worktrees,
never by checking out or modifying the caller's working tree.
"""
from collections import Counter
from pathlib import Path
import hashlib
import json
import os
import re
import shutil
import subprocess
import tempfile

ACTIVATION_REF = 'refs/tags/codex/admission-activation'
UNIT_KINDS = {'ability', 'mode', 'cardRule'}
# 印刷「墓地行动」的唯一节点路径（`PlayerCardData.PlayableFromGraveyard`）。
PLAYABLE_FROM_GRAVEYARD_PATH = 'Cards/PlayableFromGraveyard'
BASELINE_PROTOCOL = 'native-validation-then-observer-facts-v4'
BASELINE_WRITER = 'TestExport_产物落盘且排序稳定'
BASELINE_SUITE = 'BaselineObservationTests'
BASELINE_NATIVE_VALIDATION = ('RuleManagementExportTests', 'TestValidation_真实输入零违规')
BASELINE_OBSERVATION_SOURCE = '''namespace Script.Tests
{
    // Baseline-only instrumentation: call the original real-object artifact writer.
    public sealed class BaselineObservationTests : TestRunner
    {
        public void TestObserveBaselineObjects()
            => new RuleManagementExportTests().TestExport_产物落盘且排序稳定();
    }
}
'''


def only_cosmetic_resource_change(root, base, path):
    if not path.startswith('Cards/Data/') or not path.endswith('.tres') or not (root / path).is_file():
        return False
    previous = subprocess.run(['git', 'show', base + ':' + path], cwd=root, capture_output=True)
    if previous.returncode:
        return False
    old = previous.stdout.decode('utf-8-sig').replace('\r\n', '\n')
    now = (root / path).read_text(encoding='utf-8-sig').replace('\r\n', '\n')
    image_line = re.compile(r'^CardImagePath = "res://Cards/Image/[^"\r\n]+"$', re.M)
    return old != now and bool(image_line.search(old)) and bool(image_line.search(now)) \
        and image_line.sub('CardImagePath = <cosmetic>', old) == image_line.sub('CardImagePath = <cosmetic>', now)


def git(root, *args):
    p = subprocess.run(['git', *args], cwd=root, capture_output=True)
    if p.returncode:
        raise ValueError(p.stderr.decode('utf-8', errors='replace'))
    return p.stdout.decode('utf-8')


def commit(root, ref):
    sha = git(root, 'rev-parse', '--verify', ref + '^{commit}').strip()
    if not re.fullmatch('[0-9a-f]{40}', sha):
        raise ValueError('Invalid commit: ' + ref)
    if subprocess.run(['git', 'merge-base', '--is-ancestor', sha, 'HEAD'], cwd=root).returncode:
        raise ValueError('Baseline is not an ancestor of HEAD: ' + ref)
    return sha


def changed_files(root, base):
    found = set()
    for args in [('diff', '--name-status', '-z', '-M', base),
                 ('diff', '--cached', '--name-status', '-z', '-M', base)]:
        parts = git(root, *args).split('\0')
        i = 0
        while i < len(parts) and parts[i]:
            status = parts[i]
            i += 1
            count = 2 if status[0] in 'RC' else 1
            found.update(parts[i:i+count])
            i += count
    found.update(p for p in git(root, 'ls-files', '--others', '--exclude-standard', '-z').split('\0') if p)
    return sorted(found)


def unit_key(n):
    return n['cardUid'] + '@' + n['nodePath']


def units(index):
    return {unit_key(n): n for n in index.get('nodes', []) if n.get('kind') in UNIT_KINDS}


def unit_delta(before, current):
    old = {unit_key(n): n for n in before.get('nodes', [])}
    now = {unit_key(n): n for n in current.get('nodes', [])}
    current_units = units(current)
    needed = set()
    for key, n in now.items():
        if key in old and n.get('fingerprint') == old[key].get('fingerprint'):
            continue
        if n.get('kind') == 'card':
            needed.update(k for k, u in current_units.items() if u['cardUid'] == n['cardUid'])
        else:
            needed.update(k for k in current_units if key == k or key.startswith(k + '/'))
    # Removed action/mode must still cause its surviving parent ability to be checked.
    for key in old.keys() - now.keys():
        needed.update(k for k in current_units if key.startswith(k + '/'))
    removed = set(units(before)) - set(current_units)
    # A named ability can replace an anonymous path only if its full declaration,
    # with its ID removed again, matches the original anonymous declaration.
    replacements = {}
    for key, node in current_units.items():
        previous_path = node.get('anonymousPredecessorPath') or ''
        if key in old or node.get('kind') != 'ability' or not previous_path.startswith('Effects/<无ID>#'):
            continue
        previous_key = node['cardUid'] + '@' + previous_path
        previous = old.get(previous_key)
        if (previous_key in removed and previous and previous.get('kind') == 'ability'
                and not previous.get('effectId') and previous.get('fingerprint')
                and previous['fingerprint'] == node.get('anonymousPredecessorFingerprint')):
            replacements.setdefault(previous_key, []).append(key)
    removed.difference_update(key for key, matches in replacements.items() if len(matches) == 1)
    return needed, removed


def new_card_scope_errors(before, current, scope):
    prior_cards = {n['cardUid'] for n in before.get('nodes', [])}
    prior = {n['cardUid'] for n in units(before).values() if n.get('registered')}
    first = {n['cardUid'] for n in units(current).values() if n.get('registered')} - prior
    first.update(n['cardUid'] for n in units(current).values() if n['cardUid'] not in prior_cards)
    managed = {c['cardUid'] for c in scope.get('cards', []) if c.get('status') == 'Managed'}
    return ['NewCardManagedMissing:' + c for c in sorted(first - managed)]


def scope_regressions(before, current):
    errors = []
    old_activation = (before.get('admission') or {}).get('activationCommit')
    if old_activation and old_activation != (current.get('admission') or {}).get('activationCommit'):
        errors.append('ActivationBaselineChanged')
    managed = {c['cardUid'] for c in current.get('cards', []) if c.get('status') == 'Managed'}
    for c in before.get('cards', []):
        if c.get('status') == 'Managed' and c['cardUid'] not in managed:
            errors.append('ManagedScopeDowngrade:' + c['cardUid'])
    old_nodes = {(n['cardUid'], n['nodePath']) for n in before.get('nodes', [])}
    new_nodes = {(n['cardUid'], n['nodePath']) for n in current.get('nodes', [])}
    for card, path in sorted(old_nodes - new_nodes):
        if card not in managed:
            errors.append('NodeScopeRemoved:' + card + '@' + path)
    return errors


def missing_evidence(required, reports):
    passed = set()
    failed = set()
    for report in reports:
        if report.get('kind') != 'test':
            continue
        for row in report.get('scenarios', []):
            if row.get('status') == 'Passed':
                passed.add(row['scenarioId'])
            elif row.get('status') == 'Failed':
                failed.add(row['scenarioId'])
    return sorted((set(required) - passed) | (set(required) & failed))


def map_files(files, index, graph, owners=None):
    cards, contracts, unknown = set(), set(), []
    resources = {}
    for n in index.get('nodes', []):
        resources.setdefault((n.get('resourcePath') or '').removeprefix('res://'), set()).add(n['cardUid'])
    governance = {'RuleManagementModels.cs', 'RuleManagementValidator.cs', 'AdmissionValidator.cs', 'ArchitectureRules.cs'}
    for f in files:
        if f.endswith('.uid'):
            continue  # Godot-generated sidecars, also excluded from semantic input fingerprints.
        if f in resources:
            cards.update(resources[f])
        elif f in (owners or {}):
            cards.update(owners[f])
        elif f.startswith('Cards/'):
            if f in graph.get('fileContracts', {}):
                contracts.update(graph['fileContracts'][f])
                continue
            # File names are a fallback for scripts; resource identity always wins.
            ids = set(re.findall(r'(?<![A-Z0-9])(?:ZH)?([A-Z]{2}\d{3})(?=[_.\/])', f))
            if ids:
                cards.update(ids)
            elif Path(f).suffix in {'.cs', '.tres', '.gd', '.tscn', '.json', '.res', '.tbl'}:
                unknown.append(f)
        elif f.startswith('Script/Tests/') or f.startswith(('工具/', '文档/', 'logs/', '制作指南/')):
            continue
        elif Path(f).name in governance:
            continue
        elif f == 'Script/Data/Effects/Contracts/EffectContractRegistry.cs':
            contracts.update(graph.get('contracts', []))
        elif f.startswith('规则/'):
            continue  # Specification changes are compared by record identity below.
        elif f in graph.get('fileContracts', {}):
            contracts.update(graph['fileContracts'][f])
        elif f.startswith('Script/') or f in {'UWPro.csproj', 'project.godot'} or f.startswith('Scenes/'):
            unknown.append(f)
    return cards, contracts, unknown


def registration_files(root, index):
    """Map delegate owners, package registration calls and council resource scripts."""
    by_type = {}
    for card, owner in index.get('registrationOwners', {}).items():
        by_type.setdefault(owner.rsplit('.', 1)[-1], set()).add(card)
    result = {}
    for folder in ['Cards', 'Script']:
        for p in (root / folder).rglob('*.cs'):
            text = p.read_text(encoding='utf-8-sig')
            cards = set()
            for name in re.findall(r'\b(?:class|struct)\s+(\w+)', text):
                cards.update(by_type.get(name, set()))
            relative = p.relative_to(root)
            if (relative.parts[:3] == ('Cards', 'Effects', 'PlayerCards')
                    and len(relative.parts) == 5 and p.stem == p.parent.name + 'Effects'):
                # RegisterAll dispatches to the exported delegate owners without owning delegates itself.
                for name in re.findall(r'^\s*(\w+)\.Register\(\);\s*$', text, re.MULTILINE):
                    cards.update(by_type.get(name, set()))
            if cards:
                result[relative.as_posix()] = cards

    council_resources = {
        (n['resourcePath'].removeprefix('res://'), n['cardUid'])
        for n in index.get('nodes', [])
        if n.get('source') == 'council' and n.get('resourcePath', '').startswith('res://Cards/Data/CouncilCards/')
    }
    for resource, card in sorted(council_resources):
        path = root / resource
        if not path.is_file():
            continue
        declarations, separator, main = path.read_text(encoding='utf-8-sig').partition('\n[resource]')
        attached = re.search(r'^script\s*=\s*ExtResource\("([^"]+)"\)', main, re.MULTILINE) if separator else None
        if not attached:
            continue
        for script, script_id in re.findall(
                r'^\[ext_resource type="Script"(?: uid="[^"]+")? path="res://([^"]+)" id="([^"]+)"\]$',
                declarations, re.MULTILINE):
            if script_id == attached.group(1):
                result.setdefault(script, set()).add(card)
                break
    return result


def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n', encoding='utf-8', newline='\n')


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def bash_executable():
    candidate = shutil.which('bash')
    if candidate:
        return candidate
    exe = shutil.which('git')
    if exe:
        candidate = Path(exe).resolve().parent.parent / 'bin/bash.exe'
        if candidate.exists():
            return str(candidate)
    raise ValueError('bash not found (Git for Windows bin/bash.exe is supported)')


def historical_unique_gaps(validation):
    """Recognize only the missing UniqueField promises emitted by the native validator."""
    if any(validation.get(key) for key in ('rulingViolations', 'expectationViolations',
           'managedScopeViolations', 'scenarioViolations', 'exportFailures')):
        return set()
    gaps = set()
    for row in validation.get('coverageViolations', []):
        card = row.get('recordId', '')
        if (not re.fullmatch(r'[A-Z]{2,}\d{2,}', card)
                or row.get('field') != 'expectations'
                or row.get('location') != '规则/卡片验收承诺.json#coverage'
                or row.get('message') != '节点 Cards/UniqueField（cardRule，能力 UniqueField）没有任何承诺覆盖'):
            return set()
        gaps.add(card + '@Cards/UniqueField')
    return gaps


def run_baseline_stage(api, checkout, sha, name, selection, env, repaired_units=frozenset()):
    code = subprocess.run([bash_executable(), '工具/build-and-test.sh', name,
                           '--only=' + selection], cwd=checkout, env=env).returncode
    recovered = set()
    if code == 1 and selection == 'RuleManagementExportTests' and repaired_units:
        validation_path = checkout / api.GEN.relative_to(api.ROOT) / 'validation.json'
        if validation_path.is_file():
            gaps = historical_unique_gaps(read(validation_path))
            if gaps and gaps <= repaired_units:
                recovered = gaps
    if code and not recovered:
        raise ValueError(f'BaselineExportUnsupported:{sha} ({name}, exit {code})')
    report_path = checkout / 'logs' / (name + '.json')
    report = read(report_path)
    binding = read(checkout / 'logs' / (name + '.run.json'))
    methods, errors = api.report_method_index(report, name)
    failures = {m: status for m, status in methods.items() if status != api.CASE_PASSED}
    expected_failures = {BASELINE_NATIVE_VALIDATION: 'fail'} if recovered else {}
    if (errors or not methods or failures != expected_failures
            or {s for s, _ in methods} != {BASELINE_SUITE if selection == BASELINE_SUITE else 'RuleManagementExportTests'}
            or report.get('status') != 'completed' or report.get('casesFailed') != len(expected_failures)
            or report.get('engineErrors') != 0
            or binding.get('commit') != sha or binding.get('drift')
            or not binding.get('complete') or binding.get('exitCode') != code
            or binding.get('reportSha256') != digest(report_path)):
        raise ValueError('BaselineExportUntrusted:' + sha + ' (' + name + ')')
    if selection == BASELINE_SUITE and set(methods) != {(BASELINE_SUITE, 'TestObserveBaselineObjects')}:
        raise ValueError('BaselineObserverWriterMissing:' + sha)
    if selection != BASELINE_SUITE and not {
            BASELINE_NATIVE_VALIDATION,
            ('RuleManagementExportTests', BASELINE_WRITER)}.issubset(methods):
        raise ValueError('BaselineNativeValidationMissing:' + sha)
    return recovered


def baseline_export(api, sha, repaired_units=frozenset()):
    """Validate the untouched baseline, then observe its objects with today's protocol.

    The second run produces comparison facts, not a claim that old promises cover
    newly observable fields. Current-input validation remains strict in command().
    """
    cache = baseline_cache(api, sha)
    manifest_path = cache / 'manifest.json'
    if manifest_path.exists():
        manifest = read(manifest_path)
        if (manifest.get('commit') != sha or manifest.get('protocol') != BASELINE_PROTOCOL
                or manifest.get('kind') != 'baseline-observation'
                or any(not (cache / f).is_file() or digest(cache / f) != h
                for f, h in manifest.get('files', {}).items()) or not manifest.get('files')):
            raise ValueError('BaselineCacheInvalid:' + sha)
        cached_native = read(cache / 'admission-baseline-native.run.json')
        cached_repairs = set(manifest.get('nativeCoverageRepairs', []))
        if cached_native.get('exitCode') == 1:
            original_gaps = historical_unique_gaps(read(cache / 'native-validation.json'))
            if not original_gaps or cached_repairs != original_gaps:
                raise ValueError('BaselineCacheInvalid:' + sha)
        elif cached_native.get('exitCode') != 0 or cached_repairs:
            raise ValueError('BaselineCacheInvalid:' + sha)
        if not cached_repairs <= repaired_units:
            raise ValueError('BaselineCoverageRepairsMissing:' + sha)
        return read(cache / 'card-abilities.json')
    sandbox = Path(tempfile.mkdtemp(prefix='uwpro-admission-'))
    checkout = sandbox / 'checkout'
    try:
        git(api.ROOT, 'worktree', 'add', '--detach', str(checkout), sha)
        observer = 'Script/Tests/RuleManagement/AbilityNodeExporter.cs'
        # Machine configuration and imported art are not semantic inputs. Each sandbox
        # has its own compilation output; never share .godot/mono with the live project.
        shutil.copy2(api.ROOT / 'GodotPath.txt', checkout / 'GodotPath.txt')
        imported = api.ROOT / '.godot/imported'
        if imported.exists():
            (checkout / '.godot').mkdir(exist_ok=True)
            if os.name == 'nt':
                p = subprocess.run(['cmd', '/c', 'mklink', '/J', str(checkout / '.godot/imported'), str(imported)], capture_output=True)
                if p.returncode:
                    raise ValueError('Cannot link imported art: ' + p.stderr.decode(errors='replace'))
            else:
                (checkout / '.godot/imported').symlink_to(imported, target_is_directory=True)
        env = dict(os.environ)
        env.pop('SKIP_TESTS', None)
        generated = checkout / api.GEN.relative_to(api.ROOT)
        native = 'admission-baseline-native'
        observed = 'admission-baseline-observer'
        for f in ['card-abilities.json', 'contract-consumers.json', 'validation.json']:
            (generated / f).unlink(missing_ok=True)
        recovered = run_baseline_stage(api, checkout, sha, native, 'RuleManagementExportTests', env, repaired_units)
        shutil.copy2(generated / 'validation.json', sandbox / 'native-validation.json')
        shutil.copy2(generated / 'card-abilities.json', sandbox / 'native-card-abilities.json')
        # Overlay observer/test instrumentation only; preserve game/rules/assertions.
        # Do not preserve an old source mtime: MSBuild must not reuse the native DLL.
        shutil.copyfile(api.ROOT / observer, checkout / observer)
        runner = checkout / 'Script/Tests/TestsRunner.cs'
        source = runner.read_text(encoding='utf-8-sig')
        anchor = '            return runners;'
        if source.count(anchor) != 1:
            raise ValueError('BaselineObserverRegistrationUnsupported:' + sha)
        runner.write_text(source.replace(anchor, '            runners.Add(new BaselineObservationTests());\n' + anchor),
                          encoding='utf-8', newline='\n')
        instrumentation = checkout / 'Script/Tests/BaselineObservationTests.cs'
        instrumentation.write_text(BASELINE_OBSERVATION_SOURCE, encoding='utf-8', newline='\n')
        # A successful writer must create fresh facts, not reuse native artifacts.
        for f in ['card-abilities.json', 'contract-consumers.json', 'validation.json']:
            (generated / f).unlink()
        run_baseline_stage(api, checkout, sha, observed, BASELINE_SUITE, env)
        index = read(generated / 'card-abilities.json')
        if not index.get('nodes') or index.get('failures'):
            raise ValueError('BaselineObserverObjectsInvalid:' + sha)
        cache.mkdir(parents=True, exist_ok=True)
        for f in ['card-abilities.json', 'contract-consumers.json']:
            shutil.copy2(generated / f, cache / f)
        shutil.copy2(generated / 'validation.json', cache / 'observer-validation.json')
        for f in ['native-validation.json', 'native-card-abilities.json']:
            shutil.copy2(sandbox / f, cache / f)
        shutil.copy2(instrumentation, cache / 'BaselineObservationTests.cs')
        shutil.copy2(runner, cache / 'TestsRunner.observer.cs')
        for name in [native, observed]:
            for suffix in ['.json', '.run.json', '.txt']:
                shutil.copy2(checkout / 'logs' / (name + suffix), cache / (name + suffix))
        write(manifest_path, {'kind': 'baseline-observation', 'protocol': BASELINE_PROTOCOL,
                              'commit': sha, 'observer': observer, 'observerSha256':digest(api.ROOT / observer),
                              'nativeValidationRun': native, 'observerFactsRun': observed,
                              'nativeCoverageRepairs': sorted(recovered),
                              'observerValidationIsAcceptance': False,
                              'instrumentation': {'Script/Tests/TestsRunner.cs': digest(runner),
                                  'Script/Tests/BaselineObservationTests.cs': digest(instrumentation)},
                              'files': {p.name: digest(p) for p in cache.iterdir() if p.is_file()}})
        return read(cache / 'card-abilities.json')
    except Exception as exc:
        # Sandboxes are ephemeral; retain original diagnostics before cleanup.
        evidence = api.LOGS / 'admission-baseline-failures' / sha / sandbox.name
        evidence.mkdir(parents=True, exist_ok=True)
        for folder in [checkout / 'logs', sandbox]:
            if folder.exists():
                for p in folder.iterdir():
                    if p.is_file() and p.suffix in {'.json', '.txt'}:
                        shutil.copy2(p, evidence / p.name)
        generated = checkout / api.GEN.relative_to(api.ROOT)
        for f in ['validation.json', 'card-abilities.json']:
            if (generated / f).is_file():
                shutil.copy2(generated / f, evidence / f)
        write(evidence / 'failure.json', {'completed': False, 'commit': sha,
              'error': str(exc), 'protocol': BASELINE_PROTOCOL,
              'files': {p.name: digest(p) for p in evidence.iterdir() if p.is_file()}})
        raise ValueError(str(exc) + '; evidence=' + str(evidence)) from exc
    finally:
        if checkout.exists():
            # Remove the junction first; never recurse through a link to live art.
            link = checkout / '.godot/imported'
            if link.exists():
                if os.name == 'nt':
                    os.rmdir(link)
                else:
                    link.unlink()
            git(api.ROOT, 'worktree', 'remove', '--force', str(checkout))
        for name in ['native-validation.json', 'native-card-abilities.json']:
            (sandbox / name).unlink(missing_ok=True)
        sandbox.rmdir()


def baseline_cache(api, sha):
    # A newly discoverable historic field must not look like a newly made card.
    observer = digest(api.ROOT / 'Script/Tests/RuleManagement/AbilityNodeExporter.cs')
    protocol = hashlib.sha256((BASELINE_PROTOCOL + ':' + observer + ':'
                               + BASELINE_OBSERVATION_SOURCE).encode()).hexdigest()
    return api.LOGS / 'admission-baselines' / sha / protocol


def at_commit(root, sha, path, default=None):
    p = subprocess.run(['git', 'show', sha + ':' + path], cwd=root, capture_output=True)
    if p.returncode:
        return default
    return json.loads(p.stdout.decode('utf-8-sig'))


def changed_expectation_units(before, current, index, facts):
    old = {e['expectationId']: e for e in (before or {}).get('expectations', [])}
    changed_ids = set()
    for e in current.get('expectations', []):
        if old.pop(e['expectationId'], None) != e:
            changed_ids.add(e['expectationId'])
    changed = {k for k, f in facts.items() if changed_ids.intersection(f['ExpectationIds'])}
    # Removal has no current coverage facts: conservatively recheck the old card.
    removed_cards = {e['cardUid'] for e in old.values()}
    changed.update(k for k, n in units(index).items() if n['cardUid'] in removed_cards)
    return changed


def ruling_affected_cards(before, current, index):
    """None means shared/unknown scope; never interpret ruling prose."""
    old = {r['rulingId']:r for r in before.get('rulings', [])}
    now = {r['rulingId']:r for r in current.get('rulings', [])}
    cards = set()
    for rid in old.keys() | now.keys():
        if old.get(rid) == now.get(rid):
            continue
        # Removal/scope edits retain both sides' obligations.
        for record in [old.get(rid), now.get(rid)]:
            if record is None:
                continue
            scope = record.get('scope') or {}
            if scope.get('kind') in {'Card','Branch','Effect'} and scope.get('cardUid'):
                cards.add(scope['cardUid'])
            elif scope.get('kind') == 'Effect' and scope.get('effectId'):
                found = {n['cardUid'] for n in index.get('nodes', []) if n.get('effectId') == scope['effectId']}
                if not found:
                    return None
                cards.update(found)
            else:
                return None
    return cards


def check_effect_profiles(index, expectations, affected_cards, bindings=None):
    """Check printed wording against concrete effect nodes and their own scenarios."""
    errors = []
    promises = {}
    scenario_profiles = {}
    for binding in bindings or []:
        scenario_profiles.setdefault(binding['scenarioId'], set()).add(binding.get('admissionProfile'))
    for promise in expectations['expectations']:
        if promise['cardUid'] not in affected_cards:
            continue
        profiles = promise.get('admissionProfiles', {})
        if not isinstance(profiles, dict):
            errors.append('InvalidAdmissionProfiles:' + promise['expectationId'])
            continue
        for profile, scenario in profiles.items():
            key = (promise['cardUid'], promise.get('nodePath'))
            node_promises = promises.setdefault(key, {})
            if (not isinstance(scenario, str)
                    or not scenario.startswith(f"SCN-{promise['cardUid']}-")
                    or scenario not in (promise.get('requiredScenarios') or [])
                    or not promise.get('effectId')
                    or promise.get('decisionStatus') != 'Confirmed'
                    or profile in node_promises):
                errors.append('InvalidAdmissionProfileScenario:' + promise['expectationId'] + ':' + profile)
                continue
            if bindings is not None and scenario_profiles.get(scenario) != {profile}:
                errors.append('AdmissionProfileScenarioPurposeMismatch:' + scenario + ':' + profile)
            node_promises[profile] = promise['effectId']

    printed = Counter()
    declared = Counter()
    for node in index['nodes']:
        card = node['cardUid']
        if card not in affected_cards or node.get('source') != 'player':
            continue
        fields = node.get('fields', [])
        if node['kind'] == 'card':
            printed.update((card, field.removeprefix('PrintedProfile='))
                           for field in fields if field.startswith('PrintedProfile='))
        # 【JZ-A01·2026-11-24】印刷「墓地行动」不是 EffectData 能力，而是 `cardRule` 节点
        # （`PlayerCardData.PlayableFromGraveyard`，JC085 就是唯一实例）。它同样是**原生非手牌打出
        # 声明**，必须与卡文里那句「你可以从墓地中打出…就如同其在你手上一样」对上，
        # 否则 SOURCE_ZONE_PLAY 的卡文侧会比实现侧多一条（JC085 就是这样被抓出来的）。
        if node['kind'] == 'cardRule' and node.get('nodePath') == PLAYABLE_FROM_GRAVEYARD_PATH:
            declared[card, 'SOURCE_ZONE_PLAY'] += 1
            continue
        if node['kind'] != 'ability' or node.get('parentNode'):
            continue
        node_promises = promises.pop((card, node['nodePath']), {})
        text_profiles = {field.removeprefix('EffectProfile=')
                         for field in fields if field.startswith('EffectProfile=')}
        # CardText is optional on EffectData (LC002 is one example). In that
        # case the reviewed promise identifies the concrete ability node.
        for profile in sorted(text_profiles | node_promises.keys()):
            declared[card, profile] += 1
            effect_id = node_promises.get(profile)
            subject = unit_key(node) + ':' + profile
            if effect_id is None or effect_id != node.get('effectId'):
                errors.append('AdmissionProfileScenarioMissing:' + subject)
            if profile == 'TURN_INSTANCE_LIMIT' and 'MaxUsesPerTurn=1' not in fields:
                errors.append('AdmissionProfileLimitMismatch:' + subject)
            if profile == 'DESTROYED_AREA_FAME' and (
                    node.get('timing') != 'Continuous'
                    or 'PrereqKind=SelfAreaDestroyed' not in fields or 'GrantsFame' not in fields):
                errors.append('AdmissionProfileGrantMismatch:' + subject)
            if profile == 'AREA_ARRIVAL_REVEAL' and node.get('timing') not in (
                    'EnterTrigger', 'EnterTriggerOther', 'OnMove', 'UncoverTrigger', 'UncoverTriggerOther'):
                errors.append('AdmissionProfileArrivalMismatch:' + subject)
            # A compatible timing only proves the shape. The bound card scenario
            # must exercise actual reveal and the other applicable arrival paths.
    for card, profile in sorted(printed.keys() | declared.keys()):
        if printed[card, profile] != declared[card, profile]:
            errors.append(f'AdmissionProfileAbilityMismatch:{card}:{profile}:'
                          f'printed={printed[card, profile]}:declared={declared[card, profile]}')
    for (card, node_path), node_promises in promises.items():
        for profile in node_promises:
            errors.append(f'AdmissionProfileEffectMissing:{card}@{node_path}:{profile}')
    return errors


def command(api, args):
    result = {'schemaVersion': 1, 'phase': args.phase, 'completed': False, 'errors': []}
    errors = result['errors']
    try:
        # Revoke an older success BEFORE calling helpers that may terminate early.
        # An interrupted/fatal validation must never leave a same-name green receipt.
        if args.json:
            write(args.json, result)
        base = commit(api.ROOT, args.base)
        scope = read(api.RULES / '受管范围.json')
        activation = (scope.get('admission') or {}).get('activationCommit')
        if not activation:
            raise ValueError('ActivationBaselineMissing: 规则/受管范围.json admission.activationCommit')
        activation = commit(api.ROOT, activation)
        if activation != commit(api.ROOT, ACTIVATION_REF):
            raise ValueError('ActivationBaselineChanged: config and protected activation tag differ')
        files = changed_files(api.ROOT, base)
        result.update(taskBase=base, activationCommit=activation, changedFiles=files,
                      inputsDigest=api.inputs_digest(api.fingerprint_map()), commit=api.git_head())
        # Validate current artifacts BEFORE using any of their coverage claims.
        fp, binding_errors = api.load_binding(True)
        errors.extend(binding_errors)
        if fp and api.diff_maps(fp.get('inputs') or {}, api.fingerprint_map()):
            errors.append('GeneratedInputsStale: run export first')
        errors.extend(api.check_artifact_integrity(fp or {}))
        if fp and fp.get('kind') != 'export':
            errors.append('CurrentExportKindInvalid')
        if fp and not errors:
            report_path = api.ROOT / fp['report']
            if not report_path.is_file() or digest(report_path) != fp.get('reportSha256'):
                errors.append('CurrentExportReportChanged')
            else:
                api.require_run_binding(fp['report'], report_path)
                methods, issues = api.report_method_index(read(report_path), fp['report'])
                errors.extend(issues)
                if not methods or any(v != api.CASE_PASSED for v in methods.values()):
                    errors.append('CurrentExportNotPassed')
        if errors:
            raise ValueError('CurrentExportUntrusted')
        index = read(api.GEN / 'card-abilities.json')
        val = read(api.GEN / 'validation.json')
        for name in ['rulingViolations', 'expectationViolations', 'coverageViolations',
                     'managedScopeViolations', 'scenarioViolations', 'exportFailures']:
            errors.extend(name + ':' + json.dumps(v, ensure_ascii=False) for v in val.get(name, []))
        if 'admissionUnits' not in val:
            raise ValueError('AdmissionExportMissing: export with current admission validator')
        current_exp = read(api.RULES / '卡片验收承诺.json')
        facts = {r['NodeId']: r for r in val['admissionUnits']}
        changed_promises = changed_expectation_units(
            at_commit(api.ROOT, base, '规则/卡片验收承诺.json', {}), current_exp, index, facts)
        repaired_units = {k for k in changed_promises if k.endswith('@Cards/UniqueField') and k in facts
                          and not facts[k]['Errors'] and facts[k]['RequiredScenarios']}
        before = baseline_export(api, base, repaired_units if base != activation and not errors else set())
        result['baselineNativeCoverageRepairs'] = read(
            baseline_cache(api, base) / 'manifest.json')['nativeCoverageRepairs']
        activated = before if activation == base else baseline_export(api, activation)
        needed, removed = unit_delta(before, index)
        changed_units = set(needed)
        profile_cards = {key.split('@', 1)[0] for key in changed_units}
        errors.extend(new_card_scope_errors(before, index, scope))
        new_units, _ = unit_delta(activated, index)
        # Only NEW units are permanent obligations; legacy modifications are task-local.
        needed.update(k for k in new_units if k not in units(activated))
        graph = api.契约图.build()
        errors.extend('UnresolvedConsumer:' + str(x) for x in graph.get('unresolved', []))
        owner_files = registration_files(api.ROOT, index)
        cosmetic = [f for f in files if only_cosmetic_resource_change(api.ROOT, base, f)]
        semantic_files = [f for f in files if f not in cosmetic]
        result['ignoredCosmeticFiles'] = cosmetic
        cards, contracts, unknown = map_files(semantic_files, index, graph, owner_files)
        old_cards, old_contracts, old_unknown = map_files(semantic_files, before, graph, owner_files)
        cards.update(old_cards)
        contracts.update(old_contracts)
        if 'Script/Data/Effects/Contracts/EffectContractRegistry.cs' in files:
            old_graph = read(baseline_cache(api, base) / 'contract-consumers.json')
            old_contracts_by_id = {c['contractId']: c for c in old_graph['contracts']}
            current_graph = read(api.GEN / 'contract-consumers.json')
            changed_contracts = {c['contractId'] for c in current_graph['contracts']
                                 if old_contracts_by_id.pop(c['contractId'], None) != c}
            errors.extend('ContractRemovedNeedsReview:' + c for c in old_contracts_by_id)
            # Registry-only edits require the actually changed descriptors. Other
            # changed runtime consumers still add their own affected contracts.
            _, runtime_contracts, _ = map_files([f for f in files if f != 'Script/Data/Effects/Contracts/EffectContractRegistry.cs'], index, graph, owner_files)
            contracts = changed_contracts | runtime_contracts
        # A changed script can generate many cards. Actual object deltas above find
        # them; unknown scripts remain blocking rather than guessed from the file name.
        errors.extend('UnknownMapping:' + f for f in unknown if f in old_unknown)
        current_units = units(index)
        whole_resource_cards, _, _ = map_files(
            [f for f in semantic_files if f.startswith('Cards/Data/')], index, graph, owner_files)
        for card in cards:
            candidates = {k for k, n in current_units.items() if n['cardUid'] == card}
            if not candidates:
                errors.append('NoRunnableCoverageUnits:' + card)
            observed = candidates.intersection(changed_units)
            # Named script changes with identifiable object deltas can migrate the changed
            # legacy abilities. Resource edits, removals, and unobservable changes stay conservative.
            if card in whole_resource_cards or not observed or any(k.startswith(card + '@') for k in removed):
                needed.update(candidates)
        old_scope = at_commit(api.ROOT, base, '规则/受管范围.json', {})
        errors.extend(scope_regressions(old_scope, scope))
        # Original managed obligations cannot be lost even with a later task baseline.
        errors.extend(scope_regressions(at_commit(api.ROOT, activation, '规则/受管范围.json', {}), scope))
        needed.update(changed_promises)
        profile_cards.update(cards)
        profile_cards.update(key.split('@', 1)[0] for key in changed_promises)
        bindings = read(api.GEN / 'scenario-bindings.json')['bindings']
        errors.extend(check_effect_profiles(index, current_exp, profile_cards, bindings))
        if removed:
            errors.extend('RemovedUnitNeedsReview:' + k for k in sorted(removed))
        if '规则/裁定记录.json' in files:
            affected = ruling_affected_cards(at_commit(api.ROOT, base, '规则/裁定记录.json', {}),
                read(api.RULES / '裁定记录.json'), {'nodes':index['nodes'] + before.get('nodes', [])})
            if affected is None:
                affected = {e['cardUid'] for e in current_exp['expectations']}
            needed.update(unit_key(n) for n in index['nodes'] if n.get('kind') in UNIT_KINDS
                          and n['cardUid'] in affected)
        scenarios = set()
        modified_contracts = set(contracts)
        for k in sorted(needed):
            fact = facts.get(k)
            if fact is None:
                errors.append('AdmissionUnitMissing:' + k)
                continue
            errors.extend(k + ':' + e for e in fact['Errors'])
            scenarios.update(fact['RequiredScenarios'])
            contracts.update(fact['ContractIds'])
        touched_cards = {current_units[k]['cardUid'] for k in needed if k in current_units}
        for row in val.get('admissionChoices', []):
            if row['cardUid'] in touched_cards:
                errors.extend(row['cardUid'] + ':' + e for e in row['errors'])
                if row['requiresChoice'] and not row['registered']:
                    errors.append('ChoiceSpecMissing:' + row['cardUid'])
        raw_graph = read(api.GEN / 'contract-consumers.json')
        suites = set()
        for c in raw_graph['contracts']:
            if c['contractId'] in contracts:
                scenarios.update(c['requiredScenarioIds'])
                if c['contractId'] in modified_contracts:
                    suites.update(c['relatedSuites'])
        bound = {b['scenarioId']: b for b in bindings}
        for sid in scenarios:
            if sid not in bound:
                errors.append('BindingMissing:' + sid)
            else:
                suites.add(bound[sid]['suite'])
        # All changed test suites must be run, not only one bound scenario in them.
        for f in files:
            if f.startswith('Script/Tests/') and f.endswith('.cs') and (api.ROOT / f).exists():
                text = (api.ROOT / f).read_text(encoding='utf-8-sig')
                suites.update(s for s in re.findall(r'class\s+(\w+)\s*:\s*TestRunner\b', text))
        suites.update(['RuleManagementArchitectureTests', 'RuleManagementSchemaTests'])
        result.update(requiredUnits=sorted(needed), removedUnits=sorted(removed),
                      contracts=sorted(contracts), modifiedContracts=sorted(modified_contracts),
                      effectProfileCards=sorted(profile_cards),
                      requiredScenarios=sorted(scenarios), requiredSuites=sorted(suites), structureSatisfied=not errors,
                      historicalChoiceDriftCards=[r['cardUid'] for r in val.get('admissionChoices', [])
                                                  if r['errors'] and r['cardUid'] not in touched_cards])
        if args.phase == 'evidence' and not errors:
            if not args.run:
                raise ValueError('EvidenceMissing: --run is required')
            reports = []
            all_methods = {}
            for run in args.run:
                code = api.cmd_verify_evidence(type('Args', (), {'run':run})())
                if code not in (0, 5):
                    errors.append('EvidenceUntrusted:' + run)
                    continue
                folder = Path(run)
                if not folder.is_absolute() and not folder.exists():
                    folder = api.EVIDENCE_ROOT / run
                record = read(folder / 'fingerprint.json')
                cov = read(folder / 'coverage.json')
                reports.append({'kind':record['kind'], 'scenarios':cov['details']})
                if record['kind'] == 'test':
                    methods, issues = api.report_method_index(read(api.ROOT / record['report']), record['report'])
                    errors.extend(issues)
                    all_methods.update(methods)
            errors.extend('ScenarioNotPassed:' + sid for sid in missing_evidence(scenarios, reports))
            # A required suite must have every registered method executed successfully.
            suite_methods = val.get('admissionSuiteMethods', {})
            for suite in suites:
                methods = suite_methods.get(suite, [])
                if not methods:
                    errors.append('SuiteNotRegistered:' + suite)
                for method in methods:
                    if all_methods.get((suite, method)) != api.CASE_PASSED:
                        errors.append('MethodNotPassed:' + suite + '::' + method)
            result['evidenceRuns'] = args.run
            result['completed'] = not errors
        result['exitCode'] = 1 if errors else 0
    except SystemExit as exc:
        errors.append('UnderlyingValidatorRejected:' + str(exc.code))
        result['completed'] = False
        result['exitCode'] = int(exc.code) if isinstance(exc.code, int) and exc.code else 1
    except (ValueError, OSError, KeyError, TypeError) as exc:
        errors.append(str(exc))
        result['completed'] = False
        result['exitCode'] = 3
    result['errors'] = sorted(set(errors))
    result['generatorSha256'] = digest(__file__)
    if args.json:
        write(args.json, result)
    api.out('[admit] ' + args.phase + ': ' + ('satisfied' if result['exitCode'] == 0 else 'BLOCKED'))
    for error in result['errors'][:25]:
        api.out('  ' + error)
    return result['exitCode']


def accept_work(api, args):
    """Single delivery command; diagnostic build/test commands remain unrestricted."""
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_-]*', args.run_id):
        api.out('Invalid run-id')
        return 2
    dest = api.EVIDENCE_ROOT / args.run_id
    if dest.exists():
        api.out('Run already exists; do not overwrite: ' + str(dest))
        return 2
    dest.mkdir(parents=True)
    gate_hash = digest(__file__)
    cli_hash = digest(api.ROOT / '工具/规则契约.py')
    env = dict(os.environ)
    env.pop('SKIP_TESTS', None)
    import sys
    def run(*argv):
        return subprocess.run(list(argv), cwd=api.ROOT, env=env).returncode
    def cli(*argv):
        return run(sys.executable, '工具/规则契约.py', *argv)
    selftest_code = run(sys.executable, '工具/test_admission.py')
    write(dest / 'gate-selftest.json', {'command':'python 工具/test_admission.py',
        'exitCode':selftest_code, 'generatorSha256':gate_hash, 'cliSha256':cli_hash})
    if selftest_code:
        return selftest_code
    export_id = args.run_id + '-objects'
    code = cli('export', '--run-id', export_id)
    if code not in (0, 1):
        return code
    # export may return 1 solely because the previous stable evidence became stale.
    # Never ignore that error blindly: independently verify the NEW export first.
    code = cli('verify-evidence', '--run', export_id)
    if code:
        return code
    for argv in [('check',), ('check', '--generated'), ('graph',)]:
        code = cli(*argv)
        if code:
            return code
    structural = dest / 'structure.json'
    code = cli('admit', '--base', args.base, '--phase', 'structure', '--json', str(structural))
    if code:
        return code
    suites = read(structural)['requiredSuites']
    if not suites:
        api.out('Empty required suites')
        return 1
    tests_name = args.run_id + '-tests'
    code = run(bash_executable(), '工具/build-and-test.sh', tests_name, '--only=' + ','.join(suites))
    if code:
        return code
    code = cli('record-evidence', '--run-id', args.run_id + '-tests', '--report', 'logs/' + tests_name + '.json')
    if code:
        return code
    if digest(__file__) != gate_hash or digest(api.ROOT / '工具/规则契约.py') != cli_hash:
        api.out('Gate implementation changed during delivery')
        return 1
    code = cli('admit', '--base', args.base, '--phase', 'evidence', '--run', args.run_id + '-tests',
               '--json', str(dest / 'admission.json'))
    if not code:
        api.out('新增工作验收完成: ' + str(dest / 'admission.json'))
    return code
