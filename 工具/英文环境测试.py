#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
英文环境隔离测试（模板 §1.2 第 7 子项）

## 为什么要做

模板要求：**「中文环境正常，英文环境（原版英文 + 只装我们这一个包）也要正常」**。

本补丁的三语都在 `Languages/<lang>/Keyed/GNH_LocalFixes.xml`，
**如果英文环境加载不到 `Languages/English`，设置界面会显示成 `GNH_LocalFixes_Toggle_xxx` 这种键名**。

## 为什么必须用 `-savedatafolder` 隔离

直接在真实环境切语言会：
- 改 `Prefs.xml` 的 `<langFolderName>`（影响用户下次启动）
- 用 1,180 项模组加载（每次 25-60 分钟，且噪声太大）

`-savedatafolder=<临时目录>` 能让游戏把 `Config` / `Saves` 都放进临时目录，
**不碰用户的主配置**。

## ⚠ 但附录 A 第 31 条：`-savedatafolder` 会让 ModsConfig 静默失效

**现象**：不预先喂配置时，游戏会把 `activeMods` 改写成只剩 6 个官方 DLC
（`DeactivateNotInstalledMods` 干的），而 `Prefs.LogVerbose` 默认关着，
**日志里连一条 `Deactivating` 都看不到**，表现为「第二次启动变成纯原版」。

**模板给的解法**：**预先在临时目录里写好 `Config/ModsConfig.xml`**（`version` 与当前引擎一致），
`-savedatafolder` 就能正常工作。

## 用法

```bash
# ① 准备（会创建临时目录并写入最小配置）
python 工具/英文环境测试.py --prepare

# ② 启动游戏（脚本会告诉你确切命令）
python 工具/英文环境测试.py --launch

# ③ 读结果
python 工具/英文环境测试.py --check

# ④ 清理
python 工具/英文环境测试.py --cleanup
```

## 判据

| 项 | 期望 |
|---|---|
| `Patch class installed` | **12**（12 个补丁类全装上） |
| `GNH ERROR` | **0** |
| 语言目录 | 日志里 `Loading language` 应指向 `English` |
| Keyed 加载 | 设置界面文字应正常（不是键名）—— 这一条只能靠看，**日志判不了** |
| `Could not recover` | **0** |

