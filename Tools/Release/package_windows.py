"""Package existing Windows Players; include launchers, guides and Lab 5 server."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def launcher(lab):
    lines = [
        '@echo off', 'setlocal',
        f'set "LAB_PLAYER=%~dp0Player\\VR_AR_Lab{lab}.exe"',
        'if not exist "%LAB_PLAYER%" (',
        '  echo Extract the complete ZIP before starting this launcher.',
        '  pause', '  exit /b 1', ')',
    ]
    if lab >= 2:
        lines += [
            'if not defined META_SIM set "META_SIM=C:\\Program Files\\MetaXRSimulator\\v207.1"',
            'if not exist "%META_SIM%\\meta_openxr_simulator.json" (',
            '  echo Install Meta XR Simulator 207.1, or set META_SIM to its installation folder.',
            '  pause', '  exit /b 1', ')',
            'if not exist "%META_SIM%\\MetaXRSimulator.exe" (',
            '  echo MetaXRSimulator.exe was not found in META_SIM.',
            '  pause', '  exit /b 1', ')',
        ]
    if lab == 5:
        lines += [
            'powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\\Lab5\\Start_Server.ps1"',
            'if errorlevel 1 (', '  echo The local Lab 5 server could not start.',
            '  pause', '  exit /b 1', ')',
        ]
    if lab >= 2:
        lines += [
            'set "XR_RUNTIME_JSON=%META_SIM%\\meta_openxr_simulator.json"',
            'start "" "%META_SIM%\\MetaXRSimulator.exe"',
        ]
    lines.append('start "" /D "%~dp0Player" "%LAB_PLAYER%"' + (' -force-d3d11' if lab >= 2 else ''))
    lines += ['endlocal', '']
    return '\r\n'.join(lines).encode('ascii')


def guide(lab):
    intro = f'# Лабораторна робота № {lab}: Windows-збірка\n\nПовністю розпакуйте ZIP і запустіть `Run_Lab{lab}.cmd`. Папка `Player` має залишатися поруч. Unity Editor не потрібен.\n\n'
    if lab == 1:
        intro += 'WASD — рух; утримуйте ПКМ для огляду; E — взяти/відпустити; Q — кинути; R — почати заново; Esc — курсор. Установіть RAM у підсвічений слот, відпустивши E.\n'
    else:
        intro += 'Потрібен окремо встановлений Meta XR Simulator 207.1. Виберіть Bedroom, увімкніть голову й обидві руки та англійську розкладку.\n'
        if lab == 4:
            intro += 'Для обох рук виберіть Hand; Point & click OFF. [ / ] — вибір руки; WASD, R/F — рух; 1 — розкрита рука, 2 — вказівник, 3 — щипок. Активуйте кнопку, тумблер і повзунок; установіть RAM, вийміть і встановіть знову.\n'
        else:
            intro += 'Для обох рук виберіть Controller. Inputs follow визначає пристрій, що пересувається. Переміщення — WASD, R/F; огляд — ПКМ. Для UI увімкніть Point & click і Compatibility mode, вимкніть ISDK pointer offset.\n'
        if lab == 5:
            intro += '\nПотрібен Python 3.9+ через py/python у PATH. Сервер уже входить до ZIP і запускається автоматично на http://127.0.0.1:8765. На дашборді відкрийте майстер і завершіть форму, щоб надіслати результат.\n'
        if lab == 6:
            intro += '\nДочекайтеся кімнати та моделі на столі. Натисніть «Зберегти панель», дочекайтеся підтвердження, закрийте лабораторну й запустіть знову. Перевірте відновлення того самого UUID. Між запусками не видаляйте якір.\n'
    target = 'README_UK.md' if lab == 1 else f'README_LAB{lab}_UK.md'
    intro += f'\n[Докладна інструкція й перевірки](https://github.com/Gilg2mesh/VR_AR_Labs/blob/main/{target}).\n\nЗа іншого місця встановлення Meta задайте META_SIM або змініть шлях у CMD. Фізичний шолом не тестувався.\n'
    return intro.encode('utf-8')


def package(repo, build_root, output):
    output.mkdir(parents=True, exist_ok=True)
    release = {'platform': 'Windows x64', 'unity': '6000.7.1f1', 'meta_simulator': '207.1',
               'scope': 'Packaging existing validated Players, not a new interactive test.', 'archives': []}
    for lab in range(1, 7):
        build = build_root / ('Windows' if lab == 1 else f'Windows_Lab{lab}')
        archive_path = output / f'VR_AR_Lab{lab}_Windows.zip'
        if archive_path.exists():
            raise FileExistsError(archive_path)
        for required in [f'VR_AR_Lab{lab}.exe', 'UnityPlayer.dll', f'VR_AR_Lab{lab}_Data/Managed/Assembly-CSharp.dll']:
            if not (build / required).is_file():
                raise FileNotFoundError(build / required)
        records = []
        with zipfile.ZipFile(archive_path, 'x', zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
            def add(name, data):
                archive.writestr(name, data)
                records.append({'path': name, 'bytes': len(data), 'sha256': sha256(data)})
            for path in sorted(build.rglob('*')):
                if not path.is_file():
                    continue
                if path.is_symlink():
                    raise ValueError(f'Unexpected symlink: {path}')
                relative = path.relative_to(build).as_posix()
                if any(marker in relative for marker in ['BackUpThisFolder_ButDontShipItWithYourGame', 'BurstDebugInformation_DoNotShip']):
                    continue
                if path.suffix.lower() in {'.log', '.pdb'}:
                    continue
                add('Player/' + relative, path.read_bytes())
            add(f'Run_Lab{lab}.cmd', launcher(lab))
            add('README_UK.md', guide(lab))
            if lab == 5:
                for name in ['lab5_server.py', 'Start_Server.ps1', 'README_UK.md', 'test_server.py']:
                    add('Server/Lab5/' + name, (repo / 'Server/Lab5' / name).read_bytes())
            manifest = {'lab': lab, 'platform': 'Windows x64', 'unity': '6000.7.1f1', 'files': records,
                        'excluded': ['Unity debug backup folders', '*.log', '*.pdb'],
                        'source_reference': f'https://github.com/Gilg2mesh/VR_AR_Labs/tree/lab-{lab}',
                        'note': 'Hashes identify the shipped binaries; source_reference is the corresponding lab branch.'}
            archive.writestr('build-manifest.json', json.dumps(manifest, ensure_ascii=False, indent=2).encode('utf-8'))
        with zipfile.ZipFile(archive_path) as archive:
            if archive.testzip() is not None:
                raise ValueError('Archive CRC failed')
            for item in records:
                if sha256(archive.read(item['path'])) != item['sha256']:
                    raise ValueError('Archive content hash mismatch: ' + item['path'])
        entry = {'lab': lab, 'file': archive_path.name, 'bytes': archive_path.stat().st_size,
                 'sha256': sha256(archive_path.read_bytes()), 'files': len(records) + 1,
                 'crc_passed': True, 'file_hashes_passed': True}
        release['archives'].append(entry)
        print(json.dumps(entry), flush=True)
    (output / 'release-manifest.json').write_text(json.dumps(release, ensure_ascii=False, indent=2), encoding='utf-8')
    (output / 'SHA256SUMS.txt').write_text(''.join(f"{a['sha256']}  {a['file']}\n" for a in release['archives']), encoding='ascii')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--build-root', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    package(Path(__file__).resolve().parents[2], args.build_root.resolve(), args.output.resolve())
