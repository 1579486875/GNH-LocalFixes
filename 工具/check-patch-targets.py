# -*- coding: utf-8 -*-
r"""闸门：XML 补丁里 `defName="X"` 引用的目标，在 1.7 与 1.6 两个环境里是否存在。

## 为什么

`verify-patches.py` 只查 XML 结构（注释里的 `--`、`MayRequire` 守卫、`success` 等），
**不查「这个 defName 到底有没有」**。而写在 XPath 里的 `defName="X"` 如果目标不存在，
补丁会**静默不生效**（`PatchOperation` 的 XPath 匹配到 0 个节点不是错误）。

这类问题：
- 不报红字（除非补丁带 `success="Normal"`）
- 不进 `loadErrors`
- 只有人拿着清单一条条核才发现

## 两级判据（这是本脚本的关键设计）

| 情况 | 判定 | 理由 |
|---|---|---|
| **1.7 下找不到** | ❌ 缺陷 | 1.7 是主环境，目标模组装在那儿 |
| **1.6 下找不到** | ⚠ 提示 | 1.6 副本只有 339 个模组目录，缺的多数是「1.6 副本里根本没装那个模组」 |

把 1.6 的缺失一律当缺陷会产出大量假阳性；一律不管又会漏掉真的跨版本改名。

## 用法

    python 工具/check-patch-targets.py            # 只报缺陷 + 1.6 提示汇总
    python 工具/check-patch-targets.py -v         # 逐条列出

退出码：0 = 1.7 下全部可达；1 = 1.7 下有缺失
"""
import os
import re
import sys
import xml.etree.ElementTree as ET

try:
    sys.stdout.reconfigure(encoding='utf-8')
except Exception:
    pass

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATCHES = os.path.join(REPO, 'Patches')

ENVS = {
    '1.7': [r'D:\steam\steamapps\common\RimWorld\Data',
            r'D:\steam\steamapps\common\RimWorld\Mods',
            r'D:\steam\steamapps\workshop\content\294100'],
    '1.6': [r'D:\RimWorld-1.6\Data',
            r'D:\RimWorld-1.6\Mods'],
}

DEFNAME = re.compile(r'<(?:defName|Name)>\s*([^<\s]+)\s*</(?:defName|Name)>')
REF = re.compile(r'defName\s*=\s*"([^"]+)"')

# 2027-01-01 实证：第三方模组升级重构后仅在旧版中存在、且补丁自身已带守卫自动让路的向下兼容保留项。
LEGACY_COMPAT_REFS = {
    'TwilightChastityTechnology_TTChastityBelt': 'RJW_玩法_缇瓦莱特贞操科技已于2026-12-31重命名为BasicChastityKit；ConfigErrorCleanup保留兼容旧版并记入§3b待拍板',
    'TwilightChastityTechnology_TTChastityBra': 'RJW_玩法_缇瓦莱特贞操科技已于2026-12-31重命名为BasicChastityKit；ConfigErrorCleanup保留兼容旧版并记入§3b待拍板',
}


