import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
HELPER = ROOT / 'scripts/prepare-linux.py'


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
