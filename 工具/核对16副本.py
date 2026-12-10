# -*- coding: utf-8 -*-
"""1.6 副本完整性核对（常驻工具）

把第 17~18 轮总结的五条判据固化进来，避免重复踩坑。

用法：
    python 工具\\核对16副本.py              # 只报告
    python 工具\\核对16副本.py --verbose    # 打印每个模组

五条判据（每条都是从误报里学来的）：
  ① dll 按「相对路径」汇总，不按文件名
     —— 多版本模组的同名 dll 会互相覆盖（WorkTab 有 1.5/1.6/1.7 三份同名 dll）
  ② 同路径 dll 比较「代码字符串集」，不比较 SHA
     —— `<Deterministic>` 让重编译前后大小完全相同，只有 MVID 与 SHA 会变
  ③ 只扫 `Assemblies\\` 目录，不扫模组全目录
     —— 否则会把 `引用\\` 里的编译引用（Assembly-CSharp.dll）当成要部署的
  ④ 过滤 `<Version>+<commit hash>` 形式的 SourceLink 标记
     —— 它是构建元数据，不是代码
  ⑤ 「引用不同版本的 Assembly-CSharp」单独归类，不算代码差异
     —— Assembly-CSharp 是 Unity 主程序集，运行时按名解析（弱引用）
"""
import argparse
import os
import re
import hashlib
import xml.etree.ElementTree as ET


def _lp(p):
    ap = os.path.abspath(p)
    return ap if ap.startswith('\\\\?\\') else '\\\\?\\' + ap


# 路径推导（不硬编码绝对路径，符合 tool-health.py 的白名单规则）
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
MODFIX = os.path.dirname(REPO)
TAML = os.path.dirname(MODFIX)

GAME = r'D:\steam\steamapps\common\RimWorld'
GAME16 = r'D:\RimWorld-1.6'
DEP16 = os.path.join(GAME16, 'Mods')

