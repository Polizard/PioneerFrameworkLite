"""Audit hardcoded CJK strings in C# source and XML Defs to track i18n progress."""
from collections import defaultdict
from pathlib import Path
import re
import subprocess
import sys

CJK_RE = re.compile(r'[\u4e00-\u9fff]')
STR_RE = re.compile(r'(?:"(?:\\.|[^"\\])*"|@"(?:""|[^"])*")')
BACKEND_PREFIXES = (
    'Source/PioneerFramework/PhysicsEngine/',
    'Source/PioneerFramework/Gameplay/Combat/',
    'Source/PioneerFramework/Gameplay/Launch/',
    'Source/PioneerFramework/Gameplay/Landing/',
    'Source/PioneerFramework/Gameplay/GroundAssembly/',
    'Source/PioneerFramework/World/Celestial/Adapters/Physics/',
)


def main():
    root = Path(__file__).resolve().parents[1]
    files = subprocess.check_output(
        ['git', '-c', 'core.quotePath=false', 'ls-files'],
        cwd=root,
        text=True,
        encoding='utf-8',
    ).splitlines()

    by_area = defaultdict(lambda: [0, 0])
    total_files = 0
    total_strings = 0
    for rel in files:
        if not rel.startswith('Source/PioneerFramework/') or not rel.endswith('.cs') or 'ThirdParty/' in rel:
            continue
        text = (root / rel).read_text(encoding='utf-8', errors='replace')
        stripped = re.sub(r'/\*.*?\*/', '', text, flags=re.S)
        stripped = re.sub(r'//[^\n]*', '', stripped)
        hits = [m.group(0) for m in STR_RE.finditer(stripped) if CJK_RE.search(m.group(0))]
        if not hits:
            continue
        locked = rel.startswith(BACKEND_PREFIXES)
        area = rel.split('/')[2] + (' [LOCKED]' if locked else ' [UNLOCKED]')
        by_area[area][0] += 1
        by_area[area][1] += len(hits)
        total_files += 1
        total_strings += len(hits)

    print('=== Hardcoded CJK String Literals (Source/PioneerFramework/**/*.cs) ===')
    for area, (fc, sc) in sorted(by_area.items(), key=lambda x: -x[1][1]):
        print(f'  {area:32s} files={fc:3d}  strings={sc:4d}')
    print(f'  TOTAL: {total_files} files, {total_strings} string literals')
    return 0


if __name__ == '__main__':
    sys.exit(main())
