#!/usr/bin/env python3
import base64
import hashlib
import json
import os
import pathlib
import re
import secrets
import stat
import sys

MANIFEST = pathlib.Path(__file__).with_name('prepare-linux-manifest.json')
STATE = '.prepare-linux-transaction.json'
STATE_TEMP = '.prepare-linux-transaction.tmp'
LAUNCHER_TEMP = '.prepare-linux-launcher.tmp'
CONFIG_TEMP = '.prepare-linux-config.tmp'
BACKUP_TEMP = '.prepare-linux-backup.tmp'
LAUNCHER_SWAP = '.prepare-linux-launcher.swap'
RESTORE_TEMP = '.prepare-linux-restore.tmp'
CONFIG = b'<configuration>\n  <dllmap dll="System.Native" target="libmono-native.so" os="linux" />\n  <dllmap dll="libc" target="libc.so.6" os="linux" />\n  <dllmap dll="gdiplus" target="libgdiplus.so.0" os="linux" />\n</configuration>\n'
OLD = b'    MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'
NEW = b'    LD_LIBRARY_PATH="$PWD${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" MONO_CFG_DIR="$PWD/mono-local-config" MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'
INTERMEDIATE = b'    LD_LIBRARY_PATH="$PWD${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" MONO_THREADS_SUSPEND=preemptive ./ClassicUO.bin.x86_64 "$@"'
DLLS = ('System.dll', 'System.Numerics.dll')
ALIASES = ('libSDL3.so', 'libFNA3D.so', 'libFAudio.so')
DIRS = ('mono-local-config', 'mono-local-config/mono')
CONFIG_PATH = 'mono-local-config/mono/config'
ALIAS_TEMPS = {name: '.prepare-linux-' + name + '.tmp' for name in ALIASES}
TEMP_NAMES = (STATE_TEMP, LAUNCHER_TEMP, CONFIG_TEMP, BACKUP_TEMP, LAUNCHER_SWAP, RESTORE_TEMP, *ALIAS_TEMPS.values())


class PreparationError(Exception):
    pass


def exists(path):
    return os.path.lexists(path)


def same_inode(first, second):
    a, b = first.lstat(), second.lstat()
    return (a.st_dev, a.st_ino) == (b.st_dev, b.st_ino)


def regular(path):
    return not path.is_symlink() and path.is_file()


def read_regular(path):
    if not regular(path):
        raise PreparationError(f'expected a regular file: {path}')
    return path.read_bytes()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def strict_json(raw):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError(f'duplicate key: {key}')
            result[key] = value
        return result
    return json.loads(raw, object_pairs_hook=unique)


def manifest():
    try:
        data = strict_json(read_regular(MANIFEST))
    except (ValueError, OSError) as exc:
        raise PreparationError(f'invalid artifact manifest: {exc}') from exc
    if not isinstance(data, dict) or set(data) != {'version', 'artifacts'} or type(data['version']) is not int or data['version'] != 1:
        raise PreparationError('unsupported or malformed artifact manifest')
    artifacts = data['artifacts']
    if not isinstance(artifacts, dict) or set(artifacts) != {'ClassicUO.bin.x86_64', *DLLS} or any(
        not isinstance(value, str) or re.fullmatch(r'[0-9a-f]{64}', value) is None for value in artifacts.values()
    ):
        raise PreparationError('malformed artifact manifest entries')
    return artifacts


def check_directories(dist):
    for name in DIRS:
        path = dist / name
        if exists(path) and (path.is_symlink() or not path.is_dir()):
            raise PreparationError(f'unsafe Mono config directory: {path}')


def open_directory(dist, relative=''):
    fd = os.open(dist, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        for name in pathlib.PurePosixPath(relative).parts:
            next_fd = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=fd)
            os.close(fd)
            fd = next_fd
        return fd
    except BaseException:
        os.close(fd)
        raise


