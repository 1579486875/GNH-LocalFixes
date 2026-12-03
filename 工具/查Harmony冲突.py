#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
Harmony 冲突审查：找「别人也在 patch 同一方法」的模组

## 为什么需要

我们有 12 个「引擎方法」被打了 Harmony 补丁。其中几个是**热门 patch 点**：

| 方法 | 为什么热门 |
|---|---|
| `Thing.DynamicDrawPhase` | 逐帧绘制，**性能模组 / 渲染模组必抢** |
| `ListerThings.Add` | 所有注册物品的入口，**优化模组必抢** |
| `Graphic_Collection.Init` / `Graphic_Appearances.Init` | 贴图加载，**贴图模组会抢** |
| `PatchOperation.Apply` | XML 补丁引擎，**XML 工具会抢** |

**同一个方法上有多个 transpiler 时，Harmony 会按「加载顺序 + 优先级」串起来执行 ——
如果两个 transpiler 都假设「自己是唯一改这段 IL 的人」，结果就是错位（甚至崩）。**

## 判据（字符串表快速筛）

**如果某个 dll 里出现了「目标方法名」这个字符串，它就有可能 patch 那个方法**
（Harmony 的 `[HarmonyPatch(typeof(X), "方法名")]` 会把方法名存进 `#Strings` 堆）。

**这不是「确定冲突」，是「值得看的候选」** —— 之后可以逐个反编译确认。

## 用法

```bash
python 工具/查Harmony冲突.py
python 工具/查Harmony冲突.py --detail 20
```
"""

import os
import re
import struct
import sys

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "工具"))

# 复用「快速筛补丁安装.py」里的 #Strings 解析
try:
    from 快速筛补丁安装 import read_strings_heap  # type: ignore
except Exception:
    # 中文模块名 import 失败时，退回到「把源码读进来 exec」
    _p = os.path.join(ROOT, "工具", "快速筛补丁安装.py")
    _ns = {}
    exec(compile(open(_p, encoding="utf-8").read(), _p, "exec"), _ns)
    read_strings_heap = _ns["read_strings_heap"]


# 我们的 12 个目标方法（去重）
TARGETS = [
    "HasActiveModWithName",
    "Init",                   # Graphic_Appearances.Init / Graphic_Collection.Init
    "Add",                    # ListerThings.Add（名字太常见，要额外条件）
    "GetTypeInAnyAssembly",
    "GenerateLeaderTitle",
    "LoadModXML",
    "Patch",                  # PatchClassProcessor.Patch（太常见）
    "DynamicDrawPhase",
    "AdjustedRange",
    "Apply",                  # PatchOperation.Apply（太常见）
    "Complete",               # PatchOperation.Complete
]

# 这些名字太通用，单独出现不足以说明问题 —— 必须同时出现「所属类名」
GENERIC = {"Init", "Add", "Patch", "Apply", "Complete"}

# 通用名字的「配套类名」：dll 里同时出现才算候选
GENERIC_CLASS = {
    "Init": ["Graphic_Appearances", "Graphic_Collection"],
    "Add": ["ListerThings"],
    "Patch": ["PatchClassProcessor"],
    "Apply": ["PatchOperation"],
    "Complete": ["PatchOperation"],
}

SEARCH = [
    r"D:\steam\steamapps\common\RimWorld\Mods",
    r"D:\steam\steamapps\workshop\content\294100",
]

SKIP_DIRS = (".git", "备份", "_backup", "bin", "obj", "Source", "工具", "临时")
OUR_DIR = os.path.abspath(ROOT)


def main():
    detail = 0
    a = sys.argv[1:]
    for i, x in enumerate(a):
        if x == "--detail" and i + 1 < len(a):
            try:
                detail = int(a[i + 1])
            except ValueError:
                pass

    print("  我方目标方法: %d 个（其中 %d 个名字太通用，要配类名才算）"
          % (len(TARGETS), len(GENERIC)))
    print()
    print("  正在扫全部模组 dll 的 #Strings 堆（可能 3~6 分钟）...")

    hits = {}      # 方法名 -> [(模组名, dll 名)]
    scanned = 0
    for base in SEARCH:
        if not os.path.isdir(base):
            continue
        for mod in os.listdir(base):
            mp = os.path.join(base, mod)
            if not os.path.isdir(mp):
                continue
            if os.path.abspath(mp) == OUR_DIR:
                continue
            for root, dirs, files in os.walk(mp):
                if any(s in root for s in SKIP_DIRS):
                    continue
                for f in files:
                    if not f.endswith(".dll") or f.startswith("0Harmony"):
                        continue
                    p = os.path.join(root, f)
                    scanned += 1
                    try:
                        ss = read_strings_heap(p)
                    except Exception:
                        continue
                    if not ss:
                        continue
                    for m in TARGETS:
                        if m not in ss:
                            continue
                        if m in GENERIC:
                            cls = GENERIC_CLASS.get(m, [])
                            if not any(c in ss for c in cls):
                                continue
                        hits.setdefault(m, []).append((mod, f))

    print("  扫了 %d 个 dll" % scanned)
    print()
    print("=" * 84)
    print("  ⚠ 候选：别人的 dll 里出现了「我们 patch 的方法名」")
    print("=" * 84)
    total = 0
    for m in TARGETS:
        lst = hits.get(m, [])
        if not lst:
            continue
        total += len(lst)
        print()
        print("  【%s】%d 个 dll" % (m, len(lst)))
        show = lst if detail == 0 else lst[:detail]
        for mod, f in sorted(show)[:detail if detail else 12]:
            print("     %-40s %s" % (mod[:38], f[:34]))

    print()
    print("  合计候选: %d 个 dll / %d 个方法名" % (total, len([m for m in TARGETS if hits.get(m)])))
    print()
    print("  ⚠ 说明：这是「字符串表快速筛」，不是「确定冲突」。")
    print("     字符串里出现方法名，可能是：patch 该方法 / 只是引用 / 定义了自己的同名方法。")
    print("     要确定必须反编译那个 dll 看 [HarmonyPatch] 标注。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
