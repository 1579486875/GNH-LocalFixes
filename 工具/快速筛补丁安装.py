#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
快速筛：dll 里有没有「Harmony 补丁安装」的痕迹

## 为什么用「字符串表」而不是反编译

反编译一个 dll 要加载整个 assembly（`RigorMortis.dll` 有 523 类型 / 2058 方法），
**8 个 dll 逐个反编译很慢**。

**字符串表是「元数据里的 #Strings 堆」** ——
如果 dll 里调用了 `Harmony.PatchAll()`，`#Strings` 堆里**必然有** `PatchAll` 这个 MemberRef 名字，
以及 `HarmonyLib` 这个命名空间/程序集名。

**所以「字符串表里没有 `PatchAll` 也没有 `HarmonyLib`」= 这个 dll 不可能装补丁。**

## 判据

| #Strings 里有 | 含义 |
|---|---|
| `HarmonyLib` + `PatchAll` | **很可能**装了补丁（还要看是不是真的调用） |
| `HarmonyLib` 但没有 `PatchAll` | 可能只用 `[HarmonyPatch]` 标注、靠别人 `PatchAll` 装 |
| **两个都没有** | **不可能装补丁** —— 这就是 `FollowMe.dll` 的情况 |

## 用法

```bash
python 工具/快速筛补丁安装.py
```
"""

import os
import re
import sys
import struct

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))   # 仓库根
WORKSPACE = os.path.dirname(os.path.dirname(ROOT))                    # E:\TAML
MODS_DIR = os.path.join(WORKSPACE, "GNH-RimWorld-LocalBranches", "mods")
# 独立仓库里也有带 dll 的，一并筛
EXTRA = [
    os.path.join(WORKSPACE, "床铺增益建筑通用兼容-Universal Bed Facility Compatibility"),
    os.path.join(WORKSPACE, "NudityMattersMoreOpinions-CN"),
    os.path.join(WORKSPACE, "RJW寄生虫-中文补全"),
]


def read_strings_heap(path):
    """从 PE/CLI 元数据里读出 #Strings 堆，返回里面的字符串集合。

    不依赖第三方库：手工解析 PE → CLI header → metadata root → stream headers。
    """
    with open(path, "rb") as f:
        data = f.read()

    if data[:2] != b"MZ":
        return set()
    pe_off = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe_off:pe_off + 4] != b"PE\0\0":
        return set()

    # COFF header
    coff = pe_off + 4
    n_sections = struct.unpack_from("<H", data, coff + 2)[0]
    opt_size = struct.unpack_from("<H", data, coff + 16)[0]
    opt = coff + 20
    magic = struct.unpack_from("<H", data, opt)[0]
    # PE32 = 0x10B, PE32+ = 0x20B
    dd_off = opt + (96 if magic == 0x10B else 112)
    # DataDirectory[14] = CLI header
    cli_rva = struct.unpack_from("<I", data, dd_off + 14 * 8)[0]
    if cli_rva == 0:
        return set()

    sec_off = opt + opt_size
    sections = []
    for i in range(n_sections):
        s = sec_off + i * 40
        vsize, vaddr, rawsize, rawptr = struct.unpack_from("<IIII", data, s + 8)
        sections.append((vaddr, vsize, rawptr, rawsize))

    def rva_to_off(rva):
        for vaddr, vsize, rawptr, rawsize in sections:
            if vaddr <= rva < vaddr + max(vsize, rawsize):
                return rawptr + (rva - vaddr)
        return None

    cli = rva_to_off(cli_rva)
    if cli is None:
        return set()
    # CLI header: cb(4) major(2) minor(2) mdRva(4) mdSize(4) ...
    md_rva = struct.unpack_from("<I", data, cli + 8)[0]
    md = rva_to_off(md_rva)
    if md is None:
        return set()

    if data[md:md + 4] != b"BSJB":
        return set()

    # Metadata root: sig(4) major(2) minor(2) reserved(4) verLen(4) ver(...) flags(2) nStreams(2)
    ver_len = struct.unpack_from("<I", data, md + 12)[0]
    p = md + 16 + ver_len
    p += 2      # flags
    n_streams = struct.unpack_from("<H", data, p)[0]
    p += 2

    heap = None
    for _ in range(n_streams):
        off = struct.unpack_from("<I", data, p)[0]
        size = struct.unpack_from("<I", data, p + 4)[0]
        p += 8
        name_end = data.index(b"\0", p)
        name = data[p:name_end].decode("ascii", errors="ignore")
        # 名字按 4 字节对齐
        p = name_end + 1
        while (p - (md + 16 + ver_len + 4)) % 4:
            p += 1
        if name == "#Strings":
            heap = (md + off, size)
            break

    if heap is None:
        return set()

    start, size = heap
    raw = data[start:start + size]
    return set(x.decode("utf-8", errors="ignore") for x in raw.split(b"\0") if x)


def check(path):
    s = read_strings_heap(path)
    has_hl = "HarmonyLib" in s
    has_pa = "PatchAll" in s
    has_hp = "HarmonyPatch" in s
    has_h = "Harmony" in s
    return has_hl, has_pa, has_hp, has_h, len(s)


_CACHE = {}


def s_check(path):
    """返回字符串表集合（带缓存，避免重复解析）。"""
    if path not in _CACHE:
        _CACHE[path] = read_strings_heap(path)
    return _CACHE[path]


def main():
    targets = []
    if os.path.isdir(MODS_DIR):
        for n in sorted(os.listdir(MODS_DIR)):
            p = os.path.join(MODS_DIR, n)
            if not os.path.isdir(p):
                continue
            for root, dirs, files in os.walk(p):
                if ".git" in root or "Source" in root:
                    continue
                # 只看 1.7 / 1.6 / 无版本 的 Assemblies
                if os.path.basename(root) != "Assemblies":
                    continue
                # 跳过旧版本目录（1.0~1.5）
                segs = root.replace("\\", "/").split("/")
                ver = None
                for x in segs:
                    if re.match(r"^\d+\.\d+$", x):
                        ver = x
                if ver and ver not in ("1.6", "1.7"):
                    continue
                for f in files:
                    if f.endswith(".dll") and not f.startswith("0Harmony"):
                        targets.append((n, os.path.join(root, f)))
    for e in EXTRA:
        if not os.path.isdir(e):
            continue
        for root, dirs, files in os.walk(e):
            if ".git" in root or "Source" in root:
                continue
            if os.path.basename(root) != "Assemblies":
                continue
            segs = root.replace("\\", "/").split("/")
            ver = None
            for x in segs:
                if re.match(r"^\d+\.\d+$", x):
                    ver = x
            if ver and ver not in ("1.6", "1.7"):
                continue
            for f in files:
                if f.endswith(".dll") and not f.startswith("0Harmony"):
                    targets.append((os.path.basename(e), os.path.join(root, f)))

    print("  %-40s %-30s %-6s %-7s %-8s %s" % ("模组", "dll", "Harmony", "PatchAll", "HarmonyPatch", "判定"))
    print("  " + "-" * 118)
    warn = []
    for mod, p in targets:
        hl, pa, hp, h, n = check(p)
        single = "Patch" in s_check(p)      # Harmony.Patch(...) 单方法补丁
        if pa:
            verd = "✅ PatchAll"
        elif hp:
            verd = "✅ [HarmonyPatch] 类（靠别人 PatchAll）"
        elif single and (hl or h):
            verd = "✅ Harmony.Patch 单方法"
        elif hl or h:
            verd = "⚠ 引用 Harmony 但没找到安装调用"
            warn.append((mod, p))
        else:
            verd = "（不涉及 Harmony）"
        print("  %-40s %-30s %-6s %-7s %-8s %s" % (
            mod[:38], os.path.basename(p)[:28],
            "✓" if hl else "·", "✓" if pa else "·", "✓" if hp else "·", verd))

    print()
    if warn:
        print("  ⚠ 需要细看的 %d 个：" % len(warn))
        for mod, p in warn:
            print("     %s → %s" % (mod, p))
    else:
        print("  ✅ 没有可疑项")
    return 0


if __name__ == "__main__":
    sys.exit(main())
