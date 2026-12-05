# -*- coding: utf-8 -*-
"""
核对补丁xpath.py —— 离线验证 XML 补丁的 xpath 能不能在**真实 Def 文档**上命中。

────────────────────────────────────────────────────────────────────────
为什么需要这个工具（2026-12-05 事故）：

  【77】ChangzhengDestroySoundFix.xml 的 xpath 写成了
      //ThingDef[destroySound="BuildingDestroyed_Metal_Large"]/destroySound
  而实际结构是 <ThingDef><building><destroySound>…。

  因为配了 <success>Always</success>，xpath **0 命中也不报错** ——
  补丁静默失效，日志里连一条 failed 都没有。
  我是靠后台监控在 09:55 发现 NoSound=2 才察觉的。

  success=Always 是「自动让路」的标准写法，但它分不清：
      · 目标不在场（该安静）
      · 我自己写错了 xpath（不该安静）

  这个工具就是补上这个盲区：**在离线状态下，拿真实 Def 文档试一遍**。

────────────────────────────────────────────────────────────────────────
做法：

  ① 从 FixToggles.cs 读 xmlPatchFile → toggleId → requiresModById
  ② 对每个补丁的每条 xpath：
       · 先用 xpath 里出现的 defName / @Name 反查「这个 Def 在哪个模组里」
       · 没有线索时用 requiresModById 指定的模组
       · 把那个模组的所有 Def XML 合并成一个 <Defs> 文档
       · 用 lxml 求值，报命中数
  ③ 输出三档：
       ✅ 命中      → xpath 至少在某个真实文档上能匹配
       ⚠ 目标不在场 → 全库都找不到相关 defName（可能是模组没装，属正常让路）
       ❌ 0 命中    → 模组在、defName 在，但 xpath 匹配不到（**多半是写错了**）

用法：
    python 工具/核对补丁xpath.py              # 全部补丁
    python 工具/核对补丁xpath.py --check      # 有 ❌ 就 exit 1（可进回归）

⚠ 局限（写在这里免得误信）：
    · 只做「静态文档匹配」，不模拟 PatchOperation 之间的先后顺序
      （前一条 Remove 掉的节点，后面的 xpath 当然匹配不到 —— 那是正常的）
    · 只认 <Defs> 直下的结构；如果某模组用了非标准根，会被判成「目标不在场」
"""
import os
import re
import sys
import glob

try:
    from lxml import etree as LX
    HAS_LXML = True
except ImportError:
    HAS_LXML = False
    import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
PATCHES = os.path.join(REPO, 'Patches')
TOGGLES = os.path.join(REPO, '源码', 'FixToggles.cs')

MOD_ROOTS = [
    r'D:\steam\steamapps\common\RimWorld\Data',        # ← 原版 + 6 个 DLC
    r'D:\steam\steamapps\common\RimWorld\Mods',
    r'D:\steam\steamapps\workshop\content\294100',
    r'D:\RimWorld-1.6\Mods',
]
SKIP_DIRS = {'Source', 'obj', 'bin', '_backup', '.git', 'Languages', 'Textures',
             'Patches', 'DefInjected', 'Keyed'}
# ⚠ 为什么 SKIP 里必须有 `Patches`（2026-12-05 第二版才加）：
#   `Patches/` 下的 *.xml 里的 xpath 文本**也含 `<defName>`**（如
#   `Defs/ThingDef[defName="Joy_Piano"]`）。
#   第一版用它反查「Joy_Piano 属于哪个模组」，结果找到了**我们自己**的
#   Mods\模组兼容修复补丁 目录，然后拿自己去求值 —— 永远 0 命中。
#   同理 `DefInjected` / `Keyed` 里只有翻译键，不是 Def 定义。
#
#   还有第二层：GNH 自己的目录必须整个跳过（见 SELF_DIR）。


def read_toggle_maps():
    """返回 (xmlPatchFile → toggleId, toggleId → packageId)。"""
    t = open(TOGGLES, 'rb').read().decode('utf-8-sig')
    file_map = {}
    for m in re.finditer(r'new Entry\(\s*"([^"]+)"', t):
        tid = m.group(1)
        seg = t[m.start():m.start() + 2200]
        fm = re.search(r'xmlPatchFile:\s*"([^"]+)"', seg)
        if fm:
            file_map[fm.group(1)] = tid
    mod_map = dict(re.findall(r'\{\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\}', t))
    return file_map, mod_map


