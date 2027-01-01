#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
按模板 §0.2「保意图分级」给全部开关（当前 85 个）自动标档

## 为什么要做这个

模板 §0.2 原文：

> **每条修复建议都必须标档，三档里只有前两档能进推荐方案：**
>
> | 档 | 含义 | 处理方式 |
> |---|---|---|
> | **✅ 保意图** | 功能与作者意图完整保留，只去掉副作用 / 报错 / 崩溃 | 直接做；报告里写「牺牲了什么：无」 |
> | **⚠ 部分让步** | 会牺牲一小块**边缘**行为，主体功能保留 | 做，但必须在报告里逐字写明牺牲了哪一块 |
> | **⛔ 破坏意图** | 会让作者做进去的功能失效或消失 | **默认不做**。单列成「需要拍板」，由用户决定 |

**逐条手标 75 条成本太高、且容易漏** —— 所以本脚本从 `FixToggles.cs` 每个 `Entry` 的
`Desc`（那是我们自己写的、已经写明「代价是什么」的字段）里提取判据，自动标档。

## 标档判据（从 Desc 文本里找）

| 关键词 | 档 | 理由 |
|---|---|---|
| `不恢复` / `只兜` / `只静默` / `只拦` / `只吞` / `默认关闭` / `代价是` / `会失效` / `功能失效` | **⚠ 部分让步** | Desc 自己承认「牺牲了某块」 |
| `死引用` / `不存在的类型` / `不存在的字段` / `空元素` / `死字段` | **✅ 保意图** | 删的是本来就没用的 |
| `删掉` / `移除` / `删除`（但**没有**上面那组词） | **⚠ 需人工确认** | 可能是砍功能 |
| 其余 | **✅ 保意图** | 默认 |

## 用法