def create_owned_directory(dist, name, token, owned):
    relative = pathlib.PurePosixPath(name)
    parent = open_directory(dist, str(relative.parent))
    try:
        os.mkdir(relative.name, dir_fd=parent)
        child = os.open(relative.name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=parent)
        try:
            fd = os.open('.prepare-linux-owned', os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=child)
            metadata = os.fstat(fd)
            owned[name + '/.prepare-linux-owned'] = (metadata.st_dev, metadata.st_ino)
            with os.fdopen(fd, 'wb') as stream:
                stream.write(token.encode())
                stream.flush()
                os.fsync(stream.fileno())
        finally:
            os.close(child)
    finally:
        os.close(parent)


def remove_directory_marker(dist, name, remove_empty=False):
    relative = pathlib.PurePosixPath(name)
    parent = open_directory(dist, str(relative.parent))
    try:
        child = os.open(relative.name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=parent)
        try:
            os.unlink('.prepare-linux-owned', dir_fd=child)
            empty = not os.listdir(child)
        finally:
            os.close(child)
        if remove_empty and empty:
            os.rmdir(relative.name, dir_fd=parent)
    finally:
        os.close(parent)


def check_aliases(dist):
    for name in ALIASES:
        path = dist / name
        target = name + '.0'
        if not regular(dist / target):
            raise PreparationError(f'missing or unsafe native library: {target}')
        if exists(path) and (not path.is_symlink() or os.readlink(path) != target):
            raise PreparationError(f'unexpected existing alias: {path}')


def check_artifacts(dist, artifacts):
    if digest(read_regular(dist / 'ClassicUO.bin.x86_64')) != artifacts['ClassicUO.bin.x86_64']:
        raise PreparationError('bootstrap does not match the artifact manifest')
    if not regular(dist / 'cuo.so'):
        raise PreparationError('missing or unsafe cuo.so')
    for name in DLLS:
        original = dist / name
        backup = dist / (name + '.mono-dist-backup')
        if exists(original) == exists(backup):
            raise PreparationError(f'exactly one of {name} and its backup must exist')
        target = original if exists(original) else backup
        if digest(read_regular(target)) != artifacts[name]:
            raise PreparationError(f'{target.name} does not match the artifact manifest')


def launcher_text(dist):
    launcher = dist / 'ClassicUO'
    data = read_regular(launcher)
    mode = stat.S_IMODE(launcher.stat().st_mode)
    if data.count(NEW) == 1:
        return data, mode, True
    if data.count(OLD) + data.count(INTERMEDIATE) != 1:
        raise PreparationError('unrecognized launcher')
    return data, mode, False


def transformed(data):
    return data.replace(INTERMEDIATE if INTERMEDIATE in data else OLD, NEW)


def validate_prepared(dist, artifacts):
    check_artifacts(dist, artifacts)
    check_directories(dist)
    check_aliases(dist)
    current, _, prepared = launcher_text(dist)
    if not prepared or any(exists(dist / name) for name in DLLS):
        raise PreparationError('dist not prepared')
    backup = read_regular(dist / 'ClassicUO.razor-backup')
    if backup.count(OLD) + backup.count(INTERMEDIATE) != 1 or transformed(backup) != current:
        raise PreparationError('launcher backup does not match prepared launcher')
    if read_regular(dist / CONFIG_PATH) != CONFIG:
        raise PreparationError('Mono config differs')
    if any(not (dist / name).is_symlink() for name in ALIASES):
        raise PreparationError('native aliases are incomplete')


def write_exclusive(path, data, mode=0o600, owned=None):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, mode)
    if owned is not None:
        metadata = os.fstat(fd)
        owned[path.name] = (metadata.st_dev, metadata.st_ino)
    with os.fdopen(fd, 'wb') as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())


