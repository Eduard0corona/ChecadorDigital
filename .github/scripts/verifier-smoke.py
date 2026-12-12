"""Smoke test of a jornada-verify binary over the golden packages of the repository (BLK-F1-031 part 31i; TST-045).

    python3 -I .github/scripts/verifier-smoke.py <jornada-verify binary>

It runs the binary as a process, as a third party would, over each case of
tests/Jornada.Verifier.Tests/vectors/verify-v1/packages.json that leaves the entries of its package as they are or only flips
bytes: the three golden packages intact with the published keys of the vectors, tramos intact without keys, and each package
with a byte of datos/marcajes.csv changed. For each one, `<binary> <package> --json [--jwks <file>]` must give the exit code
of the case and exactly the bytes of its report plus a line feed, but for "tool", which is the one of `<binary> --version`, with
nothing on standard error. It also checks the text report (the same exit code), the help (0) and a usage error (2). The
packages are checked against their SHA-256 first, so a smoke test never passes over other bytes.

Standard library only, Python 3.10 or later, on Windows, macOS and Linux (verifier-release.yml). It prints one line per check
and exits 0 when every check passes, 1 otherwise and 2 for usage.
"""
import hashlib
import io
import json
import pathlib
import re
import subprocess
import sys
import tempfile
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
VECTORS = ROOT / 'tests' / 'Jornada.Verifier.Tests' / 'vectors' / 'verify-v1'
VECTOR_TOOL = '"tool":"jornada-verify-vectors"'
VERSION = re.compile(r'jornada-verify (\d+\.\d+\.\d+) \(jornada-verify-report/v1\)\n')
TIMEOUT = 300


def run(binary, arguments):
    result = subprocess.run([binary, *arguments], capture_output=True, timeout=TIMEOUT, check=False)
    return result.returncode, result.stdout, result.stderr


def flipped(path, flips):
    """The package with the least significant bit of each byte of 'flip' changed, its entries in the order of the ZIP (packages.json)."""
    if not flips:
        return path.read_bytes()
    with zipfile.ZipFile(path) as archive:
        entries = [(info.filename, bytearray(archive.read(info))) for info in archive.infolist()]
    for name, position in flips:
        content = next(content for entry, content in entries if entry == name)
        content[position] ^= 1
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, 'w', zipfile.ZIP_DEFLATED) as archive:
        for name, content in entries:
            archive.writestr(name, bytes(content))
    return buffer.getvalue()


def main(arguments):
    if len(arguments) != 1:
        print('uso: python3 -I .github/scripts/verifier-smoke.py <binario de jornada-verify>', file=sys.stderr)
        return 2
    # An absolute path, so that Windows finds a relative one with '/' as well; a bare name stays a command of the PATH.
    binary = str(pathlib.Path(arguments[0]).resolve()) if pathlib.Path(arguments[0]).is_file() else arguments[0]
    vectors = json.loads((VECTORS / 'packages.json').read_text(encoding='utf-8'))
    failures = []

    def check(name, condition, detail=''):
        print(f"{'OK  ' if condition else 'FALLA'} {name}{'' if condition else ': ' + detail}")
        if not condition:
            failures.append(name)

    code, out, err = run(binary, ['--version'])
    version = VERSION.fullmatch(out.decode('utf-8', 'replace'))
    check('--version', code == 0 and version is not None and not err, f'código {code}, salida {out[:120]!r}')
    if version is None:
        return 1
    tool = f'"tool":"jornada-verify/{version.group(1)}"'
    code, out, err = run(binary, ['--ayuda'])
    check('--ayuda', code == 0 and out.startswith(b'Uso: jornada-verify') and not err, f'código {code}')
    code, out, err = run(binary, ['--opcion-que-no-existe'])
    check('error de uso', code == 2 and not out and err, f'código {code}')

    packages = {}
    for package in vectors['packages']:
        data = (VECTORS / package['path']).read_bytes()
        check(f"{package['path']} con su SHA-256", hashlib.sha256(data).hexdigest() == package['sha256'])
        packages[package['name']] = VECTORS / package['path']
    with tempfile.TemporaryDirectory() as folder:
        jwks = pathlib.Path(folder, 'jwks.json')
        jwks.write_text(vectors['jwks']['published'], encoding='utf-8')
        cases = [case for case in vectors['cases'] if not case['remove'] and not case['add'] and not case['replace']]
        for index, case in enumerate(cases):
            package = pathlib.Path(folder, f'caso-{index}.zip')
            package.write_bytes(flipped(packages[case['package']], case['flip']))
            keys = ['--jwks', str(jwks)] if case['jwks'] == 'published' else []
            report = case['expected']['report']
            expected = (report.replace(VECTOR_TOOL, tool) + '\n').encode('utf-8')
            code, out, err = run(binary, [str(package), '--json', *keys])
            check(
                f"{case['name']} (--json)",
                report.count(VECTOR_TOOL) == 1 and code == case['expected']['exitCode'] and out == expected and not err,
                f"código {code} (se espera {case['expected']['exitCode']}), reporte {'igual' if out == expected else 'distinto'}, stderr {err[:120]!r}",
            )
            code, out, err = run(binary, [str(package), *keys])
            check(f"{case['name']} (texto)", code == case['expected']['exitCode'] and out and not err, f'código {code}')
    print(f'{len(failures)} comprobación(es) fallaron.' if failures else 'OK: el binario da los reportes de los paquetes dorados.')
    return 1 if failures else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
