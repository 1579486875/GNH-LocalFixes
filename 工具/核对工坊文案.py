#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
工坊简介三语（宣传文案）的数字核对

## 为什么要独立成一个脚本

**2026-12-02 本轮发现**：`工坊简介_04_模组兼容修复补丁_繁.txt` 写着「18 個補丁檔案」，
而 `Patches/` 下实际是 **22** 个 —— **三语工坊简介从来没被任何脚本核对过**。

**为什么不能塞进 `docstats.py`**：
那个脚本在「全部通过」时有 `sys.exit(0)`（第 208 行），
**插在它后面的代码永远执行不到** —— 我第一版就是这么加的，跑了一遍才发现输出里根本没有那一段。

**独立脚本没有这个耦合**，也方便接进 `full-regression.py` 当一道闸门。

## 查什么

| 项 | 判据 |
|---|---|
| **XML 补丁数** | 出现「N 個/个 補丁檔案」「N 个补丁文件」「N XML patches」时，**N 必须 == `Patches/*.xml` 的实际个数** |
| **开关数** | 出现「N 個/个 開關」「N switches」时，**N 必须 == `FixToggles` 里的 Entry 数** |
| **字节上限** | **必须 ≤ 8000**（Steam 工坊对单个条目的描述有长度上限，超了保存会报错） |

## 只报告，不自动改

**工坊简介是逐字排过版的**（有 `[b]` Markdown、有分段、有插图占位），
**自动改写极容易破坏排版**。所以本脚本**只报问题**，改由人来做。

## 用法

```bash
python 工具/核对工坊文案.py          # 只报告
python 工具/核对工坊文案.py --json   # 机器可读
```

**退出码**：0 = 全过；1 = 有问题。
"""

import glob
import io
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PAT = os.path.join(REPO, "Patches")
TOG = os.path.join(REPO, "源码", "FixToggles.cs")
COPY = r"E:\TAML\宣传文案\工坊简介_04_模组兼容修复补丁_*.txt"
MAX_BYTES = 8000


def count_patches():
    return len(glob.glob(os.path.join(PAT, "*.xml")))


def count_toggles():
    """从 FixToggles.cs 数 Entry 的个数。

    **判据（2026-12-02 实测）**：本仓库的写法是**位置参数**：

    ```csharp
    internal static readonly Entry[] All = new Entry[]
    {
        new Entry("allDiagnostics", GroupDiagnostics,
            "全部诊断一起开（总控，默认关闭）",
            ...),
        new Entry("rjwOrgasmProbe", GroupDiagnostics,
            ...),
    }
    ```

    **第一个位置参数就是 toggle id** —— 不是 `Id = "..."` 也不是 `Key = "..."`
    （第一版按 `Id = "` 正则数出来是 0，跑了一遍才发现）。

    `new Entry(` 会出现 **85** 次，但实际是 **84** 个 —— 多的那一个在注释里
    （`// new Entry(...)` 之类的示例）。所以用**唯一 id 集合**来数，不用出现次数。
    """
    if not os.path.isfile(TOG):
        return None
    t = io.open(TOG, encoding="utf-8-sig").read()
    # 位置参数版：new Entry("xxx",
    ids = set(re.findall(r'new\s+Entry\s*\(\s*"([A-Za-z0-9_]+)"', t))
    if ids:
        return len(ids)
    # 兜底：万一将来改成命名参数
    ids = set(re.findall(r'\b(?:Id|Key|ToggleId)\s*=\s*"([A-Za-z0-9_]+)"', t))
    return len(ids) if ids else None


def check_one(path, pat_n, tog_n):
    raw = open(path, "rb").read()
    text = raw.decode("utf-8-sig", errors="replace")
    name = os.path.basename(path)
    size = len(raw)
    issues = []
    seen = {"pat": [], "tog": []}

    # ---- XML 补丁数 ----
    if pat_n is not None:
        for m in re.finditer(r"(\d+)\s*(?:個|个)?\s*(?:補丁檔案|补丁文件)", text):
            seen["pat"].append(m.group(1))
            if int(m.group(1)) != pat_n:
                issues.append("「%s 個/个 補丁檔案」与实际 %d 不符" % (m.group(1), pat_n))
        for m in re.finditer(r"(\d+)\s+XML\s+patches?", text, re.I):
            seen["pat"].append(m.group(1))
            if int(m.group(1)) != pat_n:
                issues.append("「%s XML patches」与实际 %d 不符" % (m.group(1), pat_n))

    # ---- 开关数 ----
    if tog_n is not None:
        for m in re.finditer(r"(\d+)\s*(?:個|个)?\s*(?:開關|开关)", text):
            seen["tog"].append(m.group(1))
            if int(m.group(1)) != tog_n:
                issues.append("「%s 個/个 開關」与实际 %d 不符" % (m.group(1), tog_n))
        for m in re.finditer(r"(\d+)\s+switches", text, re.I):
            seen["tog"].append(m.group(1))
            if int(m.group(1)) != tog_n:
                issues.append("「%s switches」与实际 %d 不符" % (m.group(1), tog_n))

    # ---- 字节上限 ----
    if size > MAX_BYTES:
        issues.append("字节数 %d > %d（工坊描述上限）" % (size, MAX_BYTES))

    return {
        "file": name,
        "bytes": size,
        "pat_numbers_mentioned": sorted(set(seen["pat"])),
        "toggle_numbers_mentioned": sorted(set(seen["tog"])),
        "issues": issues,
    }


def main():
    as_json = "--json" in sys.argv
    pat_n = count_patches()
    tog_n = count_toggles()

    files = sorted(glob.glob(COPY))
    if not files:
        msg = "找不到 %s" % COPY
        if as_json:
            print(json.dumps({"error": msg}, ensure_ascii=False, indent=2))
        else:
            print("  ⚠ %s" % msg)
            print("     （宣传文案目录不在这台机器上？跳过）")
        return 0

    results = [check_one(f, pat_n, tog_n) for f in files]
    bad = [r for r in results if r["issues"]]

    if as_json:
        print(json.dumps({
            "patches_actual": pat_n,
            "toggles_actual": tog_n,
            "max_bytes": MAX_BYTES,
            "files": results,
            "ok": not bad,
        }, ensure_ascii=False, indent=2))
        return 1 if bad else 0

    print("=" * 78)
    print("工坊简介三语（宣传文案）核对")
    print("=" * 78)
    print("  实际值：Patches/*.xml = %s 个 / FixToggles 开关 = %s 个 / 字节上限 %d"
          % (pat_n, tog_n if tog_n is not None else "读不到", MAX_BYTES))
    print()
    for r in results:
        mark = "❌" if r["issues"] else "✅"
        print("  %s %-46s %6d 字节" % (mark, r["file"], r["bytes"]))
        if r["pat_numbers_mentioned"]:
            print("       提到的补丁数：%s" % ", ".join(r["pat_numbers_mentioned"]))
        if r["toggle_numbers_mentioned"]:
            print("       提到的开关数：%s" % ", ".join(r["toggle_numbers_mentioned"]))
        for i in r["issues"]:
            print("       · %s" % i)
    print()
    if bad:
        print("  ⚠ %d 个文案文件有问题 —— 请人工确认后改（本脚本不自动改，因为工坊简介是逐字排版的）" % len(bad))
        return 1
    print("  ✅ 三语工坊简介的数字与字节数全部通过")
    return 0


if __name__ == "__main__":
    sys.exit(main())