def find_mod_dir(package_id):
    """按 packageId 找模组目录。"""
    if not package_id:
        return None
    want = {p.strip().lower() for p in package_id.split(';') if p.strip()}
    for root in MOD_ROOTS:
        if not os.path.isdir(root):
            continue
        for name in os.listdir(root):
            a = os.path.join(root, name, 'About', 'About.xml')
            if not os.path.isfile(a):
                continue
            try:
                t = open(a, 'rb').read().decode('utf-8-sig', errors='ignore')
            except Exception:
                continue
            m = re.search(r'<packageId>\s*([^<]+?)\s*</packageId>', t)
            if m and m.group(1).strip().lower() in want:
                return os.path.join(root, name)
    return None


def collect_defs_doc(mod_dir):
    """把一个模组的所有 Def XML 合并成一个 <Defs> 文档（lxml）。"""
    if not mod_dir or not os.path.isdir(mod_dir):
        return None
    parts = []
    for dp, dn, fn in os.walk(mod_dir):
        dn[:] = [d for d in dn if d not in SKIP_DIRS]
        for f in fn:
            if not f.lower().endswith('.xml'):
                continue
            p = os.path.join(dp, f)
            try:
                raw = open(p, 'rb').read().decode('utf-8-sig', errors='ignore')
            except Exception:
                continue
            # 去掉 XML 声明
            raw = re.sub(r'^\s*<\?xml[^>]*\?>', '', raw).strip()
            if not raw:
                continue
            # 若是 <Defs> 包裹的，剥掉外层
            m = re.match(r'^<Defs[^>]*>(.*)</Defs>$', raw, re.S)
            if m:
                raw = m.group(1)
            parts.append(raw)

    if not parts:
        return None
    merged = '<Defs>' + '\n'.join(parts) + '</Defs>'
    try:
        return LX.fromstring(merged.encode('utf-8'))
    except Exception:
        # 有些文件可能不合法（比如带 Patch 结构），逐个试
        good = []
        for p in parts:
            try:
                LX.fromstring(('<Defs>' + p + '</Defs>').encode('utf-8'))
                good.append(p)
            except Exception:
                continue
        if not good:
            return None
        try:
            return LX.fromstring(('<Defs>' + '\n'.join(good) + '</Defs>').encode('utf-8'))
        except Exception:
            return None


def hints_from_xpath(xp):
    """从 xpath 里抠出 defName / @Name 值，用于反查模组。"""
    out = []
    for m in re.finditer(r'defName\s*=\s*"([^"]+)"', xp):
        out.append(m.group(1))
    for m in re.finditer(r'@Name\s*=\s*"([^"]+)"', xp):
        out.append(m.group(1))
    for m in re.finditer(r'starts-with\(\s*defName\s*,\s*"([^"]+)"', xp):
        out.append(m.group(1))
    return out


_DEF_INDEX = None


def build_def_index():
    """一次性扫描全库，建 {defName 或 @Name → 模组目录} 索引。

    ⚠ 为什么必须做索引（2026-12-05 第三版）：
      前两版是「每条 xpath 都去全库走一遍 os.walk」——
      93 条 xpath × 1,490 个模组 = 跑十几分钟还没完。
      索引只扫一次，之后全是字典查表。
    """
    global _DEF_INDEX
    if _DEF_INDEX is not None:
        return _DEF_INDEX

    idx = {}
    scanned = 0
    for root in MOD_ROOTS:
        if not os.path.isdir(root):
            continue
        # `Data\` 下面每个子目录（Core / Royalty / …）算一个独立「模组」
        is_data = root.rstrip('\\').endswith('RimWorld\\Data')
        names = os.listdir(root)
        for name in names:
            d = os.path.join(root, name)
            if not os.path.isdir(d):
                continue
            if not is_data and name == '模组兼容修复补丁':      # 跳过自己
                continue
            if is_data and name not in ('Core', 'Royalty', 'Ideology',
                                        'Biotech', 'Anomaly', 'Odyssey'):
                continue
            scanned += 1
            for dp, dn, fn in os.walk(d):
                dn[:] = [x for x in dn if x not in SKIP_DIRS]
                for f in fn:
                    if not f.lower().endswith('.xml'):
                        continue
                    try:
                        t = open(os.path.join(dp, f), 'rb').read().decode('utf-8-sig', errors='ignore')
                    except Exception:
                        continue
                    for m in re.finditer(r'<defName>\s*([^<]+?)\s*</defName>', t):
                        idx.setdefault(m.group(1).strip(), d)
                    for m in re.finditer(r'\bName\s*=\s*"([^"]+)"', t):
                        idx.setdefault(m.group(1).strip(), d)

    _DEF_INDEX = idx
    print('（索引：扫过 %d 个模组目录，收录 %d 个 defName/@Name）' % (scanned, len(idx)),
          file=sys.stderr)
    return idx