def validate_journal(data, artifacts):
    keys = {'version', 'launcher', 'launcher_mode', 'dlls', 'dll_info', 'aliases', 'dirs', 'config', 'artifacts', 'token'}
    if not isinstance(data, dict) or set(data) != keys or data['version'] != 1 or data['artifacts'] != artifacts:
        raise PreparationError('invalid transaction journal or artifact manifest changed')
    for key, names in (('dlls', DLLS), ('aliases', ALIASES), ('dirs', DIRS)):
        value = data[key]
        if not isinstance(value, dict) or set(value) != set(names) or any(type(v) is not bool for v in value.values()):
            raise PreparationError('invalid transaction journal ownership')
    info = data['dll_info']
    if not isinstance(info, dict) or set(info) != set(DLLS) or any(
        not isinstance(value, list) or len(value) != 3 or any(type(v) is not int or v < 0 for v in value)
        for value in info.values()
    ):
        raise PreparationError('invalid transaction DLL identity')
    if not isinstance(data['token'], str) or re.fullmatch(r'[0-9a-f]{32}', data['token']) is None:
        raise PreparationError('invalid transaction ownership token')
    if type(data['config']) is not bool or type(data['launcher_mode']) is not int or not 0 <= data['launcher_mode'] <= 0o7777:
        raise PreparationError('invalid transaction journal metadata')
    try:
        original = base64.b64decode(data['launcher'], validate=True)
    except (ValueError, TypeError) as exc:
        raise PreparationError('invalid transaction launcher') from exc
    if original.count(OLD) + original.count(INTERMEDIATE) != 1 or NEW in original:
        raise PreparationError('invalid transaction launcher')
    return original


