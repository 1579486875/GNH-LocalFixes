#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
兼容性审查：找「我们的 XML 补丁」与「别人的 XML 补丁」改同一个目标的地方

## 为什么需要

我们的 22 个 `Patches/*.xml` 一共 92 个 xpath、涉及 48 个 defName。
**如果某个模组也改同一个 defName 的同一处**，就可能出现：

| 情形 | 后果 |
|---|---|
| 两边都 `PatchOperationAdd` | 可能加两次（重复条目） |
| 一边 `Replace`、一边 `Remove` | 加载顺序决定谁赢，可能互相覆盖 |
| 我们删字段、别人加字段 | 别人加的会被我们删掉（或反之） |

**这些都是「上了工坊之后才会遇到的」** —— 用户的 1180 个模组里
有 1093 个是工坊模组，**任何一种组合都可能出现**。

## 判据

对每个「我们改过的 defName」，扫：
- `D:\steam\steamapps\common\RimWorld\Mods\**\Patches\*.xml`
- `D:\steam\steamapps\workshop\content\294100\**\Patches\*.xml`
- 以及各模组根下的 `Patches`（有的模组把 patch 放在版本目录里）

抽出「也引用了同一个 defName」的文件，按「操作类型」分类：
- **同类型**（都是 Add / 都是 Remove / 都是 Replace）→ **低风险**（幂等或互相覆盖但结果一致）
- **跨类型**（一边 Add 一边 Remove）→ **高风险**（结果取决于加载顺序）

## 用法

```bash
python 工具/查XML补丁冲突.py
python 工具/查XML补丁冲突.py --detail 30
```
"""

import os
import re
import sys
import io

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUR_PATCHES = os.path.join(ROOT, "Patches")

SEARCH = [
    r"D:\steam\steamapps\common\RimWorld\Mods",
    r"D:\steam\steamapps\workshop\content\294100",
]

SKIP_DIRS = (".git", "备份", "_backup", "bin", "obj", "Source", "临时", "工具")


def our_targets():
    """返回 {defName: [(文件, 操作类型)]}"""
    out = {}
    for f in sorted(os.listdir(OUR_PATCHES)):
        if not f.endswith(".xml"):
            continue
        t = io.open(os.path.join(OUR_PATCHES, f), encoding="utf-8-sig", errors="ignore").read()
        # 每个 Operation 块
        for m in re.finditer(r'<Operation\s+Class\s*=\s*"([^"]+)"(.*?)</Operation>', t, re.S):
            klass = m.group(1).split(".")[-1]
            # ⚠ 必须排除 FindMod：它的 <xpath> 是「判断模组在不在」的守卫，
            #   里面写的是模组名（Acolyte / Baron），不是 defName。
            if klass in ("PatchOperationFindMod", "FindMod"):
                continue
            body = m.group(2)
            xp_all = re.findall(r"<xpath>\s*(.*?)\s*</xpath>", body, re.S)
            for xp in xp_all:
                for d in re.findall(r'defName\s*=\s*"([^"]+)"', xp):
                    out.setdefault(d, []).append((f, klass))
    return out


def scan_others(targets):
    """扫全部模组，找引用同一 defName 的补丁。返回 {defName: [(模组名, 文件, 操作类型)]}"""
    hits = {}
    for base in SEARCH:
        if not os.path.isdir(base):
            continue
        for mod in os.listdir(base):
            mp = os.path.join(base, mod)
            if not os.path.isdir(mp):
                continue
            for root, dirs, files in os.walk(mp):
                if any(s in root for s in SKIP_DIRS):
                    continue
                # 只扫 Patches 目录下的 xml
                if os.path.basename(root) != "Patches":
                    continue
                for f in files:
                    if not f.endswith(".xml"):
                        continue
                    p = os.path.join(root, f)
                    # 先快速筛：文件里有没有我们关心的 defName
                    try:
                        t = io.open(p, encoding="utf-8-sig", errors="ignore").read()
                    except Exception:
                        continue
                    found = [d for d in targets if d in t]
                    if not found:
                        continue
                    for m in re.finditer(r'<Operation\s+Class\s*=\s*"([^"]+)"(.*?)</Operation>', t, re.S):
                        klass = m.group(1).split(".")[-1]
                        if klass in ("PatchOperationFindMod", "FindMod"):
                            continue
                        body = m.group(2)
                        for xp in re.findall(r"<xpath>\s*(.*?)\s*</xpath>", body, re.S):
                            for d in re.findall(r'defName\s*=\s*"([^"]+)"', xp):
                                if d in targets:
                                    hits.setdefault(d, []).append((mod, f, klass))
    return hits


def main():
    detail = 0
    a = sys.argv[1:]
    for i, x in enumerate(a):
        if x == "--detail" and i + 1 < len(a):
            try:
                detail = int(a[i + 1])
            except ValueError:
                pass

    ours = our_targets()
    print("  我们改了 %d 个 defName / %d 处 xpath"
          % (len(ours), sum(len(v) for v in ours.values())))
    print()
    print("  正在扫全部模组的 Patches（可能 1~3 分钟）...")
    others = scan_others(set(ours.keys()))
    print("  扫到 %d 个 defName 有「别人也在改」" % len(others))
    print()

    high, low = [], []
    for d, lst in others.items():
        our_kinds = set(k for _, k in ours.get(d, []))
        for mod, f, k in lst:
            # 跳过我们自己的仓库
            if "模组兼容修复补丁" in mod:
                continue
            if k in our_kinds:
                low.append((d, mod, f, k))
            else:
                high.append((d, mod, f, k, our_kinds))

    print("=" * 82)
    print("  ⚠ 跨类型（一边 Add 一边 Remove/Replace）—— 结果取决于加载顺序")
    print("=" * 82)
    if not high:
        print("     ✅ 没有")
    for d, mod, f, k, ok in sorted(high)[:detail if detail else 40]:
        print("     %-38s 我们=%-20s 别人=%-20s %s" % (d[:36], "/".join(sorted(ok))[:18], k[:18], mod[:26]))

    print()
    print("=" * 82)
    print("  · 同类型（风险低，但可能重复加）")
    print("=" * 82)
    if not low:
        print("     ✅ 没有")
    for d, mod, f, k in sorted(low)[:detail if detail else 30]:
        print("     %-38s %-20s %s" % (d[:36], k[:18], mod[:30]))

    print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
