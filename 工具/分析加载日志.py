# -*- coding: utf-8 -*-
"""
分析加载日志.py —— 把 RimWorld 的 Player.log 变成一份能直接下判断的报告。

────────────────────────────────────────────────────────────────────────
为什么需要它（模板 §7 的要求）：

  「判据：与动手前取的基线比对，不能有新增的错误。
    新增怎么判：别拿两份日志肉眼比字数。把错误行归一化成模式
    （去掉时间戳、GUID、行号、坐标、数量），再比『模式集合』——
    基线里已有的模式不算新增，只在这次出现的才算。要给出可核对的清单。」

  手写这个比对每次都要重新想一遍正则，容易出错。固化下来。

────────────────────────────────────────────────────────────────────────
它还解决三个具体问题：

  ① **ERROR 归属**：一条 ERROR 的堆栈里会出现好几个模组名，
     直接 grep 模组名会把归属搞错。本脚本按「ERROR 行 + 紧随其后的
     Source file / [模组名 - Start of stack trace]」来判定归属。
  ② **模式归一化**：模组会经常更新，日志里的数字（坐标、数量、GUID）
     每次都不同。归一化后才能比较「模式」而不是「文本」。
  ③ **GNH 专项**：单独把本模组的所有日志挑出来，并区分 INFO / WARN / ERROR。

用法：
    python 工具/分析加载日志.py                         # 只看当前日志
    python 工具/分析加载日志.py --baseline <旧日志>       # 与基线比对模式集合
    python 工具/分析加载日志.py --gnh                   # 只输出 GNH 相关
退出码：0 = 无 ERROR / 1 = 有 ERROR（需人工判断是否新增）
"""
import os
import re
import sys

UD = os.path.join(os.environ.get('USERPROFILE', ''), 'AppData', 'LocalLow',
                  'Ludeon Studios', 'RimWorld by Ludeon Studios')
DEFAULT_LOG = os.path.join(UD, 'Logs', 'Player.log')

TS_RE = re.compile(r'^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d+\s+')
LEVEL_RE = re.compile(r'^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d+\s+(INFO|WARN|ERROR)\s')

# 归一化：把每次都会变的东西抹掉，只留「模式」
NORM = [
    (re.compile(r'^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d+\s+'), ''),
    (re.compile(r'\[0x[0-9A-Fa-f]+\]'), '[IL]'),
    (re.compile(r'\b\d{4,}\b'), 'N'),                 # 长数字（坐标、数量、ID）
    (re.compile(r'\((-?\d+),\s*(-?\d+)(?:,\s*(-?\d+))?\)'), '(X,Y)'),   # 坐标
    (re.compile(r'\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b', re.I), 'GUID'),
    (re.compile(r'\bv?\d+\.\d+\.\d+(\.\d+)?\b'), 'VER'),
    (re.compile(r'\s+'), ' '),
]


def norm(line):
    s = line
    for pat, rep in NORM:
        s = pat.sub(rep, s)
    return s.strip()


def read_log(path):
    share = None
    try:
        import io
        f = open(path, 'rb')
        raw = f.read()
        f.close()
    except Exception as e:
        print('读取失败: %s' % e)
        return []
    text = raw.decode('utf-8', errors='replace')
    return text.splitlines()


def classify(lines):
    """返回 (errors, warns, infos)。errors 里每项是 (行号, 原文, 归属)。"""
    errors, warns, infos = [], [], []
    for i, ln in enumerate(lines):
        m = LEVEL_RE.match(ln)
        if not m:
            continue
        lvl = m.group(1)
        if lvl == 'ERROR':
            # 归属：往后 8 行里找 [模组名 - Start of stack trace] 或 Source file
            owner = '(未标注)'
            for j in range(i, min(len(lines), i + 9)):
                mm = re.search(r'\[(.+?) - Start of stack trace\]', lines[j])
                if mm:
                    owner = mm.group(1)
                    break
                ms = re.search(r'Source file:\s*(.+)$', lines[j])
                if ms:
                    p = ms.group(1).strip().strip('"')
                    parts = re.split(r'[\\/]', p)
                    # 取 workshop\content\294100\<id> 或 Mods\<名字>
                    if '294100' in parts:
                        k = parts.index('294100')
                        owner = 'workshop:' + (parts[k + 1] if k + 1 < len(parts) else '?')
                    else:
                        owner = parts[-3] if len(parts) >= 3 else p
                    break
            errors.append((i + 1, ln, owner))
        elif lvl == 'WARN':
            warns.append((i + 1, ln))
        else:
            infos.append((i + 1, ln))
    return errors, warns, infos


