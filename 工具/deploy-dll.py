#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""deploy-dll.py · 把仓库里的 DLL/About/Languages 部署到 1.7 与 1.6 两个副本。

## 为什么单独做一个

游戏运行时 DLL 被占用（`Device or resource busy`），改不了。
所以本脚本**先检查游戏是否在跑**：在跑就明确告诉你「关掉游戏再来」，
而不是让你对着一串 `cp: Device or resource busy` 猜。

## 用法

    python 工具/deploy-dll.py            # 只检查，不写
    python 工具/deploy-dll.py --write    # 真部署

## 部署什么

| 文件 | 1.7 | 1.6 |
|---|---|---|
| `bin/Release/Assemblies/GNH.LocalFixes.dll` | ✅ | ✅ |
| `About/About.xml` | ✅ | ✅ |
| `Languages/{S,T,E}/Keyed/GNH_LocalFixes.xml` | ✅ | ✅ |
| `README.md` / `技术说明.md` / `LICENSE` | ✅ | ✅ |

⚠ 2026-11-16 订正（审查 D-08）：上面那三个文档类文件原先**从不部署**，
部署侧长期停在旧版（实测两个环境的 hash 都与仓库不同）。
玩家从工坊下载后看到的就是它们，读到的却是旧说明。

⚠ **2026-11-29 订正：`Patches/` 现在也部署了。**
     旧说明写的是「那是仓库与部署共享的同一份」——**这个假设是错的**：
     `D:\steam\...\Mods\模组兼容修复补丁\Patches` 与 `D:\RimWorld-1.6\Mods\...\Patches`
     是**两个独立目录**。实测 1.6 侧停在 21/22 个文件与仓库不同
     （差的是 `038ae1a` 那次「22 个 XML 补全文件名职责」加的 2 行注释 —— 语义无差，但字节不一致），
     而 1.7 侧 22/22 一致。既然本脚本负责「让两个环境都跟上仓库」，Patches 必须一起管。
