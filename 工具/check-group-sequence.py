#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
检查组「之间」的顺序是否与 README 承诺的一致

## 为什么需要这个

`检查工具/check-group-order.py` 只检查「**组内**每个 Entry 的编号是否从小到大」，
**从来不检查「组与组之间的顺序」**。

2026-12-03 实测发现一个真 bug：
`GroupAdvanced`（只有 1 项 `deepProfilerQuiet`）**夹在 `GroupCrash` 的第 2 项和第 3 项之间** ——
界面会把「崩溃与卡死」切成两段：

```
【崩溃与卡死】
   graphicCollectionFallback
   graphicAppearancesFallback
【性能剖析（默认关闭）】      ← 组变了
   deepProfilerQuiet
【崩溃与卡死】                ← 又变回来！
   assemblyGetTypesFallback
   ...
```

而 README 第 211 行写着：
> 界面按**七类**分组，顺序固定：**诊断工具 → 性能剖析 → 崩溃与卡死 → 日志刷屏 →
> 兼容与判定 → 行为与设置 → XML 补丁**

**「顺序固定」是对用户的承诺** —— 所以源码必须与它一致。

## 判据

1. 从 `源码/FixToggles.cs` 的 `All` 数组里，按出现顺序抽出「组名序列」
2. 要求：**同一个组的所有项必须连续**（不能出现 A B A 这种「组被切开」）
3. 并且「组的首次出现顺序」必须等于 `EXPECTED` 里的顺序

## 用法

```bash
python 工具/check-group-sequence.py
```
"""

import io
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "源码", "FixToggles.cs")

# README 第 211 行承诺的顺序（常量名）
EXPECTED = [
    "GroupDiagnostics",    # 诊断工具
    "GroupAdvanced",       # 性能剖析
    "GroupCrash",          # 崩溃与卡死
    "GroupSpam",           # 日志刷屏
    "GroupCompat",         # 兼容与判定
    "GroupBehaviour",      # 行为与设置
    "GroupXmlPatches",     # XML 补丁
]

# 常量名 → README 里的中文组名（报错时更易读）
CN = {
    "GroupDiagnostics": "诊断工具",
    "GroupAdvanced": "性能剖析",
    "GroupCrash": "崩溃与卡死",
    "GroupSpam": "日志刷屏",
    "GroupCompat": "兼容与判定",
    "GroupBehaviour": "行为与设置",
    "GroupXmlPatches": "XML 补丁",
}


def main():
    if not os.path.isfile(SRC):
        print("  ❌ 找不到 %s" % SRC)
        return 1

    s = io.open(SRC, encoding="utf-8-sig", errors="ignore").read()

    # 只扫 All 数组那一段（从 `internal static readonly Entry[] All` 到文件末尾）
    i = s.find("internal static readonly Entry[] All")
    if i < 0:
        i = s.find("Entry[] All")
    seg = s[i:] if i > 0 else s

    seq = []
    for m in re.finditer(r'new\s+Entry\s*\(\s*"[^"]+"\s*,\s*(Group\w+)', seg):
        seq.append(m.group(1))

    print("  All 数组里共 %d 项 / %d 次组切换" % (len(seq), sum(1 for a, b in zip(seq, seq[1:]) if a != b) + 1))
    print()

    problems = []

    # ① 同组必须连续
    seen_done = set()
    prev = None
    for n, g in enumerate(seq, 1):
        if g != prev:
            if g in seen_done:
                problems.append("第 %d 项：组 %s（%s）被切开 —— 它在前面出现过，中间插了别的组"
                                % (n, CN.get(g, g), g))
            if prev:
                seen_done.add(prev)
            prev = g

    # ② 组的首次出现顺序必须等于 EXPECTED
    first_order = []
    for g in seq:
        if g not in first_order:
            first_order.append(g)
    if first_order != EXPECTED:
        problems.append("组的顺序是 %s" % " → ".join(CN.get(g, g) for g in first_order))
        problems.append("但 README 承诺的是 %s" % " → ".join(CN.get(g, g) for g in EXPECTED))

    # ③ 有没有 EXPECTED 里没列的组
    for g in first_order:
        if g not in EXPECTED:
            problems.append("组 %s（%s）不在 README 的七类里" % (CN.get(g, g), g))
    # ④ 有没有 EXPECTED 里列了但实际没出现的组
    for g in EXPECTED:
        if g not in first_order:
            problems.append("README 列的组 %s（%s）在 All 数组里一次都没出现" % (CN.get(g, g), g))

    print("  === 实际顺序（只列组切换处）===")
    prev = None
    for n, g in enumerate(seq, 1):
        if g != prev:
            print("     %2d. %s（%s）" % (n, CN.get(g, g), g))
        prev = g
    print()

    if problems:
        print("  ❌ 有问题 %d 条：" % len(problems))
        for p in problems:
            print("     - %s" % p)
        return 1

    print("  ✅ 组间顺序与 README 一致，且同组连续")
    return 0


if __name__ == "__main__":
    sys.exit(main())