**关键约束**：这一局必须**只装** `Core` + `Harmony` + 本补丁 ——
这样加载 **5-10 分钟**就完，不用等 25-60 分钟。
"""

import os
import re
import shutil
import subprocess
import sys
import datetime
import xml.etree.ElementTree as ET

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TMP = os.path.join(REPO, "临时-英文环境测试")
GAME = r"D:\steam\steamapps\common\RimWorld\RimWorld.exe"
MAIN_CFG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml"

# 最少需要的东西：Core + Harmony + 本补丁
MINIMAL_MODS = [
    "ludeon.rimworld",
    "brrainz.harmony",
    "gnh.cn.cys.localfixes",
]


def prepare():
    """建临时目录，写入最小 ModsConfig + 英文 Prefs。"""
    if os.path.isdir(TMP):
        print("  临时目录已存在，先 cleanup 或改名")
        return False

    os.makedirs(os.path.join(TMP, "Config"), exist_ok=True)
    os.makedirs(os.path.join(TMP, "Saves"), exist_ok=True)

    # 读主配置，只取 version 与 knownExpansions（DLC 可以不装 —— 缺 DLC 已单独验过）
    ver = "1.7.5026 rev1164"
    try:
        r = ET.fromstring(open(MAIN_CFG, "rb").read().decode("utf-8-sig"))
        ver = r.findtext("version") or ver
    except Exception as e:
        print("  ⚠ 读主 ModsConfig 失败（用默认 version）：%r" % (e,))

    cfg = '<?xml version="1.0" encoding="utf-8"?>\n<ModsConfigData>\n'
    cfg += '  <version>%s</version>\n' % ver
    cfg += '  <activeMods>\n'
    for m in MINIMAL_MODS:
        cfg += '    <li>%s</li>\n' % m
    cfg += '  </activeMods>\n'
    cfg += '  <knownExpansions />\n'
    cfg += '</ModsConfigData>\n'
    open(os.path.join(TMP, "Config", "ModsConfig.xml"), "w", encoding="utf-8", newline="\n").write(cfg)

    # Prefs.xml：把语言切成英文
    prefs = '''<?xml version="1.0" encoding="utf-8"?>
<PrefsData>
  <langFolderName>English</langFolderName>
  <logVerbose>True</logVerbose>
  <simulateTripleCamera>False</simulateTripleCamera>
</PrefsData>
'''
    open(os.path.join(TMP, "Config", "Prefs.xml"), "w", encoding="utf-8", newline="\n").write(prefs)

    print("  ✅ 已准备：%s" % TMP)
    print("     ModsConfig：%d 个模组（%s）" % (len(MINIMAL_MODS), ", ".join(MINIMAL_MODS)))
    print("     Prefs：langFolderName = English / logVerbose = True")
    print()
    print("  下一步：python 工具/英文环境测试.py --launch")
    return True


def launch():
    """用 -savedatafolder 启动（不阻塞，交给后台任务）。"""
    if not os.path.isdir(TMP):
        print("  ❌ 还没 prepare"); return
    cmd = '"%s" -savedatafolder="%s"' % (GAME, TMP)
    print("  执行：%s" % cmd)
    subprocess.Popen(cmd, shell=True)
    print("  已启动（游戏会用临时目录做 Config/Saves，不碰主配置）")


def check():
    """读临时目录里的 Player.log。"""
    log = os.path.join(TMP, "Player.log")
    if not os.path.isfile(log):
        # 有的版本会放到 Logs\ 下
        alt = os.path.join(TMP, "Logs", "Player.log")
        log = alt if os.path.isfile(alt) else log
    if not os.path.isfile(log):
        print("  ❌ 找不到 %s" % log)
        print("     （可能游戏还没启动，或 -savedatafolder 没生效）")
        return
    raw = open(log, "rb").read()
    t = raw.decode("utf-8", errors="ignore")
    print("  日志 %d 字节" % len(raw))
    for line in t.split("\n"):
        if line.startswith(("Version:", "Command:", "Started:")):
            print("    %s" % line.strip())
    print()
    def cnt(p):
        return sum(1 for l in t.split("\n") if p in l)
    checks = [
        ("Patch class installed", cnt("Patch class installed"), 12),
        ("GNH ERROR", sum(1 for l in t.split("\n") if "ERROR" in l and "GNH LocalFixes" in l), 0),
        ("Could not recover", cnt("Could not recover from errors loading play data"), 0),
        ("Resetting", sum(1 for l in t.split("\n") if "Mods config data is from" in l and "Resetting" in l), 0),
    ]
    print("  判据：")
    for name, got, want in checks:
        ok = "✅" if got == want else "❌"
        print("    %s %-24s = %-4s （期望 %s）" % (ok, name, got, want))
    print()
    print("  ⚠ 语言是否真的切到英文，只能看设置界面（日志判不了）")
    print("     —— 打开「选项 → 模组设置 → 多模组红字修复补丁」，看文字是不是「【图集兜底】多图集贴图取不到」")


def cleanup():
    if os.path.isdir(TMP):
        shutil.rmtree(TMP)
        print("  ✅ 已删除 %s" % TMP)
    else:
        print("  （目录不存在）")


if __name__ == "__main__":
    a = sys.argv[1] if len(sys.argv) > 1 else ""
    if a == "--prepare":
        prepare()
    elif a == "--launch":
        launch()
    elif a == "--check":
        check()
    elif a == "--cleanup":
        cleanup()
    else:
        print("用法：--prepare / --launch / --check / --cleanup")
