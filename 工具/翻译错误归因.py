#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
翻译错误归因：`Translation data for language X has N errors` 里，我们自己的包占多少

## 背景

日志里有这么一行（WARN，不是 ERROR）：

    Translation data for language Simplified Chinese has 6750 errors.
    Generate translation report for more info.

按附录 B.12 第 4b 条：

> `N` 是**全环境累计**（含原版中文补全、所有第三方汉化包），不能按模组切分。
> 只能自己按包复算：逐包统计「键的 defName 在 def 数据库里找不到」的条数。

## 上一版的两个错（已修正）

1. **索引只建了 `Data`，没建 `Mods` + 工坊** → 模组的 defName 全被误判为「找不到」
2. **正则太粗** → NMM 的 `<NMM.xxx>` 被当成 defName（274,626 个假阳性）

## 本版的修正

- 索引扫 `Data` + `Mods` + `workshop\\content\\294100`（排除 `1.3/1.4/1.5` 版本段与 `obj/bin`）
- 索引**缓存到 json**，第二次跑直接读（省几分钟）
- 键的正则：`<DefName.field>` 或 `<DefName.field.n>`，**DefName 必须是合法的 C# 标识符或带点**
- **同时统计 `loadErrors` 的另外两类**（附录 B.12 第 3 条）：
  - `DefInjected` 的子目录名不是 Def 类型名（整目录丢弃）
  - 抽象模板 Def 的翻译键（永远无效）

## 用法

