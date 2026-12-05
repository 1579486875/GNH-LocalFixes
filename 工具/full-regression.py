#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""full-regression.py · 一键跑完本仓库的所有闸门（收工前必跑）。

## 为什么

到目前为止各个检查是**散着跑**的：`final-check` / `tool-health` / `verify_patch` /
`count-numbers` / `docstats` / `static-audit` …… 每次都得记住「跑了哪些、漏了哪个」。
而「漏跑一个」这件事本轮已经发生过 —— 这就是为什么要一键化。

## 设计

脚本**自适应**：按自己所在仓库有哪些工具，跑哪些闸门。同一份代码放进两个仓库都能用。

判据只有一条：**任何一个闸门 exit 非 0 → 整体 exit 1**。
"""
import os, sys, glob, subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
PY = sys.executable

# (显示名, 脚本相对路径, 额外参数, 是否收工必跑)
GATES = {
    # ── NMM 汉化 ──
    'NudityMattersMoreOpinions-CN': [
        ('版本/结构/部署一致性', '工具/final-check.py', [], True),
        ('工具自身健康度', '工具/tool-health.py', [], True),
        ('汉化补丁完好性', '工具/verify_patch.py', [], True),
        ('数字权威统计', '工具/count-numbers.py', [], False),
        ('部署目录同步（dry-run）', '工具/sync-deploy.py', [], True),
    ],
    # ── LocalFixes ──
    'GNH-LocalFixes': [
        # 2026-11-16 加（审查 D-02）：模板 §1.1 要求「版本号三处一致」。
        # 实测 About 1.4.63 / csproj 1.4.57 / DLL 1.4.57.0 —— 最近 6 次改版只改了 About。
        ('版本号一致性', '工具/check-version-consistency.py', [], True),
        ('开关表一致性', '工具/verify-toggles.py', [], True),
        # 2026-11-16 加（审查 §1.1「开关存在 ≠ 开关有效」）：
        # 逐个核对 86 个开关是否真的连到实现 —— patchClassName / xmlPatchFile / TryInstall 三条路。
        # 第一版拿 id 字面量 grep，误报 30 个；正确口径见脚本头部注释。
        ('开关接线', '工具/audit-toggle-wiring.py', [], True),
        ('编号审计', '工具/audit-numbering.py', [], True),
        ('分组排序（组内编号）', '工具/check-group-order.py', [], True),
        ('分组顺序（组间）', '工具/check-group-sequence.py', [], True),
        # 【2026-12-03 新增】这三个「快 + 只读」的检查以前没接进回归（0~25 秒就跑完）。
        ('requiresModById 大小写', '工具/audit_pkgid_case.py', [], True),
        ('本地化八条硬规则', '工具/审本地化八条.py', [], True),
        ('修复必要性复核', '工具/复核必要性.py', [], True),
        ('默认关闭表', '工具/check-default-off.py', [], True),
        ('语言文件编号', '工具/check-lang-numbers.py', [], True),
        ('XML 分组', '工具/check-xml-group.py', [], True),
        ('About 速览', '工具/check-about-list.py', [], True),
        ('注释覆盖', '工具/audit-comments.py', [], True),
        ('补丁执行结果', '工具/verify-patches.py', [], True),
        ('success=Always 覆盖', '工具/audit_success_always.py', [], True),
        ('类型引用', '工具/audit-type-refs.py', [], True),
        ('新修项', '工具/check-newfix.py', [], True),
        ('语言键（R22）', '工具/verify-r22-langkeys.py', [], True),
        ('迁移（R5）', '工具/verify-r5-migration.py', [], True),
        ('静态审计', '工具/static-audit.py', [], True),
        ('工具自身健康度', '工具/tool-health.py', [], True),
        # 2026-11-17 本轮加：模板 §B.17.4「两份同名语言目录只同步了一半」。
        # 反编译 1.7.5011.24 的 Verse.LoadedLanguage 实证：AllDirectories 先试
        # folderName（= Prefs.langFolderName = "ChineseSimplified (简体中文)"），
        # 命中就 continue，永不回退 legacyFolderName。
        # 本仓库目前只有 `Languages/ChineseSimplified` 一套，靠 legacy 回退命中 ——
        # 能用，但这是**唯一**的加载路径；将来若补一份带括号的，两套必须一致。
        ('语言目录对一致性（B.17.4）', '工具/check-dup-langdirs.py', [], True),
        # 2026-11-17 本轮加：requiresModById 指向的 packageId 必须真的存在。
        # 写成死 id 的开关永远不会激活，界面上也不会提示「目标未安装」——
        # 等于一条静默消失的修复。这类错不报红字、不崩，只能靠清单核对。
        ('前置模组存在性', '工具/check-requires-mods.py', [], True),
        # 2026-11-17 本轮加：全仓库 .py 的语法与编译告警。
        # 起因：`verify-patches.py` / `audit-toggle-wiring.py` / `update-template-1818.py`
        # 三个脚本的 docstring 里写了单个反斜杠 + 非法转义字符（Windows 路径、Markdown 反引号），
        # 每次运行先打一条 SyntaxWarning。不影响功能，但污染闸门输出，且 Python 3.12+ 逐步收紧。
        # 2026-11-17 本轮加：XML 补丁里 defName="X" 的引用目标在 1.7 / 1.6 两个环境是否可达。
        # verify-patches.py 只查 XML 结构，**不查「这个 defName 到底有没有」** ——
        # XPath 匹配到 0 个节点不是错误，补丁会静默不生效，日志里一个字都没有。
        # 两级判据：1.7 下缺 = 缺陷；1.6 下缺 = 提示（1.6 副本只有 339 个模组目录）。
        ('补丁目标可达性', '工具/check-patch-targets.py', [], True),
        # 2026-11-17 本轮加：引用\Assembly-CSharp.dll 必须与 **1.6 引擎副本**逐哈希一致。
        # 这条是「反过来」的：本工程**有意**钉在 1.6 的程序集，以保证两版兼容
        #（用 1.6 的 API 编译 → 1.6 和 1.7 都能跑；用 1.7 的编译 → 1.6 玩家那边
        #  MissingMethodException，而编译期完全看不出来）。
        # 它防的是「有人顺手跑了 工具/sync-refs.ps1」—— 那个按 1.7 主安装同步，
        # 一跑就静默破坏 1.6 兼容，且编译照样通过。
        ('refs 编译基线（钉 1.6）', '工具/check-refs-baseline.py', [], True),
        ('Python 语法（全仓库）', '工具/check-py-syntax.py', [], True),
        # 2026-11-17 本轮加：《边缘世界本地化翻译提示词》第七步 ——
        # 译文里的英文半角双引号必须换成全角 “ ”。424k 个文本节点里漏一个肉眼查不出来，
        # 它不报错、不影响加载，只有玩家读到那句时才看得出别扭。
        # 只扫中文目录；值里含代码 / XML 属性片段的按白名单放行（半角在那里是语法的一部分）。
        ('译文引号风格（全角）', '工具/check-quote-style.py', [], True),
        # 2026-11-17 本轮加：仓库 ↔ 两个部署目录（1.7 主安装 / 1.6 引擎副本）逐文件比对。
        # 起因：本轮改了 README 却没部署，全量回归却全绿 —— 「改了仓库忘同步」是最容易漏的一步。
        ('部署目录一致性（--check）', '工具/deploy-dll.py', ['--check'], True),
        ('文档数字对账', '工具/docstats.py', ['--check'], True),
        # 2026-12-02 加：三语工坊简介的数字与字节数。
        # 为什么单独一道：docstats 只查 About.xml 与 README，宣传文案是独立仓库（GNH-Workshop-Copy），
        # 本轮发现「繁」写着「18 個補丁檔案」而实际 22 个，从来没被任何脚本核对过。
        ('工坊简介三语数字', '工具/核对工坊文案.py', [], True),
        # 2026-12-03 加：模板 §0.2「保意图分级」—— 86 个开关必须都能标出档位，
        # 且不许出现「⚠ 需人工确认」或「⛔ 破坏意图」。
        # 判据来源：每个 Entry 的 Desc 里有没有「牺牲某块」的措辞；
        # 那 13 条自动判据分不清的已人工逐条定性（写在 工具/保意图标档.py 的 MANUAL 里）。
        ('保意图标档', '工具/保意图标档.py', ['--check'], True),
        # 2026-12-04 加：每个 XML 补丁文件的开关，要么在 FixToggles.requiresModById 里
        # 登记了前置模组，要么该文件自带 success=Always / 容器守卫。
        #
        # 为什么必须有这道闸：本轮把 `XmlPatchGate` 的 Complete() 兜底判据从
        # 「Apply 返回 false」收紧成「登记过前置且该模组确实没启用」——
        # 目的是不让 xpath 写错这类真缺陷被静默吃掉。代价是：**没登记前置、
        # 又没有守卫的文件，在目标模组没装时会重新刷红字**。
        # 所以每加一个 XML 补丁文件，就必须同步登记前置 —— 这条检查就是防漏。
        # 实测（加这道闸时）：22 个文件里 17 个已登记，5 个有守卫不需要登记，0 个遗漏。
        ('XML 前置登记', '工具/核对XML前置登记.py', [], True),
        # 2026-12-05 加：【77】的 xpath 少写一层 /building/、又被 success=Always 静默，
        # 是靠后台监控在运行时才发现「那两条 NoSound 还在」。这道门把这类错误提前到离线。
        # 判据分四档：命中 / 守卫已满足 / 目标不在场 / 需人工确认；只有「语法错误」才拦。
        # 已知局限见脚本文件头（全局 xpath、索引歧义、合并文档不完整）。
        ('XML 补丁 xpath 可求值', '工具/核对补丁xpath.py', ['--check'], True),
    ],
}

name = os.path.basename(REPO)
gates = GATES.get(name)
if gates is None:
    print(f"⚠ 不认识这个仓库：{name}")
    print(f"   已知：{list(GATES)}")
    sys.exit(2)

print(f"{'='*78}")
print(f"全量回归：{name}   共 {len(gates)} 个闸门")
print(f"{'='*78}\n")

passed, failed, skipped = [], [], []
for label, rel, args, must in gates:
    p = os.path.join(REPO, rel)
    if not os.path.exists(p):
        print(f"  ⏭  {label:<24} 缺脚本 {rel}")
        skipped.append(label)
        continue
    r = subprocess.run([PY, p] + args, capture_output=True, text=True,
                       encoding='utf-8', errors='replace', cwd=REPO)
    ok = r.returncode == 0
    mark = '✅' if ok else '❌'
    tail = ''
    if not ok:
        lines = [l for l in (r.stdout or '').split('\n') + (r.stderr or '').split('\n') if l.strip()]
        tail = ('  ← ' + lines[-1][:56]) if lines else ''
    print(f"  {mark} {label:<24} exit={r.returncode}{tail}")
    (passed if ok else failed).append(label)

print(f"\n{'='*78}")
print(f"通过 {len(passed)} / 失败 {len(failed)} / 跳过 {len(skipped)}")
if failed:
    print("\n失败清单：")
    for x in failed:
        print(f"   - {x}")
    sys.exit(1)
if skipped:
    print("\n跳过清单（缺脚本）：")
    for x in skipped:
        print(f"   - {x}")
print("\n✅ 全量回归通过")
sys.exit(0)