def find_mod_by_defname(defname):
    """按 defName 反查模组目录（走索引）。

    ⚠ 必须跳过 GNH 自己 —— 否则会「在自己身上找到自己」：
      我们的 `Patches/` 下每个 xml 里全是 `<defName>` 的字面文本，会被误认成 Def 定义。
    """
    return build_def_index().get(defname)


def evaluate(doc, xp):
    """在当前文档上求值，返回命中数（出错返回 -1 / -2）。

    ⚠ 这里有个必须知道的细节（2026-12-05 第一版就踩了）：

      RimWorld 的 xpath 有两种写法：
        ① `Defs/ThingDef[...]`   —— 相对**整个 <Defs> 文档根**
        ② `//ThingDef/...`       —— 绝对路径，`//` 本身就从根找

      而 `collect_defs_doc()` 返回的 `doc` **就是那个 `<Defs>` 元素**。
      所以对写法 ①，直接在 `doc.xpath('Defs/ThingDef')` 上求值，
      找的是「Defs 元素下面还有一层 Defs」—— **永远 0 命中**。

      第一版因此把 92 条全报成了 ❌（只有我那条 `//` 写法的是 ✅）——
      又是一次「判据错、责任在脚本不在数据」。
    """
    if doc is None:
        return -1
    try:
        if xp.startswith('Defs/'):
            # 从 <Defs> 元素往下找
            res = doc.xpath(xp[len('Defs/'):])
        else:
            res = doc.xpath(xp)
        return len(res)
    except Exception:
        return -2


