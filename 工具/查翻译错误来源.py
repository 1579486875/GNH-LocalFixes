#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
定位「翻译数据错误」的来源（静态分析版）

## 背景

游戏每局加载完会打一条：
```
WARN [Verse] Translation data for language Simplified Chinese has 6750 errors.
```

**6750 这个数字从第十一轮起就一直存在**，但**从来没查过它的来源**。
之前记的是「要定位需要游戏内 → 开发者模式 → 生成翻译报告」——
**但那要做交互式操作**。这个脚本用**静态分析**先缩小范围。

## RimWorld 的「翻译错误」有三种常见来源

| # | 来源 | 静态能查吗 | 判据 |
|---|---|:--:|---|
| **1** | **同一个 `LanguageData` 里出现重复的键** | ✅ 能 | 同一文件内 `<Key>` 出现两次以上 |
| **2** | **`DefInjected` 里的 defName 在本机找不到** | ✅ 能 | `<SomeDefName.label>` 里的 `SomeDefName` 不在任何 `Defs/*.xml` 里 |
| **3** | **键名不合法**（空、含非法字符、层级不对） | ✅ 能 | 键名匹配 `^[A-Za-z0-9_.]+$` |

## 用法

```bash
python 工具/查翻译错误来源.py                 # 只看统计
python 工具/查翻译错误来源.py --detail 30     # 每类列前 30 条
python 工具/查翻译错误来源.py --repo CoreZh   # 只查某一个仓库
```

## 注意

