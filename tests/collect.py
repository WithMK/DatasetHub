"""No production credentials, paths or data required."""
import hashlib
import json
from pathlib import Path
import sqlite3
import subprocess
import tempfile
from datetime import datetime, timezone, timedelta

ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT/'src/Collector/bin/Release/net10.0/DatasetHub.dll'


def prepare(base, day):
    cfg = json.loads((ROOT/'config/sem.example.json').read_text())
    cfg.update(storage=str(base/'store'), first_day=day)
    machine = cfg['machines'][0]
    machine.update(enabled=True, synthetic=True)
    date = datetime.strptime(day, '%Y%m%d').date()
    for i, pc in enumerate(machine['pcs']):
        source = base/pc['id']
        pc['root'] = str(source)
        hour = source/day/'H-08'
        hour.mkdir(parents=True)
        (hour/'one.log').write_text(
            f'SEM_LOG_Version=2.0\n{date} 08:15:0{i}.023\tTRIM01\tAlarm\tA\tR\t\tRaised\tStage\tE-01\tEvent\t테스트 {i}\n',
            encoding='utf-8-sig')
        (hour.parent/'closed.json').write_text('{"revision":1,"files":1}')
    path = base/'site.json'
    path.write_text(json.dumps(cfg))
    return path


def test(base):
    day = (datetime.now(timezone(timedelta(hours=9)))-timedelta(days=1)).strftime('%Y%m%d')
    cfg = prepare(base, day)
    store = base/'store'
    exports = store/'exports'
    src = base/'CTRL01'/day
    seal = src/'closed.json'
    original = src/'H-08'/'one.log'
    raw = original.read_bytes()

    def run(code=0, *args):
        p = subprocess.run(['dotnet', DLL, cfg, *(args or ['--daily'])], capture_output=True, text=True, timeout=30)
        assert p.returncode == code, (p.stdout, p.stderr)
        return p.stdout

    seal.rename(src/'pending')
    output = run(2)
    assert 'MISSING' in output and 'SIDE01 OK' in output
    assert not list(exports.glob('*/snapshot.json'))
    (src/'pending').rename(seal)
    with subprocess.Popen(['dotnet', DLL, cfg, '--watch', '02:00'], stdout=subprocess.PIPE, text=True) as watch:
        try:
            for line in watch.stdout:
                if line.startswith('NEXT '):
                    break
            assert watch.poll() is None and line.startswith('NEXT ')
        finally:
            watch.terminate()
    run(0, '--range', day, day)
    manifest, = exports.glob('*/snapshot.json')
    before = manifest.read_bytes()
    with sqlite3.connect(store/'state.db') as db:
        assert db.execute('select count(*) from files').fetchone()[0] == 2
        db.execute('delete from files')
    run()
    with sqlite3.connect(store/'state.db') as db:
        assert db.execute('select count(*) from files').fetchone()[0] == 2
    original.write_bytes(raw.replace(b'E-01', b'E-02'))
    assert 'CONFLICT' in run(2)
    original.write_bytes(raw)
    late = src/'H-08'/'late.log'
    late.write_bytes(raw.replace(b'E-01', b'E-03'))
    assert 'INCOMPLETE' in run(2)
    seal.write_text('{"revision":2,"files":2}')
    run()
    run()
    first, second = sorted(exports.glob('*/snapshot.json'))
    assert first.read_bytes() == before and original.read_bytes() == raw
    assert json.loads(second.read_text())['previous'] == hashlib.sha256(before).hexdigest().upper()
    late.write_bytes(raw.replace(b'TRIM01', b'TRIM02'))
    assert 'MACHINE' in run(2)
    cfg.write_text(cfg.read_text().replace(str(base/'store').replace('\\','\\\\'),str(base/'CTRL01').replace('\\','\\\\')))
    assert 'OVERLAP' in run(1)
    print('PASS daily, missing PC, repeated range, DB recovery, conflict, late revision, machine and overlap')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory() as folder:
        test(Path(folder))