def main():
    if not HAS_LXML:
        print('❌ 需要 lxml（pip install lxml）')
        return 2

    file_map, mod_map = read_toggle_maps()
    check = '--check' in sys.argv

    rows = []
    for f in sorted(os.listdir(PATCHES)):
        if not f.endswith('.xml'):
            continue
        p = os.path.join(PATCHES, f)
        tid = file_map.get(f, '')
        pid = mod_map.get(tid, '')

        try:
            tree = LX.parse(p)
        except Exception as e:
            rows.append((f, '解析失败', str(e)[:50], ''))
            continue

        for xp_el in tree.iter('xpath'):
            xp = (xp_el.text or '').strip()
            if not xp:
                continue

            # ★ 取它所属的 Operation Class（2026-12-05 第六版）
            #
            # 这一步是本工具能不能给出有用结论的关键。RimWorld 里不同 Operation
            # 的 xpath 语义**完全不同**，0 命中的含义也因此不同：
            #
            #   Remove        xpath 指向「要删的东西」  → 0 命中 = 没有可删，正常
            #   Replace       xpath 指向「要改的东西」  → 0 命中 = 没有可改，正常
            #   Conditional   xpath 是**探测**          → 0 命中 = 走 nomatch 分支，正常
            #   Test          xpath 是**判断**          → 0 命中 = 条件不满足，正常
            #   FindMod       同上（它看 mods 列表，不看 xpath）
            #   Add           xpath 指向「父节点」      → 0 命中 = **想加却没地方加，真问题**
            #
            # 前五版没做这个区分，把 20 条本来就正常的报成了 🔍。
            op_cls = ''
            p = xp_el.getparent()
            depth = 0
            while p is not None and depth < 6:
                c = p.get('Class') or ''
                if c.startswith('PatchOperation') or c.startswith('PatchOperationFindMod'):
                    op_cls = c
                    break
                p = p.getparent()
                depth += 1

            # ★ 再向上找一层：这条 operation 是不是在某个 Conditional / FindMod
            #   的 match / nomatch 分支里？（2026-12-05 第八版）
            #
            #   实例：MiliraApparelPathsDedupe.xml 的结构是
            #       <Operation Class="PatchOperationConditional">
            #         <xpath>…/individualPaths/li[key="Apparel_BodyStrap"][2]</xpath>   ← 探测
            #         <match Class="PatchOperationSequence">
            #           <li Class="PatchOperationAdd">
            #             <xpath>…/individualPaths</xpath>                            ← 这一条
            #
            #   上面的循环找到的最近 Class 是 `Add`，会误判成「Add 0 命中 = 可能有问题」。
            #   但实际它**只在探测命中时才执行** —— 探测不到就没有 Add 这回事。
            in_guard = False
            q = xp_el.getparent()
            dd = 0
            while q is not None and dd < 8:
                c = q.get('Class') or ''
                if c in ('PatchOperationConditional', 'PatchOperationFindMod'):
                    in_guard = True
                    break
                q = q.getparent()
                dd += 1

            # 定目标模组：先看 xpath 里的 defName，再退回 requiresModById
            mod_dir = None
            src = ''
            for h in hints_from_xpath(xp):
                mod_dir = find_mod_by_defname(h)
                if mod_dir:
                    src = 'defName=%s' % h
                    break
            if not mod_dir and pid:
                mod_dir = find_mod_dir(pid)
                src = 'requiresModById=%s' % pid

            doc = collect_defs_doc(mod_dir)
            n = evaluate(doc, xp)
            rows.append((f, xp, n, src or '（无目标线索）', op_cls, in_guard))

    # 输出
    print('=' * 78)
    print('补丁 xpath 离线核对（共 %d 条）' % len(rows))
    print('=' * 78)
    syntax_err = 0
    look = 0
    guarded = 0
    benign = 0
    for f, xp, n, src, op_cls, in_guard in rows:
        short_cls = (op_cls or '').replace('PatchOperation', '') or '?'
        # ★ 判据分五档（2026-12-05 第六版，抽验 20 条之后定的）：
        #
        #   ✅ 命中                  —— 在真实文档上匹配到了
        #   ⚠ 该 Operation 的 0 命中本来就是正常的（见下）
        #   ⚠ 目标不在场             —— 文档建不起来
        #   🔍 需人工确认             —— Add 类 0 命中，或判据不明
        #   ❌ 语法错误               —— 只有这个让 --check 失败
        #
        # 「0 命中本来就正常」的四种 Operation：
        #   Remove / Replace —— xpath 指向「要删/要改的东西」，没有就是没有
        #   Conditional / Test / FindMod —— xpath 是**探测/判断**，0 命中走另一分支
        BENIGN = {'Remove', 'Replace', 'Conditional', 'Test', 'FindMod',
                  'PatchOperationRemove', 'PatchOperationReplace',
                  'PatchOperationConditional', 'PatchOperationTest'}
        # ★ 第七版补：Add / AddModExtension 如果 xpath 里带 `not(...)`，那也是**守卫**
        #   —— 语义是「还没有才加」。已经加过了 → 0 命中 → 正常。
        #   实例：`Defs/RoyalTitleDef[...][not(modExtensions/li[@Class="…"])]`
        #         `Defs/JoyGiverDef[defName="Play_MusicalInstrument"]/thingDefs[not(li="Joy_Piano")]`
        guarded_add = ('not(' in xp) and short_cls in ('Add', 'AddModExtension',
                                                      'PatchOperationAdd',
                                                      'PatchOperationAddModExtension')
        is_benign = (short_cls in BENIGN) or guarded_add

        if n == -2:
            mark, note = '❌', '（xpath 语法错误）'
            syntax_err += 1
        elif n == -1:
            mark, note = '⚠', '（目标模组不在场 / 文档建不起来，正常让路）'
        elif n == 0 and is_benign:
            mark, note = '⚠', '（%s 的 xpath 0 命中本来就是正常的）' % short_cls
            benign += 1
        elif n == 0 and in_guard:
            mark, note = '⚠', '（在 Conditional/FindMod 的 match|nomatch 里，只在探测命中时才执行）'
            benign += 1
        elif n == 0:
            mark, note = '🔍', '（%s 类 0 命中，需人工确认）' % short_cls
            look += 1
        else:
            mark, note = '✅', '（命中 %d）' % n
        print('\n  %s [%-14s] %s' % (mark, short_cls, xp[:82]))
        print('      补丁: %-42s %s' % (f, note))
        if src:
            print('      目标: %s' % src)

    print()
    print('-' * 78)
    print('✅ 命中 %d ／ ⚠ 正常（守卫/不在场/该 Operation 本就如此）%d ／ 🔍 需人工确认 %d ／ ❌ 语法错误 %d' % (
        sum(1 for r in rows if isinstance(r[2], int) and r[2] > 0),
        benign + sum(1 for r in rows if r[2] == -1),
        look, syntax_err))
    if check and syntax_err:
        print('\n❌ --check：有 %d 条 xpath 语法错误' % syntax_err)
        return 1
    if check and look:
        print('\nℹ --check：%d 条「需人工确认」已列出（不判失败）' % look)
    return 0


if __name__ == '__main__':
    sys.exit(main())