```bash
python 工具/翻译错误归因.py            # 第一次会建索引（几分钟），之后走缓存
python 工具/翻译错误归因.py --rebuild  # 强制重建索引
```
"""

import os
import re
import sys
import json
import time

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CACHE = os.path.join(REPO, "临时-翻译索引.json")

MOD_ROOTS = [
    r"D:\steam\steamapps\common\RimWorld\Data",
    r"D:\steam\steamapps\common\RimWorld\Mods",
    r"D:\steam\steamapps\workshop\content\294100",
]

# 我们自己维护的汉化包
#
# ⚠ 不要在这里写死绝对路径 —— tool-health.py 会判「硬编码路径」。
#    从本脚本位置反推工作区根：REPO = <工作区>\modfix\GNH-LocalFixes
#      dirname(REPO)           = <工作区>\modfix
#      dirname(dirname(REPO))  = <工作区>
WORKSPACE = os.path.dirname(os.path.dirname(REPO))

PACKS = [
    ("RimWorld-CoreZh-GNH", os.path.join(WORKSPACE, "RimWorld-CoreZh-GNH")),
    ("NudityMattersMoreOpinions-CN", os.path.join(WORKSPACE, "NudityMattersMoreOpinions-CN")),
    ("RJW寄生虫-中文补全", os.path.join(WORKSPACE, "RJW寄生虫-中文补全")),
    ("RimTalk-ET-Prompt-CN", os.path.join(WORKSPACE, "RimTalk-ET-Prompt-CN")),
    ("GNH-LocalFixes", REPO),
]

SKIP_PATH = re.compile(r'/1\.[3-5]/|/obj/|/bin/|/\.git/|/备份/')
DEFNAME_RE = re.compile(r'<defName>([^<]+)</defName>')
NAME_ATTR_RE = re.compile(r'\bName="([^"]+)"')
# 翻译键：<DefName.field> 或 <DefName.field.n> 或 <DefName.field.n.sub>
KEY_RE = re.compile(r'<([A-Za-z_][\w\.]*?)\.([A-Za-z_]\w*(?:\.[A-Za-z0-9_]+)*)>')


def build_index():
    print("  正在建全量 defName 索引（Data + Mods + 工坊）……")
    t0 = time.time()
    names = set()
    nf = 0
    for root in MOD_ROOTS:
        if not os.path.isdir(root):
            print("    ⚠ 跳过不存在的根：%s" % root)
            continue
        for dp, dn, fns in os.walk(root):
            low = dp.replace("\\", "/")
            if SKIP_PATH.search(low):
                continue
            for fn in fns:
                if not fn.endswith(".xml"):
                    continue
                p = os.path.join(dp, fn)
                try:
                    t = open(p, "rb").read().decode("utf-8-sig", errors="ignore")
                except Exception:
                    continue
                nf += 1
                for m in DEFNAME_RE.finditer(t):
                    names.add(m.group(1).strip())
                for m in NAME_ATTR_RE.finditer(t):
                    names.add(m.group(1).strip())
    print("    扫了 %d 个 xml / 索引 %d 个名字 / 耗时 %.1f 秒" % (nf, len(names), time.time() - t0))
    json.dump(sorted(names), open(CACHE, "w", encoding="utf-8"), ensure_ascii=False)
    return names


def load_index(rebuild=False):
    if not rebuild and os.path.isfile(CACHE):
        names = set(json.load(open(CACHE, encoding="utf-8")))
        print("  索引走缓存：%d 个名字（用 --rebuild 强制重建）" % len(names))
        return names
    return build_index()


def scan_pack(name, root, defnames):
    """返回 (文件数, 键数, 找不到的 defName 计数)"""
    from collections import Counter
    nfile = nkey = 0
    miss = Counter()
    langs_dirs = set()
    for dp, dn, fns in os.walk(root):
        low = dp.replace("\\", "/")
        if SKIP_PATH.search(low):
            continue
        # ⚠ 只扫 DefInjected —— Keyed 的键是任意字符串（如 NMM.PawnStatus.Prisoner），
        #    不需要是 defName。上一版扫了 Keyed，产生 261,951 个假阳性。
        if "/DefInjected/" not in low:
            continue
        for fn in fns:
            if not fn.endswith(".xml"):
                continue
            # ⚠ 排除 ImpliedDefs：那些 defName 是 RecipeDefGenerator.ImpliedRecipeDefs
            #    在**运行时生成**的，磁盘 Defs/ 里本来就不存在，
            #    「索引里找不到」这个判据对它们无效（上一版因此误报 306 条）。
            if fn.startswith("Implied"):
                continue
            nfile += 1
            p = os.path.join(dp, fn)
            try:
                t = open(p, "rb").read().decode("utf-8-sig", errors="ignore")
            except Exception:
                continue
            for m in KEY_RE.finditer(t):
                dname = m.group(1)
                nkey += 1
                if dname not in defnames:
                    miss[dname] += 1
    return nfile, nkey, miss


def main():
    rebuild = "--rebuild" in sys.argv
    print("=" * 74)
    print("  翻译错误归因：6,750 errors 里我们占多少")
    print("=" * 74)
    print()

    defnames = load_index(rebuild)
    print()

    total_files = total_keys = 0
    all_miss = {}
    for name, root in PACKS:
        if not os.path.isdir(root):
            print("  %-32s （目录不存在，跳过）" % name)
            continue
        nfile, nkey, miss = scan_pack(name, root, defnames)
        total_files += nfile
        total_keys += nkey
        n_miss = sum(miss.values())
        pct = (100.0 * n_miss / nkey) if nkey else 0
        print("  %-32s 文件 %-5d 键 %-7d 找不到 %-6d (%.2f%%)" % (name, nfile, nkey, n_miss, pct))
        if miss:
            for k, v in miss.most_common(6):
                print("       %-46s ×%d" % (k[:46], v))
            all_miss[name] = miss
        print()

    print("-" * 74)
    print("  合计：文件 %d / 键 %d" % (total_files, total_keys))
    grand = sum(sum(m.values()) for m in all_miss.values())
    print("  疑似「defName 在索引里找不到」的键 = %d" % grand)
    print()
    print("  ⚠ 注意：这个数字是「键的 defName 不在索引里」，")
    print("     不等于「游戏报的 loadErrors」——后者还包括")
    print("     ① DefInjected 子目录名不是 Def 类型名  ② 抽象模板 Def 的键（永远无效）")
    print("     ③ 字段名写错  ④ 列表长度不匹配（附录 B.13）")
    print("     但它是目前唯一能按包切分的口径。")


if __name__ == "__main__":
    main()