REPOS = [
    ('GNH-LocalFixes', REPO),
    ('LocalBranches', os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods')),
    ('CoreZh', os.path.join(TAML, 'RimWorld-CoreZh-GNH')),
    ('NMM-CN', os.path.join(TAML, 'NudityMattersMoreOpinions-CN')),
    ('RJW寄生虫', os.path.join(TAML, 'RJW寄生虫-中文补全')),
    ('米莉拉', os.path.join(TAML, '米莉拉关键物品制作补丁-MiliraKeyComponentPatch')),
    ('MihoChildren', os.path.join(TAML, 'MihoChildrenTextureFix')),
    ('床铺', os.path.join(TAML, '床铺增益建筑通用兼容-Universal Bed Facility Compatibility')),
]

# 噪声过滤（判据 ③④⑤）
NOISE_SUBSTR = ('obj' + chr(92), 'bin' + chr(92), '/obj/', '/bin/',
                '.pdb', 'SourceLink')
COMMIT_RE = re.compile(r'^\.[\d.]+\+[0-9a-f]{20,}$')
ASSEMBLY_REF_RE = re.compile(r'Assembly-CSharp, Version=')


def read_about(mod):
    a = os.path.join(mod, 'About', 'About.xml')
    if not os.path.isfile(_lp(a)):
        return None
    try:
        r = ET.fromstring(open(_lp(a), 'rb').read().decode('utf-8-sig'))
        return {
            'pkg': (r.findtext('packageId') or '').strip(),
            'ver': (r.findtext('modVersion') or r.findtext('Version') or '').strip(),
            'sv': sorted((x.text or '').strip() for x in r.findall('supportedVersions/li')),
            'name': (r.findtext('name') or '').strip(),
        }
    except Exception:
        return None


def find_mods(base):
    if os.path.isfile(_lp(os.path.join(base, 'About', 'About.xml'))):
        return [base]
    out = []
    if not os.path.isdir(_lp(base)):
        return out
    for d in sorted(os.listdir(_lp(base))):
        p = os.path.join(base, d)
        if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
            out.append(p)
    return out


def classify_strings(raw):
    """→ (代码字符串集, 引用版本集)

    判据 ②④⑤：分离出「真正的代码字符串」与「程序集引用版本」
    """
    code = set()
    refs = set()
    for m in re.finditer(rb'[\x20-\x7e]{6,}', raw):
        s = m.group(0).decode('ascii', 'ignore')
        # 判据 ③：编译路径噪声
        if any(n in s for n in NOISE_SUBSTR):
            continue
        # 判据 ④：SourceLink commit 标记
        if COMMIT_RE.match(s):
            continue
        # 判据 ⑤：程序集引用（弱引用，不算代码差异）
        if ASSEMBLY_REF_RE.search(s):
            refs.add(s)
            continue
        if s.startswith(('System', 'Microsoft', 'InternalCall')):
            continue
        code.add(s)
    return frozenset(code), frozenset(refs)


def dlls_of(mod):
    """判据 ①③：按相对路径汇总，只扫 Assemblies

    → {相对路径: (SHA前10, 代码串集, 引用版本集)}
    """
    out = {}
    for dp, dn, fn in os.walk(_lp(mod)):
        dn[:] = [d for d in dn if d not in ('obj', 'bin', '.git', '_backup', '备份',
                                            'Source', '源码', '引用', 'refs')]
        if os.path.basename(dp).lower() != 'assemblies':
            continue
        for f in fn:
            if not f.lower().endswith('.dll') or 'harmony' in f.lower():
                continue
            p = os.path.join(dp, f)
            try:
                raw = open(_lp(p), 'rb').read()
            except Exception:
                continue
            h = hashlib.sha256(raw).hexdigest()[:10]
            code, refs = classify_strings(raw)
            rel = os.path.relpath(p, _lp(mod)).replace(os.sep, '/')
            out[rel] = (h, code, refs)
    return out


def main():
    ap = argparse.ArgumentParser(description='1.6 副本完整性核对')
    ap.add_argument('--verbose', '-v', action='store_true', help='打印每个模组')
    args = ap.parse_args()

    # 建 1.6 索引
    idx16 = {}
    if os.path.isdir(_lp(DEP16)):
        for d in os.listdir(_lp(DEP16)):
            p = os.path.join(DEP16, d)
            a = read_about(p)
            if a and a['pkg']:
                idx16[a['pkg'].lower()] = p

    print('=' * 100)
    print('  1.6 副本完整性核对')
    print('=' * 100)
    print()
    print('  1.6 副本：%s（%d 个模组）' % (DEP16, len(idx16)))
    print()

    rows = []
    for lab, base in REPOS:
        for mod in find_mods(base):
            a = read_about(mod)
            if not a or not a['pkg']:
                continue
            pkg = a['pkg'].lower()
            d16 = idx16.get(pkg)
            if not d16:
                rows.append((lab, a, '不在 1.6', '', None))
                continue
            b = read_about(d16)
            issues = []
            notes = []

            if b['ver'] != a['ver']:
                issues.append('ver %s≠%s' % (a['ver'], b['ver']))
            if b['sv'] != a['sv']:
                notes.append('sv 不同')

            da, db = dlls_of(mod), dlls_of(d16)
            only_a = sorted(set(da) - set(db))
            only_b = sorted(set(db) - set(da))
            if only_a:
                issues.append('1.6 缺 %s' % only_a[:2])
            if only_b:
                notes.append('1.6 多 %s' % only_b[:2])

            # 判据 ①②⑤：同路径比代码串，引用差异单独记
            code_diff = []
            ref_diff = []
            for k in sorted(set(da) & set(db)):
                if da[k][1] != db[k][1]:
                    d = (da[k][1] - db[k][1]) | (db[k][1] - da[k][1])
                    if d:
                        code_diff.append('%s(%d 处)' % (k.split('/')[-1], len(d)))
                if da[k][2] != db[k][2]:
                    ref_diff.append(k.split('/')[-1])
            if code_diff:
                issues.append('**代码不同** %s' % code_diff[:2])
            if ref_diff:
                notes.append('引用版本不同 %s' % ref_diff[:2])

            rows.append((lab, a, 'ok' if not issues else '; '.join(issues),
                         '; '.join(notes), os.path.basename(d16)))

    ok = [r for r in rows if r[2] == 'ok']
    n16 = [r for r in rows if r[2] == '不在 1.6']
    bad = [r for r in rows if r[2] not in ('ok', '不在 1.6')]

    print('  仓库里 %d 个带 packageId 的模组' % len(rows))
    print('    ✅ 齐且代码一致      %d' % len(ok))
    print('    · 不在 1.6 副本      %d' % len(n16))
    print('    ⚠ 有代码差异          %d' % len(bad))
    print()

    if n16:
        print('  ── 不在 1.6 副本 ──')
        for lab, a, _, _, _ in n16:
            only17 = (a['sv'] == ['1.7'])
            print('     %-44s 支持 %-16s %s' % (
                a['name'][:44], ','.join(a['sv']) or '(无)',
                '只 1.7 → 正常' if only17 else '环境差异（可选装）'))
        print()

    if bad:
        print('  ── 有代码差异 ──')
        for lab, a, issue, note, d16 in bad:
            print('     %-44s' % a['name'][:44])
            print('        pkg   %s' % a['pkg'])
            print('        问题  %s' % issue)
            if note:
                print('        附注  %s' % note)
            print('        1.6   %s' % d16)
        print()
    else:
        print('  ✅ 除「不在 1.6 副本」之外，没有任何代码差异')

    if args.verbose:
        print()
        print('  ── 全部模组 ──')
        for lab, a, issue, note, d16 in rows:
            mark = '✅' if issue == 'ok' else ('·' if issue == '不在 1.6' else '⚠')
            print('     %s %-44s %s' % (mark, a['name'][:44], issue[:40]))

    print()
    print('=' * 100)
    return 1 if bad else 0


if __name__ == '__main__':
    raise SystemExit(main())