"""
import os, sys, shutil, subprocess, hashlib

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)

TARGETS = [
    (r"D:\steam\steamapps\common\RimWorld\Mods\模组兼容修复补丁", '1.7'),
    (r"D:\RimWorld-1.6\Mods\模组兼容修复补丁", '1.6'),
]

SRC_DLL = os.path.join(ROOT, 'bin', 'Release', 'Assemblies', 'GNH.LocalFixes.dll')
SRC_AB = os.path.join(ROOT, 'About', 'About.xml')
LANGS = ('ChineseSimplified', 'ChineseTraditional', 'English')

WRITE = '--write' in sys.argv


def sha(p):
    return hashlib.sha256(open(p, 'rb').read()).hexdigest()


def game_running():
    try:
        r = subprocess.run(['tasklist'], capture_output=True, text=True, errors='ignore')
        return 'RimWorld.exe' in (r.stdout or '')
    except Exception:
        return False


print(f"仓库 DLL: {os.path.getsize(SRC_DLL):,} B" if os.path.exists(SRC_DLL) else "❌ 仓库 DLL 不存在（先编译）")
if not os.path.exists(SRC_DLL):
    sys.exit(1)

running = game_running()
print(f"游戏进程: {'**正在运行**（DLL 会被占用）' if running else '未运行'}")

total = miss = same = diff = 0
for d, label in TARGETS:
    if not os.path.isdir(d):
        print(f"  ⚠ [{label}] 目标目录不存在：{d}")
        continue
    pairs = [(SRC_DLL, os.path.join(d, 'Assemblies', 'GNH.LocalFixes.dll')),
             (SRC_AB, os.path.join(d, 'About', 'About.xml'))]
    # 2026-11-16 加（审查 D-08）：文档也是发布内容 ——
    # 玩家从工坊下载后会在模组目录里看到它们，而它们此前从不部署，
    # 于是部署侧长期停在旧版（实测两个环境的 README / 技术说明 hash 都与仓库不同）。
    for _doc in ('README.md', '技术说明.md', 'LICENSE'):
        _s = os.path.join(ROOT, _doc)
        if os.path.exists(_s):
            pairs.append((_s, os.path.join(d, _doc)))
    for L in LANGS:
        pairs.append((os.path.join(ROOT, 'Languages', L, 'Keyed', 'GNH_LocalFixes.xml'),
                      os.path.join(d, 'Languages', L, 'Keyed', 'GNH_LocalFixes.xml')))
    # 2026-11-29 加：Patches/ 也要部署（1.6 与 1.7 是两个独立目录，不共享）
    _pdir = os.path.join(ROOT, 'Patches')
    if os.path.isdir(_pdir):
        for _n in sorted(os.listdir(_pdir)):
            if _n.lower().endswith('.xml'):
                pairs.append((os.path.join(_pdir, _n), os.path.join(d, 'Patches', _n)))
    for src, dst in pairs:
        if not os.path.exists(src):
            miss += 1
            print(f"  ⚠ [{label}] 源缺失：{os.path.relpath(src, ROOT)}")
            continue
        total += 1
        if os.path.exists(dst) and sha(src) == sha(dst):
            same += 1
            continue
        diff += 1
        if not WRITE:
            continue
        try:
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copy2(src, dst)
        except PermissionError:
            print(f"  ❌ [{label}] 写不进去（被占用）：{os.path.basename(dst)} —— 请先关游戏")
            continue
        except Exception as ex:
            print(f"  ❌ [{label}] {os.path.basename(dst)}：{ex}")
            continue
        ok = sha(src) == sha(dst)
        print(f"  {'✅' if ok else '❌'} [{label}] {os.path.basename(dst)}")

print(f"\n文件 {total} 个：一致 {same} / 需更新 {diff} / 源缺失 {miss}")
if diff and not WRITE:
    if running:
        print("\n⚠ 游戏正在运行 —— 先关掉游戏，再加 --write 部署（DLL 会被占用）。")
    else:
        print("\n加 --write 才会真部署。")
    # 2026-11-17 本轮加：--check 模式给闸门用（有差异就 exit 1）。
    # 起因：README.md 这类文档改了仓库却没部署，是**最容易漏**的一步 ——
    # 本轮就是这样（先改了 README，跑全量回归全绿，但部署目录里还是旧的）。
    # 有了这个开关，full-regression 才能把「仓库 ↔ 两个部署目录」也纳入必过项。
    # 2026-11-17 本轮加：部署目录里的开发过程垃圾也计入 --check 失败。
    # 姊妹仓库（NMM 汉化）实测有 14 个 .bak-*（同步脚本自己写进部署目录的备份），
    # 因为「.bak 被豁免 + 多余不算失败」两条叠在一起，躺了几个月没人发现。
    # 本仓库的 deploy-dll.py 不写备份，目前两环境都是 0 个；这条是给未来兜底的。
    import os as _os
    _JUNK = ('.bak', '.bak-sync', '.orig', '.tmp', '.old', '.rej')
    _junk = []
    for _t, _label in TARGETS:
        for _dp, _dn, _fns in _os.walk(_t):
            for _fn in _fns:
                if _fn.lower().endswith(_JUNK):
                    _junk.append(_os.path.join(_dp, _fn))
    if _junk:
        print("\n⚠ 部署目录里有开发过程垃圾 %d 个：" % len(_junk))
        for _j in _junk[:10]:
            print("   " + _j)
        if '--check' in sys.argv:
            print("❌ --check：部署目录不干净")
            sys.exit(1)
    if '--check' in sys.argv and (diff or miss):
        print("❌ --check：存在未部署的差异")
        sys.exit(1)
elif WRITE:
    print("\n✅ 部署完成" if diff == 0 or not running else "\n⚠ 部分文件因占用未写入")