**这个脚本查的是「我们自己的 4 个汉化仓库」**，不是「别人的汉化包」。
**如果 4 个仓库的「可疑键总数」远小于 6750，那 6750 主要来自别人** ——
这也是一个有价值的结论（说明不是我们的锅）。
"""

import io
import os
import re
import sys
from collections import Counter, defaultdict

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WORKSPACE = os.path.dirname(os.path.dirname(ROOT))
REPOS = {
    "CoreZh": os.path.join(WORKSPACE, "RimWorld-CoreZh-GNH"),
    "NMM-CN": os.path.join(WORKSPACE, "NudityMattersMoreOpinions-CN"),
    "RJW寄生虫": os.path.join(WORKSPACE, "RJW寄生虫-中文补全"),
    "RimTalk": os.path.join(WORKSPACE, "RimTalk-ET-Prompt-CN"),
}

# 游戏本体与模组的 Defs 目录（用于判断「defName 存在不存在」）
DEF_SOURCES = [
    r"D:\steam\steamapps\common\RimWorld\Data",
    r"D:\steam\steamapps\common\RimWorld\Mods",
    r"D:\steam\steamapps\workshop\content\294100",
]

SKIP_DIRS = (".git", "备份", "_backup", "bin", "obj", "工具", "Source", "临时")

# 合法的翻译键：字母数字下划线点
KEY_RE = re.compile(r"^[A-Za-z0-9_.]+$")

# ⚠ 必须排除的 XML 结构标签（2026-12-03 踩过）：
#   不排除的话，`<li>` 会被当成「翻译键」，然后「一个文件里出现几万次 li」
#   → 报出「144,621 个重复键」这种假数字（实测踩了一次）。
STRUCT_TAGS = {
    "li", "value", "xpath", "success", "Operation", "modExtensions", "comps",
    "statBases", "graphicData", "soundDef", "verbs", "tools", "stages",
    "description", "label", "defName", "match", "nomatch", "mods", "mod",
    "enabled", "Priority", "patch", "Patch", "Defs", "LanguageData",
    "languageWorkerClass", "rulesFiles", "rulePack",
}


def iter_xml(base):
    for root, dirs, files in os.walk(base):
        if any(s in root for s in SKIP_DIRS):
            continue
        for f in files:
            if f.endswith(".xml"):
                yield os.path.join(root, f)


def collect_defnames():
    """扫全库 Defs，收集所有「定义过的名字」。

    包括：
    - `<defName>X</defName>`（ThingDef 等的实际名字）
    - `Name="X"`（抽象模板的 Name，也可用于 DefInjected 的父级引用）
    """
    names = set()
    for base in DEF_SOURCES:
        if not os.path.isdir(base):
            continue
        for p in iter_xml(base):
            try:
                t = io.open(p, encoding="utf-8-sig", errors="ignore").read()
            except Exception:
                continue
            names.update(re.findall(r"<defName>\s*([^<\s]+)\s*</defName>", t))
            names.update(re.findall(r'\bName="([^"]+)"', t))
    return names


def analyze_repo(name, base, defnames, detail):
    """分析一个仓库，返回 (重复键数, 找不到的defName数, 非法键名数)。"""
    dup = 0
    missing = 0
    illegal = 0
    dup_samples = []
    missing_samples = []
    illegal_samples = []
    missing_counter = Counter()

    for p in iter_xml(base):
        rel = os.path.relpath(p, base)
        if "About" in rel:
            continue     # About.xml 不是翻译文件
        try:
            t = io.open(p, encoding="utf-8-sig", errors="ignore").read()
        except Exception:
            continue

        # 去掉注释（避免把注释里的内容当成键）
        t2 = re.sub(r"<!--[\s\S]*?-->", "", t)

        # 收集本文件所有键
        keys = [k for k in re.findall(r"<([A-Za-z0-9_.]+)>[^<]*</\1>", t2)
                if k not in STRUCT_TAGS]
        c = Counter(keys)
        for k, v in c.items():
            if v > 1:
                dup += v - 1
                if len(dup_samples) < detail:
                    dup_samples.append((rel, k, v))

        # 判「DefInjected 里的 defName 找不到」
        #   路径含 DefInjected 时，键的第一段（点号前）通常是 defName
        if "DefInjected" in rel:
            for k in keys:
                head = k.split(".")[0]
                if not head or head in defnames:
                    continue
                # 排除「结构标签」误抓
                if head in ("li", "value", "xpath", "success", "Operation"):
                    continue
                missing += 1
                missing_counter[head] += 1
                if len(missing_samples) < detail:
                    missing_samples.append((rel, k, head))

        # 非法键名
        for k in keys:
            if not KEY_RE.match(k):
                illegal += 1
                if len(illegal_samples) < detail:
                    illegal_samples.append((rel, k))

    print()
    print("=" * 78)
    print(name)
    print("=" * 78)
    print("  重复键（多出来的条数）      : %d" % dup)
    print("  DefInjected 找不到的 defName: %d" % missing)
    print("  非法键名                    : %d" % illegal)
    print("  三类合计                    : %d" % (dup + missing + illegal))

    if detail and dup_samples:
        print()
        print("  --- 重复键（前 %d 条）---" % len(dup_samples))
        for rel, k, v in dup_samples:
            print("     %-40s %s × %d" % (os.path.basename(rel)[:38], k, v))

    if detail and missing_samples:
        print()
        print("  --- 找不到的 defName（前 %d 条）---" % len(missing_samples))
        for rel, k, head in missing_samples:
            print("     %-40s %s（head=%s）" % (os.path.basename(rel)[:38], k[:40], head[:24]))
        print()
        print("  --- 出现最多的 10 个「找不到的 defName」---")
        for head, n in missing_counter.most_common(10):
            print("     %-46s %d 次" % (head[:44], n))

    if detail and illegal_samples:
        print()
        print("  --- 非法键名（前 %d 条）---" % len(illegal_samples))
        for rel, k in illegal_samples:
            print("     %-40s %r" % (os.path.basename(rel)[:38], k[:40]))

    return dup, missing, illegal


def main():
    detail = 0
    only = None
    args = sys.argv[1:]
    for i, a in enumerate(args):
        if a == "--detail" and i + 1 < len(args):
            try:
                detail = int(args[i + 1])
            except ValueError:
                pass
        if a == "--repo" and i + 1 < len(args):
            only = args[i + 1]

    targets = {k: v for k, v in REPOS.items() if os.path.isdir(v)}
    if only:
        targets = {k: v for k, v in targets.items() if only.lower() in k.lower()}

    print("正在收集本机所有 defName（这需要扫 Data + Mods + workspace，约 30~60 秒）...")
    defnames = collect_defnames()
    print("收集到 %d 个「定义过的名字」" % len(defnames))

    total = [0, 0, 0]
    for name, base in targets.items():
        r = analyze_repo(name, base, defnames, detail)
        for i in range(3):
            total[i] += r[i]

    print()
    print("=" * 78)
    print("四个仓库合计")
    print("=" * 78)
    print("  重复键           : %d" % total[0])
    print("  找不到的 defName : %d" % total[1])
    print("  非法键名         : %d" % total[2])
    print("  ---")
    print("  合计             : %d" % sum(total))
    print()
    print("  对照：游戏报的是 6750 个 translation errors。")
    if sum(total) < 6750:
        print("  → **我们的 4 个仓库只占其中 %d 个**，其余 %d 个来自别人（别人的汉化包 / 模组自带语言文件）。"
              % (sum(total), 6750 - sum(total)))
    else:
        print("  → **我们的 4 个仓库就能解释大部分** —— 需要逐个修。")
    print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
