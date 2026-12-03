#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
给设置界面的「问题简介」批量加分段

## 背景

用户反馈【墙与门】那条「写成一坨了」。

实测 85 个 `Entry` 里：
- **只有 4 个用了 `\n`**（【70】×8 / 【71】×6 / 【图集兜底】×1 / 【75】×1）
- **45 条「字数 > 250 且完全没分段」** —— 在游戏 UI 里会撑成一大块，玩家读三行就跳过

## 但大部分条目其实「已经标了段首」

35 条用了 `★` 作为段首标记（如 `+ "★ 后果：…"`），
**只是没有 `\n`，所以在 UI 里连成一整块。**

**最小改动**：在 `+ "★ ` 前加 `\n\n` ——
既保留作者原有的分段意图，又让 UI 真的换段。

## 判据

只改「同时满足」的：
1. 该 `Entry` 的 `\n` 计数 == 0（还没分段的）
2. 该 `Entry` 里有 `★`

已经分过段的（`\n` > 0）不动 —— 免得重复加。

## 用法

```bash
python 工具/给简介加分段.py --dry-run    # 只看要改哪些
python 工具/给简介加分段.py --write      # 真的改
```
"""

import io
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CS = os.path.join(ROOT, "源码", "FixToggles.cs")


def main():
    dry = "--dry-run" in sys.argv or "--write" not in sys.argv

    raw = open(CS, "rb").read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    s = raw.decode("utf-8-sig")

    starts = [m.start() for m in re.finditer(r"\bnew\s+Entry\s*\(", s)]
    print("  共 %d 个 Entry" % len(starts))

    changed = []
    # 从后往前改，避免偏移
    for i in range(len(starts) - 1, -1, -1):
        st = starts[i]
        end = starts[i + 1] if i + 1 < len(starts) else len(s)
        blk = s[st:end]

        m = re.match(r'new\s+Entry\s*\(\s*"([^"]+)"', blk)
        key = m.group(1) if m else "?"

        # 判据 ①：该条还没有 \n
        if "\\n" in blk:
            continue
        # 判据 ②：该条有 ★
        if "★" not in blk:
            continue

        # 改法：`+ "★ ` → `+ "\n\n★ `
        #   只匹配「字符串字面量的开头就是 ★」的那种（避免改到 ★ 在中间的）
        new_blk, n = re.subn(r'(\+\s*")★ ', r'\1\\n\\n★ ', blk)
        if n == 0:
            continue
        s = s[:st] + new_blk + s[end:]

        # 重新计算后续 starts 的偏移（因为长度变了）
        delta = len(new_blk) - len(blk)
        starts = [x + delta if x > st else x for x in starts]

        changed.append((key, n))

    changed.reverse()
    print()
    print("  === %s ===" % ("要改的 %d 条（dry-run）" % len(changed) if dry else "已改 %d 条" % len(changed)))
    for key, n in changed:
        print("     %-38s 加 %d 个分段" % (key[:36], n))

    if dry:
        print()
        print("  （dry-run，未写入。要真改请加 --write）")
        return 0

    out = s.encode("utf-8")
    if bom:
        out = b"\xef\xbb\xbf" + out
    open(CS, "wb").write(out)
    print()
    print("  ✅ 已写入 %s（%d 字节）" % (os.path.basename(CS), len(out)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
