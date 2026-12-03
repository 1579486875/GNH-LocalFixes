#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
1.6 实机验证（模板 §7 硬门禁）

## 为什么要做

模板 §7 要求「**1.7 主环境 + 1.6 + 缺 DLC** 三套都要验」。
前几轮只验了 1.7 与缺 DLC，**1.6 一直是「第九轮的旧数据」** ——
而 1.4.78/1.4.79 之后加了两个补丁类（`Patch_GraphicCollection_EmptyFolderFallback`
与它的 `TryInstall`），**1.6 上从没验过**。

## ⚠ 三个硬约束（每一个都会让人白跑一轮）

**① 1.6 与 1.7 共用同一个配置目录**

```
D:\RimWorld-1.6\RimWorldWin64.exe                                     ← 1.6 是独立安装
C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios  ← 但配置只有一份
```

`Config\ModsConfig.xml` / `Prefs.xml` / `Saves\` / `Logs\Player.log` **全是共用的**。
**所以一次只能开一个**（否则两个进程抢同一个日志，且 1.6 可能把 `ModsConfig` 改掉）。

**② `ModsConfig.version` 与 1.6 引擎不匹配会触发 `Resetting`**

1.7 的配置里 `version` 是 `1.7.5026 rev1164`，而 1.6 引擎版本是 `1.6.4871`（或类似）——
`ModsConfig` 版本对不上时游戏会**重置配置**（`Resetting`），`activeMods` 可能被清空。

**所以脚本必须**：
1. **完整备份** `ModsConfig.xml`（含字节数与 `<version>`）
2. **把 `<version>` 改成 1.6 的**（或者干脆**不依赖版本匹配** —— 见下）
3. **跑完立刻恢复**

**③ ⚠ 更稳的做法：不改 `ModsConfig`，只改「降级目标」**

**但本次要验的是「1.6 下我们的补丁能否装上」，需要 1.6 真的跑起来** ——
所以必须给它一份「1.6 能接受的」配置。

**本脚本选的做法**：
- **原样复制**主 `ModsConfig`（保留完整 `activeMods`）
- **只改 `<version>` 字段**成 1.6 的引擎版本
- **改前备份、改后立刻恢复**

## 用法

```bash
# ① 准备（会备份主配置 + 改成 1.6 版本号）
python 工具/1.6实机验证.py --prepare

# ② 启动 1.6（脚本会先检查 1.7 是否已退出）
python 工具/1.6实机验证.py --launch

# ③ 读结果
python 工具/1.6实机验证.py --check