```bash
python 工具/保意图标档.py            # 打印表格
python 工具/保意图标档.py --markdown # 输出 Markdown 表格（可直接贴进文档）
python 工具/保意图标档.py --check    # 只报「⚠ 需人工确认」与「⛔」两类，exit=1 表示有
```
"""

import io
import os
import re
import sys

sys.stdout.reconfigure(encoding='utf-8')

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOG = os.path.join(REPO, "源码", "FixToggles.cs")

# ⚠ 部分让步：Desc 自己承认「牺牲了某块」
# ⚠ 2026-12-03 订正：「默认关闭」不该算「部分让步」——
# 诊断工具 / 可选优化默认关闭是**设计**，不是「牺牲了某块功能」。
# 它单独归为「✅ 保意图（默认关闭）」，因为本项开着的时候也不改任何游戏行为。
PARTIAL = ("不恢复", "只兜", "只静默", "只拦", "只吞", "代价是",
           "会失效", "功能失效", "不修外观", "只是让日志", "只让日志")

# 默认关闭（设计如此，不是牺牲）
DEFAULT_OFF = ("默认关闭", "默认关", "off by default")

# ✅ 保意图：Desc 明确说「删的是死引用 / 不存在的东西」
HARMLESS = ("死引用", "不存在的类型", "不存在的字段", "空元素", "死字段",
            "已经不存在的", "压根不存在", "本来就不存在")

# 需要人工确认：Desc 里有「删/移除」但没说是死引用
REMOVE = ("删掉", "移除", "删除", "摘掉")


def load_entries():
    """从 FixToggles.cs 里提取 (id, label, desc)。

    写法是 `new Entry("id", GroupXxx, "标签", "描述" + "描述"...)` ——
    描述可能是多段 `+` 拼接，所以用括号配平来切。
    """
    t = io.open(TOG, encoding="utf-8-sig").read()
    out = []
    for m in re.finditer(r'new\s+Entry\s*\(\s*"([A-Za-z0-9_]+)"\s*,\s*(Group[A-Za-z]+)\s*,', t):
        eid = m.group(1)
        grp = m.group(2)
        # 从 m.end() 开始，按括号/引号配平切到 `)` 结束
        i = m.end()
        depth = 0
        parts = []
        cur = None
        n = len(t)
        while i < n:
            c = t[i]
            if c == '"' and (i == 0 or t[i-1] != '\\'):
                if cur is None:
                    cur = []
                else:
                    parts.append("".join(cur))
                    cur = None
            elif cur is not None:
                cur.append(c)
            elif c == '(':
                depth += 1
            elif c == ')':
                if depth == 0:
                    break
                depth -= 1
            i += 1
        # parts 依次是：[标签, 描述（可能多段合并）]
        label = parts[0] if parts else ""
        desc = "".join(parts[1:]) if len(parts) > 1 else ""
        out.append((eid, grp.replace("Group", ""), label, desc))
    return out


# ---------------------------------------------------------------------------
# 2026-12-03 加：13 条「需人工确认」的逐条定性
#
# 自动判据只能看 Desc 里有没有「删掉 / 摘掉」这类词 —— 它分不清「删的是死引用」还是「删的是活功能」。
# 这 13 条已经**人工读过 Desc 并逐条判过**（记录在 文档/审查记录-20261202-第十一轮.md 的「保意图标档汇总」）。
#
# 判据（模板 §0.2 三问）：
#   ① 这个行为是谁的意图？
#   ② 修完玩家少了哪一样？
#   ③ 牺牲的是「已坏」还是「本来能用」的？
# ---------------------------------------------------------------------------
MANUAL = {
    "crossPromotionUnpatch":
        ("⚠ 部分让步",
         "牺牲：CrossPromotion 在模组页面的 Steam 信息展示。理由：它调的是 Steam 官方早已废弃的接口，"
         "一打开「模组」页面就崩 —— 牺牲的是「已经坏掉的」，不是「本来能用的」"),
    "filterRjwpeStaleDefs":
        ("✅ 保意图", "Desc 明说「那批定义从来没生效过」「行为与实际完全等价」"),
    "patchLoadModXMLFilterTelandaGenes":
        ("✅ 保意图", "Desc 明说摘的是「无人消费的那批数据表」"),
    "rqpFactionLeaderGuard":
        ("⚠ 部分让步",
         "牺牲：那一次背景修正没做成（只发生一次，在世界生成初始化帝国头衔时）。"
         "理由：那条异常只在遍历集合时改动集合，它自己的 try/catch 本来就会接住，游戏不会中断 —— "
         "本项只是把红字合并成一条提示"),
    "xmlElToroAnimsRottiRef":
        ("✅ 保意图", "删的是「已经被删掉的 Rotti 种族」的悬空引用"),
    "xmlTY2ValleyArtillery":
        ("✅ 保意图", "删的是 VFE Security 1.6 已删除的 CompProperties（不删整个 Def 加载失败）"),
    "xmlIncestuosIssueRestore":
        ("✅ 保意图", "**是补不是删** —— 把被别的模组误删的 issue 补回来"),
    "xmlDamageDefPurificationBurn":
        ("✅ 保意图", "Desc 明说「那条从来没生效过的倍率条目」"),
    "xmlRjw17SraeLibField":
        ("✅ 保意图", "删的是 1.7 下不存在的字段；1.6 下不执行"),
    "xmlRjw17HediffVisible":
        ("✅ 保意图", "Desc 明说「删掉不改变任何行为，只消日志」"),
    "xmlCumworksBadCompRef":
        ("✅ 保意图", "删的类型不存在；宿主与其它组件都不动"),
    "xmlMiliraApparelPaths":
        ("✅ 保意图", "修的是重复键（先删全部再加回恰好一条），正常时 xpath 不命中、一个字节都不改"),
    "xmlVoeSushiMigration":
        ("✅ 保意图", "按上游给出的合并关系把 8 条换成 4 条，数值照抄原文件"),
    "xmlMihoRemoteRepairerPart":
        ("✅ 保意图",
         "**是补不是删** —— 给原版 HediffDef 补一个 defaultInstallPart=Brain。"
         "那个 Hediff 带着 GiveAbility（远程修理），删掉 forcedHediffs 那行会把能力一起拿走；"
         "补部位既消掉了「has null Part」红字，又保住了原作者想给工匠狐的能力，"
         "不删任何东西、不改任何数值"),
    "magicStorageRavenDroneV119Compat":
        ("✅ 保意图",
         "Desc 所说「旧签名已移除」指渡鸦 v1.1.9 上游重构并迁走了旧方法名，"
         "本项非但未删任何功能，反而完整桥接新版签名并恢复 Magic Storage 全部 7 条无人机物流补丁"),
    "msxMagicStorageTopologyBridge":
        ("✅ 保意图",
         "Desc 所说「Magic Storage 移除了 FinishTopologyChange」指上游架构升级移除旧方法，"
         "本项改将 MSX 桥接绑定到 NotifyNetworkClients 恢复跨区即时刷新并降级失效红字，不删原功能"),
}


def classify(label, desc, eid=None):
    # 人工定性优先（那 13 条自动判据分不清）
    if eid and eid in MANUAL:
        return MANUAL[eid]
    hay = label + " " + desc
    if any(k in hay for k in HARMLESS):
        return "✅ 保意图", "Desc 明说是死引用 / 不存在的东西"
    if any(k in hay for k in DEFAULT_OFF) and not any(k in hay for k in PARTIAL):
        return "✅ 保意图（默认关闭）", "默认关闭是设计（诊断/可选优化），本项开着时也不改游戏行为"
    if any(k in hay for k in PARTIAL):
        hit = next(k for k in PARTIAL if k in hay)
        return "⚠ 部分让步", "Desc 承认「%s」" % hit
    if any(k in hay for k in REMOVE):
        hit = next(k for k in REMOVE if k in hay)
        return "⚠ 需人工确认", "Desc 里有「%s」但没说是死引用" % hit
    return "✅ 保意图", "未发现「牺牲某块」的措辞"


def main():
    as_md = "--markdown" in sys.argv
    only_check = "--check" in sys.argv

    entries = load_entries()
    rows = []
    for eid, grp, label, desc in entries:
        tier, why = classify(label, desc, eid)
        rows.append((eid, grp, label, tier, why))

    from collections import Counter
    c = Counter(r[3] for r in rows)

    if only_check:
        bad = [r for r in rows if r[3].startswith("⚠ 需人工确认") or r[3].startswith("⛔")]
        if bad:
            print("⚠ 需要人工确认的 %d 条：" % len(bad))
            for eid, grp, label, tier, why in bad:
                print("   %-42s %-12s %s" % (eid, grp, why))
            print()
            print("判据：读它的 Desc，回答模板 §0.2 的三个问题 ——")
            print("  ① 这个行为是谁的意图？② 修完玩家少了哪一样？③ 牺牲的是「已坏」还是「本来能用」？")
            return 1
        print("✅ 没有「⚠ 需人工确认」或「⛔」的项")
        return 0

    if as_md:
        print("| id | 组 | 标签 | 档 | 依据 |")
        print("|---|---|---|---|---|")
        for eid, grp, label, tier, why in rows:
            print("| `%s` | %s | %s | **%s** | %s |" % (eid, grp, label[:30], tier, why))
        return 0

    print("=" * 100)
    print("模板 §0.2「保意图分级」自动标档（%d 个开关）" % len(entries))
    print("=" * 100)
    print()
    for tier in ("✅ 保意图", "✅ 保意图（默认关闭）", "⚠ 部分让步", "⚠ 需人工确认", "⛔ 破坏意图"):
        n = c.get(tier, 0)
        if n:
            print("  %-14s %3d 条" % (tier, n))
    print()
    print("  %-42s %-12s %-12s %s" % ("id", "组", "档", "依据"))
    print("  " + "-" * 96)
    for eid, grp, label, tier, why in rows:
        print("  %-42s %-12s %-12s %s" % (eid[:40], grp[:10], tier, why[:40]))
    print()
    if c.get("⚠ 需人工确认") or c.get("⛔ 破坏意图"):
        print("  ⚠ 有需要人工确认的项 —— 跑 --check 看清单")
        return 1
    print("  ✅ 没有「需人工确认」或「⛔」的项")
    return 0


if __name__ == "__main__":
    sys.exit(main())