def main(argv):
    path = DEFAULT_LOG
    baseline = None
    only_gnh = '--gnh' in argv

    if '--baseline' in argv:
        k = argv.index('--baseline')
        if k + 1 < len(argv):
            baseline = argv[k + 1]

    lines = read_log(path)
    if not lines:
        print('日志为空或读不到: ' + path)
        return 2

    errors, warns, infos = classify(lines)

    print('=' * 78)
    print('日志分析 · %s' % path)
    print('=' * 78)
    print('总行数 %d ／ INFO %d ／ WARN %d ／ ERROR %d' % (len(lines), len(infos), len(warns), len(errors)))

    # ---- GNH 专项 ----
    gnh = [(i + 1, ln) for i, ln in enumerate(lines) if 'GNH LocalFixes' in ln]
    gnh_err = [(n, l) for n, l in gnh if LEVEL_RE.match(l) and LEVEL_RE.match(l).group(1) == 'ERROR']
    gnh_warn = [(n, l) for n, l in gnh if LEVEL_RE.match(l) and LEVEL_RE.match(l).group(1) == 'WARN']
    print('\n【本模组 GNH LocalFixes】共 %d 条（ERROR %d ／ WARN %d ／ 其余 INFO）'
          % (len(gnh), len(gnh_err), len(gnh_warn)))
    for n, l in gnh_err:
        print('  ❌ L%d %s' % (n, l[:200]))

    if only_gnh:
        for n, l in gnh[:60]:
            print('  L%-6d %s' % (n, l[:200]))
        return 1 if gnh_err else 0

    # ---- ERROR 按归属 ----
    print('\n【ERROR 按归属】')
    by_owner = {}
    for n, l, o in errors:
        by_owner.setdefault(o, []).append((n, l))
    for o in sorted(by_owner, key=lambda x: -len(by_owner[x])):
        items = by_owner[o]
        mine = ' ← **本模组**' if 'GNH' in o else ''
        print('  %3d × %s%s' % (len(items), o, mine))
        for n, l in items[:2]:
            print('        L%-6d %s' % (n, TS_RE.sub('', l)[:150]))

    # ---- 与基线比模式 ----
    if baseline:
        base_lines = read_log(baseline)
        if base_lines:
            b_err, _, _ = classify(base_lines)
            base_pat = set(norm(l) for _, l, _ in b_err)
            now_pat = set(norm(l) for _, l, _ in errors)
            new = now_pat - base_pat
            gone = base_pat - now_pat
            print('\n【与基线比模式】基线 ERROR 模式 %d 种 ／ 本次 %d 种' % (len(base_pat), len(now_pat)))
            if new:
                print('  ⚠ 新增 %d 种：' % len(new))
                for p in sorted(new):
                    print('     + %s' % p[:170])
            else:
                print('  ✅ 0 种新增')
            if gone:
                print('  （基线有、这次没有：%d 种）' % len(gone))
        else:
            print('\n⚠ 基线读不到: ' + baseline)

    # ---- 进度标记 ----
    print('\n【进度标记】')
    marks = ['Patch class installed', 'Map.FinalizeInit', 'RegenerateEverythingNow',
             'StartedNewGame', 'SpawnSetup', 'GeneratingMap', '断链修复',
             'Patch operation', 'Failed to find a node']
    for m in marks:
        c = sum(1 for ln in lines if m in ln)
        if c:
            print('  %-28s %d' % (m, c))

    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv))