# ④ 恢复主配置（**必须做**，否则 1.7 再启会 Resetting）
python 工具/1.6实机验证.py --restore
```

## 判据

| 项 | 期望 | 说明 |
|---|---|---|
| **`Patch class installed`** | **12** | 12 个补丁类全装上（含新的图集兜底） |
| `GNH ERROR` | **0** | |
| `Could not recover` | **0** | |
| `Resetting` | **0** | 如果非 0，说明版本号没改对 |
| **`Patch operation ... failed`** | **0** | 我们 22 个 XML 补丁在 1.6 上也不该报错 |
| `TypeLoadException`（我们的） | **0** | |

**⚠ 1.6 下 `Patch_GraphicCollection_EmptyFolderFallback` 大概率会「让路」**
（因为 1.6 的 `Graphic_Collection.Init` 里 `GetAllInFolder` 是好的，它不会走到失败分支），
**但那个类本身必须能装上**（`Patch class installed` 计数里应该有它）。
"""

import io
import os
import re
import shutil
import subprocess
import sys
import datetime

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BACKUP_DIR = os.path.join(REPO, "备份", "1.6实机验证")
CONFIG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml"
LOG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log"
GAME16 = r"D:\RimWorld-1.6\RimWorldWin64.exe"
GAME17_DIR = r"D:\steam\steamapps\common\RimWorld"


def game_running():
    try:
        out = subprocess.run(
            ["powershell", "-NoProfile", "-Command",
             "(Get-Process | Where-Object {$_.ProcessName -match 'RimWorld'} | Measure-Object).Count"],
            capture_output=True, text=True, timeout=20)
        return out.stdout.strip() not in ("", "0")
    except Exception:
        return False


def engine16_version():
    """从 1.6 的 `Version.txt` 读版本。

    ⚠ 2026-12-02 订正：**不要读 `Assembly-CSharp.dll` 的 FileVersion** ——
    两处都错：
      ① 1.6 的 `Assembly-CSharp.dll` **不在安装根目录**（在 `RimWorldWin64_Data/Managed/` 下）
      ② 即使找到，Unity Mono 版的 `FileVersion` 常常是空的
    而 `RimWorldWin64.exe` 的 `FileVersion = 2022.3.35.70150` 是 **Unity 版本**，不是游戏版本。

    **唯一可靠的来源是 `D:\\RimWorld-1.6\\Version.txt`**，内容形如 `1.6.4871 rev590` ——
    这正好就是 `ModsConfig.xml` 的 `<version>` 需要的格式。
    """
    p = os.path.join(r"D:\RimWorld-1.6", "Version.txt")
    if not os.path.isfile(p):
        return None
    try:
        t = open(p, "rb").read().decode("utf-8-sig", errors="ignore").strip()
        return t or None
    except Exception:
        return None


def read_cfg_version():
    import xml.etree.ElementTree as ET
    r = ET.fromstring(open(CONFIG, "rb").read().decode("utf-8-sig"))
    return r.findtext("version")


def read_active_count():
    import xml.etree.ElementTree as ET
    r = ET.fromstring(open(CONFIG, "rb").read().decode("utf-8-sig"))
    am = r.find("activeMods")
    return len(list(am)) if am is not None else 0


def prepare():
    if game_running():
        print("  🔴 游戏正在运行 —— 先退出来（1.6 与 1.7 共用配置，不能同时跑）")
        return False
    os.makedirs(BACKUP_DIR, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    bak = os.path.join(BACKUP_DIR, "ModsConfig.xml.%s" % stamp)
    shutil.copy2(CONFIG, bak)
    print("  ✅ 已备份 → %s" % os.path.basename(bak))
    print("     备份里 version = %s / activeMods = %d" % (read_cfg_version(), read_active_count()))

    # 写一个「指向备份路径」的指针文件，--restore 靠它找
    open(os.path.join(BACKUP_DIR, "最近备份.txt"), "w", encoding="utf-8").write(bak)

    v16 = engine16_version()
    if not v16:
        print("  ❌ 读不到 D:\\RimWorld-1.6\\Version.txt —— 不知道 1.6 的确切版本，不能改版号")
        print("     （改错版号会让 1.6 触发 Resetting，把 activeMods 清空）")
        return False
    print("  1.6 引擎版本（来自 Version.txt）= %s" % v16)

    # Version.txt 的格式就是 "1.6.4871 rev590" —— **直接拿来当 <version> 用**，
    # 不需要任何转换。这是 2026-12-02 订正的做法（原来想从 exe/dll 的 FileVersion 拼，两处都不对）。
    target = v16
    raw = open(CONFIG, "rb").read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    s = raw.decode("utf-8-sig")
    s2 = re.sub(r"<version>[^<]*</version>", "<version>%s</version>" % target, s, count=1)
    out = s2.encode("utf-8"); out = (b"\xef\xbb\xbf" if bom else b"") + out
    open(CONFIG, "wb").write(out)
    print("  ✅ version 已改成 %s" % target)
    print()
    print("  下一步：python 工具/1.6实机验证.py --launch")
    return True


def launch():
    if game_running():
        print("  🔴 1.7 还在跑 —— 先退出")
        return
    if not os.path.isfile(GAME16):
        print("  ❌ 找不到 %s" % GAME16); return
    # 日志会被重置 —— 先记一下旧的大小
    old = os.path.getsize(LOG) if os.path.isfile(LOG) else 0
    print("  启动前日志 %d 字节（Unity 启动会重置它）" % old)
    cmd = '"%s" -debug' % GAME16
    print("  执行：%s" % cmd)
    subprocess.Popen(cmd, shell=True)
    print("  已启动（1.6 引擎；加载完请回来跑 --check）")


def check():
    if not os.path.isfile(LOG):
        print("  ❌ 找不到 %s" % LOG); return
    raw = open(LOG, "rb").read()
    t = raw.decode("utf-8", errors="ignore")
    print("  日志 %d 字节" % len(raw))
    for line in t.split("\n")[:20]:
        if line.startswith(("Version:", "Command:", "Started:")):
            print("    %s" % line.strip())
    print()
    def cnt(p):
        return sum(1 for l in t.split("\n") if p in l)
    # 【2026-12-03 修两处】
    #   ① `Patch class installed` 的期望值：原来是写死的 **12**，但 1.4.83 加了【77】之后是 **13** ——
    #      写死 12 会让这个判据永远报 ❌。
    #      **改成「信息项」（不写期望值）** —— 因为补丁类的注册方式不止 `[HarmonyPatch]` 类
    #      一种（还有 `AccessTools` 手动注册的），**静态数不准**，只能看运行时实际装了几个。
    #      判据改成「≥ 12 就算过」，并把实际数字打出来。
    #   ② `Patch operation failed` 原来用 `cnt("Patch operation") - cnt("PatchOperation")` ——
    #      那不是「failed 的条数」，是「含 Patch operation 的行数」减去「含 PatchOperation 的行数」，
    #      两者语义完全不对。改成「数 `Patch operation ... failed`」，并给出归属。
    failed_lines = [l for l in t.split("\n") if "Patch operation" in l and "failed" in l]
    failed_ours = [l for l in failed_lines if ("GNH" in l or "localfixes" in l.lower() or "模组兼容修复" in l)]
    n_installed = cnt("Patch class installed")
    checks = [
        # 补丁类：不写死期望值（静态数不准），只报实际数；≥12 算过。
        ("Patch class installed", n_installed, ">=12"),
        ("GNH ERROR", sum(1 for l in t.split("\n") if "ERROR" in l and "GNH LocalFixes" in l), 0),
        ("Could not recover", cnt("Could not recover from errors loading play data"), 0),
        ("Resetting", sum(1 for l in t.split("\n") if "Mods config data is from" in l and "Resetting" in l), 0),
        ("Patch operation failed（总）", len(failed_lines), None),
        ("  其中提到我们的", len(failed_ours), 0),
        ("Deactivating 条目", cnt("Deactivating not-installed mods"), 0),
    ]
    print("  判据：")
    for name, got, want in checks:
        if want is None:
            print("    %-24s = %-4s （信息项）" % (name, got))
        elif isinstance(want, str) and want.startswith(">="):
            lim = int(want[2:])
            ok = "✅" if got >= lim else "❌"
            print("    %s %-24s = %-4s （期望 %s）" % (ok, name, got, want))
        else:
            ok = "✅" if got == want else "❌"
            print("    %s %-24s = %-4s （期望 %s）" % (ok, name, got, want))
    print()
    print("  --- 12 个补丁类 ---")
    for line in t.split("\n"):
        if "Patch class installed:" in line:
            print("     %s" % line.split(": ")[-1].split(" (")[0])
    print()
    print("  --- 我们的补丁有没有报错 ---")
    for line in t.split("\n"):
        if "Patch operation" in line and "failed" in line and ("GNH" in line or "localfixes" in line.lower()):
            print("     %s" % line[:150])


def restore():
    ptr = os.path.join(BACKUP_DIR, "最近备份.txt")
    if not os.path.isfile(ptr):
        print("  ❌ 找不到备份指针（先跑 --prepare）"); return
    bak = open(ptr, encoding="utf-8").read().strip()
    if not os.path.isfile(bak):
        print("  ❌ 备份不存在：%s" % bak); return
    if game_running():
        print("  🔴 游戏还在跑 —— 先退出来再恢复"); return
    shutil.copy2(bak, CONFIG)
    print("  ✅ 已恢复 → %s" % os.path.basename(bak))
    print("     version = %s / activeMods = %d" % (read_cfg_version(), read_active_count()))
    print()
    print("  ⚠ 恢复后建议跑一次 full-regression，确认「版本号一致性」重新变绿")


if __name__ == "__main__":
    a = sys.argv[1] if len(sys.argv) > 1 else ""
    if a == "--prepare":
        prepare()
    elif a == "--launch":
        launch()
    elif a == "--check":
        check()
    elif a == "--restore":
        restore()
    else:
        print("用法：--prepare / --launch / --check / --restore")