def recover(dist, artifacts, owned=None):
    owned = owned or {}

    def owned_temp(path):
        metadata = path.lstat()
        return owned.get(path.name) == (metadata.st_dev, metadata.st_ino)

    def check_anchored(path, expected, anchors):
        if not exists(path):
            return
        content = read_regular(path)
        if owned_temp(path):
            valid = expected.startswith(content)
        else:
            valid = content == expected and any(exists(anchor) and same_inode(path, anchor) for anchor in anchors)
        if not valid:
            raise PreparationError(f'temporary file ownership is uncertain or content changed: {path}')
    journal = dist / STATE
    if not exists(journal):
        if exists(dist / STATE_TEMP):
            raise PreparationError('temporary journal ownership is uncertain; inspect it manually')
        return finish_committed(dist, artifacts)
    try:
        data = strict_json(read_regular(journal))
    except ValueError as exc:
        raise PreparationError(f'invalid transaction journal: {exc}') from exc
    original = validate_journal(data, artifacts)
    check_directories(dist)
    current = read_regular(dist / 'ClassicUO')
    if stat.S_IMODE((dist / 'ClassicUO').stat().st_mode) != data['launcher_mode']:
        raise PreparationError('launcher permissions changed; recovery refused')
    if current not in (original, transformed(original)):
        raise PreparationError('launcher changed; recovery refuses to overwrite it')
    backup = dist / 'ClassicUO.razor-backup'
    backup_temp = dist / BACKUP_TEMP
    check_anchored(backup_temp, original, (backup,))
    if exists(backup):
        content = read_regular(backup)
        if content != original or not exists(backup_temp) or not same_inode(backup, backup_temp):
            raise PreparationError('launcher backup changed or ownership is uncertain')
    elif current != original:
        raise PreparationError('launcher backup is missing')
    launcher_temp = dist / LAUNCHER_TEMP
    check_anchored(launcher_temp, transformed(original), (dist / 'ClassicUO', dist / LAUNCHER_SWAP))
    if exists(dist / RESTORE_TEMP):
        raise PreparationError('temporary recovery file ownership is uncertain; inspect it manually')
    if current != original and (not exists(launcher_temp) or not same_inode(dist / 'ClassicUO', launcher_temp)):
        raise PreparationError('prepared launcher ownership is uncertain')
    if exists(dist / LAUNCHER_SWAP) and (not exists(launcher_temp) or not same_inode(dist / LAUNCHER_SWAP, launcher_temp)):
        raise PreparationError('launcher swap changed')
    check_anchored(dist / CONFIG_TEMP, CONFIG, (dist / CONFIG_PATH,))
    if journal.name != STATE_TEMP and exists(dist / STATE_TEMP) and (not regular(dist / STATE_TEMP) or not os.path.samefile(journal, dist / STATE_TEMP)):
        raise PreparationError('temporary transaction journal ownership is uncertain')
    for name in DLLS:
        old, saved = dist / name, dist / (name + '.mono-dist-backup')
        if not data['dlls'][name]:
            raise PreparationError('invalid transaction DLL ownership')
        if not exists(old) and not exists(saved):
            raise PreparationError(f'{name} and its backup are both missing')
        for path in (old, saved):
            if exists(path):
                metadata = path.lstat()
                if (digest(read_regular(path)) != artifacts[name] or
                    [metadata.st_dev, metadata.st_ino, stat.S_IMODE(metadata.st_mode)] != data['dll_info'][name]):
                    raise PreparationError(f'{path.name} changed; recovery refused')
        if exists(old) and exists(saved) and not os.path.samefile(old, saved):
            raise PreparationError(f'{name} and its backup both exist as different files')
    for name in ALIASES:
        path = dist / name
        if exists(path) and (not path.is_symlink() or os.readlink(path) != name + '.0'):
            raise PreparationError(f'alias changed: {path}')
        anchor = dist / ALIAS_TEMPS[name]
        if exists(anchor) and (not anchor.is_symlink() or os.readlink(anchor) != name + '.0' or
                               not (owned_temp(anchor) or (exists(path) and same_inode(path, anchor)))):
            raise PreparationError(f'alias marker ownership is uncertain or changed: {anchor}')
        if data['aliases'][name] and exists(path) and (not exists(anchor) or not same_inode(path, anchor)):
            raise PreparationError(f'alias ownership is uncertain: {path}')
        if not data['aliases'][name] and (not exists(path) or exists(anchor)):
            raise PreparationError(f'pre-existing alias changed: {path}')
    config = dist / CONFIG_PATH
    if exists(config) and read_regular(config) != CONFIG:
        raise PreparationError('Mono config changed; recovery refused')
    if data['config'] and exists(config) and (not exists(dist / CONFIG_TEMP) or not same_inode(config, dist / CONFIG_TEMP)):
        raise PreparationError('Mono config ownership is uncertain')
    if not data['config'] and (not exists(config) or exists(dist / CONFIG_TEMP)):
        raise PreparationError('pre-existing Mono config changed')
    for name in DIRS:
        marker = dist / name / '.prepare-linux-owned'
        if data['dirs'][name] and exists(marker):
            content = read_regular(marker)
            metadata = marker.lstat()
            current_owned = owned.get(name + '/.prepare-linux-owned') == (metadata.st_dev, metadata.st_ino)
            if content != data['token'].encode() and not (current_owned and data['token'].encode().startswith(content)):
                raise PreparationError(f'directory ownership marker changed: {marker}')
    if current != original:
        write_exclusive(dist / RESTORE_TEMP, original, data['launcher_mode'])
        os.chmod(dist / RESTORE_TEMP, data['launcher_mode'])
        os.replace(dist / RESTORE_TEMP, dist / 'ClassicUO')
    if exists(backup):
        backup.unlink()
    for name in reversed(DLLS):
        old, saved = dist / name, dist / (name + '.mono-dist-backup')
        if not exists(old):
            os.link(saved, old, follow_symlinks=False)
        if exists(saved):
            saved.unlink()
    for name in ALIASES:
        if data['aliases'][name] and exists(dist / name):
            (dist / name).unlink()
    if data['config'] and exists(config):
        directory_fd = open_directory(dist, 'mono-local-config/mono')
        try:
            os.unlink('config', dir_fd=directory_fd)
        finally:
            os.close(directory_fd)
    for name in reversed(DIRS):
        path = dist / name
        marker = path / '.prepare-linux-owned'
        if data['dirs'][name] and exists(marker):
            remove_directory_marker(dist, name, remove_empty=True)
    for name in TEMP_NAMES:
        path = dist / name
        if path != journal and exists(path):
            path.unlink()
    journal.unlink()