def index(roots):
    names = set()
    for root in roots:
        if not os.path.isdir(root):
            continue
        for dp, dn, fns in os.walk(root):
            # 版本段过滤：只认当前版本目录（模板 §24）
            low = dp.replace('/', '\\').lower()
            if any(('\\%s\\' % v) in low + '\\'
                   for v in ('1.3', '1.4', '1.5')) and '\\1.6\\' not in low and '\\1.7\\' not in low:
                continue
            for fn in fns:
                if not fn.lower().endswith('.xml'):
                    continue
                try:
                    t = open(os.path.join(dp, fn), 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                for m in DEFNAME.finditer(t):
                    names.add(m.group(1))
    return names


def main():
    verbose = '-v' in sys.argv
    # 2026-11-17 加：环境缺失按 skip 处理（exit 0），不按失败处理。
    # 判据依赖本机装没装 RimWorld。按失败处理会让换台机器 / 别人的 CI 永远红 ——
    # 那不是代码问题。但必须明确打印「本项未核」，不能静默通过。
    if not os.path.isdir(ENVS['1.7'][0]):
        print('⏭ 跳过：找不到 1.7 游戏目录')
        print('   %s' % ENVS['1.7'][0])
        print('   本项**未核**（不是通过）。')
        return 0
    files = sorted(f for f in os.listdir(PATCHES) if f.lower().endswith('.xml'))
    refs = {}
    provided = set()
    for f in files:
        t = open(os.path.join(PATCHES, f), 'rb').read().decode('utf-8-sig')
        for m in REF.finditer(t):
            refs.setdefault(m.group(1), set()).add(f)
        # 2026-12-17：补丁自身在 <value> 里新增的 Def（如为缺失的 ApparelLayerDef、DamageDef 兜底）
        # 也会以 <defName>X</defName> 形式出现在补丁文件里；它们不是对外部目标的存在性引用。
        # 经 GLM 红队建议收紧：只解析真正的 <value> 子树，注释或 XPath 字面文本一律不算自产。
        try:
            root = ET.fromstring(t)
            for value in root.iter('value'):
                for el in value.iter():
                    if el.tag in ('defName', 'Name') and el.text and el.text.strip():
                        provided.add(el.text.strip())
        except ET.ParseError as ex:
            print('⚠ 无法解析补丁 XML（不计自产定义）：%s：%s' % (f, ex))
    # 2026-12-29：仅豁免 PatchOperationConditional 且自带 <nomatch> 子节点的直接 <xpath> 中的 defName
    # —— 那类节点恰恰表示「它不存在时才进入 nomatch 执行修复（存在则自动让路）」，不要求在 1.7 中存在。
    absent_guards = set()
    for f in files:
        ft = open(os.path.join(PATCHES, f), 'rb').read().decode('utf-8-sig')
        try:
            root = ET.fromstring(ft)
            for el in root.iter():
                if el.attrib.get('Class') == 'PatchOperationConditional' and el.find('nomatch') is not None:
                    xp = el.find('xpath')
                    if xp is not None and xp.text:
                        for m in REF.finditer(xp.text):
                            absent_guards.add(m.group(1))
        except ET.ParseError:
            pass
    self_refs = sorted(set(refs) & provided)
    if self_refs:
        print('Patches 自产定义（由本补丁在 <value> 中新增，不要求外部预存）：%s' % ', '.join(self_refs))
    # 只有该 defName 仅出现在缺席守卫里（未在非守卫位置出现）时才豁免；避免掩盖真实缺失。
    guard_only = set()
    for name in sorted(absent_guards):
        only_guard = True
        for f in refs.get(name, ()):
            ft = open(os.path.join(PATCHES, f), 'rb').read().decode('utf-8-sig')
            try:
                root = ET.fromstring(ft)
            except ET.ParseError:
                only_guard = False
                break
            for el in root.iter():
                if el.tag == 'xpath' and el.text and name in REF.findall(el.text):
                    # 找到父元素
                    parent = next((pa for pa in root.iter() if el in list(pa)), None)
                    if parent is None or parent.attrib.get('Class') != 'PatchOperationConditional' or parent.find('nomatch') is None:
                        # 如果是 nomatch 内层 Remove 的 xpath，同样属于「仅当缺失时清理死引用」
                        if parent is None or parent.attrib.get('Class') != 'PatchOperationRemove':
                            only_guard = False
                            break
            if not only_guard:
                break
        if only_guard:
            guard_only.add(name)
    if guard_only:
        print('Patches 缺席守卫豁免（仅当 X 不存在时才进入 nomatch/清理死引用）：%s' % ', '.join(sorted(guard_only)))
    refs = {k: v for k, v in refs.items() if k not in provided and k not in guard_only}

    print('Patches：%d 个文件 / %d 个唯一 defName 引用' % (len(files), len(refs)))
    idx = {}
    for env, roots in ENVS.items():
        idx[env] = index(roots)
        print('  %s 环境 defName 索引：%d' % (env, len(idx[env])))

    bad7, legacy7, miss6 = [], [], []
    for name in sorted(refs):
        if name not in idx['1.7']:
            if name in LEGACY_COMPAT_REFS:
                legacy7.append(name)
            else:
                bad7.append(name)
        if name not in idx['1.6']:
            miss6.append(name)

    if legacy7:
        print('\n=== 1.7 旧版向下兼容保留（已豁免，记入 §3b 待拍板）===')
        for n in legacy7:
            print('  ⏭ %-46s ← %s | %s' % (n, ', '.join(sorted(refs[n])), LEGACY_COMPAT_REFS[n]))

    print('\n=== 1.7 下找不到（缺陷）===')
    if bad7:
        for n in bad7:
            print('  ❌ %-46s ← %s' % (n, ', '.join(sorted(refs[n]))))
    else:
        print('  ✅ 全部 %d 个都能在 1.7 环境里找到' % len(refs))

    print('\n=== 1.6 下找不到（提示 —— 多半是 1.6 副本没装那个模组）===')
    print('  共 %d 个' % len(miss6))
    if verbose:
        for n in miss6:
            print('  · %-46s ← %s' % (n, ', '.join(sorted(refs[n]))))
    elif miss6:
        print('  ' + ', '.join(miss6[:12]) + ('…' if len(miss6) > 12 else ''))

    print('\n' + '=' * 74)
    if bad7:
        print('❌ 1.7 下有 %d 个 defName 引用不可达 —— 那些补丁会静默不生效' % len(bad7))
        return 1
    print('✅ 1.7 下全部可达')
    return 0


if __name__ == '__main__':
    sys.exit(main())
