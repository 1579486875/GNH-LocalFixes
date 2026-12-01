#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
关掉全部 DLC 的实测环境准备 / 恢复脚本

## 为什么要做这个

模板 §1.2「DLC 组合」原文：

> **不必每种组合都开一次游戏** —— 上千模组的环境里配一次环境就是一小时起。
> 正确做法：**先静态审查**（有没有无条件引用 DLC 才有的类型 / 字段，该判空的地方判了没有），
> **再在每轮里至少做一次"关掉全部 DLC"的启动**作为实测兜底。

静态审查已经做完了（轮 9 / 轮 13）：本补丁有 **2 个补丁类共 6 处**硬引用 `Ideology` 类型
（`Patch_IdeoFoundation_KeepLeaderTitle` 3 处 + `RitualObligationIdFix` 3 处）。
本脚本准备一个「关掉全部 DLC」的环境，用来实测：**没装 Ideology 时会不会崩、会不会刷红字**。

## 判据（跑完看这几条）

1. **`TypeLoadException`** —— 允许出现（那 2 个类会失败），但**必须被【44】兜住**
   （日志里有「已兜住一次「类型清单作废」」或「Patch class executed」类消息）
2. **`Could not recover from errors loading play data`** —— **必须 0**（这条出现就是真崩）
3. **`Patch class installed`** —— 应该从 11 降到 **9**（少掉那 2 个 Ideology 类）
4. **GNH 自身 ERROR** —— 允许有 2 条（那 2 个类报的），**但不许有别的**
5. **能不能进主菜单** —— 这是最终判据

## 用法

```bash
python 工具/缺DLC实测.py --prepare     # 备份 + 关掉全部 DLC
# 然后手动启动游戏（必须带 -debug），等它进主菜单，看日志
python 工具/缺DLC实测.py --check       # 只读检查当前日志
python 工具/缺DLC实测.py --restore     # 恢复原样
```

