# -*- coding: utf-8 -*-
"""给 技术说明.md 追加 1.4.85 一节（保持原文件的行尾与 BOM 状态）。"""
import os

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
P = os.path.join(REPO, '技术说明.md')

with open(P, 'rb') as f:
    raw = f.read()
had_bom = raw.startswith(b'\xef\xbb\xbf')
crlf = raw.count(b'\r\n')
lf = raw.count(b'\n')
nl = '\r\n' if crlf == lf and crlf > 0 else '\n'
print('原文件: %d 字节, BOM=%s, CRLF=%d LF=%d -> 行尾用 %r' % (
    len(raw), had_bom, crlf, lf, nl))

SECTION = '''
---

## 1.4.85（2026-12-04）—— 修 5 处真缺陷、收紧 XML 兜底判据

> 本节全部来自一次**独立代码复核**（外部审查员读代码后提出，我逐条核实）。
> 其中 3 条它判「严重」、我复核后判**假阳性**，另 5 条确认成立并已修 —— 见文末「复核结论」。

### ① `TryForgetListings()` 会抛，但文档声称「失败返回 false」

**缺陷**：方法的 XML 注释写着「成功返回 true；**失败返回 false 而不是抛异常**」，
但方法体里**没有任何 try/catch**。两个真实的抛出点：

- `AccessTools.Method(t, "ForgetListings")` —— 目标有同名重载时抛 `AmbiguousMatchException`；
- `m.Invoke(null, null)` —— 被调方内部异常会包成 `TargetInvocationException` 抛出来。

异常一旦抛出，会冒到 `Heal()` 的总 catch，结果是**后面的 ③ 置空 Def 坏图形、
④ 置空实例坏图形、⑤ 清 GraphicDatabase 全部被跳过** —— 不只是「这一步没生效」。

**修法**：整段包 try/catch（异常降级成 false），并把
`AccessTools.Method(t, "ForgetListings")` 改成
`AccessTools.Method(t, "ForgetListings", Type.EmptyTypes, null)`，
从源头上精确匹配**无参**重载。

**证据**：`源码/TextureChainHealFix.cs` 的 `TryForgetListings`，含完整订正说明。
**保意图**：成功路径行为完全不变（2026-12-04 R32 实测日志里 `ForgetListings=✅` 证明这条路本来是通的）。

### ② 状态机：两个普通 static bool → 一个 volatile 三态 int

**缺陷**：`_pending` 由 `MarkPending()` 在 `Map.FinalizeInit` 的**工作线程**写，
`_done` 由 `HealBeforeRegenerate()` 在**主线程**读写，而 `MarkPending()` 里是
**顺序写两个变量**：

```csharp
_pending = true;
_done = false;
```

两个线程之间没有任何同步或内存栅栏。主线程完全可能读到「新的 `_pending=true`」但
「旧的 `_done=true`」—— 于是 `HealBeforeRegenerate()` 第一行 `if (_done) return;` 直接返回，
**错过本张地图唯一的一次重画时机**。

**修法**：合并成**一个** `volatile int _state`（Idle / Pending / Done）。
单一变量不存在「两个变量看到不同时刻的值」这种撕裂；`volatile` 保证写入立即可见且不被重排。

**为什么不用 `Interlocked.CAS`**：本场景的并发只有「工作线程写一次 → 主线程读若干次」，
不存在两个线程同时改的窗口，CAS 带来的复杂度不值得。

**修法附带**：`MarkPending()` 里改成「先重置 `_attempts`、再置 Pending」——
反过来的话，主线程可能在 `_state` 已是 Pending 的瞬间读到上一张地图残留的 `_attempts` 已达上限。

### ③ 先消费状态、后干活 → 失败后本张地图永久不再重试

**缺陷**：旧写法是**先**无条件写 `_done = true; _pending = false;` **再**调 `Heal(...)`。
配合 ① 的缺陷：`Heal` 一旦在中途抛异常并被它自己的 catch 吞掉，**状态已经消费掉了** ——
本张地图永久不再重试，而日志里只有一条「清理失败」，看不出「再也不会试」。

**修法**：`Heal()` 改成返回 `bool`（`true` = 已了结 / `false` = 可重试），
调用方改成「`Heal` 报告已了结才提交 Done」。

**配套**：新增 `_attempts` 与 `MaxAttempts = 3`。失败保留 Pending 让下次重画再试，
但**封顶 3 次** —— `MapDrawer.RegenerateEverythingNow` 会被玩家改地图显示设置、切地图等操作
反复调用，不封顶就是几十趟全图遍历 + 几十条 Warning。
到顶后判 Done 并打一条「已连续失败 3 次，停止重试」，保证日志里能看出「放弃了」而不是「安静地没做」。

### ④ 两个 `[HarmonyPatch]` 类没有让路守卫

**缺陷（隐患，非当前故障）**：旧写法是

```csharp
[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
```

不带守卫。那种写法下 Harmony 在**安装期**自己去解析目标方法；解析不到就抛
`ArgumentException: Undefined target method for patch method ...`，
而中央安装器 `LocalFixesMod.InstallPatchClass` 会把它记成
`SafeLogError("Patch class ... failed to install ...")` —— **那是 Error 级，会刷红字**。

**实测确认（本轮反编译 1.6.9676.17735）**：`Verse.Map.FinalizeInit()` 与
`Verse.MapDrawer.RegenerateEverythingNow()` 在 1.6 里**都存在、都是 public、都是无参**，
所以**当前版本不会触发**。但只要将来某个版本改名/移除，或有人把 dll 放到更旧的运行时上，
就会在安装阶段刷红字。

**修法**：改成无目标的 `[HarmonyPatch]` + 自己解析 `TargetMethod()` + `Prepare()` 判定。
`Prepare()` 返回 false 时 Harmony 会整类跳过、**不抛异常**，安装器看到的是「0 个目标方法」，
只留一条安装日志，没有红字。

### ⑤ `CountProbes()` 里的死代码

```csharp
r[i] = got == null ? -1 : got.Count;     // Enumerable.ToList() 永不返回 null
```

拿不到内容会抛异常（已由外层 catch 变成 -1），所以那个 null 分支永远走不到。
去掉，让判据看起来和实际一样简单。

### ⑥ `XmlPatchGate.Complete()` 的兜底判据过宽（**本轮最重的一处**）

**缺陷**：旧实现在 `PatchOperation.Apply` 的 Postfix 里，只要 `__result == false` 就把
**文件名**记进 `failedFiles`，然后 `Complete()` 阶段按文件名放过那条 `failed` 报错。

这段逻辑的注释声称：

> 「`ApplyWorker` 正常返回 false → `Apply` 返回 false，不打日志。
>  所以『返回 false 且日志里没有 Error』精确等于『目标不在场』。」

**那个推论不成立。** `ApplyWorker` 返回 false 的原因至少有三类：

1. 目标模组 / Def 确实不在场 —— 设计内，应当静默；
2. **xpath 语法合法但写错了**，0 命中 —— **真缺陷**，必须暴露；
3. 上游改了结构，谓词不再匹配 —— **真缺陷**，必须暴露。

而这三类在 `Apply` 那一层长得**一模一样**（都是静默返回 false）。
旧实现把三类都降级成一条普通 Message，正是本模板最反对的**静默失效**。

**还有两个连带问题**：

- **粒度错配**：`failedFiles` 是文件名集合。同一文件里 A 操作因「前置模组没装」失败并被登记后，
  B 操作哪怕是因为 xpath 写错而失败，`Complete()` 也会被一起放过。
- **永久缓存**：`failedFiles` 从不清理。开发者热重载 Defs 后，第一轮留下的旧状态会继续
  掩盖后续轮次的真失败。

**修法三件**：

1. `failedFiles`（文件名集合）→ **`failedOperations`（`PatchOperation` 对象身份）**。
   `PatchOperation` 没有重写 `Equals`（本轮用 DecompilerServer 核实），所以默认就是引用相等。
   顺带解决永久缓存：每轮 `ApplyPatches` 都会重新解析 XML 生成**新对象**，旧记账天然不污染新轮次。
2. 登记条件收紧成**两个同时成立**：这个开关**登记过**前置模组（`FixToggles.requiresModById`），
   且那个模组**确实没启用**（新增 `FixToggles.IsRequiredModMissing(toggleId)`）。
   证明不了的一律不登记 —— 让 `Complete()` 照常报 ERROR。
3. 新增 `reportedUnexplained`：对「证明不了」的那类打一条 Warning，
   明确指出「目标模组看起来在场，很可能是 xpath 写错了」，避免玩家对着红字无从下手。

**代价与它的必要性**：没登记前置的项在目标缺失时会多一条红字。
那是**可以接受**的 —— 宁可多一条红字让人来看，也不让真缺陷消失。
为控制这个代价，本轮同时加了第 33 道回归门 `核对XML前置登记.py`：
实测 22 个 XML 文件里 **17 个已登记前置、5 个有 `success=Always`/容器守卫不需登记、0 个遗漏**，
所以当前**不会新增任何红字**。

### ⑦ 顺带修的注释失实（两处）

| 文件 | 旧注释 | 实情 |
|---|---|---|
| `Patches/NMM_StaleCompCleanup.xml` | 「旧版 NMM 下本补丁会删掉玩家在用的 10 个组件，这条取舍是刻意的：功能失效 > 崩溃」 | **C# 侧早已分流**：`ShouldYieldByTargetState` 调 `NmmHasNewArchitecture()`，旧架构下**整段让路、一条都不删** |
| `Patches/RJW17_SraeLibFieldCleanup.xml` | 「守卫 `//MaterialDef` 在那台 1.6 测试副本上失效了」 | 失效的不是类型判断，而是「用 XML 节点猜游戏版本」这个思路本身 —— Data 目录可以被替换。真正的判据是运行时问 dll 有没有那个字段（`SraeLibHasTargetField`），已实现 |

两处都按纪律**留痕订正**（写出旧说法与为什么不成立），不静默覆盖。

### ⑧ XML：`Patch_NivarianStarfallBeaconTexPath.xml` 的 Sequence 短路耦合

**缺陷**：旧结构是**一个** Sequence，里面「Test(StarfallBeacon) → Replace(StarfallBeacon)
→ Replace(VerdantBlessing)」。

`PatchOperationSequence` 是**短路**的（`ApplyWorker` 任一子项返回 false 就 return false），
所以一旦上游作者把 StarfallBeacon 那条修好了（或那件物品被移除），
第一个 Test 就 0 命中 → **整段停止** → VerdantBlessing 那条永远不被执行。
症状是「只修好一件、另一件继续紫白方块」，而**日志里一条错都没有**（外层 `success=Always`）。

**修法**：拆成两个互不影响的 Operation，各自「Test 自己的旧值 + Replace 自己」。
代价是每次加载多解析一个 Operation（微秒级），换来的是「各修各的」。

**顺带**：该文件第 39 行附近还写着「所以整段包在 `PatchOperationFindMod` 里」，
而实现里**从来没有 FindMod**（下面 55 行那段注释自己解释了「刻意不用 FindMod」）。
属于「注释与实现相反」，已留痕订正。

---

## 本轮复核掉的 3 条「严重」报告（假阳性，附证据）

> 模板要求「子代理报回来的『已通过』你要复核再采信」，同理，它报的「严重」也要复核。

| # | 审查员的判断 | 我的复核 | 证据 |
|---|---|---|---|
| 1 | `[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]` 在 1.6 上会因目标不存在而抛红字 | **假阳性** | 反编译 1.6.9676.17735：`Verse.Map.FinalizeInit()` 与 `Verse.MapDrawer.RegenerateEverythingNow()` **都存在、public、无参**。→ 但底层担忧成立，故仍按 ④ 加固 |
| 2 | `//MaterialDef` 版本守卫在 1.6 混搭环境会误删有效的 `targetNullifyingHediffs` | **假阳性（当前环境）** | 实测 `D:\\RimWorld-1.6\\Data` 六个目录里 `<MaterialDef>` **0 命中**；1.7 的 `Data\\Core\\Defs\\MaterialDefs\\` 有 2 个文件命中。且 C# 侧 `SraeLibHasTargetField()` 按字段存在性直接分流 |
| 3 | `NMM_StaleCompCleanup.xml` 会删掉 1.6 上有效的 comp | **假阳性** | `NmmHasNewArchitecture()` 按「有没有 `NudityMattersMore.CompNMM`」分流；旧架构下整段让路。审查员自己在第二轮也撤回了这条 |

**教训**：子代理能读代码，但**不能查证外部事实**（手里没有 1.6 的 assembly 就只能推断）。
凡是涉及「某版本里有没有某个方法/类型」的结论，**必须自己反编译核**。

---

## 本版新增的工具（都可复算，不是一次性脚本）

| 工具 | 用途 |
|---|---|
| `工具/验证字符串落盘.py` | 按 **UTF-16-LE** 搜 DLL 元数据，确认源码改动真的编进去了 |
| `工具/校验XML字节保真.py` | 四步校验：解析 / BOM / 换行**风格** / 只改预期处 |
| `工具/修复BOM.py` | `edit`/`write` 会静默剥掉 UTF-8 BOM，按 `git show HEAD:` 为准补回 |
| `工具/核对XML前置登记.py` | 配合 ⑥ 的判据收紧：没登记前置又没守卫的文件会重新刷红字，这道闸防漏（已进回归第 33 道门） |
| `工具/扫描代码隐患.py` | 六类已知坑的静态扫描（重载歧义 / 无守卫 / 空 catch / 裸 PatchAll / 热路径 / 死代码） |

**回归**：33 / 33 全绿（此前 32 道）。
'''

out = (raw.decode('utf-8-sig') if had_bom else raw.decode('utf-8'))
if not out.endswith(nl):
    out += nl
out += SECTION.replace('\n', nl)

data = out.encode('utf-8')
if had_bom:
    data = b'\xef\xbb\xbf' + data
with open(P, 'wb') as f:
    f.write(data)
    f.flush()
    os.fsync(f.fileno())

after = open(P, 'rb').read()
print('写入后: %d 字节（增加 %d）' % (len(after), len(after) - len(raw)))
print('BOM 一致: %s' % (after.startswith(b'\xef\xbb\xbf') == had_bom))
print('行尾一致: %s' % ((after.count(b'\r\n') == after.count(b'\n')) == (crlf == lf)))
