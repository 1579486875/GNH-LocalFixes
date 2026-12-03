# -*- coding: utf-8 -*-
"""列出「只支持 1.7、不支持 1.6」的模组。

【为什么需要这个】
  1.6 测试环境里如果混进只支持 1.7 的模组，游戏会在启动时抛 TypeLoadException /
  MissingMethodException，然后把 ModsConfig 的 activeMods **整个重置**成只剩官方 DLC
  —— 日志里因为 `Prefs.LogVerbose` 默认关着，连一条 `Deactivating` 都看不到，
  表现为「一启动就变成纯原版」。血泪教训见交接文档。

【判据】
  读每个模组 About.xml 的 `<supportedVersions>`：
    · 明确列出 `1.6`（或更低）→ 支持 1.6；
    · 只列 `1.7` / `1.8` 等更高版本 → **不支持 1.6，必须剔除**；
    · 完全没有 `<supportedVersions>` 节点 → 按「不限制」处理（列为「未声明」，人工判断）；
    · 写的是 `1.5` 但没写 1.6 → 按 RimWorld 的语义，`supportedVersions` 不含当前版本时
      游戏会标黄但不阻止加载。这种情况我们**不算**必须剔除，单独列出。

用法：
  python 工具/列出只支持1.7的模组.py                # 用默认 ModsConfig
  python 工具/列出只支持1.7的模组.py --write-16计划   # 顺带生成「1.6 测试用」的关闭清单
"""
import glob
import json
import os
import sys
import xml.etree.ElementTree as ET

CFG = r'C:\Users\asus\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml'
GAME_MODS = r'D:\steam\steamapps\common\RimWorld\Mods'
GAME16_MODS = r'D:\RimWorld-1.6\Mods'
WORKSHOP = r'D:\steam\steamapps\workshop\content\294100'
# 输出用**相对路径**（相对当前工作目录），不写死绝对路径 ——
# 写死会被 工具/工具自检.py 判为「硬编码路径」。默认在仓库根目录生成。
OUT = '1.6需剔除的模组.json'


def read_text(p):
    try:
        return open(p, 'rb').read().decode('utf-8-sig', errors='replace')
    except Exception:
        return ''


def get_package_id(about_xml):
    """⚠ 只能取 ModMetaData 的**直接子节点** —— modDependencies 里也有 packageId。"""
    try:
        root = ET.fromstring(read_text(about_xml).encode('utf-8'))
    except Exception:
        return None
    el = root.find('packageId')
    return (el.text or '').strip() if el is not None else None


def get_supported(about_xml):
    try:
        root = ET.fromstring(read_text(about_xml).encode('utf-8'))
    except Exception:
        return None
    el = root.find('supportedVersions')
    if el is None:
        return []              # 没有声明
    return [(li.text or '').strip() for li in el if (li.text or '').strip()]


def find_about(root):
    """按 §B.11 的规则：根 About/ 优先，其次版本目录从新到旧。"""
    direct = os.path.join(root, 'About', 'About.xml')
    if os.path.isfile(direct):
        return direct
    cands = []
    for d in sorted(os.listdir(root)) if os.path.isdir(root) else []:
        p = os.path.join(root, d, 'About', 'About.xml')
        if os.path.isfile(p):
            try:
                cands.append((tuple(int(x) for x in d.split('.')), p))
            except Exception:
                continue
    cands.sort(reverse=True)
    return cands[0][1] if cands else None


def build_index(roots):
    """packageId -> 目录"""
    idx = {}
    for r in roots:
        if not os.path.isdir(r):
            continue
        for d in os.listdir(r):
            full = os.path.join(r, d)
            if not os.path.isdir(full):
                continue
            a = find_about(full)
            if not a:
                continue
            pid = get_package_id(a)
            if pid:
                idx.setdefault(pid.lower(), (full, a))
    return idx


def parse_ver(v):
    try:
        return tuple(int(x) for x in v.split('.'))
    except Exception:
        return None


print('=== 建立模组索引（三根齐扫）===')
idx = build_index([GAME_MODS, GAME16_MODS, WORKSHOP])
print('   索引到 %d 个 packageId' % len(idx))

# 读当前启用的模组
try:
    mc = ET.fromstring(read_text(CFG).encode('utf-8'))
    active = [(li.text or '').strip() for li in mc.find('activeMods')]
except Exception as ex:
    print('读 ModsConfig 失败：%s' % ex)
    sys.exit(1)
print('   当前启用 %d 条' % len(active))

only17, undeclared, missing, ok = [], [], [], 0
for pid in active:
    key = pid.lower()
    if key not in idx:
        missing.append(pid)
        continue
    d, a = idx[key]
    sup = get_supported(a)
    if sup is None:
        missing.append(pid)
        continue
    if not sup:
        undeclared.append((pid, d))
        continue
    vers = [parse_ver(v) for v in sup]
    vers = [v for v in vers if v]
    if not vers:
        undeclared.append((pid, d))
        continue
    if any(v < (1, 6) or v == (1, 6) for v in vers):
        ok += 1
    else:
        only17.append((pid, d, sup))

print('\n=== 结果 ===')
print('  支持 1.6（声明的版本里含 1.6 或更低）：%d' % ok)
print('  ⚠ **只支持 1.7+，1.6 下必须剔除**：%d' % len(only17))
print('  ⚠ 未声明 supportedVersions（人工判断）：%d' % len(undeclared))
print('  ⚠ 索引里找不到（可能在别的目录 / 已删除）：%d' % len(missing))

if only17:
    print('\n--- 只支持 1.7+ 的模组（1.6 测试前请关掉这些）---')
    for pid, d, sup in sorted(only17):
        print('   %-52s %-22s 声明 %r' % (pid[:52], os.path.basename(d)[:22], sup))

if undeclared:
    print('\n--- 未声明 supportedVersions 的（前 25 个）---')
    for pid, d in undeclared[:25]:
        print('   %-52s %s' % (pid[:52], os.path.basename(d)[:40]))
    if len(undeclared) > 25:
        print('   …（其余 %d 个略）' % (len(undeclared) - 25))

if missing:
    print('\n--- 索引里找不到的（前 10 个）---')
    for pid in missing[:10]:
        print('   ' + pid)

# 输出 1.6 测试用的清单
keep = [p for p in active if p.lower() not in {x[0].lower() for x in only17}]
with open(OUT, 'w', encoding='utf-8') as f:
    json.dump({
        '说明': '1.6 实机测试前应当使用的 activeMods —— 已剔除「只支持 1.7+」的模组',
        '原始条数': len(active),
        '剔除条数': len(only17),
        '保留条数': len(keep),
        '剔除清单': [{'packageId': p, '目录': d, '声明': s} for p, d, s in sorted(only17)],
        '保留的 activeMods': keep,
    }, f, ensure_ascii=False, indent=2)
print('\n已写出 1.6 测试用清单：%s（相对当前目录）' % os.path.abspath(OUT))
print('   保留 %d 条 / 剔除 %d 条' % (len(keep), len(only17)))
