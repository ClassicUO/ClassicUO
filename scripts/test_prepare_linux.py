import importlib.util
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest
from unittest import mock

ROOT = pathlib.Path(__file__).resolve().parent.parent
HELPER = ROOT / 'scripts/prepare-linux.py'
SPEC = importlib.util.spec_from_file_location('prepare_linux', HELPER)
PREPARE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PREPARE)


def snapshot(dist):
    return {str(p.relative_to(dist)): ('link', os.readlink(p)) if p.is_symlink()
            else ('file', p.read_bytes()) if p.is_file() else ('dir',)
            for p in dist.rglob('*')}


class PreparationTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix='classicuo fixture ')
        self.addCleanup(self.tmp.cleanup)
        self.dist = pathlib.Path(self.tmp.name) / 'dist with spaces'
        self.dist.mkdir()
        for name in ('ClassicUO', 'ClassicUO.bin.x86_64', 'System.dll', 'System.Numerics.dll'):
            shutil.copyfile(ROOT / 'tools/monokickstart' / name, self.dist / name)
        for name in ('libSDL3.so.0', 'libFNA3D.so.0', 'libFAudio.so.0'):
            shutil.copyfile(ROOT / 'external/lib64' / name, self.dist / name)
        (self.dist / 'cuo.so').write_bytes(b'fixture')

    def run_helper(self, *args):
        return subprocess.run(['python3', str(HELPER), *args, str(self.dist)], capture_output=True, text=True)

    def test_prepare_idempotent_and_check_read_only(self):
        before = snapshot(self.dist)
        self.assertNotEqual(self.run_helper('--check').returncode, 0)
        self.assertEqual(snapshot(self.dist), before)
        result = self.run_helper()
        self.assertEqual(result.returncode, 0, result.stderr)
        prepared = snapshot(self.dist)
        self.assertEqual(self.run_helper('--check').returncode, 0)
        self.assertEqual(snapshot(self.dist), prepared)
        self.assertEqual(self.run_helper().returncode, 0)
        self.assertEqual(snapshot(self.dist), prepared)
        self.assertEqual((self.dist / 'System.dll.mono-dist-backup').read_bytes(), (ROOT / 'tools/monokickstart/System.dll').read_bytes())
        self.assertEqual((self.dist / 'System.Numerics.dll.mono-dist-backup').read_bytes(), (ROOT / 'tools/monokickstart/System.Numerics.dll').read_bytes())

    def test_manifest_schema_and_hash_reject_before_mutation(self):
        helper = pathlib.Path(self.tmp.name) / 'helper'
        helper.mkdir()
        shutil.copyfile(HELPER, helper / HELPER.name)
        manifest = json.loads((ROOT / 'scripts/prepare-linux-manifest.json').read_text())
        for data in ({'version': 2, 'artifacts': manifest['artifacts']},
                     {'version': 1, 'artifacts': {}},
                     {'version': 1, 'artifacts': dict(manifest['artifacts'], **{'System.dll': '0' * 64})}):
            with self.subTest(data=data):
                (helper / 'prepare-linux-manifest.json').write_text(json.dumps(data))
                before = snapshot(self.dist)
                result = subprocess.run(['python3', str(helper / HELPER.name), str(self.dist)], capture_output=True)
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(before, snapshot(self.dist))
        (helper / 'prepare-linux-manifest.json').write_text('{"version":1,"version":1,"artifacts":{}}')
        before = snapshot(self.dist)
        result = subprocess.run(['python3', str(helper / HELPER.name), str(self.dist)], capture_output=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(before, snapshot(self.dist))

    def test_failures_at_distinct_boundaries_roll_back(self):
        for boundary in ('second-dll', 'config', 'launcher', 'validate'):
            with self.subTest(boundary=boundary):
                self.setUp()
                before = snapshot(self.dist)
                original_link = os.link
                original_replace = os.replace
                def failing_link(src, dst, *args, **kwargs):
                    if boundary == 'second-dll' and str(dst).endswith('System.Numerics.dll.mono-dist-backup'):
                        raise OSError('injected DLL failure')
                    if boundary == 'config' and str(dst) == 'config' and kwargs.get('dst_dir_fd') is not None:
                        raise OSError('injected config failure')
                    return original_link(src, dst, *args, **kwargs)
                def failing_replace(src, dst, *args, **kwargs):
                    if boundary == 'launcher' and str(dst).endswith('/ClassicUO'):
                        raise OSError('injected launcher failure')
                    return original_replace(src, dst, *args, **kwargs)
                with mock.patch.object(PREPARE.os, 'link', side_effect=failing_link), \
                     mock.patch.object(PREPARE.os, 'replace', side_effect=failing_replace), \
                     mock.patch.object(PREPARE, 'validate_prepared', side_effect=PREPARE.PreparationError('injected validation failure') if boundary == 'validate' else PREPARE.validate_prepared):
                    with self.assertRaises(PREPARE.PreparationError):
                        PREPARE.prepare(self.dist, PREPARE.manifest())
                self.assertEqual(before, snapshot(self.dist))

    def test_partial_write_flush_and_fsync_failures_roll_back(self):
        for name in (PREPARE.STATE_TEMP, '.prepare-linux-owned', PREPARE.CONFIG_TEMP, PREPARE.BACKUP_TEMP, PREPARE.LAUNCHER_TEMP):
            for boundary in ('write', 'flush', 'fsync'):
                with self.subTest(name=name, boundary=boundary):
                    self.setUp()
                    before = snapshot(self.dist)
                    original_fdopen = os.fdopen
                    original_fsync = os.fsync
                    failed = [False]

                    class FailingStream:
                        def __init__(self, stream): self.stream = stream
                        def __enter__(self): return self
                        def __exit__(self, *args): return self.stream.__exit__(*args)
                        def fileno(self): return self.stream.fileno()
                        def write(self, data):
                            if boundary == 'write' and not failed[0]:
                                failed[0] = True
                                self.stream.write(data[:1])
                                self.stream.flush()
                                raise OSError('injected partial write')
                            return self.stream.write(data)
                        def flush(self):
                            self.stream.flush()
                            if boundary == 'flush' and not failed[0]:
                                failed[0] = True
                                raise OSError('injected flush')

                    def fdopen(fd, *args, **kwargs):
                        target = os.readlink(f'/proc/self/fd/{fd}')
                        stream = original_fdopen(fd, *args, **kwargs)
                        return FailingStream(stream) if pathlib.Path(target).name == name else stream

                    def fsync(fd):
                        if boundary == 'fsync' and not failed[0] and pathlib.Path(os.readlink(f'/proc/self/fd/{fd}')).name == name:
                            failed[0] = True
                            raise OSError('injected fsync')
                        return original_fsync(fd)

                    with mock.patch.object(PREPARE.os, 'fdopen', side_effect=fdopen), mock.patch.object(PREPARE.os, 'fsync', side_effect=fsync):
                        with self.assertRaises(PREPARE.PreparationError):
                            PREPARE.prepare(self.dist, PREPARE.manifest())
                    self.assertTrue(failed[0])
                    self.assertEqual(before, snapshot(self.dist))

    def interrupt_preparation(self):
        code = '''import importlib.util, os, sys
spec = importlib.util.spec_from_file_location("p", sys.argv[1]); p = importlib.util.module_from_spec(spec); spec.loader.exec_module(p)
original = p.os.link
def interrupt(src, dst, *args, **kwargs):
    result = original(src, dst, *args, **kwargs)
    if str(dst).endswith("ClassicUO.razor-backup"): os._exit(86)
    return result
p.os.link = interrupt
p.main([sys.argv[2]])
'''
        return subprocess.run(['python3', '-c', code, str(HELPER), str(self.dist)], capture_output=True, text=True)

    def test_config_directory_swap_does_not_write_outside_dist(self):
        outside = pathlib.Path(self.tmp.name) / 'outside'
        outside.mkdir()
        original = PREPARE.open_directory
        switched = False
        def swap(dist, relative=''):
            nonlocal switched
            if relative == 'mono-local-config/mono' and not switched:
                switched = True
                (dist / 'mono-local-config/mono').rename(dist / 'mono-local-config/saved')
                (dist / 'mono-local-config/mono').symlink_to(outside, target_is_directory=True)
            return original(dist, relative)
        with mock.patch.object(PREPARE, 'open_directory', side_effect=swap):
            with self.assertRaises(PREPARE.PreparationError):
                PREPARE.prepare(self.dist, PREPARE.manifest())
        self.assertTrue(switched)
        self.assertEqual(list(outside.iterdir()), [])
        self.assertTrue((self.dist / PREPARE.STATE).exists())

    def test_interrupted_preparation_recovers_without_mutating_on_check(self):
        before = snapshot(self.dist)
        mode = (self.dist / 'ClassicUO').stat().st_mode
        self.assertEqual(self.interrupt_preparation().returncode, 86)
        interrupted = snapshot(self.dist)
        self.assertNotEqual(self.run_helper('--check').returncode, 0)
        self.assertEqual(interrupted, snapshot(self.dist))
        result = self.run_helper('--recover')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(before, snapshot(self.dist))
        self.assertEqual(mode, (self.dist / 'ClassicUO').stat().st_mode)

    def test_recovery_preserves_unowned_matching_temp_files(self):
        code = '''import importlib.util, os, sys
spec = importlib.util.spec_from_file_location("p", sys.argv[1]); p = importlib.util.module_from_spec(spec); spec.loader.exec_module(p)
original = p.os.link
def interrupt(src, dst, *args, **kwargs):
    result = original(src, dst, *args, **kwargs)
    if str(dst).endswith("System.dll.mono-dist-backup"): os._exit(86)
    return result
p.os.link = interrupt
p.main([sys.argv[2]])
'''
        original_launcher = (self.dist / 'ClassicUO').read_bytes()
        for name, content in ((PREPARE.LAUNCHER_TEMP, b''),
                              (PREPARE.LAUNCHER_TEMP, PREPARE.transformed(original_launcher)),
                              (PREPARE.BACKUP_TEMP, original_launcher),
                              (PREPARE.CONFIG_TEMP, PREPARE.CONFIG),
                              (PREPARE.RESTORE_TEMP, b''),
                              (PREPARE.STATE_TEMP, b'')):
            with self.subTest(name=name, length=len(content)):
                self.setUp()
                result = subprocess.run(['python3', '-c', code, str(HELPER), str(self.dist)], capture_output=True)
                self.assertEqual(result.returncode, 86)
                (self.dist / name).write_bytes(content)
                before = snapshot(self.dist)
                result = self.run_helper('--recover')
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('uncertain', result.stderr)
                self.assertEqual(before, snapshot(self.dist))

    def test_interrupted_partial_temp_is_preserved_for_manual_inspection(self):
        code = '''import importlib.util, os, sys
spec = importlib.util.spec_from_file_location("p", sys.argv[1]); p = importlib.util.module_from_spec(spec); spec.loader.exec_module(p)
original = p.write_exclusive
def interrupt(path, data, mode=0o600, owned=None):
    if path.name == p.LAUNCHER_TEMP:
        path.write_bytes(data[:12]); os._exit(86)
    return original(path, data, mode, owned)
p.write_exclusive = interrupt
p.main([sys.argv[2]])
'''
        result = subprocess.run(['python3', '-c', code, str(HELPER), str(self.dist)], capture_output=True)
        self.assertEqual(result.returncode, 86)
        before = snapshot(self.dist)
        result = self.run_helper('--recover')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('uncertain', result.stderr)
        self.assertEqual(before, snapshot(self.dist))

    def test_recovery_refuses_unowned_matching_alias(self):
        code = '''import importlib.util, os, sys
spec = importlib.util.spec_from_file_location("p", sys.argv[1]); p = importlib.util.module_from_spec(spec); spec.loader.exec_module(p)
original = p.pathlib.Path.symlink_to
def interrupt(path, *args, **kwargs):
    if path.name.startswith(".prepare-linux-lib"): os._exit(86)
    return original(path, *args, **kwargs)
p.pathlib.Path.symlink_to = interrupt
p.main([sys.argv[2]])
'''
        result = subprocess.run(['python3', '-c', code, str(HELPER), str(self.dist)])
        self.assertEqual(result.returncode, 86)
        (self.dist / 'libSDL3.so').symlink_to('libSDL3.so.0')
        before = snapshot(self.dist)
        result = self.run_helper('--recover')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('ownership', result.stderr)
        self.assertEqual(before, snapshot(self.dist))

    def test_recover_finishes_marker_cleanup_after_commit(self):
        code = '''import importlib.util, os, sys
spec = importlib.util.spec_from_file_location("p", sys.argv[1]); p = importlib.util.module_from_spec(spec); spec.loader.exec_module(p)
original = p.os.unlink
def interrupt(path, *args, **kwargs):
    result = original(path, *args, **kwargs)
    if str(path).endswith(p.STATE): os._exit(86)
    return result
p.os.unlink = interrupt
p.main([sys.argv[2]])
'''
        result = subprocess.run(['python3', '-c', code, str(HELPER), str(self.dist)])
        self.assertEqual(result.returncode, 86)
        before = snapshot(self.dist)
        self.assertNotEqual(self.run_helper('--check').returncode, 0)
        self.assertEqual(before, snapshot(self.dist))
        result = self.run_helper('--recover')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.run_helper('--check').returncode, 0)

    def test_recovery_refuses_changed_backup_without_any_mutation(self):
        self.assertEqual(self.interrupt_preparation().returncode, 86)
        (self.dist / 'System.dll.mono-dist-backup').write_bytes(b'changed')
        before = snapshot(self.dist)
        result = self.run_helper('--recover')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('changed', result.stderr)
        self.assertEqual(before, snapshot(self.dist))

    def test_recovery_refuses_replaced_identical_backup(self):
        self.assertEqual(self.interrupt_preparation().returncode, 86)
        backup = self.dist / 'System.dll.mono-dist-backup'
        data = backup.read_bytes()
        backup.unlink()
        backup.write_bytes(data)
        before = snapshot(self.dist)
        result = self.run_helper('--recover')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('changed', result.stderr)
        self.assertEqual(before, snapshot(self.dist))

    def test_recovery_preserves_preexisting_resources(self):
        for name in PREPARE.ALIASES:
            (self.dist / name).symlink_to(name + '.0')
        config = self.dist / PREPARE.CONFIG_PATH
        config.parent.mkdir(parents=True)
        config.write_bytes(PREPARE.CONFIG)
        before = snapshot(self.dist)
        self.assertEqual(self.interrupt_preparation().returncode, 86)
        result = self.run_helper('--recover')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(before, snapshot(self.dist))

    def test_real_msbuild_honors_isolated_artifacts_and_default_output(self):
        project = ROOT / 'src/ClassicUO.Client/ClassicUO.Client.csproj'
        artifacts = pathlib.Path(self.tmp.name) / 'build artifacts'
        args = ['dotnet', 'msbuild', str(project), '-p:Configuration=Release',
                '-getProperty:OutputPath,BaseIntermediateOutputPath']
        default = json.loads(subprocess.run(args, check=True, text=True, capture_output=True).stdout)['Properties']
        self.assertEqual((project.parent / default['OutputPath']).resolve(), ROOT / 'bin/Release/net10.0')
        isolated = json.loads(subprocess.run(args + ['-p:ArtifactsPath=' + str(artifacts)], check=True, text=True, capture_output=True).stdout)['Properties']
        for key in ('OutputPath', 'BaseIntermediateOutputPath'):
            self.assertTrue(pathlib.Path(isolated[key]).resolve().is_relative_to(artifacts.resolve()), isolated)
        fna = ROOT / 'external/FNA/FNA.Core.csproj'
        props = ROOT / 'scripts/isolated-build.props'
        result = subprocess.run(['dotnet', 'msbuild', str(fna), '-p:Configuration=Release',
                                 '-p:ArtifactsPath=' + str(artifacts), '-p:DirectoryBuildPropsPath=' + str(props),
                                 '-getProperty:OutputPath,BaseIntermediateOutputPath,IntermediateOutputPath'],
                                check=True, text=True, capture_output=True)
        for path in json.loads(result.stdout)['Properties'].values():
            self.assertTrue(pathlib.Path(path).resolve().is_relative_to(artifacts.resolve()), path)

    @unittest.skipUnless(os.environ.get('CLASSICUO_TEST_REAL_PUBLISH') == '1', 'set CLASSICUO_TEST_REAL_PUBLISH=1 for isolated NativeAOT publish')
    def test_real_publish_does_not_change_repository_output(self):
        output = ROOT / 'bin/Release'
        watched = [output, ROOT / 'external/FNA/obj_core']
        before = {str(p): snapshot(p) if p.exists() else None for p in watched}
        artifacts = pathlib.Path(self.tmp.name) / 'artifacts'
        env = dict(os.environ, CLASSICUO_ARTIFACTS_PATH=str(artifacts))
        result = subprocess.run(['bash', str(ROOT / 'scripts/build-naot.sh'), str(self.dist)],
                                cwd=self.tmp.name, env=env, text=True, capture_output=True)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual({str(p): snapshot(p) if p.exists() else None for p in watched}, before)
        self.assertTrue((artifacts / 'bin/ClassicUO.Client').is_dir())
        self.assertTrue((artifacts / 'obj/ClassicUO.Client').is_dir())
        self.assertTrue((artifacts / 'obj/FNA.Core').is_dir())
        self.assertGreater((self.dist / 'cuo.so').stat().st_size, len(b'fixture'))
        self.assertEqual((self.dist / 'prepare-linux.py').read_bytes(), HELPER.read_bytes())
        self.assertEqual((self.dist / 'prepare-linux-manifest.json').read_bytes(), (ROOT / 'scripts/prepare-linux-manifest.json').read_bytes())

    def test_publish_script_is_cwd_independent_and_ships_helper(self):
        fakebin = pathlib.Path(self.tmp.name) / 'fake bin'
        fakebin.mkdir()
        dotnet = fakebin / 'dotnet'
        dotnet.write_text('#!/bin/sh\nprintf "%s\\n" "$*" >> "$TEST_COMMANDS"\n')
        dotnet.chmod(0o755)
        commands = pathlib.Path(self.tmp.name) / 'commands'
        env = dict(os.environ, PATH=str(fakebin) + os.pathsep + os.environ['PATH'], TEST_COMMANDS=str(commands))
        result = subprocess.run(['bash', str(ROOT / 'scripts/build-naot.sh'), str(self.dist)], cwd=self.tmp.name, env=env, capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        lines = commands.read_text().splitlines()
        self.assertEqual(len(lines), 2)
        self.assertIn(str(ROOT / 'src/ClassicUO.Bootstrap/src/ClassicUO.Bootstrap.csproj'), lines[0])
        self.assertIn(str(ROOT / 'src/ClassicUO.Client'), lines[1])
        self.assertEqual((self.dist / 'prepare-linux.py').read_bytes(), HELPER.read_bytes())
        self.assertEqual((self.dist / 'prepare-linux-manifest.json').read_bytes(), (ROOT / 'scripts/prepare-linux-manifest.json').read_bytes())

    def test_reject_conflicts_before_mutation(self):
        for case in ('system_backup', 'numeric_backup', 'numeric_unknown', 'numeric_original_symlink', 'numeric_backup_symlink', 'numeric_both', 'launcher_backup', 'config_symlink', 'nested_symlink', 'config_file_symlink', 'launcher_symlink', 'native_collision'):
            with self.subTest(case=case):
                self.setUp()
                dist = self.dist
                outside = pathlib.Path(self.tmp.name) / 'outside'
                outside.mkdir()
                if case == 'system_backup': (dist / 'System.dll.mono-dist-backup').symlink_to('missing')
                if case == 'numeric_backup': (dist / 'System.Numerics.dll.mono-dist-backup').symlink_to('missing')
                if case == 'numeric_unknown': (dist / 'System.Numerics.dll').write_bytes(b'unknown')
                if case == 'numeric_original_symlink':
                    (dist / 'System.Numerics.dll').unlink()
                    (dist / 'System.Numerics.dll').symlink_to('missing')
                if case == 'numeric_backup_symlink':
                    (dist / 'System.Numerics.dll').unlink()
                    (dist / 'System.Numerics.dll.mono-dist-backup').symlink_to(ROOT / 'tools/monokickstart/System.Numerics.dll')
                if case == 'numeric_both': shutil.copyfile(dist / 'System.Numerics.dll', dist / 'System.Numerics.dll.mono-dist-backup')
                if case == 'launcher_backup': (dist / 'ClassicUO.razor-backup').symlink_to('missing')
                if case == 'config_symlink': (dist / 'mono-local-config').symlink_to(outside, target_is_directory=True)
                if case == 'nested_symlink':
                    (dist / 'mono-local-config').mkdir()
                    (dist / 'mono-local-config/mono').symlink_to(outside, target_is_directory=True)
                if case == 'config_file_symlink':
                    (dist / 'mono-local-config/mono').mkdir(parents=True)
                    (dist / 'mono-local-config/mono/config').symlink_to(outside / 'config')
                if case == 'launcher_symlink':
                    (dist / 'ClassicUO').unlink()
                    (dist / 'ClassicUO').symlink_to(ROOT / 'tools/monokickstart/ClassicUO')
                if case == 'native_collision': (dist / 'libSDL3.so').write_bytes(b'conflict')
                before = snapshot(dist)
                self.assertNotEqual(self.run_helper().returncode, 0)
                self.assertEqual(snapshot(dist), before)
                self.assertEqual(list(outside.iterdir()), [])


if __name__ == '__main__':
    unittest.main()
