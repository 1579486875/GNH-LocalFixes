#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
查分支维护模组的 Patches 有没有「xpath 目标失配」

## 为什么要这个

**`PatchOperation` 的 xpath 找不到目标时，行为分两种**：

| 情况 | 行为 |
|---|---|
| 没写 `success="Always"` | **打 `Patch operation failed` 红字**（能被日志抓到） |
| 写了 `success="Always"` | **静默跳过**（日志里什么都没有） |

**第二种是「隐形失效」** —— 补丁看起来装着，实际什么都没改。

这个脚本**静态**判断「xpath 的目标在本机是否存在」：
- `PatchOperationAdd` / `Remove` / `Replace` / `Insert` 的 `xpath`
- `PatchOperationFindMod` / `Sequence` / `Conditional` 里的 `xpath`

## 判据

xpath 里最常见的失配形态是「引用某个 defName」：

```xml
<Operation Class="PatchOperationReplace">
  <xpath>Defs/ThingDef[defName="SomeThing"]/statBases/Beauty</xpath>
  ...
```

**如果 `SomeThing` 不在任何 `Defs/*.xml` 里，这条就永远不生效。**

所以本脚本做两件事：
1. **抽出所有 xpath 里 `[defName="X"]` / `[@Name="X"]` 的 X**
2. **检查 X 是否在本机的 defName 全集里**

## 用法

```bash
python 工具/查分支补丁目标.py
python 工具/查分支补丁目标.py --detail 40
```
"""

import os
import re
import sys
import io
import xml.etree.ElementTree as ET

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WORKSPACE = os.path.dirname(os.path.dirname(ROOT))
MODS_DIR = os.path.join(WORKSPACE, "GNH-RimWorld-LocalBranches", "mods")

DEF_SOURCES = [
    r"D:\steam\steamapps\common\RimWorld\Data",
    r"D:\steam\steamapps\common\RimWorld\Mods",
    r"D:\steam\steamapps\workshop\content\294100",
    MODS_DIR,
]

SKIP_DIRS = (".git", "备份", "_backup", "bin", "obj", "Source", "临时")

# xpath 里引用名字的两种写法
RE_DEFNAME = re.compile(r'defName\s*=\s*"([^"]+)"')
RE_ATTR_NAME = re.compile(r'@Name\s*=\s*"([^"]+)"')


def iter_xml(base):
    for root, dirs, files in os.walk(base):
        if any(s in root for s in SKIP_DIRS):
            continue
        for f in files:
            if f.endswith(".xml"):
                yield os.path.join(root, f)


def collect_names():
    """扫全库，收集所有「定义过的名字」（defName + Name 属性）。"""
    names = set()
    for base in DEF_SOURCES:
        if not os.path.isdir(base):
            continue
        for p in iter_xml(base):
            # 跳过 Patches 目录（那里的 defName= 是 xpath 里的引用，不是定义）
            if os.sep + "Patches" + os.sep in p:
                continue
            try:
                t = io.open(p, encoding="utf-8-sig", errors="ignore").read()
            except Exception:
                continue
            names.update(re.findall(r"<defName>\s*([^<\s]+)\s*</defName>", t))
            names.update(re.findall(r'\bName="([^"]+)"', t))
    return names


def collect_xpaths(base):
    """扫一个模组的 Patches，抽出所有 xpath 与它引用的名字。"""
    out = []   # (文件, 操作的 Class, xpath 原文, 引用的名字列表)
    for p in iter_xml(base):
        if os.sep + "Patches" + os.sep not in p:
            continue
        try:
            t = io.open(p, encoding="utf-8-sig", errors="ignore").read()
        except Exception:
            continue
        # 粗粒度扫：找 <Operation Class="X"> ... <xpath>...</xpath>
        for m in re.finditer(
            r'<Operation\s+Class\s*=\s*"([^"]+)"(.*?)</Operation>', t, re.S
        ):
            klass = m.group(1).split(".")[-1]
            body = m.group(2)
            # ⚠ 必须排除 PatchOperationFindMod（第 82 次判据错误）：
            #   FindMod 的 <xpath> 不是「要改的目标」，而是「判断某个模组在不在」的**守卫**。
            #   找不到时它走 <nomatch>，那是**设计如此**，不是失配。
            #   实测把 FindMod 算进去会误报 6 条（fxz.moelotlzombie.update 的
            #   CC_CompressedChicken / HX_pool_A / HX_pool_B 那些）。
            if klass in ("PatchOperationFindMod", "FindMod"):
                continue
            for xm in re.finditer(r"<xpath>\s*(.*?)\s*</xpath>", body, re.S):
                xp = xm.group(1).strip()
                refs = RE_DEFNAME.findall(xp) + RE_ATTR_NAME.findall(xp)
                out.append((os.path.relpath(p, base), klass, xp, refs))
    return out


def main():
    detail = 0
    a = sys.argv[1:]
    for i, x in enumerate(a):
        if x == "--detail" and i + 1 < len(a):
            try:
                detail = int(a[i + 1])
            except ValueError:
                pass

    print("正在收集本机所有 defName / Name ...")
    names = collect_names()
    print("收集到 %d 个名字\n" % len(names))

    total_xp = 0
    total_bad = 0
    bad_by_mod = {}

    for n in sorted(os.listdir(MODS_DIR)):
        p = os.path.join(MODS_DIR, n)
        if not os.path.isdir(p):
            continue
        xps = collect_xpaths(p)
        if not xps:
            continue
        bad = []
        for rel, klass, xp, refs in xps:
            total_xp += 1
            missing = [r for r in refs if r not in names]
            if missing:
                bad.append((rel, klass, xp, missing))
        if bad:
            total_bad += len(bad)
            bad_by_mod[n] = bad

    print("=" * 78)
    print("xpath 总数: %d" % total_xp)
    print("目标失配:   %d" % total_bad)
    print("=" * 78)

    for n, bad in bad_by_mod.items():
        print()
        print("  ⚠ %s（%d 条）" % (n, len(bad)))
        show = bad if detail == 0 else bad[:detail]
        for rel, klass, xp, missing in show:
            one = missing[0]
            extra = (" 等 %d 个" % len(missing)) if len(missing) > 1 else ""
            print("     %-28s %-22s  缺 %s%s" % (os.path.basename(rel)[:26], klass[:20], one, extra))
            if len(xp) < 110:
                print("        xpath: %s" % xp)

    if not bad_by_mod:
        print()
        print("  ✅ 所有 xpath 的目标都能在本机找到")

    print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
