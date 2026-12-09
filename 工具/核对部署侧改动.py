# -*- coding: utf-8 -*-
"""核对部署侧改动是否还在（对照《部署侧改动清单》）

用途：重装模组 / Steam 更新 / 手动覆盖之后，跑一遍确认那几处修复没被冲掉。
退出码：全部在位 → 0；有缺失 → 1
"""
import os
import sys
import xml.etree.ElementTree as ET

MARK = 'PubicHair'


def _lp(p):
    ap = os.path.abspath(p)
    return ap if ap.startswith('\\\\?\\') else '\\\\?\\' + ap


def read(p):
    return open(_lp(p), 'rb').read().decode('utf-8-sig', errors='ignore')


# ── 检查项：(名称, 类型, 路径, 期望)
CHECKS = [
    # ① LT：文件应该不存在
    ('LT 的 Stats_SexTraining.xml 已删',
     'absent',
     r'D:\steam\steamapps\common\RimWorld\Mods\RJW_玩法_缇瓦莱特贞操科技\Patches\Stats_SexTraining.xml',
     None),

    # ② Sar0 1.7 两份
    ('Sar0 PubicHair（1.7 部署 / 1.6 目录）',
     'contains',
     r'D:\steam\steamapps\common\RimWorld\Mods\RJW-Sar0-本体核心\1.6\Defs\PawnRenderNodeTagDefs.xml',
     MARK),
    ('Sar0 PubicHair（1.7 部署 / 1.7 目录）',
     'contains',
     r'D:\steam\steamapps\common\RimWorld\Mods\RJW-Sar0-本体核心\1.7\Defs\PawnRenderNodeTagDefs.xml',
     MARK),

    # ③ Sar0 1.6 副本
    ('Sar0 PubicHair（1.6 副本）',
     'contains',
     r'D:\RimWorld-1.6\Mods\RJW-Sar0-本体核心\1.6\Defs\PawnRenderNodeTagDefs.xml',
     MARK),

    # ④ WorkTab About 版本号
    ('WorkTab About 版本 1.7-fix2（1.6 副本）',
     'modversion',
     r'D:\RimWorld-1.6\Mods\WorkTab (GNH 1.7 分支)\About\About.xml',
     '1.7-fix2'),
]

print('=' * 92)
print('  部署侧改动核对（对照《部署侧改动清单-20261209.md》）')
print('=' * 92)
print()

ok = 0
bad = []

for name, kind, path, expect in CHECKS:
    exists = os.path.isfile(_lp(path))
    short = path[-58:]

    if kind == 'absent':
        good = not exists
        print('  %s %s' % ('✅' if good else '🔴', name))
        print('       %s' % short)
        if good:
            print('       状态：不存在（正确）')
            ok += 1
        else:
            print('       状态：**存在**（应该删掉；见清单 §1.1）')
            bad.append(name)
        print()
        continue

    if not exists:
        print('  🔴 %s' % name)
        print('       %s' % short)
        print('       状态：文件不存在（可能模组被重装到别的目录）')
        bad.append(name)
        print()
        continue

    if kind == 'contains':
        good = expect in read(path)
        print('  %s %s' % ('✅' if good else '🔴', name))
        print('       %s' % short)
        print('       状态：%s' % ('含 %s' % expect if good else '**缺 %s**（见清单 §1.2）' % expect))
        if good:
            ok += 1
        else:
            bad.append(name)
        print()

    elif kind == 'modversion':
        try:
            r = ET.fromstring(read(path))
            ver = (r.findtext('modVersion') or r.findtext('Version') or '').strip()
        except Exception as e:
            print('  🔴 %s' % name)
            print('       XML 解析失败：%s' % str(e)[:60])
            bad.append(name)
            print()
            continue
        good = (ver == expect)
        print('  %s %s' % ('✅' if good else '🔴', name))
        print('       %s' % short)
        print('       当前版本：%s（期望 %s）' % (ver, expect))
        if good:
            ok += 1
        else:
            bad.append(name)
        print()

print('=' * 92)
print('  结果：%d / %d 项正确' % (ok, len(CHECKS)))
if bad:
    print('  需要处理：')
    for b in bad:
        print('     - %s' % b)
    print()
    print('  处理依据见 E:\\TAML\\文档\\部署侧改动清单-20261209.md')
else:
    print('  ✅ 全部在位，部署侧改动没有被冲掉')
print('=' * 92)

sys.exit(0 if not bad else 1)
