#!/usr/bin/env python3
"""
游戏文字抽取：找出代码里所有要翻译的英文，补进 Resources/FoundationPit/Lang/{zh-Hans,ru}.txt（英文 Tab 译文）。
  - Loc.T(...) 里的全部字符串字面量；Loc.F(...) 第一个参数（模板）里的字符串字面量；
  - 用变量传进 Loc 的几处：物品名（Sim/Catalog.cs 的 Name）、背包物品的 Name / Desc、帮助文字（Hud.cs 的 lines 数组）、
    角的名字（Sim/Hoist.cs 的 CornerName）、PSX 开关提示。
用法：python3 Tools/Loc/extract.py          补表（新的一条译文留空，排在文件末尾）
      python3 Tools/Loc/extract.py --check  有没翻译的就失败（列出来）
"""
import os, re, sys, glob

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
SCRIPTS = os.path.join(ROOT, 'Assets', 'FoundationPit', 'Scripts')
LANG = os.path.join(ROOT, 'Assets', 'FoundationPit', 'Resources', 'FoundationPit', 'Lang')
FILES = ['zh-Hans', 'ru']

STR = re.compile(r'"((?:[^"\\]|\\.)*)"')


def unescape(s):
    return s.encode('utf-8').decode('unicode_escape').encode('latin-1').decode('utf-8')


def call_args(src, start):
    """从 '(' 后面开始，返回到匹配的 ')' 为止的参数文本，以及第一个顶层逗号之前的部分。"""
    depth, i, in_str, first_end = 1, start, False, None
    while i < len(src):
        c = src[i]
        if in_str:
            if c == '\\':
                i += 2
                continue
            if c == '"':
                in_str = False
        elif c == '"':
            in_str = True
        elif c in '([{':
            depth += 1
        elif c in ')]}':
            depth -= 1
            if depth == 0:
                break
        elif c == ',' and depth == 1 and first_end is None:
            first_end = i
        i += 1
    return src[start:i], src[start:first_end if first_end is not None else i]


def collect():
    keys = []

    def add(s):
        s = unescape(s)
        if s and s not in keys:
            keys.append(s)

    for path in sorted(glob.glob(os.path.join(SCRIPTS, '**', '*.cs'), recursive=True)):
        src = open(path, encoding='utf-8').read()
        for m in re.finditer(r'\bLoc\.(T|F)\(', src):
            whole, first = call_args(src, m.end())
            for s in STR.findall(whole if m.group(1) == 'T' else first):
                add(s)
        name = os.path.basename(path)
        if name in ('Catalog.cs', 'Backpack.cs'):
            for m in re.finditer(r'\b(?:Name|Desc) = "((?:[^"\\]|\\.)*)"', src):
                add(m.group(1))
        if name == 'Hoist.cs':
            m = re.search(r'CornerName = \{([^}]*)\}', src)
            if m:
                for s in STR.findall(m.group(1)):
                    add(s)
        if name == 'Hud.cs':
            m = re.search(r'string\[\] lines =\s*\{(.*?)\};', src, re.S)
            if m:
                for s in STR.findall(m.group(1)):
                    add(s)
        if name == 'GameRoot.cs':
            m = re.search(r'Name => On \? "([^"]*)" : "([^"]*)"', src)
            if m:
                add(m.group(1)); add(m.group(2))
    return keys


def esc(s):
    return s.replace('\t', '\\t').replace('\n', '\\n')


def load(path):
    rows = {}
    if os.path.exists(path):
        for line in open(path, encoding='utf-8').read().split('\n'):
            if not line or line.startswith('#') or '\t' not in line:
                continue
            k, v = line.split('\t', 1)
            rows[k] = v
    return rows


def main():
    check = '--check' in sys.argv
    keys = collect()
    bad = 0
    for f in FILES:
        path = os.path.join(LANG, f + '.txt')
        rows = load(path)
        missing = [k for k in keys if not rows.get(esc(k))]
        if check:
            for k in missing:
                print(f'[{f}] missing: {k!r}')
            bad += len(missing)
            continue
        out = [f'# 游戏文字翻译：{f}。每行 英文模板<Tab>译文；{{0}} 按位置保留；\\n = 换行。由 Tools/Loc/extract.py 补表。']
        for k in keys:
            out.append(esc(k) + '\t' + rows.get(esc(k), ''))
        stale = [k for k in rows if k not in {esc(x) for x in keys}]
        if stale:
            out.append('# 代码里已经不用的（保留备查）')
            out += [f'#{k}\t{rows[k]}' for k in stale]
        open(path, 'w', encoding='utf-8').write('\n'.join(out) + '\n')
        print(f'{f}: {len(keys)} keys, {len(missing)} untranslated')
    if check:
        print('LOC CHECK ' + ('PASSED' if bad == 0 else f'FAILED ({bad} missing)'))
        return 1 if bad else 0
    return 0


if __name__ == '__main__':
    sys.exit(main())
