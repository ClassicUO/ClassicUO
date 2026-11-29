#!/usr/bin/env python3
import hashlib
import os
import pathlib
import sys

CHECK = '--check' in sys.argv[1:]
ARGS = [arg for arg in sys.argv[1:] if arg != '--check']
DIST = pathlib.Path(ARGS[0]).resolve() if len(ARGS) == 1 else None
EXPECTED = 'b186cc07d7dc6dbabf1bf2c268d72223d57ee5228400e3e2acbd428fc03e8cdf'
EXPECTED_NUMERICS = '9d7feded918a419a44ba265f7434fb43a2560db3763c10479b34155e8aa30d77'
CONFIG = '<configuration>\n  <dllmap dll="System.Native" target="libmono-native.so" os="linux" />\n  <dllmap dll="libc" target="libc.so.6" os="linux" />\n  <dllmap dll="gdiplus" target="libgdiplus.so.0" os="linux" />\n</configuration>\n'
OLD = '    MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'
NEW = '    LD_LIBRARY_PATH="$PWD${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" MONO_CFG_DIR="$PWD/mono-local-config" MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'
INTERMEDIATE = '    LD_LIBRARY_PATH="$PWD${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'

def fail(message):
    sys.exit('Preparation stopped: ' + message)

if len(ARGS) != 1 or sys.argv[1:].count('--check') > 1:
    fail('usage: python3 prepare-linux.py [--check] <ClassicUO dist directory>')
launcher = DIST / 'ClassicUO'
backup = DIST / 'System.dll.mono-dist-backup'
system = DIST / 'System.dll'
numerics = DIST / 'System.Numerics.dll'
numerics_backup = DIST / 'System.Numerics.dll.mono-dist-backup'
config = DIST / 'mono-local-config/mono/config'
try:
    if launcher.is_symlink() or not launcher.is_file():
        fail('launcher must be a regular file, not a symlink')
    text = launcher.read_text()
    if not (DIST / 'ClassicUO.bin.x86_64').is_file() or not (DIST / 'cuo.so').is_file():
        fail('missing bootstrap files')
    if hashlib.sha256((DIST / 'ClassicUO.bin.x86_64').read_bytes()).hexdigest() != '0e69e1b66b01f2e9308324a538e850a4bd3987b8da362cd0acab2e9fbcae0811':
        fail('bootstrap does not match the tested artifact')
    system_present = os.path.lexists(system)
    backup_present = os.path.lexists(backup)
    if system_present and backup_present:
        fail('both System.dll and its backup exist; resolve manually')
    target = system if system_present else backup
    if target.is_symlink() or not target.is_file() or hashlib.sha256(target.read_bytes()).hexdigest() != EXPECTED:
        fail('System.dll does not match the tested artifact')
    numeric_present = os.path.lexists(numerics)
    numeric_backup_present = os.path.lexists(numerics_backup)
    if numeric_present and numeric_backup_present:
        fail('both System.Numerics.dll and its backup exist; resolve manually')
    numeric_target = numerics if numeric_present else numerics_backup
    if numeric_target.is_symlink() or not numeric_target.is_file() or hashlib.sha256(numeric_target.read_bytes()).hexdigest() != EXPECTED_NUMERICS:
        fail('System.Numerics.dll does not match the tested artifact')
    if NEW not in text and text.count(OLD) + text.count(INTERMEDIATE) != 1:
        fail('unrecognized launcher; no changes made')
    for directory in (DIST / 'mono-local-config', config.parent):
        if os.path.lexists(directory) and (directory.is_symlink() or not directory.is_dir()):
            fail('Mono config directory is not a real directory: ' + str(directory))
    if os.path.lexists(config) and (config.is_symlink() or not config.is_file() or config.read_text() != CONFIG):
        fail('existing Mono config differs or is not a regular file; no changes made')
    for name in ('SDL3', 'FNA3D', 'FAudio'):
        link = DIST / ('lib' + name + '.so')
        expected = link.name + '.0'
        if not (DIST / expected).is_file():
            fail('missing ' + expected)
        if os.path.lexists(link) and (not link.is_symlink() or os.readlink(link) != expected):
            fail('unexpected existing ' + str(link))
    if CHECK:
        if system_present or numeric_present or NEW not in text or not config.exists() or any(not (DIST / ('lib' + name + '.so')).is_symlink() for name in ('SDL3', 'FNA3D', 'FAudio')):
            fail('dist not prepared; run without --check')
        print('Prepared:', DIST)
        sys.exit(0)
    launcher_backup = DIST / 'ClassicUO.razor-backup'
    if NEW not in text and os.path.lexists(launcher_backup):
        fail('launcher backup already exists')
    if system_present:
        os.link(system, backup, follow_symlinks=False)
        system.unlink()
    if numeric_present:
        os.link(numerics, numerics_backup, follow_symlinks=False)
        numerics.unlink()
    for name in ('SDL3', 'FNA3D', 'FAudio'):
        link = DIST / ('lib' + name + '.so')
        if not os.path.lexists(link):
            link.symlink_to(link.name + '.0')
    directory_fd = os.open(DIST, os.O_RDONLY | os.O_DIRECTORY)
    try:
        for name in ('mono-local-config', 'mono'):
            try:
                os.mkdir(name, dir_fd=directory_fd)
            except FileExistsError:
                pass
            next_fd = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=directory_fd)
            os.close(directory_fd)
            directory_fd = next_fd
        try:
            config_fd = os.open('config', os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o644, dir_fd=directory_fd)
        except FileExistsError:
            config_fd = os.open('config', os.O_RDONLY | os.O_NOFOLLOW, dir_fd=directory_fd)
            with os.fdopen(config_fd, 'r') as f:
                if f.read() != CONFIG:
                    fail('existing Mono config changed')
        else:
            with os.fdopen(config_fd, 'w') as f:
                f.write(CONFIG)
    finally:
        os.close(directory_fd)
    if NEW not in text:
        with launcher_backup.open('x') as f:
            f.write(text)
        fd = os.open(launcher, os.O_WRONLY | os.O_NOFOLLOW)
        with os.fdopen(fd, 'w') as f:
            f.write(text.replace(INTERMEDIATE if INTERMEDIATE in text else OLD, NEW))
            f.truncate()
    print('Prepared:', DIST)
    print('Backups are retained in dist. Select its ClassicUO script in Razor.')
except OSError as exc:
    fail(str(exc) + ' (inspect any changes already made before retrying)')