def finish_committed(dist, artifacts):
    validate_prepared(dist, artifacts)
    pairs = [(BACKUP_TEMP, 'ClassicUO.razor-backup'), (LAUNCHER_TEMP, 'ClassicUO'),
             (CONFIG_TEMP, CONFIG_PATH)] + [(ALIAS_TEMPS[name], name) for name in ALIASES]
    found = False
    for marker, target in pairs:
        marker_path, target_path = dist / marker, dist / target
        if exists(marker_path):
            found = True
            if not exists(target_path) or not same_inode(marker_path, target_path):
                raise PreparationError(f'owned marker differs from prepared file: {marker_path}')
    if not found or any(exists(dist / name) for name in (STATE_TEMP, LAUNCHER_SWAP, RESTORE_TEMP)):
        raise PreparationError('no recoverable completed transaction')
    for marker, _ in pairs:
        if exists(dist / marker):
            (dist / marker).unlink()


def prepare(dist, artifacts):
    check_artifacts(dist, artifacts)
    check_directories(dist)
    check_aliases(dist)
    launcher, mode, prepared = launcher_text(dist)
    config = dist / CONFIG_PATH
    if exists(config) and read_regular(config) != CONFIG:
        raise PreparationError('existing Mono config differs')
    if prepared:
        validate_prepared(dist, artifacts)
        print('Prepared:', dist)
        return
    if any(not exists(dist / name) for name in DLLS):
        raise PreparationError('partial legacy preparation; inspect backups before proceeding')
    if exists(dist / 'ClassicUO.razor-backup'):
        raise PreparationError('launcher backup already exists')
    journal = {
        'version': 1,
        'token': secrets.token_hex(16),
        'launcher': base64.b64encode(launcher).decode('ascii'),
        'launcher_mode': mode,
        'dlls': {name: True for name in DLLS},
        'dll_info': {name: [os.stat(dist / name).st_dev, os.stat(dist / name).st_ino,
                            stat.S_IMODE(os.stat(dist / name).st_mode)] for name in DLLS},
        'aliases': {name: not exists(dist / name) for name in ALIASES},
        'dirs': {name: not exists(dist / name) for name in DIRS},
        'config': not exists(config),
        'artifacts': artifacts,
    }
    encoded = json.dumps(journal, sort_keys=True).encode('utf-8')
    owned = {}
    try:
        write_exclusive(dist / STATE_TEMP, encoded, owned=owned)
        os.link(dist / STATE_TEMP, dist / STATE, follow_symlinks=False)
        (dist / STATE_TEMP).unlink()
    except FileExistsError as exc:
        raise PreparationError(f'{exc}; transaction marker conflict, inspect before retrying') from exc
    except OSError as exc:
        if exists(dist / STATE) and exists(dist / STATE_TEMP) and same_inode(dist / STATE, dist / STATE_TEMP):
            try:
                recover(dist, artifacts)
            except (OSError, PreparationError) as recovery_error:
                raise PreparationError(f'{exc}; journal recovery stopped: {recovery_error}') from exc
        elif exists(dist / STATE):
            raise PreparationError(f'{exc}; unexpected transaction journal, inspect before retrying') from exc
        elif exists(dist / STATE_TEMP):
            temp = dist / STATE_TEMP
            metadata = temp.lstat()
            if (owned.get(STATE_TEMP) != (metadata.st_dev, metadata.st_ino) or
                not encoded.startswith(read_regular(temp))):
                raise PreparationError(f'{exc}; temporary journal ownership is uncertain; inspect it manually') from exc
            temp.unlink()
        raise PreparationError(f'{exc}; no distribution changes made') from exc

    def record_owned(path):
        metadata = path.lstat()
        owned[path.name] = (metadata.st_dev, metadata.st_ino)

    try:
        for name in DLLS:
            old, backup = dist / name, dist / (name + '.mono-dist-backup')
            os.link(old, backup, follow_symlinks=False)
            metadata = backup.lstat()
            if (not regular(backup) or digest(read_regular(backup)) != artifacts[name] or
                [metadata.st_dev, metadata.st_ino, stat.S_IMODE(metadata.st_mode)] != journal['dll_info'][name]):
                raise PreparationError(f'{name} changed during preparation')
            old.unlink()
        for name in ALIASES:
            if journal['aliases'][name]:
                anchor = dist / ALIAS_TEMPS[name]
                anchor.symlink_to(name + '.0')
                record_owned(anchor)
                os.link(anchor, dist / name, follow_symlinks=False)
        for name in DIRS:
            if journal['dirs'][name]:
                create_owned_directory(dist, name, journal['token'], owned)
        check_directories(dist)
        if journal['config']:
            write_exclusive(dist / CONFIG_TEMP, CONFIG, 0o644, owned)
            directory_fd = open_directory(dist, 'mono-local-config/mono')
            try:
                os.link(dist / CONFIG_TEMP, 'config', dst_dir_fd=directory_fd, follow_symlinks=False)
            finally:
                os.close(directory_fd)
        write_exclusive(dist / BACKUP_TEMP, launcher, 0o644, owned)
        os.link(dist / BACKUP_TEMP, dist / 'ClassicUO.razor-backup', follow_symlinks=False)
        write_exclusive(dist / LAUNCHER_TEMP, transformed(launcher), mode, owned)
        os.chmod(dist / LAUNCHER_TEMP, mode)
        os.link(dist / LAUNCHER_TEMP, dist / LAUNCHER_SWAP, follow_symlinks=False)
        if read_regular(dist / 'ClassicUO') != launcher or stat.S_IMODE((dist / 'ClassicUO').stat().st_mode) != mode:
            raise PreparationError('launcher changed during preparation')
        os.replace(dist / LAUNCHER_SWAP, dist / 'ClassicUO')
        validate_prepared(dist, artifacts)
        for name in reversed(DIRS):
            if journal['dirs'][name]:
                remove_directory_marker(dist, name)
        (dist / STATE).unlink()
    except (OSError, PreparationError) as exc:
        try:
            recover(dist, artifacts, owned)
        except (OSError, PreparationError) as recovery_error:
            raise PreparationError(f'{exc}; automatic recovery stopped: {recovery_error}; use --recover after inspecting conflicts') from exc
        raise PreparationError(f'{exc}; changes rolled back') from exc
    try:
        for name in TEMP_NAMES:
            if exists(dist / name):
                (dist / name).unlink()
    except OSError as exc:
        raise PreparationError(f'preparation completed but marker cleanup failed: {exc}; run --recover') from exc
    print('Prepared:', dist)
    print('Backups are retained in dist. Select its ClassicUO script in Razor.')


def main(args):
    if len(args) == 1:
        action, path = 'prepare', args[0]
    elif len(args) == 2 and args[0] in ('--check', '--recover'):
        action, path = args
    else:
        raise PreparationError('usage: python3 prepare-linux.py [--check|--recover] <ClassicUO dist directory>')
    dist = pathlib.Path(path)
    if dist.is_symlink() or not dist.is_dir():
        raise PreparationError('distribution must be a real directory')
    dist = dist.resolve()
    artifacts = manifest()
    if action == '--recover':
        recover(dist, artifacts)
        print('Recovered:', dist)
        return
    if any(exists(dist / name) for name in (STATE, *TEMP_NAMES)):
        raise PreparationError('incomplete transaction or temporary file; inspect and run --recover')
    if action == '--check':
        validate_prepared(dist, artifacts)
        print('Prepared:', dist)
    else:
        prepare(dist, artifacts)


if __name__ == '__main__':
    try:
        main(sys.argv[1:])
    except (OSError, PreparationError) as exc:
        sys.exit('Preparation stopped: ' + str(exc))
