#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
洋红方块 · 二分法定位工具

## 用途

把 1,180 个模组按二分法逐步缩小，直到找出「哪一批模组会触发洋红方块」。

## 前置条件（很重要）

**先用 `texAtlasProbe` 确认「二分法有意义」** —— 见 `审查记录-20261201-第十轮.md` 轮 36：

| 探针结果 | 二分是否有意义 |
|---|---|
| `EnumerateResourcePaths` 那层就返回 0 | ❌ **没意义**（引擎/环境问题） |
| `EnumerateFiles` 有条目但 `HasExtension` 过滤掉了 | ❌ **没意义**（扩展名匹配问题，能精准修） |
| `LoadAll` 返回 0 但 `GetAllInFolder` 有值 | ✅ **有意义**（某条路径被打坏） |

## 判据（每轮只看这一个数字）

```
grep -c "No textures found" Player.log
```

- **> 0** → 这一批模组会触发洋红
- **== 0** → 这一批模组不触发

**但要注意**：`Things/Special` 的 3 条是**启动早期光效**（`[75]` 会修），
所以**判据应该是「除 Things/Special 之外的条数」**：

```bash
grep "No textures found" Player.log | grep -vc "Things/Special"
```

## 用法

```bash
# ① 初始化（记录全量基线）
python 工具/洋红二分法.py --init

# ② 看下一步该测哪一批
python 工具/洋红二分法.py --next

# ③ 把游戏关掉，应用「这一批模组」（保留这批，关掉其余）
python 工具/洋红二分法.py --apply A

# ④ 启动游戏（必须带 -quicktest 才快），等 ExecuteWhenFinished
#    然后读结果
python 工具/洋红二分法.py --read

# ⑤ 根据结果推进
python 工具/洋红二分法.py --result yes    # 这一批会触发
python 工具/洋红二分法.py --result no     # 这一批不触发

# 随时看状态
python 工具/洋红二分法.py --status
```

## 安全设计

- **`--apply` 会改 `ModsConfig.xml`**，所以：
  - 每次都先备份（带时间戳，在 `备份/洋红二分法/`）
  - `--restore` 可以随时回到全量
- **DLC 与前置（Harmony）永远保留**，不参与二分
- **`--apply` 前必须先关游戏**（脚本会检查）

## 为什么判据用「除 Things/Special 之外」

`Things/Special/{Darklight,Fire,Redlight}` 这 3 条是**每个环境都会出现**的
（它们是 `CompDarklightOverlay..cctor` 等**静态构造**阶段触发的，与模组无关，`[75]` 会在
`ExecuteWhenFinished` 之后清缓存重取）。