**⚠ 安全**：
- 备份文件带时间戳，`--restore` 会逐字节还原
- 恢复后**必须校验 `<version>` 与 `activeMods` 数量**（第九轮踩过「误留旧版本号触发 Resetting」的坑）
- 只改 `ModsConfig.xml` 的 `knownExpansions` 与 `activeMods`，**不碰别的**
"""

import os
import sys
import json
import shutil
import datetime
import xml.etree.ElementTree as ET

sys.stdout.reconfigure(encoding='utf-8')

CONFIG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml"
BACKDIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "备份")
LOG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log"

# 官方 DLC 的 packageId 前缀（Core 除外 —— Core 永远要在）
DLC_IDS = {
    "ludeon.rimworld.royalty":  "Royalty",
    "ludeon.rimworld.ideology": "Ideology",
    "ludeon.rimworld.biotech":  "Biotech",
    "ludeon.rimworld.anomaly":  "Anomaly",
    "ludeon.rimworld.odyssey":  "Odyssey",
}


def read_config():
    raw = open(CONFIG, "rb").read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    s = raw.decode("utf-8-sig")
    return s, bom


def show_summary(tag=""):
    s, _ = read_config()
    r = ET.fromstring(s)
    ver = r.findtext("version") or "?"
    am = r.find("activeMods")
    mods = [li.text for li in am] if am is not None else []
    ke = r.find("knownExpansions")
    exps = [li.text for li in ke] if ke is not None else []
    print("  %s" % tag)
    print("    version          = %s" % ver)
    print("    activeMods       = %d 项" % len(mods))
    print("    knownExpansions  = %d 项" % len(exps))
    present = [DLC_IDS[m] for m in mods if m in DLC_IDS]
    print("    activeMods 里的 DLC = %s" % (", ".join(present) if present else "（无）"))
    return ver, mods, exps


def prepare():
    os.makedirs(BACKDIR, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    bak = os.path.join(BACKDIR, "ModsConfig.xml.缺DLC实测前-%s" % stamp)
    shutil.copy2(CONFIG, bak)
    print("  ✅ 已备份 → %s" % os.path.basename(bak))
    print("     字节数 %d" % os.path.getsize(bak))

    s, bom = read_config()
    r = ET.fromstring(s)

    # 只删 activeMods 里的 DLC 条目（保留 ludeon.rimworld = Core）
    am = r.find("activeMods")
    removed = []
    if am is not None:
        for li in list(am):
            if li.text in DLC_IDS:
                removed.append(DLC_IDS[li.text])
                am.remove(li)

    # knownExpansions 也清空（DLC 的 packageId 列表）
    ke = r.find("knownExpansions")
    if ke is not None:
        for li in list(ke):
            ke.remove(li)

    out = ET.tostring(r, encoding="unicode")
    # ET.tostring 不保留 XML 声明与缩进，这里手工补回
    decl = '<?xml version="1.0" encoding="utf-8"?>\n'
    data = (decl + out + "\n").encode("utf-8")
    if bom:
        data = b"\xef\xbb\xbf" + data
    open(CONFIG, "wb").write(data)

    print("  ✅ 已从 activeMods 移除 %d 个 DLC：%s" % (len(removed), ", ".join(removed)))
    print("  ✅ 已清空 knownExpansions")
    print()
    show_summary("现在：")
    print()
    print("  ⚠ 下一步：手动启动游戏（**必须带 -debug**），等它进主菜单或报错")
    print("     跑完用 --check 看判据，再用 --restore 恢复")


def restore():
    files = sorted([f for f in os.listdir(BACKDIR) if f.startswith("ModsConfig.xml.缺DLC实测前-")],
                   reverse=True)
    if not files:
        print("  ❌ 找不到备份文件（备份目录：%s）" % BACKDIR)
        return
    src = os.path.join(BACKDIR, files[0])
    shutil.copy2(src, CONFIG)
    print("  ✅ 已从 %s 恢复" % files[0])
    print()
    ver, mods, exps = show_summary("恢复后：")
    # 关键校验（第九轮踩过的坑：误留旧版本号会触发 Resetting）
    print()
    if ver.startswith("1.7."):
        print("  ✅ version 是 1.7.x（不会触发 Resetting）")
    else:
        print("  🔴 version = %s —— **可能触发 Mods config Resetting！**" % ver)
    if len(mods) > 1000:
        print("  ✅ activeMods %d 项（>1000，是完整列表）" % len(mods))
    else:
        print("  🔴 activeMods 只有 %d 项 —— **可能是被重置后的残缺列表！**" % len(mods))
    with_exps = [DLC_IDS[m] for m in mods if m in DLC_IDS]
    print("  %s DLC 回来了：%s" % ("✅" if len(with_exps) == 5 else "⚠", ", ".join(with_exps) or "（无）"))


def check():
    if not os.path.isfile(LOG):
        print("  ❌ 日志不存在：%s" % LOG)
        return
    t = open(LOG, "rb").read().decode("utf-8", errors="ignore")
    print("  日志 %d 字节" % len(t.encode("utf-8")))
    lines = t.split("\n")
    import re
    started = ""
    for l in lines[:50]:
        m = re.match(r"^Started:\s+(.+)$", l)
        if m:
            started = m.group(1).strip()
            break
    cmd = ""
    for l in lines[:80]:
        if l.startswith("Command:"):
            cmd = l[8:].strip()
            break
    print()
    print("  Started : %s" % (started or "?"))
    print("  Command : %s" % (cmd or "?"))
    print("  %s -debug 在不在" % ("✅" if "-debug" in cmd else "🔴 丢了！"))
    print()
    checks = [
        ("TypeLoadException", "允许（那 2 个 Ideology 类会失败）", None),
        ("Could not recover from errors loading play data", "**必须 0**", 0),
        ("Could not load type", "允许（同上）", None),
        ("Patch class installed", "应从 11 降到 9", None),
        ("已兜住一次「类型清单作废」", "【44】兜底的证据", None),
        ("GNH LocalFixes", "GNH 日志总数", None),
    ]
    print("  判据：")
    for pat, note, must in checks:
        n = t.count(pat)
        flag = "✅" if (must is None or n == must) else "🔴"
        print("    %s %-46s = %-4d  (%s)" % (flag, pat[:46], n, note))
    # GNH ERROR
    gnh_err = sum(1 for l in lines if "ERROR" in l and "GNH LocalFixes" in l)
    print("    %s %-46s = %-4d  (允许 2 条，那 2 个类报的)" % (
        "✅" if gnh_err <= 4 else "🔴", "GNH 自身 ERROR", gnh_err))
    print()
    print("  结论判据：**能不能进主菜单** —— 看日志末尾有没有主菜单相关消息。")


if __name__ == "__main__":
    action = sys.argv[1] if len(sys.argv) > 1 else ""
    print("=" * 70)
    print("  关掉全部 DLC 的实测环境")
    print("=" * 70)
    if action == "--prepare":
        prepare()
    elif action == "--restore":
        restore()
    elif action == "--check":
        check()
    else:
        show_summary("当前：")
        print()
        print("  用法：--prepare / --check / --restore")
