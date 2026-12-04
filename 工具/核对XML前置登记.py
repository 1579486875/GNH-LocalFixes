# -*- coding: utf-8 -*-
"""
核对XML前置登记.py —— 查「每个 XML 补丁文件对应的开关，有没有登记前置模组」。

────────────────────────────────────────────────────────────────────────
为什么需要它（2026-12-04 立的检查）：

  `XmlPatchGate` 在 `Complete()` 阶段会放过「目标不在场」的那些失败，
  免得目标模组没装时刷一串红字。2026-12-04 之后，这个「放过」的判据收紧了 ——

      只有 `FixToggles.requiresModById` 里**登记过**前置模组、
      且那个模组**确实没启用**时，才静默兜底。

  证明不了的一律让 `Complete()` 照常报 ERROR。这是故意的（宁可多一条红字，
  也不让 xpath 写错这类真缺陷被埋掉），但代价是：

      **没登记前置的 XML 文件，在目标模组没装时会重新刷红字。**

  所以每加一个 XML 补丁文件，就必须同步在 `requiresModById` 里登记它的前置。
  这个脚本就是查漏的那道闸。

  ⚠ 有一种情况**可以不登记**：补丁本身自带 `<success>Always</success>`
    或包在 `PatchOperationConditional` / `PatchOperationSequence` 里 ——
    那样失败根本不会冒到 `Complete()`。脚本会把这类单独列出来，不报警。

用法（在仓库根目录跑）：
    python 工具/核对XML前置登记.py
    python 工具/核对XML前置登记.py --strict     # 连「有守卫所以不用登记」的也报警

退出码：0 = 全部有交代 / 1 = 有文件既没登记前置、又没有守卫
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
PATCH_DIR = os.path.join(REPO, 'Patches')
FIXTOGGLES = os.path.join(REPO, '源码', 'FixToggles.cs')

# 这些操作自己不产生「failed」—— 失败会被外层容器吞掉，不需要前置登记来兜底
GUARDED_PARENTS = ('PatchOperationSequence', 'PatchOperationConditional')


def entries(text):
    """[(id, 位置)] —— 扫出所有 new Entry("xxx", ...)。"""
    out = []
    for m in re.finditer(r'new\s+Entry\(\s*"([^"]+)"', text):
        out.append((m.group(1), m.start()))
    return out


def requires_map(text):
    """从 requiresModById 的字面量里提取 {开关id: 前置模组id}。"""
    m = re.search(r'requiresModById\s*=\s*new\s+Dictionary<string,\s*string>\([^)]*\)\s*\{',
                  text)
    if not m:
        # 再试一次：跨行的初始化
        m = re.search(r'requiresModById\s*=[\s\S]{0,200}?\{', text)
    if not m:
        return {}
    start = m.end()
    depth = 1
    i = start
    while i < len(text) and depth > 0:
        if text[i] == '{':
            depth += 1
        elif text[i] == '}':
            depth -= 1
        i += 1
    block = text[start:i - 1]
    # 去掉注释，避免把注释里的示例当成真登记
    block = re.sub(r'//[^\n]*', '', block)
    return {k: v for k, v in re.findall(r'"([^"]+)"\s*,\s*"([^"]+)"', block)}


def has_guard(xml_path):
    """这个补丁文件里的定位型操作是否都被守卫包着（那样失败不会冒到 Complete）。"""
    with open(xml_path, 'rb') as f:
        raw = f.read().decode('utf-8-sig', errors='ignore')
    has_always = '<success>Always</success>' in raw
    has_container = any(('<Operation Class="%s"' % g) in raw for g in GUARDED_PARENTS)
    return has_always, has_container


def main(argv):
    strict = '--strict' in argv

    if not os.path.isdir(PATCH_DIR):
        print('找不到 Patches 目录: ' + PATCH_DIR)
        return 2
    with open(FIXTOGGLES, 'rb') as f:
        text = f.read().decode('utf-8-sig', errors='ignore')

    ent = entries(text)
    req = requires_map(text)
    files = sorted(n for n in os.listdir(PATCH_DIR) if n.lower().endswith('.xml'))

    print('=' * 78)
    print('XML 前置登记核对 · %d 个补丁文件 · %d 个开关 · %d 条前置登记'
          % (len(files), len(ent), len(req)))
    print('=' * 78)

    problems = []
    for fn in files:
        pos = text.find('"' + fn + '"')
        if pos < 0:
            problems.append((fn, 'FixToggles.cs 里没提到这个文件名', 'no-entry'))
            print('  ❌ {:<52} 没在 FixToggles 里登记'.format(fn))
            continue
        # 找这个文件名之前最近的 new Entry("id"
        cand = [e for e in ent if e[1] < pos]
        if not cand:
            problems.append((fn, '找不到对应的 Entry', 'no-entry'))
            print('  ❌ {:<52} 找不到对应的 Entry'.format(fn))
            continue
        toggle_id = cand[-1][0]

        if toggle_id in req:
            print('  ✅ {:<52} {} → {}'.format(fn, toggle_id, req[toggle_id]))
            continue

        has_always, has_container = has_guard(os.path.join(PATCH_DIR, fn))
        if has_always or has_container:
            tag = []
            if has_always:
                tag.append('success=Always')
            if has_container:
                tag.append('容器守卫')
            note = '有守卫（%s），失败不冒到 Complete' % '/'.join(tag)
            if strict:
                problems.append((fn, '没登记前置（但有守卫）', 'guarded'))
                print('  ⚠ {:<52} {}  没登记前置，但{}'.format(fn, toggle_id, note))
            else:
                print('  ➖ {:<52} {}  没登记前置，但{}'.format(fn, toggle_id, note))
            continue

        problems.append((fn, '没登记前置，也没有守卫', 'bare'))
        print('  ❌ {:<52} {}  既没登记前置、也没有 Always/容器守卫'.format(fn, toggle_id))

    print('-' * 78)
    hard = [p for p in problems if p[2] in ('bare', 'no-entry')]
    if hard:
        print('需要处理 %d 条（目标模组缺失时会刷红字）：' % len(hard))
        for fn, why, kind in hard:
            print('   %s  —— %s' % (fn, why))
        return 1
    print('全部有交代。')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv))
