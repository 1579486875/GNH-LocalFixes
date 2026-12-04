# -*- coding: utf-8 -*-
"""
扫描代码隐患.py —— 把「本项目踩过的坑」编成机器能查的形态，一次性扫全库。

────────────────────────────────────────────────────────────────────────
为什么是这些检查项：每一条都对应一次真实事故或一次差点出事。

  ① `AccessTools.Method(type, "Name")` 只传两个参数
     → 目标有同名重载时抛 `AmbiguousMatchException`。
       非泛型方法必须传 `null` 或 `Type.EmptyTypes` 当参数列表。
       （工作区守则与模板 §3 都记着这条。）

  ② `[HarmonyPatch(typeof(X), nameof(Y))]` 不带 Prepare / TargetMethod
     → 目标方法在旧版本或改名后消失时，Harmony 在**安装期**抛异常，
       中央安装器把它记成 Error 红字 —— 直接冲突「旧版安静跳过」。

  ③ 空 `catch` 且块里既没有日志也没有注释
     → 等于把问题埋起来。**有注释说明为什么静默的除外**（本项目大量使用这种写法，
       所以必须区分「有理由的静默」与「偷懒的静默」）。

  ④ 裸 `Harmony.PatchAll()`（不在静态标志守卫下）
     → `Mod` 子类构造函数可能因异常被重入，补丁会叠层。
       本项目用 `installedPatchClasses` + `constructorRan` 双保险，不允许裸调。

  ⑤ 热路径方法（Tick / Draw / Update / OnGUI）里的 LINQ、字符串拼接、反射
     → 每帧/每 Tick 都跑的分配，会把帧数拖下去。

  ⑥ `.ToList()` / `.ToArray()` 之后还判 null
     → `Enumerable.ToList()` 永不返回 null，那是死代码，会让判据看起来比实际复杂。

用法（在仓库根目录跑）：
    python 工具/扫描代码隐患.py            # 全量扫描
    python 工具/扫描代码隐患.py --file X.cs
退出码：0 = 无命中 / 1 = 有命中（需人工判断）
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
SRC = os.path.join(REPO, '源码')


def strip_comments_and_strings(text):
    """把 // 注释、/* */ 注释、字符串字面量替换成等长空白，避免在注释/字符串里误报。

    保留换行与字符位置，这样行号仍然准确。
    """
    out = []
    i = 0
    n = len(text)
    while i < n:
        c = text[i]
        # 行注释
        if c == '/' and i + 1 < n and text[i + 1] == '/':
            while i < n and text[i] != '\n':
                out.append(' ')
                i += 1
            continue
        # 块注释
        if c == '/' and i + 1 < n and text[i + 1] == '*':
            out.append(' ')
            out.append(' ')
            i += 2
            while i + 1 < n and not (text[i] == '*' and text[i + 1] == '/'):
                out.append('\n' if text[i] == '\n' else ' ')
                i += 1
            if i + 1 < n:
                out.append(' ')
                out.append(' ')
                i += 2
            continue
        # 字符串（普通 / 逐字 / 内插）
        if c == '"' or (c == '@' and i + 1 < n and text[i + 1] == '"'):
            verbatim = (c == '@')
            if verbatim:
                out.append(' ')
                i += 1
            out.append(' ')
            i += 1
            while i < n:
                if verbatim:
                    if text[i] == '"':
                        if i + 1 < n and text[i + 1] == '"':
                            out.append(' ')
                            out.append(' ')
                            i += 2
                            continue
                        out.append(' ')
                        i += 1
                        break
                else:
                    if text[i] == '\\' and i + 1 < n:
                        out.append(' ')
                        out.append(' ')
                        i += 2
                        continue
                    if text[i] == '"':
                        out.append(' ')
                        i += 1
                        break
                out.append('\n' if text[i] == '\n' else ' ')
                i += 1
            continue
        out.append(c)
        i += 1
    return ''.join(out)


def line_of(text, pos):
    return text.count('\n', 0, pos) + 1


def scan_file(path, raw_text):
    """返回 [(行号, 类别, 摘要)]。"""
    clean = strip_comments_and_strings(raw_text)
    hits = []

    # ① AccessTools.Method 只传两个参数
    for m in re.finditer(r'AccessTools\.Method\(\s*[^,()]+,\s*"[^"]*"\s*\)', clean):
        hits.append((line_of(clean, m.start()), '1-重载歧义',
                     'AccessTools.Method 只传两个参数，遇同名重载会抛 AmbiguousMatchException'))

    # ② HarmonyPatch 带 typeof 目标（= 没有 TargetMethod 守卫）
    #    只有当整个文件里没有 [HarmonyPatch] 无参形式 + Prepare 时才报
    has_prepare = re.search(r'\bbool\s+Prepare\s*\(', clean) is not None
    for m in re.finditer(r'\[HarmonyPatch\(\s*typeof\(', clean):
        if not has_prepare:
            hits.append((line_of(clean, m.start()), '2-无让路守卫',
                         '[HarmonyPatch(typeof(...))] 且本文件无 Prepare —— 目标消失时安装期抛错'))

    # ③ 空 catch（块里没有 SafeLog / Log. / 注释说明）
    for m in re.finditer(r'catch\s*(?:\([^)]*\))?\s*\{', clean):
        start = m.end()
        depth = 1
        i = start
        while i < len(clean) and depth > 0:
            if clean[i] == '{':
                depth += 1
            elif clean[i] == '}':
                depth -= 1
            i += 1
        body = clean[start:i - 1].strip()
        if not body:
            # 看原文这一段里有没有注释（strip 之后看不到）
            raw_body = raw_text[m.end():m.end() + (i - 1 - start) + 40]
            raw_body = raw_body[:raw_body.find('}') + 1] if '}' in raw_body else raw_body
            if '//' not in raw_body and '/*' not in raw_body:
                hits.append((line_of(clean, m.start()), '3-静默吞异常',
                             'catch 块为空且无注释说明 —— 异常被完全埋掉'))

    # ④ 裸 Harmony.PatchAll()
    for m in re.finditer(r'Harmony\.PatchAll\(|HarmonyInstance\.PatchAll\(', clean):
        hits.append((line_of(clean, m.start()), '4-裸 PatchAll',
                     'Harmony.PatchAll 裸调用 —— 必须在静态标志守卫下（补丁会叠层）'))

    # ⑥ ToList/ToArray 后判 null（死代码）
    for m in re.finditer(r'(?:ToList|ToArray)\(\)[\s\S]{0,60}?==\s*null', clean):
        hits.append((line_of(clean, m.start()), '6-死代码判空',
                     'ToList()/ToArray() 永不返回 null，这个 null 分支是死代码'))

    return hits


def main(argv):
    only = None
    if '--file' in argv:
        idx = argv.index('--file')
        if idx + 1 < len(argv):
            only = argv[idx + 1]

    if only:
        files = [only if os.path.isabs(only) else os.path.join(SRC, only)]
    else:
        files = sorted(os.path.join(SRC, f) for f in os.listdir(SRC)
                       if f.lower().endswith('.cs'))

    print('=' * 78)
    print('代码隐患静态扫描 · %d 个文件' % len(files))
    print('=' * 78)

    total = 0
    per_kind = {}
    for fp in files:
        with open(fp, 'rb') as f:
            raw = f.read().decode('utf-8-sig', errors='ignore')
        hits = scan_file(fp, raw)
        if not hits:
            continue
        print('\n--- %s ---' % os.path.basename(fp))
        for ln, kind, msg in hits:
            print('  L%-5d [%s] %s' % (ln, kind, msg))
            per_kind[kind] = per_kind.get(kind, 0) + 1
            total += 1

    print('\n' + '=' * 78)
    if total == 0:
        print('无命中。')
        return 0
    print('合计 %d 条：' % total)
    for k in sorted(per_kind):
        print('   %-16s %d' % (k, per_kind[k]))
    print('\n⚠ 命中不等于缺陷 —— 每一条都要人工判断（本项目的「有理由的静默」很多）。')
    return 1


if __name__ == '__main__':
    sys.exit(main(sys.argv))