**如果把它们算进去，任何环境都会「> 0」，二分法就永远判「会触发」。**
"""

import os
import re
import sys
import json
import shutil
import datetime

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
STATE = os.path.join(REPO, "临时-洋红二分法状态.json")
BACKDIR = os.path.join(REPO, "备份", "洋红二分法")
CONFIG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml"
LOG = r"C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log"

# 永不参与二分的（官方 DLC + 前置 + 本补丁自己）
ALWAYS_ON = {
    # 官方 DLC
    "ludeon.rimworld",
    "ludeon.rimworld.royalty",
    "ludeon.rimworld.ideology",
    "ludeon.rimworld.biotech",
    "ludeon.rimworld.anomaly",
    "ludeon.rimworld.odyssey",
    # Harmony 与运行时补丁器
    "brrainz.harmony",
    "vortex.purepatcher",
    # 通用框架（关掉它们会让依赖者整体报错，二分结果失真）
    "unlimitedhugs.hugslib",
    "imranfish.xmlextensions",
    "meandssh.rs.bscfrwk",
    "meandssh.rs.corecpnt",
    "humblecoder.prerequisite",
    "latta.fsharp.core",
    # 引擎桥 / 调试与工具类
    "chezhou.rimunity",
    "brrainz.rimbridgeserver",
    "brrainz.visualexceptions",
    "rimcrow.companion",
    # 本补丁
    "gnh.cn.cys.localfixes",
}


def load_state():
    if os.path.isfile(STATE):
        return json.load(open(STATE, encoding="utf-8"))
    return None


def save_state(st):
    json.dump(st, open(STATE, "w", encoding="utf-8"), ensure_ascii=False, indent=2)


def read_mods():
    import xml.etree.ElementTree as ET
    r = ET.fromstring(open(CONFIG, "rb").read().decode("utf-8-sig"))
    am = r.find("activeMods")
    return [li.text for li in am] if am is not None else []


def game_running():
    import subprocess
    try:
        out = subprocess.run(
            ["powershell", "-NoProfile", "-Command",
             "(Get-Process | Where-Object {$_.ProcessName -match 'RimWorld'} | Measure-Object).Count"],
            capture_output=True, text=True, timeout=20)
        return out.stdout.strip() not in ("", "0")
    except Exception:
        return False


def measure_notx():
    """返回 (总条数, 除 Things/Special 之外的条数)"""
    if not os.path.isfile(LOG):
        return None, None
    t = open(LOG, "rb").read().decode("utf-8", errors="ignore")
    lines = [l for l in t.split("\n") if "No textures found" in l]
    total = len(lines)
    others = sum(1 for l in lines if "Things/Special" not in l)
    return total, others


def write_mods(mods):
    """写回 ModsConfig，保留 version / knownExpansions / 其它字段"""
    import xml.etree.ElementTree as ET
    raw = open(CONFIG, "rb").read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    r = ET.fromstring(raw.decode("utf-8-sig"))
    am = r.find("activeMods")
    if am is None:
        raise RuntimeError("ModsConfig 里没有 activeMods")
    for li in list(am):
        am.remove(li)
    for m in mods:
        ET.SubElement(am, "li").text = m
    decl = '<?xml version="1.0" encoding="utf-8"?>\n'
    data = (decl + ET.tostring(r, encoding="unicode") + "\n").encode("utf-8")
    if bom:
        data = b"\xef\xbb\xbf" + data
    open(CONFIG, "wb").write(data)


def cmd_init():
    mods = read_mods()
    cand = [m for m in mods if m not in ALWAYS_ON]
    os.makedirs(BACKDIR, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    bak = os.path.join(BACKDIR, "ModsConfig.xml.全量-%s" % stamp)
    shutil.copy2(CONFIG, bak)
    st = {
        "created": datetime.datetime.now().isoformat(),
        "baseline_backup": bak,
        "all_mods": mods,
        "candidates": cand,
        # 栈：每项是「待测的候选集合」
        "stack": [cand],
        "history": [],     # [{"tested": [...], "notx": n, "verdict": "yes/no"}]
        "found": None,
    }
    save_state(st)
    print("  ✅ 初始化完成")
    print("     总模组 %d / 候选（不含 DLC/前置/本补丁）%d" % (len(mods), len(cand)))
    print("     备份 → %s" % os.path.basename(bak))
    print()
    print("  下一步：python 工具/洋红二分法.py --next")


def cmd_next():
    st = load_state()
    if not st:
        print("  ❌ 还没初始化，先跑 --init"); return
    if st.get("found"):
        print("  🎯 已定位到：%s" % ", ".join(st["found"])); return
    if not st["stack"]:
        print("  栈空了 —— 可能需要在 --result 时把「不触发」的那半再拆")
        return
    cur = st["stack"][-1]
    half = len(cur) // 2
    print("  === 第 %d 轮 ===" % (len(st["history"]) + 1))
    print("     当前待测集合 %d 个模组" % len(cur))
    if len(cur) <= 3:
        print("     ⚠ 已经很小了，可以直接逐个测：")
        for i, m in enumerate(cur):
            print("        A%d: %s" % (i + 1, m))
    else:
        print("     本轮要测的 A 组（约一半）：%d 个" % (len(cur) - half))
        for m in cur[:len(cur) - half]:
            print("        %s" % m)
        print("     B 组（另一半，保留判断力）：%d 个" % half)
    print()
    print("  下一步：")
    print("     1) 关掉游戏")
    print("     2) python 工具/洋红二分法.py --apply A")
    print("     3) 启动游戏（带 -quicktest），等 ExecuteWhenFinished")
    print("     4) python 工具/洋红二分法.py --read")
    print("     5) python 工具/洋红二分法.py --result yes|no")


def cmd_apply(which):
    st = load_state()
    if not st:
        print("  ❌ 还没初始化"); return
    if game_running():
        print("  🔴 游戏正在运行 —— 先关掉再改 ModsConfig"); return
    cur = st["stack"][-1]
    half = len(cur) // 2
    a_group = cur[:len(cur) - half]
    b_group = cur[len(cur) - half:]
    if which.upper() == "A":
        group = a_group
    elif which.upper() == "B":
        group = b_group
    else:
        print("  ❌ which 只能是 A 或 B"); return
    mods = list(ALWAYS_ON) + group
    # 保持原加载顺序
    order = {m: i for i, m in enumerate(st["all_mods"])}
    mods.sort(key=lambda m: order.get(m, 10**9))
    os.makedirs(BACKDIR, exist_ok=True)
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    shutil.copy2(CONFIG, os.path.join(BACKDIR, "ModsConfig.xml.测%s前-%s" % (which.upper(), stamp)))
    write_mods(mods)
    print("  ✅ 已应用 %s 组：%d 个模组（含 DLC/前置/本补丁）" % (which.upper(), len(mods)))
    print("     ⚠ 记住：测完要 --restore 或继续 --result 推进")


def cmd_read():
    total, others = measure_notx()
    if total is None:
        print("  ❌ 日志不存在"); return
    print("  === 本轮读数 ===")
    print("     No textures found 总数        = %d" % total)
    print("     其中 Things/Special（光效）     = %d" % (total - others))
    print("     **判据：除 Things/Special 之外 = %d**" % others)
    print()
    print("     判定：%s" % ("🔴 会触发（>0）" if others > 0 else "✅ 不触发（==0）"))
    print()
    print("  下一步：python 工具/洋红二分法.py --result %s" % ("yes" if others > 0 else "no"))


def cmd_result(verdict):
    st = load_state()
    if not st:
        print("  ❌ 还没初始化"); return
    cur = st["stack"].pop()
    half = len(cur) // 2
    a_group = cur[:len(cur) - half]
    b_group = cur[len(cur) - half:]
    v = verdict.lower() in ("yes", "y", "1", "true")
    st["history"].append({"tested": a_group, "count": len(a_group), "verdict": "yes" if v else "no"})
    if v:
        # A 组会触发 → 缩小到 A
        nxt = a_group
    else:
        # A 组不触发 → 缩小到 B
        nxt = b_group
    if len(nxt) <= 3:
        st["found"] = nxt
        save_state(st)
        print("  🎯 已缩小到 %d 个：" % len(nxt))
        for m in nxt:
            print("     %s" % m)
        print()
        print("  下一步：逐个验证（每次只留 1 个候选 + DLC/前置）")
        print("     或 python 工具/洋红二分法.py --status 看完整历史")
    else:
        st["stack"].append(nxt)
        save_state(st)
        print("  ✅ 已推进：下一轮待测 %d 个" % len(nxt))
        print("  下一步：python 工具/洋红二分法.py --next")


def cmd_restore():
    st = load_state()
    if not st:
        print("  ❌ 还没初始化"); return
    if game_running():
        print("  🔴 游戏正在运行 —— 先关掉"); return
    shutil.copy2(st["baseline_backup"], CONFIG)
    mods = read_mods()
    print("  ✅ 已恢复全量配置（%d 个模组）" % len(mods))
    print("     来源：%s" % os.path.basename(st["baseline_backup"]))


def cmd_status():
    st = load_state()
    if not st:
        print("  ❌ 还没初始化"); return
    print("  === 洋红二分法状态 ===")
    print("     创建时间       : %s" % st["created"])
    print("     总模组         : %d" % len(st["all_mods"]))
    print("     候选（可二分）  : %d" % len(st["candidates"]))
    print("     已完成轮数     : %d" % len(st["history"]))
    print()
    if st["history"]:
        print("     历史：")
        for i, h in enumerate(st["history"], 1):
            print("        %2d) 测 %-4d 个 → %s" % (i, h["count"], "会触发" if h["verdict"] == "yes" else "不触发"))
    print()
    if st.get("found"):
        print("     🎯 已定位：%s" % ", ".join(st["found"]))
    else:
        cur = st["stack"][-1] if st["stack"] else []
        print("     当前待测 %d 个" % len(cur))
        print("     实际剩 %d 轮（log2）" % (max(1, (len(cur) - 1).bit_length())))


if __name__ == "__main__":
    a = sys.argv[1] if len(sys.argv) > 1 else ""
    if a == "--init":
        cmd_init()
    elif a == "--next":
        cmd_next()
    elif a == "--apply":
        cmd_apply(sys.argv[2] if len(sys.argv) > 2 else "")
    elif a == "--read":
        cmd_read()
    elif a == "--result":
        cmd_result(sys.argv[2] if len(sys.argv) > 2 else "")
    elif a == "--restore":
        cmd_restore()
    elif a == "--status":
        cmd_status()
    else:
        print("用法：--init / --next / --apply A|B / --read / --result yes|no / --restore / --status")
