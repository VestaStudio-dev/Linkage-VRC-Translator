"""Writes the first version of the release notes: how to install it, what CHANGELOG.md says, and the checksums.

notes.py <version> <signed: true or false> <folder with the files>
"""
import hashlib
import pathlib
import re
import sys

CHANGES = 'https://github.com/VestaStudio-dev/Linkage-VRC-Translator/blob/main/CHANGELOG.md'
POLICY = 'https://github.com/VestaStudio-dev/Linkage-VRC-Translator#code-signing-policy'
INSTALL = ('**Download `Linkage-VRC-Translator-Setup.exe`** and open it. Already have an earlier version? Just run the new file, or click '
           '**Update** in the program: your settings, keys and models stay. Windows 10 or 11, 64-bit, no administrator rights needed. '
           'The zip file is the same program without the setup.')
UNSIGNED = ('If Windows says "Windows protected your PC", click **More info**, then **Run anyway**: the file is not digitally signed yet.')


def changes(text, version):
    found = re.search(rf'^## {re.escape(version)} [^\n]*\n(.*?)(?=^## |\Z)', text.replace('\r\n', '\n'), re.S | re.M)
    if not found or not found.group(1).strip():
        sys.exit(f'CHANGELOG.md says nothing about {version}.')
    return found.group(1).strip()


def main(version, signed, folder):
    parts = [INSTALL] + ([] if signed == 'true' else [UNSIGNED])
    parts += ['## What is new', changes(pathlib.Path('CHANGELOG.md').read_text('utf-8'), version), f'[Everything that changed]({CHANGES}) ・ [Code signing policy]({POLICY})']
    sums = [f'{hashlib.sha256(file.read_bytes()).hexdigest()}  {file.name}'
            for file in sorted(pathlib.Path(folder).iterdir()) if file.suffix in ('.exe', '.zip')]
    print('\n\n'.join(parts) + '\n\n```\n' + '\n'.join(sums) + '\n```')


main(*sys.argv[1:])
