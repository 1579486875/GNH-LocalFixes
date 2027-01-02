# 多模组红字修复补丁（GNH.LocalFixes）

> **多项针对性修复 —— 每一项都对应一次真实故障，每一项都独立生效。**

> **当前版本：1.4.116** · 共 125 项修复，**134 个独立开关**（每一条都能在游戏设置里单独关；准确条数以设置界面顶部汇总为准）。`Patches\` 下 31 个 XML 补丁自 v1.4.10 起也各有开关。完整版本变迁见《技术说明.md》。

> **v1.4.116（2027-01-02）**：全仓性能收口优化：新增启动期全局类型索引缓存 `StartupTypeCache`（构造期钉住快照、结束后自动转为 `WeakReference` 释放内存，消除 139 处 `AccessTools.TypeByName` 在缺模组时的全程序集 `GetTypes()` 重复扫描，显著缩短 1.6/1.7 启动时间），并新增热路径无锁开关缓存 `FastToggle` 消除 5 处高频 Tick/Render 的设置字典查询。

> **v1.4.115（2027-01-02）**：新增【122】`ColonistBarBelowDevColonyGroupsCompatFix`（修复 `Foxy.ColonistBarBelowDev` 在 1.7 下仍查找已重构为 2 参的 `LTO Colony Groups` `CalculateDrawLocs` 旧 4 参方法导致的 `Static..cctor` `NullReferenceException` 红字，将原作 `Transpiler` 安全重定向至新版 2 参 `CalculateDrawLocs` 与 `PlaceBesidePortraits` 并支持自动让路），并压缩简介长度至 8000 UTF-8 字节上限以内。

> **v1.4.114（2027-01-02）**：升级【88】（`Patch_ApplyPatches_FilterRemovedAriandelExt` 覆盖跨模组 Patch 注入，消除 `MiliraGoldenFeatherRecruitRestore` 6 条红字），并新增【115】~【121】：清理 UFLI 推进器空白 `relatedBuildCommands`、合并米莉拉便携控制台双 `<apparel>` 消除 `LastLayer` 报错、保护 FPA 脱衣不覆写头饰露发位（`【117】`）、根治 FPA 边走边做负高潮计数/切动画重置乒乓与非超频无限续命同时 100% 保护 RJW 超频做爱按钮（`【118】`）、双端修复 `MultipleOrgasm + ClimaxFX` 卡 100 与每秒 60 次无限喷水（`【119】`）、阻止 `AutoTranslationCore` MemoryDrop 回盖排在其后的汉化模组（`【120】`），以及将 `RimMT` 并行中的 `RJW_Genes` 催情信息素安全分流回主线程执行（`【121】`）。

> **v1.4.113（2027-01-01）**：新增【114】`RetentacledTStripStubGeneFix`（在不修改第三方文件的前提下，仅当 `pahandabear.retentacled` 遗留基因 `TStrip` 仍为空壳残桩时，将断链图标 `Genes/Tentacle_Body` 指向同模组实际存在的 `TexturesOld/Tentacle_Body`，归入隐藏分类 `HiddenTentacleGenes` 并退出随机基因包池，同时挂接启动收尾与 `AutoTranslatorScanner.ApplyChangedDefBatch` 基因批次后置防覆写还原，消除洋红缺图与旧机翻「面对爱欲打击者」）。

> **v1.4.112（2027-01-01）**：新增【112】`HugsQuickstartCoverageCompatFix`（仅在当前非隐藏初始派系定居点基数超过 15 个时，将 HugsLib 快速测试硬编码传入 `WorldGenerator.GenerateWorld` 的 `0.05f` 极微星球覆盖率自适应上调，从源头消除 19 条 `Failed to find faction base tile` 选址饱和报错）与【113】`DeityNameRuleCaseAndExhaustionFix`（将原版 `NamerDeityChristian` 中误写的小写 `[color]` 规范为匹配 `GlobalUtility` 的 `[Color]` 并清空解析缓存，同时在仅限 `r_deityName` 的神明命名全池耗尽时才平滑追加原版序号后缀，根治 `Could not get new name` 报错）。

> **v1.4.111（2027-01-01）**：新增【110】`VeeAnimalMutatorFix`（为 Vanilla Landmarks Expanded 全部 6 个动物生态突变器补齐世界生成期群系有效动物前置校验，并以按 `(Kind, Biome, IsCoastal, MinCommonality)` 分键的线程安全缓存接管 `GetAnimalKind`，无匹配动物时返回共享空列表而非 `null`，一次性消除 `Venomous` 红字、5 兄弟类空引用崩溃与跨群系脏缓存）与【111】`GroupAnimationOffsetNullGuardFix`（在 `Rimworld_Animations.GroupAnimationDef.GetOffset` 读取 `offsetDefs[actor].FindOffset` 前注入 4 条 IL 判空守卫，缺失、越界或内部 `offsets` 为空时安全跳过查询并保留后半段手动与动态偏移校正）。

> **v1.4.110（2027-01-01）**：新增【109】`SlaveKimonoTextureCaseFix`（在内存纹理索引与前缀树中为 `hehehew.SizedApparelforSlaves` 原地重映射 15 张大小写错位的 `SlaveKimono_*` 贴图与遮罩键为小写 `Slavekimono_*`，消除壮体型缺图红字并恢复遮罩渲染；不改第三方源文件）。

> **v1.4.109（2027-01-01）**：新增【103】`Patch_LoadModXML_WhorebedsCompsContainerFix`（为 Whorebeds 三张窑子床补齐 `<comps />` 容器消除 Unlimited Cumworks 2 条 XPath 报错并恢复精液管网收集）、【104】`Patch_LoadModXML_DragonianDedupIconsFix`（跳过 DragonianRaceMod 同包自重名 4 个 XenotypeIconDef 后续副本消 4 条红字）、【105】`MagicStorageRavenDroneCompatFix`（桥接渡鸦 v1.1.9 的 `IsPhysicalCandidate` 与 5 参 `VanillaStorageCapacity` 恢复 Magic Storage 7 条无人机物流补丁）、【106】`MsxMagicStorageTopologyBridgeFix`（将 MSX 拓扑变更通知桥接至 `NotifyNetworkClients` 消失效红字并恢复跨区即时刷新）、【107】`RavenRjwCumpilationFluidCompatFix`（Finalizer 将渡鸦体液收集 `TargetMethod` 重定向至 3 参 `HandleFluidGatherer` 消【44】隔离）、【108】`RsmfMechDispatcherCompatFix`（屏蔽旧 `now` 参数补丁并无分配桥接至单参 `ShouldTryDispatch(Pawn)` 消【44】隔离）。

> **v1.4.108（2026-12-30）**：新增【101】`DuplicatePsdTextureSkipFix`（跳过同目录已被 `.png/.jpg/.jpeg/.dds` 遮蔽的冗余 `.psd` 纹理，消零 8 条重复加载告警及显存泄漏）与【102】`Patch_LoadModXML_AriandelDiscreteTickFix`（在 XML 加载期仅对 AriandelLibrary 离散整型通道中绝对值 >= 1 的 `<tick>` 小数等价规整为整数，消零 48 条 `Parsed as int` 刷屏，不触碰浮点曲线与小于 1 真缺陷）。

> **v1.4.107（2026-12-30）**：修复文档数字自检的误报——About 的「修复速览（100 条，编号与设置界面一一对应）」说的是**编号上限**（100 条有编号），而总修复项还含图集兜底、墙与门等 3 条无编号修复共 103 条。运行时自检现与 `工具\docstats.py` 同口径：旧写法「现在 N 条」比总修复项，新写法「修复速览（N 条）」比编号上限，不再每次启动误报「文档过期」。不增减修复项、开关或补丁。

| 项目 | 说明 |
|---|---|
| **适用游戏版本** | RimWorld **1.6 / 1.7**（`About.xml` 的 `supportedVersions` 里同时声明了 `<li>1.6</li>` 与 `<li>1.7</li>`） |
| **前置依赖** | [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)（`brrainz.harmony`） |
| **支持的语言** | 模组设置界面是**简中 / 繁中 / 英文三语**（`Languages\ChineseSimplified` + `Languages\ChineseTraditional` + `Languages\English`）；自检日志是「中文说明 + 英文标识符」。本模组**不翻译任何游戏文本**，中英文环境都会生效 |
| **作者** | 大赢经直插白皮赢道 |
| **AI 协作** | 代码由 AI 助手「DeepSeek娘·汐蓝」辅助编写；设计、需求、审阅与实机验证由作者完成 |
| **仓库 / 问题反馈** | <https://github.com/1579486875/GNH-LocalFixes> |
| **详细技术说明** | [技术说明.md](技术说明.md)（各项的根因分析、反编译证据） |

---


## ⚠ 收工必跑：新增修复项的适配检查

```bash
python 工具/check-newfix.py         # 必须 0 报错才能发版
```

**为什么有这一条**：2026-11-09 用户报「【43】明明没装 NMM，界面却不标『目标模组未启用』」。
根因是 `FixToggles.cs` 里 `requiresModById` 是**手工登记表**，而【43】从没登记过 ——
界面不知道该查哪个 packageId，那个状态对它**永远不会出现**。
代码注释里 2026-10-29 已经因为同一原因补过三项，**这是第二次**。

**新增一项修复要同步的 6 处**（脚本查前 4 处）：

| # | 位置 | 漏了会怎样 |
|---|---|---|
| 1 | `FixToggles.cs` 的 `new Entry(...)` | 界面上没这一项 |
| 2 | 三语 Keyed 的 Label + Desc | 界面显示成键名 |
| 3 | **`requiresModById`** | **永远不显示「目标模组未启用」**（本次事故） |
| 4 | **补丁类登记表**（`LocalFixesMod.cs`） | `GetTypes()` 整体失败时该补丁静默漏装 |
| 5 | `xmlPatchFile:` ↔ `Patches/*.xml` | 开关指向不存在的文件 / 文件没有开关 |
| 6 | `About`/`README`/工坊简介/清单图条数 | 交给 `docstats.py` |

**「有没有单一目标模组」是人工判断**，脚本判不出来。所以用
`工具/no-single-target.json` 白名单：**确认没有目标的项连理由一起记下来**。
新增修复项时忘了登记 → 检查报错；「刻意不登记」→ 有据可查。

> 判据一句话：**它有明确的目标模组吗？有就登记 packageId；没有就进白名单写理由。**

---

## ⚠ 收工必跑：高危类型引用审计

```bash
python 工具/audit-type-refs.py      # 必须 0 HIGH 才能发版
```

**为什么有这一条**：2026-11-09 的 v1.4.26 因为【43】里两条无守卫的
`PatchOperationAdd`（往 `BasePawn/comps` 补 `NudityMattersMore.CompProperties_NMM`），
把用旧版 NMM 的玩家整片炸掉 —— **工坊 20+ 玩家取消订阅**。

判据：XML 补丁里出现 `Class="X"` 时，`X` 必须满足**至少一条**，否则报 HIGH：

1. 是**原版类型**（在 `Assembly-CSharp.dll` 的类型表里）；
2. 属于**本模组自己的 dll**；
3. 属于本模组 `modDependencies` 里某个**硬依赖**包的 dll；
4. 该 Operation 带 `MayRequire="<目标 packageId>"`，或被 `PatchOperationFindMod` /
   `PatchOperationTest` / `PatchOperationConditional` 包着。

前三条工具自动判；第四条工具也会识别。判不出来的极少数（命名空间与 packageId
无字面关系）登记在脚本的 `CONFIRMED` 表里，**只能人工加**。

> 同一个错误在 v1.3.28 已经犯过一次（补 `RJW_BGS.RaceGeneDef`，v1.3.29 撤回），
> 当时只写进了 README 的历史变更段、没变成可执行的检查，所以 v1.4.25 又踩了一遍。
> 这一条就是把它变成机械检查。

## ⚠ 开工先查：有没有人提问题

每次维护的**第一件事**不是改代码，是看有没有人在等回复。

```bash
gh issue list --repo 1579486875/GNH-LocalFixes --state all
gh pr    list --repo 1579486875/GNH-LocalFixes --state all
```

工坊评论区也扫一眼 —— 那边的反馈不会进 GitHub，但往往比 issue 更早暴露崩溃。

**放在开工而不是收工**：issue 里常常藏着新版本才有的问题，先看一眼，这一轮的修改方向可能就要变；等收工才看，等于白做一轮。

四种处理：

| 情况 | 做法 |
|---|---|
| 能修 | 修掉 → 说明改了什么 → 回复 + 关闭 |
| 已经解决的 | 回复说明从哪个版本起好的 → 关闭 |
| 不是本模组的问题 | 摆数据 / 证据说清是哪个环节 → 关闭，留一句「有新证据随时重开」 |
| 需要对方回测 | 说明要测什么 → **先不关**，等他回 |

**别留一堆「已回复但开着」的 issue** —— 后来的人会以为问题还没处理。

回复要**耐心、客气、像人写的**：先谢再答、用他给的数字说话、承认自己那边的错。
「什么算 AI 味」的对照表和三段示例在 [`文档/维护-对外沟通规范.md`](文档/维护-对外沟通规范.md)。

⚠ 这条不是建议：2026-11-19 有一条 issue 因为「回复了但没关」被用户点名，
还发现它被提交人点过「重新打开」（`stateReason: REOPENED`），open 状态下很容易让人误解。

## ⚠ 收工必跑：一键全量回归

```bash
python 工具/full-regression.py      # 必须「失败 0」才能发版
```

**为什么有这一条**：闸门一多，就一定会漏跑某一个 —— 这一条把「该跑哪些」变成
一次调用，按仓库里实际有哪些工具**自适应**，同一份代码放进两个仓库都能用。

它覆盖四类：

| 类别 | 查什么 | 典型失败意味着 |
|---|---|---|
| **一致性** | 版本号三处（`About` / csproj / DLL）、开关表、分组排序、编号体系、About 速览、文档数字 | 说明书与实现错位 —— 不报错、不崩，只有人照文档操作时才发现 |
| **接线** | 每个 `Entry` 是否真的被 `TryInstall` 装上、每个 XML 开关是否指向真实存在的补丁文件 | 死开关：界面上有、实际什么都不做 |
| **可达性** | XML 补丁的 defName / 类型在**两个版本环境**里是否都能命中；`requiresModById` 指向的 packageId 是否真的存在 | 静默消失的修复 —— 一条永远不会激活的开关 |
| **卫生** | Python 语法与编译告警、语言目录对一致性、译文引号风格、注释覆盖、静态审计 | 输出脏、未来某次 Python 升级后直接崩 |

其中三条是 **2026-11-17 这轮加**的，都是「数据层看着没问题、游戏里却完全不生效」那一类：

- **语言目录对一致性**：反编译 1.7.5011.24 的 `Verse.LoadedLanguage` 可见，`AllDirectories`
  先试 `folderName`（= `Prefs.langFolderName`，本机是 `ChineseSimplified (简体中文)`），
  **命中就 `continue`，永不回退** `legacyFolderName`。所以两份同名语言目录里，
  只有带括号那份会被加载 —— 只改一份 = 改了没效果，而且逐文件 hash 核对对比的也是那份没改的。
- **前置模组存在性**：`requiresModById` 写成死 id 的开关永远不会激活，界面上也不会提示
  「目标未安装」，等于一条静默消失的修复。
- **Python 语法**：`verify-patches.py` / `audit-toggle-wiring.py` 等几个脚本的 docstring 里
  写了单个反斜杠 + 非法转义字符（Windows 路径、Markdown 反引号），每次运行先打一条
  `SyntaxWarning`。不影响功能，但污染闸门输出，且 Python 3.12+ 会逐步收紧成 `SyntaxError`。

**失败怎么处理**：先看它报的那一行，再**怀疑脚本自己** —— 本轮 23 道闸门里，
有 5 次「报不通过」最后查明是判据口径错了（详见 `文档/口径教训-第三轮.md`），
照着第一版结论去改会把正确的东西改坏。

## 📖 这是什么？（不懂技术也能读）

装了成百上千个模组之后，RimWorld 多少会出点小毛病。常见的就这几种：

- **日志被刷屏** —— 某个模组每秒写一行废话，真正的问题被埋在几万行里；
- **功能明明装了却不起作用** —— 而且游戏不报错，你根本不知道哪里不对；
- **隔一会儿就卡一下** —— 某个模组在后台反复抛异常再自己吞掉；
- **某个操作直接崩** —— 打开某个界面、生成某个人物就出错；
- **两个模组互相打架** —— 谁都不肯改，你夹在中间。

这些毛病的共同点是：**模组作者自己写错了一行，或者两个模组撞上了**。
报给作者要等，自己又改不动 —— 卡在中间很难受。

**本补丁包就是把这些毛病一个个找出来、就地修掉。**

它修的是一批**互相独立**的小问题，每一个都遵循「最小改动」原则：
只碰必须碰的那一行，其余一律不动。其中任何一项没生效，
都不会影响其余任何一项 —— 它要修的，恰恰就是「一处失败、连累一片」这类毛病。

> 💡 **一句话**：它不是内容模组，不会给你加任何新东西；
> 它只是让**你已经装的那些模组**能正常工作。

---

## 🚀 三步装好

### 创意工坊订阅（推荐）

在创意工坊搜「多模组红字修复补丁」订阅即可。**记得同时订阅 Harmony**（如果还没装）。

### 手动安装

**第 1 步**：确认已经装了 **Harmony**。
绝大多数整合包都自带；没有的话去创意工坊订阅（搜 `Harmony`，作者 Andreas Pardeike）。

**第 2 步**：把 `模组兼容修复补丁` 这个文件夹整个放进 RimWorld 的模组目录：

```
<你的 Steam 库>\steamapps\common\RimWorld\Mods\
```

放好之后，目录结构应该是这样（`About` 里必须有 `About.xml`）：

```
Mods\
└── 模组兼容修复补丁\
    ├── About\
    │   └── About.xml
    ├── Assemblies\
    │   └── GNH.LocalFixes.dll
    └── Patches\
        └── （24 个 XML 补丁）
```

**第 3 步**：启动游戏 → 主菜单点「模组」→ 找到「多模组红字修复补丁」→ 勾选启用。

**排序**：把它放在**模组列表靠下的位置**（Harmony 之后，最好也在被它修复的那些模组之后）。
About.xml 里已经写好了 `loadAfter`，游戏的自动排序基本能处理对；
实在不确定就放最后。

> 改完顺序记得点「保存」，游戏会提示重启 —— 重启后生效。

---

## 🎮 装好之后怎么用？

**不用做任何事。** 装好、启用、进游戏，它就自动开始工作了。

### 134 个设置项（每一项都能单独关）

**选项 → 模组设置 → 多模组红字修复补丁**

界面按**七类**分组，顺序固定：**诊断工具 → 性能剖析 → 崩溃与卡死 → 日志刷屏 → 兼容与判定 → 行为与设置 → XML 补丁**。
每组内部**有编号的修复按编号从小到大排**，无编号的（诊断工具、性能剖析、XML 总控）排在该组**末尾** ——
所以从上往下读，编号是递增的，不会出现「…【61】【65】【54】」这种跳来跳去。

> 开关右侧会对**异常状态**做标注（正常项不标 —— 没标就是好的）：
> 灰色「已关闭」= 你关掉了；暗黄「目标模组未启用」= 这一项要修的模组不在场（没装、或者装了没勾选，都算），它在空转。

> ✅ **134 个开关覆盖全部 122 条编号**（编号与开关**不是严格一一对应**，两个方向都有）：
> - `xmlPatchGate` 本身不修任何问题、只是让 XML 补丁能单独关掉，所以它**不占编号**；
> - 一条修复可能占两个开关（「乐器分组」「telanda 争用」各拆成两条，方便单独排查）；
> - 一个开关也可能覆盖多条 —— 「配置自检噪音」这一个 XML 文件里装着 **11 节**彼此独立的小修复
>   （文件内用 A~K 编号，避免与全局修复编号撞车），关掉它就是那 11 节一起关。
>
> ⚠ 上面这些数字由 `工具/docstats.py` 从源码数出来；`工具/check-about-list.py`、
> `工具/check-lang-numbers.py`、`工具/check-default-off.py` 分别盯「About 速览 ↔ 实现」
> 「三份语言文件的标题编号 ↔ 实现」「自称默认关闭的项是否真的默认关闭」。
> **不要手改这些数字**；hand-edit 一定会和实现失同步（本仓库已经踩过两次）。
> 「坏程序集不再拖垮整批补丁」的实现虽然不是 `[HarmonyPatch]` 类（它是给 `Assembly.GetTypes()`
> 挂的一层兜底），但它同样登记在 `FixToggles` 里、同样可以在界面里关掉。
> 改完要重启游戏才生效。
> 24 个 XML 补丁从 v1.4.10 起都能在界面最下面那一组里单独关掉；
> 删掉对应 XML 文件同样有效 —— 两种方式等价。

### 每条的「问题简介」是分段的（v1.4.84 起）

**设置界面里每一行下面那段小字（问题简介），从 v1.4.84 起按「信息层」分段**，
用空行隔开「问题 / 根因 / 本项 / 边界」——**不再是「一大坨连续文字」**。

**为什么改**：一段连续的长文字在游戏 UI 里会撑成一大块，玩家读三行就跳过了。

**85 条的分段情况**（⚠ 这是 v1.4.84 做分段时的快照；之后又加了几条开关，本表未逐条重新统计 —— 上表三个数字之和 85 与当前 121 个开关的差，就是新增未计入的那几条）：

| 情况 | 条数 | 说明 |
|---|---:|---|
| **有分段** | **54** | 用空行分成 2~5 段 |
| 无分段，180~215 字 | 4 | **判断后「不改」** —— 它们是「一句话说完」的类型，硬拆反而更难读 |
| 无分段，< 180 字 | 27 | 本来就不需要（UI 里 2~3 行） |

**分段的判据不是「字数」，是「信息层数」**：

- **值得分段**：
  - **多种症状并列**（如【39】三处调试输出、【63】五层结构）
  - **「症状 → 根因 → 本项 → 边界」四层结构**（如【61】691 字）
  - **有「用法」要单独说明**（如「详细错误勘探」）
- **不值得分段**：
  - **一句话说完的**（如【37】215 字：「模组写了 `visible` 字段，1.6/1.7 都没有 → 删掉不改变行为，只消日志」）
  - **只有「问题 + 修法」两句的**
  - **本来就很短的（< 180 字）**

> 这一条**不需要改代码**，纯文字改动；
> 但它影响「玩家能不能快速读懂每条修的是什么事」，
> 所以从 v1.4.84 起算作一次**界面可读性改进**。
>
> **改完要重启游戏才生效**（简介是编译进 dll 的）。

| 分组（界面从上到下的顺序） | 项数 | 里面是什么 |
|---|---|---|
| **诊断工具（默认关闭，不占编号）** | 7 | 一个总控 + 六个只读探针：**RJW 高潮取证**、**详细错误勘探**、**世界生成期死亡取证**、**定位 Parsed X as int**、**贴图图集断点探针**、**衣物层探针**。**总控是「全选」语义**：总控一键全开或全关本组六个探针，总控自身只有在六个子项全部开启时才显示勾选。它们都只读、不改游戏数据、不卸载别人的补丁 |
| **性能剖析（默认关闭，不占编号）** | 1 | 只有一项：关掉游戏自带的 DeepProfiler。**出厂默认关**——它省日志和内存，但也会让开发者模式的性能剖析失效 |
| **崩溃与卡死** | 27 | 不修就会崩、卡死、或者「一处失败连累一片」的那些 |
| **日志刷屏** | 21 | 只刷日志、不影响玩法的：神殿警告、RJW-Genes 调试输出、载具调试菜单、RJW PE 废弃定义、RI-Furniture 房间要求自检、实时绘制空引用、三处调试输出、读档 /fixPawn 报错、重复「可分配」组件、机械师带宽面板、世界生成 720 条「找不到玩家派系」、设施链接重复告警、鼠族基因扩展的调试输出、Def 描述首尾空白、TSIND 车库门静默、**空音效静默【73】**、**设置界面图标刷红字【74】**、RJW 技能排序扩展 |
| **兼容与判定** | 42 | 射程计算、中文环境下 DLC 名判定失效、XmlExtensions FindMod、两个模组抢同一批 defName，外加 ExtraWeapon2 死亡回调护栏、淫妻与公牛的两条、无限精液工坊的组件引用、帝国头衔集合改动、**Graphic_Appearances 空引用兜底【72】**、**LH 胸腹扩展误放大外来高清 SA 贴图【80】**、**Rimefeller 后台线程刷新建筑师面板报错【81】**、**ShameAndDesire 机械族无社交关系导致恋人查询空引用【82】**、**RavenRace NSFW 的 RJW 兼容补丁引用旧 API 导致性行为失败【83】**、**MilianChancellor（代行者）初始化被新版 AriandelLibrary 补丁异常中断【84】**、**ElToro_BAddon 的 BestialLovers Postfix 未判 relations 为空导致机械族目击报错【85】**、**AutoTranslator 旧版 UI 测量拦截在 ModSummaryWindow 绘制期间的原生崩溃守卫【86】**、**VoidUniverseVGE 引擎足印补丁在生成新地图时误用 Find.CurrentMap 的空引用守卫【87】**、**SA 身体部位字段恢复（原独立模组并入）** |
| **行为与设置** | 3 | 领袖头衔保护、抵消「月经体液」每次启动强制关设置、RJW 高潮节奏 |
| **XML 补丁（可单独关闭）** | 32 | 31 个补丁文件各一项 + 组末的总控 `xmlPatchGate`（不占编号） |

顶部有三个批量按钮：**全部开启（默认）** / **全部关闭** / **只留「崩溃与卡死」**。
每一项下面都有一行说明（中文环境中文、英文环境英文），写清它修的是什么、关掉会怎样。

**2026-12-22 独立巡检订正**：`SA 身体部位字段恢复` 组件只处理 **Human 与 SnowRabbit**，不能覆盖 Wolfein 等外星种族。AutoTranslator 后续版本已把外星种族的 SA 逻辑字段也写入中文译文，需在自动翻译侧停用 `SizedApparel.*` 逻辑字段译文；详见 `源码/SABodyPartFieldRestoreFix.cs` 文件头订正留痕。本条仅订正文档，不改组件行为。

**2026-12-23 长期防护升级**：在既有 `saBodyPartFieldRestore` 开关下新增 `AutoTranslatorSAFieldGuard`（源码 `源码/AutoTranslatorSAFieldGuardFix.cs`）：在 AutoTranslator 4.6 的 `ApplyDefBatch` 运行时内存注入入口，仅丢弃 `SizedApparel.*` 的结构字段（partName/boneName/defaultHediffName/bodyPartOf/customPath/defNameOverride/name/hediffName/varName/newHediffName/bodyPartName 等），保留 label/description 的自动翻译；Human/SnowRabbit 的每 60 tick 恢复仍作二道兜底。AutoTranslator 不在场或改版时反射自动让路。版本 1.4.95。另在 `StaticConstructorOnStartup` 由 `SAFixNativeSkeletonGuard` 还原原生 DefInjected 翻成中文的 `SkeletonDef.name`（全种族：aya人工种族SA/NL体型兼容/希尔薇SA/战舰少女SA 等，只恢复骨骼名，不动坐标/贴图）。

**2026-12-24 新增【81】Rimefeller 的后台线程重载回调改主线程**：Rimefeller 给 HugsLib 的 `LoadReloadInitialize` 挂了 Postfix，而 HugsLib 把这个长事件放到后台线程运行；Postfix 末尾的 `MainTabWindow_Architect.CacheDesPanels()` 会在非主线程触发建筑师面板懒加载与管线拆除按钮的贴图读取 → 每次启动 12 条跨线程 ERROR + 1 条 [BAM Tab Manager] TargetInvocationException（共 13 条）。本项仅在 `Rimefeller.RimefellerMod.Postfix` 被非主线程调用时跳过，并用 `LongEventHandler.ExecuteWhenFinished` 排到主线程收尾时原样重放；其余模组的 Postfix 不受影响，Rimefeller 的分类归整与面板刷新照做。未启用 Rimefeller、签名不符或手动关闭本项即不介入。实测（quicktest PID 47044）：12 条跨线程贴图 ERROR 归零；同链的 BAM TargetInvocationException 仍留 1 条——它是独立根因（启动期 Current.Game 为 null 时 BamTabMover 枚举 ResolvedAllowedDesignators 取 Current.Game.Rules 空引用）。【2026-12-26 已纳入本项】重放时若 `Current.Game == null`（启动期尚无进行中的游戏）则跳过本次重放并写 INFO 日志，BAM 的启动期报错随之消失；运行中定义重载（`Current.Game != null`）仍原样重放。依据：Rimefeller 1.2.2086 的 1.7 定义中 47 个非抽象 ThingDef 有 30 个本就自带 Rimefeller 分类、16 个分类为 null（原循环也跳过），唯一被原循环改写的是不可拆除的油污 `Filth_OilSlick`（空串分类），故启动期跳过不会丢失任何正常建筑分类。版本 1.4.98。

**2026-12-26 新增【82】ShameAndDesire 机械族目击不再触发原版恋人查询空引用**：S&D（核心/不忠等）在机械族目击裸体、被目击、宾客反应等路径里直接调用原版 `LovePartnerRelationUtility.LovePartnerRelationExists` / `HasAnyLovePartner`，而机械族没有社交关系追踪器（`pawn.relations == null`，原版 `Pawn.SpawnSetup` 自己就判 `relations != null`，是合法状态），原版查询解引用即 NRE——12-26 20:34 一次机械族目击连刷 **19 条 ERROR**（栈顶：`LovePartnerRelationExists` 15 条、`HasAnyLovePartner` 4 条）。本项给原版三个查询 `LovePartnerRelationExists` / `ExLovePartnerRelationExists` / `HasAnyLovePartner` 各挂一个 Harmony Prefix：只在 `pawn/first/second == null` 或 `first.relations == null` 时按「没有恋人／前任」返回 `false`，正常 Pawn 一律走原逻辑；不改 S&D 或游戏本体文件，不吞异常，不改 `IsLovePartnerRelation` 等纯 Def 判断。S&D 五件套全量反编译里，会解引用 relations 的 `LovePartnerRelationUtility` 调用只有这三类（其余仅 `IsLovePartnerRelation` 纯 Def 判断），全部被守卫。原版 1.6 与 1.7 的三个方法签名经反编译核对一致（编译基线钉 1.6）；未启用 S&D（`eagleowl.sd.core`）时不显示该开关的消耗提示，前缀挂在原版方法上、S&D 不在时只是恒放行零副作用；手动关闭本项则根本不安装。**边界**：S&D 自身另有 42 行（21 个文件）对 `pawn.relations.` 的直接访问（如 `InfoHelper.cs:955`、`Envy.cs:193`），本项不守卫那些路径；若机械族以被看者等身份进入可能另露新条目，属上游缺陷、非本项失效。版本 1.4.98。

**2026-12-27 新增【83】RavenRace NSFW 的 RJWCompat 坏 Prefix 兼容替换**：RavenRace NSFW v1.1.8 的 `1.7\RJWCompat\Assemblies\RJWCompat.dll` 里，`RavenRace.RJWCompat.Patch_SexInteractionHelper.Prefix` 按旧版 RJW 编译，IL 的 `IL_00ce: callvirt` 仍引用 `rjw.RjwSexTypeDef rjw.Modules.Interactions.SexInteraction::get_Sextype()`；当前 RJW 的 `Sextype` 返回 `rjw.xxx.rjwSextype`、旧类型已不存在，所以任何走到 `SexInteractionHelper.ChooseInteraction` 的 RJW 性行为（Boomalope 交配、虫族性侵等）都在 JIT 阶段抛 `MissingMethodException`（try/catch 接不住），toil 4 中断、结算不发生，每次失败再带 1 条 `JobDriver_SexBaseInitiator.End()` 次生 NRE。**本项不牺牲功能**：启动后自动检测坏 Prefix 的 IL 仍引用缺失签名，才在 `[StaticConstructorOnStartup]` 之后的 `LongEventHandler.ExecuteWhenFinished` 阶段，从 `ChooseInteraction` 上按 PatchMethod 精确 `Unpatch` 这一条，并挂上本包的等价 `ReplacementPrefix`——用当前 RJW 的属性反射读取 `Sextype` 打印日志、用静态缓存的反射复刻「玩家手动选定互动 → 强制应用」全流程；无选定互动时前几行直接放行（无反射、零分配、不 LINQ）。**自动让路**：若作者将来重编修好（IL 不再引用旧签名）或移除该 Prefix，本项跳过不解绑；RJW 未启用/接口缺失时安静跳过；作者修改后只有仍能确认旧 token 缺失才会动手，失败会回滚自己的补丁并记 Failed。只动 `Patch_SexInteractionHelper.Prefix`，不碰 RavenRace/RJW 其它补丁，不改任何第三方文件。另：设置界面中【81】【82】的简介已按统一风格精简（详细说明保留在本 README 与对应源码文件头）。版本 1.4.99。

**2026-12-27 新增【84】MilianChancellor（代行者）静态构造被新版 AriandelLibrary 的 Harmony 补丁异常中断**：Steam 于 06:14 自动更新 `AriandelLibrary.dll` 后，`AriandelLibrary.AL_ShroudPower : AL_Ability : LegacyShroudAbility` 自己不再声明 `CanCast`（改由基类 `LegacyShroudAbility` 继承）；旧 `MilianChancellor.dll`（0.9.17）的 `Compatibility..cctor` 调 `RegentImperium.Initialize()`，后者用 `AccessTools.PropertyGetter(AL_ShroudPower,"CanCast")` 拿到继承 getter 并交给 Harmony 3 挂前缀，被 `IsDeclaredMember()` 拒绝，抛 `ArgumentException: You can only patch implemented methods/constructors. Patch the declared method virtual Verse.AcceptanceReport AriandelLibrary.Spell.LegacyShroudAbility::get_CanCast() instead.`；静态构造中断且被 CLR 缓存失败，后续调用 `Compatibility.IsChancellor` 的生成/技能流程再抛 `TypeInitializationException`。**本项（最小让步）**：只给 `RegentImperium.Initialize` 挂一个精确 Finalizer——仅当异常是 `ArgumentException` 且消息同时包含 `You can only patch implemented methods/constructors` 与 `AriandelLibrary.Spell.LegacyShroudAbility::get_CanCast` 时吞掉并记一次 INFO，让 cctor 继续执行 `RegentCombat.Initialize` / `RegentDefaults.Initialize` / `RegentWork.Enable` 与后续 Def 校验；其它异常原样返回。**代价（逐字写明）**：`Initialize` 在失败点之后的 ShroudPower 相关挂载（`GizmoDisabled` / `Activate` 重载）仍不会执行，该子功能原本就因崩溃不可用，本项不声称恢复它；要等上游修复。**自动让路与顺序**：MilianChancellor/AriandelLibrary 缺失，或 `AL_ShroudPower` 已自行声明 `CanCast`（getter 不再继承）或该属性消失时跳过不挂；作者以后用别的方式绕过则 Finalizer 空转放行。本项需 LocalFixes 排在 `eddie.milianchancellor` 之后（Mod 类按 activeMods 顺序构造，早于它时程序集尚未加载、TypeByName 会返回 null）；当前 ModsConfig 位次 1193 > 926，About.xml 的 `loadAfter` 已登记 `eddie.milianchancellor`。版本 1.4.100。

**2026-12-27 新增【85】ElToro_BAddon 的 BestialLovers Postfix 空 relations 守卫**：13:30 全局日志扫描报告显示，真实会话 PID 5812 在 13:27:18/13:29:39 出现 16 条 S&D 机械族目击 NRE。栈顶全部是 `ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers.Postfix(Pawn first, Pawn second, ref bool __result)`（ElToro_BAddon.dll 416,256 B / 2026-12-06 18:42:12）：原作者写的是 `if (!__result && first != null && first != null && (first.relations.DirectRelationExists(...)))`——把 `second != null` 笔误成第二个 `first != null`，且完全没有判 `first.relations`；机械族等非社交 Pawn 的 `relations == null` 是原版合法状态。【82】的 Prefix 已正确让原版查询安全返回 false（日志有 `【82】首次拦截`），但 Harmony 的 Postfix 链照常执行 ElToro 的这个 Postfix，它见到 `!__result && first != null` 就解引用 `first.relations` 再次 NRE；即【82】没失效，只是把同一底层缺陷推到了同链第三方 Postfix。**本项（保意图、零功能损失）**：不动第三方 DLL/XML、不回退【82】、不吞异常；在 LocalFixes Mod 构造期（当前 activeMods 位次 1193 > ElToro.BAddon 1043，About 已 loadAfter）给 ElToro 的这个 Postfix 方法本身加一个 Harmony Prefix：`first == null || second == null || first.relations == null` → 返回 false 跳过该 Postfix 方法体（不修改 `__result`，保留【82】/原版已算出的安全值），首次命中写一条 INFO；否则返回 true，作者的 MatingCompanion / ChosenPartner / LifePartner 三种 BestialLovers 关系判定原样执行。对 `second == null` 也跳过，是作者原代码笔误想表达的守卫本意。**自动让路**：ElToro_BAddon/目标 Postfix 缺失，或参数不再精确为 `(Pawn first, Pawn second, ref bool __result)` → 写 INFO 跳过；作者日后自行补判空后，本守卫对正常输入放行其新逻辑、对空输入跳过的正是其新逻辑也不会解引用的路径（不覆盖新逻辑）；关闭开关即不安装。热路径仅 3 个空引用判断，无 LINQ/分配。版本 1.4.101。

**2026-12-27 新增【86】AutoTranslator 4.6 旧版 UI 测量拦截在 ModSummaryWindow 绘制期间的原生 AV 崩溃守卫**：19:44 崩溃分析报告实证——生成世界加载界面下方的 `Verse.ModSummaryWindow` 每行文字高频调用 `Verse.Text.CalcSize`，被 AutoTranslator `ResolveLegacyTextForMeasurement.Prefix`（全局挂 `Text/GenUI/GUIStyle` 的 `CalcSize/CalcHeight/GetWidthCached`）接管后进入 `UIInterceptor`，在主线程 JIT 代码中触发进程级 `0xC0000005` 访问违例；12-17/18/19/23/27 至少 5 份 dump 同一崩溃家族（落点分别在 NormalizeChineseVariant、EqualityComparer、ConcurrentDictionary、Regex、GC 分配），与任何 Def 或红字无关。**保意图修法**：不改 AutoTranslator DLL/设置、不全局关闭作者的旧版 UI 拦截。给原版私有静态 `Verse.ModSummaryWindow.DrawContents(Rect)` 挂最薄的作用域 Prefix/Finalizer 维护 `[ThreadStatic] summaryDrawDepth`；再给 AutoTranslator 的 `ResolveLegacyTextForMeasurement.Prefix(object[])` 方法本身挂嵌套 Harmony Prefix（与【85】同机制）：仅当 `summaryDrawDepth > 0`（正在绘制 ModSummaryWindow）时返回 false 跳过作者旧版测量 Prefix，文本度量回到游戏原版；绘制结束（正常或异常退出都由 Finalizer 还原、不吞异常）后返回 true，作者原拦截一字节不改地执行——普通界面、工具提示、其它加载画面文字的实时 UI 翻译测量照常。**让步**：仅 ModSummaryWindow 绘制期间，已被旧版拦截缓存译文的文字量宽/量高按原文而非译文计算，该加载画面窗口可能轻微宽度偏差/截断/留白，离开加载界面立即结束；不改显示内容/存档。**自动让路**：只对已知受影响二进制 MVID `1a8778a5db434dcaa7fd873846d34878`（1.7 AutoTranslator DLL 2,771,456 B / 2026-12-21 19:26:03）生效；作者更新后 MVID 变化即写 INFO 自动让路、完全不挂；类型/Prefix/DrawContents 缺失或签名变化安静跳过；安装后复核两处 Harmony 补丁表，失败回滚并交 FixReport 记 Failed；独立开关 `autoTranslatorLegacyMeasureSummaryGuard`；About loadAfter 已登记 `Auto.AITranslation.Core`。版本 1.4.102。**边界（如实声明、不夸大）**：原生 AV 的确切根因（UIInterceptor 数据竞争 / GC 堆损坏 / 注入副作用等）尚未由 AutoTranslator 作者确证，本项是按崩溃栈做的**症状级规避**，不是修复 UIInterceptor 根本缺陷；历史 5 份 dump 都落在 ModSummaryWindow，但同一 DLL 在其它高频 CalcSize 界面理论上仍可能触发同类 AV，本项只关闭已定位窗口，**不保证其它界面或其它根因不再崩**，需长期实机观察。MVID allowlist 是保守方向（宁漏勿伤）：不覆盖同版本号但不同构建来源/跨平台的其它 MVID，也不对未知新版本自动生效；作者更新后本项**一次装配期 INFO 日志**自动让路、不再挂载，若更新后生成世界仍出现同类崩溃，请把新 `Player.log` 与崩溃转储里的新 MVID 反馈给维护者，人工确认后再追加到受影响清单。

**2026-12-28 新增【87】VoidUniverseVGE 的引擎足印 Postfix 在新地图生成阶段误用 Find.CurrentMap 的空引用守卫**：00:30:35 崩溃诊断的日志里，第一次 Quickstarter 地图（涅瓦莲逆重飞船探索队）生成时出现 `Error in GenStep: NullReferenceException`，栈顶为工坊 3587277884《Dlc collaboration - Void universe》（`HaiLuan.VoidUniverse`）的 `VoidUniverseVGE.Patch_InsideFootprint.postfix(ref bool __result, IntVec3 loc, Map map)`（`1.7\VGE\Assemblies\VoidUniverseVGE.dll`，8,704 B，2026-10-13，源码行 `Patch_DrawSubstructureFootprint.cs:77`）。反编译与 IL：作者虽然收到 `map` 参数，方法体却两次直接 `call Find::get_CurrentMap()` 取 `listerThings`（IL_0014、IL_002e）；新地图 GenStep 时 `Find.CurrentMap` 仍为 null，于是链式访问抛 NRE。游戏引擎捕获了该 GenStep 异常并继续进入地图（它不是 00:30:35 的进程级 `ExecutionEngineException` 崩溃）。**修法（保意图 · 只纠正异常路径的地图来源）**：不改第三方 DLL/XML、不重写正常路径。给外层原版 `RimWorld.GravshipUtility.InsideFootprint` 挂 Finalizer（原方法返回 bool，可合法注入 `ref bool __result` 与参数 `loc/map`；作者 postfix 返回 void，首版直接给它挂带 `ref __result` 的 Finalizer 会被 Harmony 以 A void operation has no result 拒绝，已实机验证后改为外层方案）：正常返回（`__exception == null`）原样返回、作者代码零改动；仅当异常是 `NullReferenceException` 且 `Find.CurrentMap == null`、传入的 `map` 有效时，按作者同一逻辑重算——取 `map.listerThings` 中 `VGEDefOf.VGE_GravhulkEngine` / `VGEDefOf.VGE_GravjumperEngine` 两种引擎（反射作者 `VGEDefOf` 静态字段，不新造 Def），逐一同作者公开静态 `GetRadius(Thing)` 计算半径，仅当原本 `!__result && loc.InHorDistOf(engine.Position, radius)` 成立时置 `__result=true`；只吞这一条已确认的生成期 NRE 并写一次 INFO。其它异常、或 `Find.CurrentMap` 非空/map 无效时原样返回 `__exception`；回退自身若失败则保留原始异常上抛、不掩盖。**自动让路**：安装前扫描第三方 postfix 的 IL，用模块 `ResolveMethod` 解析每个 call/callvirt 的真实目标（外部方法在 IL 中是 MemberRef token，不能与 MethodDef token 直接比数值），确认仍调用 `Verse.Find.get_CurrentMap`；作者日后改用 `map` 参数后该调用消失 → 写 INFO 自动让路、不挂 Finalizer。回退仅在异常 `StackTrace` 明确含 `VoidUniverseVGE.Patch_InsideFootprint` 时执行，不吞其它异常。目标类型/签名/`GetRadius(Thing)` 缺失也 INFO 跳过；安装后 `Harmony.GetPatchInfo` 复核 Finalizer，失败 Unpatch 回滚并交 FixReport 记 Failed。独立开关 `voidUniverseFootprintCurrentMapGuard`（兼容组紧接【86】），`requiresModById=hailuan.voiduniverse`，About loadAfter 新增 `HaiLuan.VoidUniverse`（本机位次 232 < LocalFixes 1199）。**边界**：仅修「Find.CurrentMap 为空导致 NRE」这一条生成期路径；若作者在 `Find.CurrentMap` 非空但指向另一张地图时仍读取旧地图，本项不改变其行为（正常路径照旧），需上游改为使用 `map` 参数；不解决 00:30:35 的 ExecutionEngineException 崩溃或 19:44 的 AutoTranslator UI AV。热路径正常路径只多一次 Finalizer 判空；回退只在原本必崩的生成路径运行，首次写 INFO。版本 1.4.103。另：v1.4.102 精简了设置界面【84】【85】【86】三语文案（详见技术说明）。

> **★ 改动要重启游戏才生效。** 补丁一旦挂上就没法中途摘掉 —— 这个界面决定的是
> 「下次启动游戏时装哪几项」，而不是运行时动态开关。改完请正常退出重进。

> **那我什么时候该关某一项？** 绝大多数情况不用动。真正需要关的只有一种：
> **上游模组自己把问题修好了，而我们的补丁会盖掉作者的改动**（「替原版做判断」型，
> 不是「补空值」型）。详见下面的
> [上游模组更新后，本补丁会不会帮倒忙？](#-上游模组更新后本补丁会不会帮倒忙)。

两个历史最久的开关（**保护自定义的领袖头衔**、**修复 VFE Empire「乐器空间」的空引用崩溃**）
仍在「崩溃与卡死」/「行为与设置」两组里，说明文字一字未减：

- **领袖头衔**：已经定好的头衔（主席、教宗……）不会再被重新随机。想给某个文化换头衔：
  把头衔清空（或临时关掉这一项）再点一次「随机符号」。
- **VFE 乐器空间**：九个用到它的爵位（Archcount / Marquess / Archduke / Magister / Despot /
  HighStellarch 等）的房间需求靠它才能正常工作。**★ 多数情况下不用管它** —— 本补丁会先探测
  「原版那句判断现在还崩不崩」，一旦发现 VFE Empire 自己修好了就**自动让路、什么都不做**。
  只有「作者改了判断逻辑本身的写法」时才用得上这个开关。

### 🟢 洋红方块（污渍 / 雕塑 / 废墟 / 光效）—— **1.4.82 实测兜回 169/180（约 94%），成功率 99.4%**

> **⚠ 2026-12-02 23:07 实测数据（1.4.82 / 引擎 1.7.5026.1164 / 1,180 模组）**：
>
> ```
> 【图集兜底】滚动汇总（第 170 次）：成功 169 / 跳过（原版未失败）2683 / 枚举为空 0 / 单张取不到 0
> ```
>
> | 指标 | 值 | 说明 |
> |---|---:|---|
> | **`attempted`（实际进兜底）** | **170** | 已稳定，不再涨 |
> | **`fixedCount`（成功修好）** | **169** | |
> | **成功率** | **99.4%** | 169 / 170 |
> | `跳过（原版未失败）` | 2683 | 原版本来就好的 graphic（不该被碰） |
> | **`枚举为空`** | **0** | 枚举完全正常 |
> | **`单张取不到`** | **0** | 单张取完全正常 |
> | `兜底时抛异常` | **0** | 无异常 |
>
> **完整的账**：
>
> ```
> No textures found（原版失败日志）  = 180
> attempted（实际进兜底）            = 170
> fixedCount（成功修好）             = 169
>
> 180 − 170 = 10   ← 从来没进兜底（其中 6 个是 Things/Special 的启动早期光效）
> 170 − 169 =  1   ← 进了兜底但没修成
> 180 − 169 = 11   ← 最终没修好的
> ```

**修法**：`Graphic_Collection.Init` 在「多图集取不到图」时会退化成洋红方块。
本补丁加了一层兜底：原版失败时，改用「枚举虚拟层文件名 + 单张直取」重建图集。
**原版逻辑一行不改，它成功时本补丁零开销。**

#### ⚠ 不要用 `No textures found` 的条数判断补丁有没有用

**（这一条是踩了 4 轮才想明白的，写在这里免得你也被误导）**

日志里的 `Collection cannot init: No textures found at path ...` 是 **`Graphic_Collection.Init` 自己打的**，
**发生在我们的兜底之前**。

**所以**：
- **`Init` 先打一条日志**（`No textures found` 计数 +1）
- **然后我们的 `Postfix` 把这张图修好**
- **日志条数不会因为修好而减少** —— 它照旧是 180

**正确的判断方式**：看 `Player.log` 里搜 `【图集兜底】滚动汇总`，**看「成功 / 第 N 次」那个比值**。

**那剩下约 11 个是什么**：

| 来源 | 条数 | 说明 |
|---|---:|---|
| **`Things/Special`（启动早期光效 Darklight / Fire / Redlight）** | **6** | `CompDarklightOverlay..cctor` 在 `StaticConstructorOnStartupUtility.CallAll()` 里跑，**那时 Harmony patch 还没装上**（`Install()` 在 `Mod` 构造函数里，`CallAll` 在其之后） |
| 其他 | ~5 | 待查 |

**这 6 个「启动早期光效」是有办法补的**（把 `Install()` 提前到 `[StaticConstructorOnStartup]` 类的静态构造里），
但那是**另一件事**，不在 1.4.82 的范围。

**1.4.78 → 1.4.82 的进展**：

| 版本 | 现象 | `fixedCount` |
|---|---|---:|
| **1.4.78 第一版** | 漏了 `TryInstall` → `Install()` 从没跑 → 静态字段全 null → **2,927 条 NullReferenceException** | **0** |
| **1.4.78 第二版**（修了 `TryInstall`） | **NRE 归零，真的兜回 3 个** | 3 |
| **1.4.79** | 加了四条「限前 3 次」的诊断 | 3（看不到真数） |
| **1.4.80** | 删了 `graphicData` 判空 + 加了全量汇总 | 3（汇总时序错，打了「尝试 0」） |
| **1.4.81** | 汇总改成**滚动汇总**（每 50 次一条） | **≥ 149** |
| **1.4.82** | 汇总节流改每 10 次（能看到全过程） | **169 / 170 = 99.4%** ✅ |

**所以现在的状态是「修好了约 94%，还剩约 11 个（其中 6 个是启动早期光效）」** ——
**不是「已修复」，但已经是很高的覆盖率了。**

#### 1.4.84 新增【76】：把那条链修好，不再只是绕过它（治本）

上面那一整节讲的都是**兜底**（治标）：原版失败之后，我们绕开坏掉的那条链，用「单张直取」把图补回来。它能把 169/180 救回来，但**每建一个新图形都要再兜一次**，而且剩下的那 11 个永远兜不到。

**根因（反编译 Waylith.dll 逐行走出来的，不是猜）**：

```
ContentFinder<Texture2D>.GetAllInFolder(path)
  └─ Resources.LoadAll<Texture2D>("Textures/" + path)
       └─ Waylith 的 EnumerateResourcePathsUnder
            └─ ResourceFiles.TryResolveCaseInsensitive(path, expectFile: false)
                 └─ ResolvedDirectories.GetOrAdd(path, 解析函数)   ← 会把 null 也缓存
```

清这个字典的唯一位置是 `AddVirtualFiles()`，而它**只在 ContentPack.Mount 时调用** ——加载结束后再也不清。所以只要某条路径解析失败过一次，`GetAllInFolder` 对它就**永远**返回 0。

**修法**：Waylith 提供了 `ResourceFiles.ForgetListings()`（public，引擎自己零调用，是留给模组用的）。进地图时调一次，把 `ResolvedDirectories` 里的 null 全清掉，解析会重新走一遍
（此时虚拟根已齐，会成功）。然后再清两处已经固化的坏图形：

| 清哪里 | 为什么 |
|---|---|
| `GraphicData.cachedGraphic` | Def 上缓存的图形对象 |
| `Thing.graphicInt` / `styleGraphicInt` | **地图上已经生成的实例**各自缓存了一份。只清 Def 的话，已经出现的污渍、雕塑、废墟**依然是洋红** |

第二步用的是原版的 `Thing.Notify_ColorChanged()` —— 反编译确认它同时做三件事：清 `graphicInt`、清 `styleGraphicInt`、标记 `MapMeshDirty`（这块网格要重画）。

**挂在哪一步**：`MapDrawer.RegenerateEverythingNow` 的 **Prefix**。三个理由：

1. **主线程** —— `Map.FinalizeInit` 是通过 `LongEventHandler.ExecuteWhenFinished` 把重画排进队列的，队列由主线程执行；
2. **顺序对** —— Prefix 在重画之前，所以重画用的是清理后重新解析的图；
3. **关得掉** —— Prefix 第一行就是开关判断，关掉本项后它直接返回，什么都不做。

**怎么自己验**：搜 `【断链修复】`，应该看到这样一行 ——

```
【断链修复】第 1 次清理（进地图后首次重画（MapDrawer.RegenerateEverythingNow 之前））：ForgetListings=✅ / 置空 Def 上的坏图形=3 / 置空地图实例上的坏图形=44 / GraphicDatabase.Clear=✅ ｜ 探针（清前→清后）：Things/Filth/Spatter 0→6（✅ 修好）；Things/Filth/PoolSoft 0→4（✅ 修好）
```

**探针那一段是重点**：它直接量「清之前这条路径能取到几张图、清之后能取到几张」。
- `0→6` = 链路真的修好了；
- `0→0` = 清理无效（说明这条路径不是缓存问题，需要另找原因）；
- `6→6` = 这条路径本来就没坏（探针选错了）。

⚠ **如果没有这行日志**，先确认开关「【76】贴图断链：清 Waylith 的目录解析缓存（治本）」是开的。
⚠ **在 1.6 上不会有这行** —— 1.6 不是 Waylith 引擎、没有这个 API，本项会整体让路（日志里会说「跳过」）。

**和两个兜底项的关系**：不冲突，是叠加。【76】修链（治本），【图集兜底】【墙与门】继续留着兜漏网的（治标）。关掉【76】就回到「只靠兜底」的旧状态。

---

### 🟢 墙显示成红紫斜条纹 —— **1.4.83 新增「墙与门」兜底，程序层已修（观感层待目视）**

> **⚠ 这是「和洋红方块完全不同的另一个问题」**，虽然看起来都是「贴图不对」。
> **用户实测反馈**：「墙还是那样」「不只有原版的墙贴图会这样，我拿其他模组的材料试了，还是这样」。

#### 为什么会「换什么材质都一样」

**墙用的是 `Verse.Graphic_Appearances`，不是 `Graphic_Collection`** ——
它**直接继承 `Graphic`**，与【图集兜底】处理的那个类**是两个平行的类**，
所以**上一版的图集兜底对它完全无效**。

完整绘制链（五层，全部反编译核对）：

```
ThingDef.graphicData(graphicClass=Graphic_Appearances, linkType=CornerFiller)
  → Graphic_Appearances.Init(subGraphics 长度 = StuffAppearanceDef 数量)
    → Graphic_LinkedCornerFiller(: Graphic_Linked)
      → Graphic_Linked.LinkedDrawMatFrom(按四邻连接算 LinkDirections 0..15)
        → MaterialAtlasPool.MaterialAtlas(把一张图按 4×4 切成 16 块, scale 0.1875, offset 含 1/32 padding)
```

**失败链条**：
1. `GetAllInFolder("Things/Building/Linked/Wall")` 返回空或**部分空**
2. **部分**槽位 `tex == null` → `subGraphics[i] == null`
3. `SubGraphicFor(thing)` 按 `thing.Stuff.stuffProps.appearance.index` 取槽位 ——
   **木板墙取 `Planks`、砖墙取 `Bricks`**，那些槽位是 null 时直接 NRE
4. 【72】拦下 NRE → 返回兜底材质 → **玩家看到红紫斜条纹**

#### 修法：「墙与门」兜底两版判据的实测对比

| 版本 | 判据 | 实测结果 |
|---|---|---|
| **第一版** | `subGraphics` 里**所有**元素都是 null | **只兜回 4 条**（`Fence`×1 + `Fence_Blueprint`×3），**墙 0 条** ❌ |
| **第二版**（现行） | **只要有一个槽位是 null** 就补，且**只补 null 槽位** | **兜回 5 条**：**`Wall`×4** + `Fence`×1 ✅ |

**第二版的实测日志**：
```
【墙与门】已用「单张直取」兜回 Things/Building/Linked/Wall（appearance 6 个，匹配到 3 个）  ×4
【墙与门】已用「单张直取」兜回 Things/Building/Linked/Fence（appearance 6 个，匹配到 2 个）  ×1
```

#### 「6 个 appearance，匹配到 3 个」是什么意思

| appearance | 来源 | 匹配 |
|---|---|:--:|
| `Smooth` / `Planks` / `Bricks` | **原版** `Wall_Atlas_Smooth` / `_Planks` / `_Bricks` | **✅ 3 个** |
| `Metal` | 原版（但**没有** `Wall_Atlas_Metal`） | ❌ |
| `Refleum` | **模组** 2297729625 的 `Wall_Atlas_Refleum.png` | 需「两路合并」才匹配到 |
| `Mana` | **模组** 3643594275 | 同上 |

**那 3 个没匹配到的槽位，照原版行为填成 `subGraphics[Smooth.index]`** ——
所以三个都有值，**任何材质都不会再拿到 null**。

**⚠ 1.4.83 还补了一个枚举缺陷**：原来的枚举只扫「游戏本体的虚拟层」(`Resources`)，**看不到模组的贴图目录** ——
已改成「原版 + 各启用模组 `Textures`」两路合并。

#### 怎么自己验

1. **看日志**：搜 `【墙与门】已用` —— 应该看到 `Things/Building/Linked/Wall（appearance 6 个，匹配到 N 个）`
2. **看画面**：进一局有人类的图，**墙不再是红紫斜条纹**
3. **看开关**：模组设置里「崩溃与卡死」组里有一项叫「墙与门」（标签是 `【墙与门】所有墙显示成红紫斜条纹`），默认开启。
   ⚠ 它**没有数字编号** —— 设置界面里不会显示 `【数字】` 这种字样，别去搜数字。



**现象**：地图上的污渍 / 雕塑 / 废墟 / 光效偶尔显示成洋红色方块，日志里每次进地图最多约 **180 条**：

```
ERROR Collection cannot init: No textures found at path Things/Filth/Spatter
ERROR Collection cannot init: No textures found at path Things/Building/Ruins/AncientSpacerCrate
```

#### 它不影响功能

| 指标 | 实测 |
|---|---|
| **`Exception drawing`** | **0**（画面不报错、不崩） |
| 存档 / 读档 | 正常 |
| TPS / FPS | 正常 |
| 只有贴图显示 | 受影响（4 类装饰物） |

#### 我们排除了三种解释（都做过对照实验）

| 曾经的怀疑 | 怎么被排除的 |
|---|---|
| **① 引擎缺陷**（`Suffixes` 剥掉 `.dds.split` 后没人拼回来） | 这条机制**真实存在**，但它**不足以产生洋红** —— 56 项模组环境下 11 次实验全部 0 条 |
| **② 本补丁【74】清了资源缓存** | **清 1 条时出 178 条，清 426 条时出 0 条**（方向相反，互斥） |
| **③ 启动少了 `-debug`** | 无 `-debug` 时**既出现过 0 条、也出现过 178 条** |

#### 真正的相关项：加载规模

| 组 | 环境 | `No textures` |
|---|---|---|
| **A** | **主环境（1,180 项模组）** | **5 次全部 >0**（178 / 179 / 180 / 181 / 3） |
| **B** | **精简 profile（56 项）** | **11 次全部 =0** |

**16 个样本，无一例外。**

#### 所以

> **这不是本补丁的问题，也不是「修一下就好」的问题。**
> **它是 1.7（Waylith 引擎）在「大模组量」下的一个已知表现 ——**
> 引擎里那条「名字对不上实物」的链（`ContentPack.Suffixes` 剥掉 `.dds.split` 之后没人拼回来）
> 在加载压力大的时候会被踩到，而小环境下踩不到。

**已知缓解**：换精简配置（少装模组）就不会出现 —— 但**那不该是玩家的责任**。

**已上报**：这一条已作为引擎侧现象记录在案。**等官方修 `SourcePathOf` 那一环。**

**⚠ 不要为了「避免洋红」而去加 `-debug`** —— 没有证据支持。

---

### 怎么确认它真的装上了？

启动一次游戏，然后打开日志文件：

```
C:\Users\<你的用户名>\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log
```

> 更快的方法：在游戏里按 <kbd>`</kbd>（反引号，Tab 键上方那个）打开开发者日志窗口，
> 但那个窗口只显示最近的条目，**完整的还是看文件**。

在文件里搜 **`[GNH LocalFixes]`**，正常情况下能看到**十几条**以它开头的安装记录，形如：

```
[GNH LocalFixes] Patch class installed: Patch_ModLister_HasActiveModWithName (1 target method(s)).
[GNH LocalFixes] 已安装音乐淡出保护补丁（MusicManagerPlay.UpdateMusicFadeout）。
[GNH LocalFixes] 已安装 Allies are Helpful 空引用修复（PawnTendAndRescuePatch.Postfix，改写 5 处）。
...
```

**这些日志是好事** —— 说明补丁装上了。日志多不代表出错。

---

## ❓ 常见问题

**Q1：装了之后游戏会变卡吗？**

不会。落在热路径上的 4 个补丁都做了最廉价的前置判断 ——
正常情况下只花一次 `null` 比较就直接返回，等于没有它。
所有耗时的反射查找都只在**启动时做一次**，之后不再重复。

实测：装本补丁前后对比，日志里 `Exception ticking` 从 **4 条降到 0 条**、
`Duplicate stacktrace` 从 **83 条降到 2 条** —— 反而是变快了。

---

**Q2：它会不会和我别的模组冲突？**

它本身就是**为解决模组冲突而写**的，所以设计上尽可能不侵入：
每个修复只碰必须碰的那一行，正常路径下它的代码等于不存在。

唯一的硬依赖是 Harmony。除此之外它不依赖任何模组 ——
你卸载任何一个被修复的模组，本补丁只会安静地跳过对应那一项。

---

**Q3：我只想要其中几个修复，可以吗？**

可以。本补丁由两部分组成，**互不依赖**：

| 位置 | 内容 | 删掉的后果 |
|---|---|---|
| `Patches\` | 24 个 XML 补丁（只改 Def 数据） | 对应的那批修复不再生效（`ConfigErrorCleanup.xml` 一个文件就含 **11 节**独立小修复，见【33】的说明） |
| `Assemblies\` | 一个 dll（代码级修复） | 其余修复全部失效 |

删掉不想要的那部分即可，剩下部分照常工作。

---

**Q4：游戏更新了 / 被修复的模组更新了，会不会失效？**

**单个修复失效不会影响其它修复**，日志里会明确写出哪一条没装上。

本补丁已声明支持 **1.6 与 1.7**（见 `About.xml` 的 `supportedVersions`）。
再往后的**新大版本**仍需要等它跟进 —— 有些修复依赖游戏内部的实现细节，
跨版本后哪几条还成立，以实机日志里 `[GNH LocalFixes]` 的自检结果为准。

---

**Q5：为什么装了它，日志里还是有红字？**

本补丁**只修它列出的这些问题**。日志里的其它红字来自别的模组。

想知道某个红字是不是本补丁负责的？打开 [技术说明.md](技术说明.md)，
对照开头那张「修复速览」表即可。

---

**Q6：卸载它，存档会坏吗？**

**不会。** 本补丁不在存档里写任何数据 —— 它只在游戏运行时修正行为，
退出游戏就什么都不剩。随时可以卸载，存档不受影响。

---

**Q7：它支持英文游戏吗？**

支持，而且**效果完全一样**。
本补丁修的是别的模组的**行为**，不涉及那些模组的文本，
所以你的游戏是中文、英文还是其它语言都不影响。

---

**Q8：为什么有的修复叫「消音」，不会把真正的错误也藏起来吗？**

不会。所有「消音」类修复都遵守同一条规则：**只拦那一句确定无害的输出**。

例如第 21 项：它只拦 `[RJW-Genes] multipreg checks` 这**一个字符串**
（已用反编译确认该字符串在整个 dll 里只出现一次），
该模组的 Error / Warning / Debug 三个方法**一个都不碰**，
真正的报错与警告一条都不会少。

---

**Q9：这个补丁包的修复项，我该关心哪几项？**

不用关心。装了就全都生效，出问题日志会告诉你。

如果你想快速了解它到底修了什么，看 [技术说明.md](技术说明.md) 开头的速览表，
每一项都写清楚了「出的什么问题 —— 怎么修」。

---

## 🔧 出问题了怎么排查

按顺序来，大多数问题在前两步就能定位。

### 第 ① 步：确认补丁有没有加载

在 `Player.log` 里搜 `[GNH LocalFixes]`：

| 情况 | 含义 | 怎么办 |
|---|---|---|
| 搜到十几条 | 补丁已加载 ✓ | 进第 ② 步 |
| **一条都没有** | 模组根本没被加载 | 见下面「补丁没加载」 |

**补丁没加载的常见原因**：

1. 游戏里没勾选它 → 去「模组」页面勾上并保存；
2. 目录结构不对 → `About\About.xml` 必须在正确的位置（见上面的目录树）；
3. 缺 Harmony → 装上前置再试；
4. packageId 冲突 → 如果你同时装了另一个同 packageId 的版本，
   游戏只会加载其中一个。

### 第 ② 步：看有没有安装失败

日志里搜 `failed to install` 或 `failed; that fix is NOT active`：

```
[GNH LocalFixes] MusicManagerFadeoutFix.Install() failed; that fix is NOT active this session: ...
```

**这不是灾难** —— 那一项没装上，**其它各项照常工作**，游戏不会因此出问题。
把这段完整日志发到仓库的 Issues 即可。

### 第 ③ 步：怀疑是本补丁引起的

**最快的判断方法**：在游戏里取消勾选本补丁 → 重启 → 看问题还在不在。

| 结果 | 结论 |
|---|---|
| 问题消失了 | 大概率是本补丁引起的 → 请提 Issue 并附上完整日志 |
| 问题还在 | 与本补丁无关，去查别的模组 |

### 提 Issue 时请附上

- `Player.log` 里所有含 `[GNH LocalFixes]` 的行；
- 出问题前后的日志片段（20~50 行）；
- 你装了哪些相关模组（尤其是被本补丁修复的那些）。

---

## 📦 想只留一部分 / 想卸载

| 想做的事 | 怎么做 |
|---|---|
| **完全卸载** | 游戏里取消勾选，或把文件夹移出 `Mods\`。存档不受影响。 |
| **只留 XML 补丁** | 删掉 `Assemblies\` 整个目录 |
| **只留代码修复** | 删掉 `Patches\` 整个目录 |
| **只留某几项 XML 补丁** | 进 `Patches\` 删掉对应的 `.xml` 文件（文件名即用途） |
| **只留某几项修复** | **设置界面里逐项开关**（v1.4.0 起代码侧能单独关，v1.4.10 起 XML 补丁也能；共 133 个开关，每一处都有开关；改完重启生效） |

> ⚠ 改完记得重启游戏。

---

## 📋 修复速览

（完整版见 [技术说明.md](技术说明.md)）

| # | 修的是什么 | 出的什么问题 | 怎么修 |
|---|---|---|---|
| 1 | ElToro 人兽杂交「观看」任务 | 任务类缺失，JobDef 加载失败 | 照同类任务补齐 |
| 2 | CeleTech 智能切换武器 | 原版射程计算不判空，每 15 tick 崩一次 | 加空值守卫 |
| 3 | VFE Empire 爵位层级 | 另一个模组把爵位扩展整片清空，16 个爵位的层级人物退化成同一级 | 其中 15 个（VFE 9 + 原版 6）按「实际生效的 def」精确补回，第 16 个留作兜底 |
| 4 | Vehicle Framework 开发者面板 | 拿「显示名+defName」整串去查 Def，成片红字 | 先解析出纯 defName 再查 |
| 5 | VFE Empire 乐器空间 | `placeWorkers` 为 null 时直接 Contains，静态构造崩 | 只替换那句判断 |
| 6 | 打开「模组配置」页即崩溃 | CrossPromotion 调了 Steam 已废弃接口 | 把那个前缀从补丁链上摘掉 |
| 7 | RJW 动物动画悬空引用 | 模组删了 Rotti，动画定义里还列着 | 摘掉那两处死条目 |
| 8 | VFE 的钢琴/营火/石棺补丁整块没执行 | 它自己的 `PatchOperationFindMod` 比的是显示名，中文下 Royalty 被译成「皇权」而匹配不上 | 补做 VFE 的钢琴、营火、石棺 |
| 9 | CCOE 月经结算空引用 | 反射读错对象，抛 TargetException | 挂收尾器，只在真抛时接管 |
| 10 | 原版植入体「0 权重」崩溃 | 预算为 0 时抽到 null 再解引用 | 前缀预判 + 收尾器兜底 |
| 11 | 非乐器混进「乐器」分组 | 每帧强转失败，游戏掉到约 2fps | 在登记进分组时就摘掉 |
| 12 | 中文下 `Royalty` 这类判定匹配不上 | 官方 DLC 的显示名被翻译成「皇权」 | 按 packageId 末段再判一次 |
| 13 | 天鹰溪谷联邦给炮塔塞了已删除的类型 | 整个 Def 加载失败、炮塔消失 | 移除该节点 |
| 14 | XmlExtensions 的 FindMod 静默跳过 | 与第 12 项同病，走的是另一条判定路径 | 加前置检查 |
| 15 | 领袖头衔定好了自己变回去 | `GenerateLeaderTitle` 不读旧值、直接覆盖 | 已有值就跳过整个方法 |
| 16 | 连续开新局会卡死在殖民者生成 | NMM 的跨局残留记录撞号 | 前缀删掉那条残留 |
| 17 | Onahole mimic 生成器刷警告 | 空矩形被 resolver 拒绝 | 提前拦下，与原版等价 |
| 18 | 金鸢尾兰「某不知名的沙皇」变智人 | 该模板缺 `xenotypeSet` | 补一个固定的 |
| 19 | 雪兔纹身图标 | `iconPath` 大小写与磁盘文件名不符，文化界面刷红字 | 改回磁盘上真实的名字 |
| 20 | Allies are Helpful 的空引用 | 角色「当前没有工作」时那道守卫失效，随后直接读空对象 | 把那几次读取改成 null 安全 |
| 21 | RJW 基因扩展的调试刷屏 | 每帧问一次的「怀孕了吗」里留了无节流调试输出，开发者模式下一局刷 3 万行 | 只拦那一句，报错警告一条不少 |
| 22 | 近战动画的补丁整批没装上 | 某个模组引用了不存在的程序集，「列类型清单」整体失败，把也在扫类型的模组一起打断 | 把失败的那几个跳过，让清单还能用 |
| 24 | 三处「只有开发者模式才会报」的自检噪音 | 量子温控设备挡不住子弹与视线（有玩法影响）、树脂被当装备却没有攻击方式、汉化给交互标签加了方括号 | 各自补上原版自带的豁免字段，不改玩法 |
| 24 | 两个动物遗传模组抢同一批 defName | 游戏遇重名不是忽略、而是给后来的追加随机数字，25 个基因名字每次启动都不同 | 按在场情况分两种处理，双方独有的定义一个不动 |
| 25 | 雪兔系列公共库的渲染并发缺陷 | SRCELib 用两个全局静态容器做缓存却无锁，被自己的渲染补丁每帧调用 | 给那个方法套一把锁（前缀进锁、收尾器出锁） |
| 26 | Guards For Me 的行为树节点复制转错类型 | DeepCopy 从原版复制时忘改强转目标，基类其实是兄弟类，每次加载三条红字且整棵子树没复制进来 | 用 Transpiler 只换两条 IL 指令的目标类型 |
| 27 | RJW 月经体液的「强制关闭」副作用 | 该模组每次启动都把 Cumpilation 的 9 个开关写成 false（源码里 11 行赋值，其中 EnableAutoDeflateClean 重复 3 次），玩家在设置里打开也没用（磁盘上看着还是开着的） | 在所有延迟动作跑完之后，让 Cumpilation 自己重新读一次盘 |
| 28 | RJW PE 的残留 def 报错 | SoundDef_Replacement.xml 用的是已被作者改名的旧类型 `rjwpe.SoundReplacementDef`（2025-09-04 起改叫 `rjwpe.VoiceReplacementDef`，新文件已完整实现该功能），启动时必报「Type ... is not a Def type」 | 摘掉那批从来没生效过的定义；判据是「类型现在是否存在」，作者加回来就自动失效 |
| 29 | RI-Furniture 皇权自检刷屏 | 每次启动刷 54 条「皇权房间要求补丁未生效」—— disroom.mashiro 把爵位的房间要求列表整片清空，而那是玩家故意启用的效果 | 只静音它这一路的自检结论，该模组其它日志照常输出 |
| 30 | 「乱伦许可」删掉了某条戒律的 `issue` 节点 | 那条 `PreceptDef` 的 `preceptClass` 是空的，实例化成基类 `Precept`；基类 `DrawIcon` 直接读 `def.issue.Icon`，于是打开文化界面一次刷 350 条红字，本机 10 个文化受累 | 用 `PatchOperationConditional` 幂等地把 `issue` 补回（只补这一个字段，不复活被一并删掉的 `comps`） |
| 31 | 米莉拉领航员制服丢了 layers 与 comps | `Milira_NavigatorUniform` 把父类的 `apparel/layers` 与 `comps` 写成了空元素 —— XML 继承里这等于「覆盖成空」而不是「不覆盖」：layers 为空让 `ApparelProperties.LastLayer` 取末项时越界，每次染色刷「Failed to get last layer」；comps 为空则让这件制服丢掉「避免友伤」（`AncotLibrary.CompProperties_AvoidAllyDamage`） | 把 layers 补成 `OnSkin`（与 PawnKind 的 `apparelLayer` 要求一致；父类给的 `Shell` 本身是笔误），把空 comps 删掉、让继承阶段把父类链的完整列表拿回来 |
| 32 | HediffDef 被当成 DamageDef 引用 | 「Fortification Industrial - Citadel」在 `damageMultipliers` 里写了 `<damageDef>PurificationBurn</damageDef>`，而它在 Monolyn Race 里是 **HediffDef** —— 每次启动报 `No Verse.DamageDef named PurificationBurn` | 摘掉那条从来没生效过的倍率条目（行为与原状完全一致）；不改写成别的 DamageDef，因为那会把倍率错套到其它伤害上、属于改平衡 |
| 33 | 配置自检噪音与字段级清理（`ConfigErrorCleanup.xml`，A~K 共 11 节） | 一堆各自独立的小毛病：A 量子温控设备的通行性与射击/视线豁免、B softresin 被当成可装备物、C Sex_MC_UAP 标签里的方括号、D 贞操带/胸罩漏写耐久与可燃字段（写了 `useHitPoints=false` 却没写 `DeteriorationRate` 与 `flammable`，开发者模式下每局刷 `has >0 DeteriorationRate but can't deteriorate` / `flammable but has no hitpoints`）、E 两个基因分类的显示优先级撞号、F OA 会计记录写了不存在的字段、G 三条指向不存在 def 的交叉引用、H 缇瓦莱特两件贞操装备引用的缺失层补回、I 无限精液工坊漏加载的 PleasureDamage 伤害定义补回、J 餐厅套餐排除不能原版进食的营养凝胶、K 墨诺灵：中世纪教会两条专属背景故事缺 spawnCategories 触发 `no spawn categories` | 每节都自带「目标不存在就整段不执行」的守卫；只改字段与配置自检，不动玩法。K 只给两条只被 `fixedAdultBackstories` 点名使用的 BackstoryDef 补 `shuffleable=false`（它们原本就不可能进随机池）；若未来作者补上 spawnCategories 想参与随机池，应关闭本项 |
| 34 | 两个基因分类的排序优先级撞号 | `RS_DarkArchite` 与 `Lolium` 的 `displayPriorityInXenotype` 都是 999，报「Multiple gene categories share the same displayPriorityInXenotype」 | 把 `RS_DarkArchite` 改成 998，不改基因效果 |
| 35 | 三条指向不存在 def 的交叉引用 | `RI_ToggleProducerLoading_Living` 只在 1.7 目录、`SR_CarrotArmorH` 提供方已不在、`WolfeinExecutiveSteakLunch` 的模组未启用，每局各刷 3 条 | 各自删掉引用项（本来就解析失败，行为等价） |
| 36 | 雪兔服装扩展的 SRAELib 字段对不上 | 它的早期版本在 `1.6\Assemblies` 里躺着两个**程序集名都是 `SRAELib 1.0.0.0`** 的 dll（一个 19,456 字节有 `targetNullifyingHediffs`、一个 18,944 字节没有），游戏加载到旧的那个 → `ThoughtDef_HediffAttraction` 报「doesn't correspond to any field」 | **2026-11-05 作者已自行修好**（删掉旧 dll、补了 `1.7\Assemblies`），所以本项**自动让路、什么都不做**——判据是「目标类型有没有那个字段」，字段在就整段跳过，绝不去删作者的「认知护盾免疫」配置。只有当玩家仍装着旧 dll（字段确实缺失）时才执行删除；1.6 下永不执行 |
| 37 | 有人给 `HediffStage` 写了 `visible` 字段 | 1.6 与 1.7 的 `Verse.HediffStage` 都只有 `becomeVisible`，没有 `visible` → 每次加载刷「doesn't correspond to any field in type HediffStage」 | 删掉那个字段。两版都不认它，删了不改变任何行为，只消日志 |
| 38 | RavenRace 的史莱姆覆盖层在实时绘制时抛空引用 | 每帧刷一次 `Exception drawing ...`，把真正的报错埋掉 | 在 RavenRace 自己的 `SlimeThingOverlayCapture.BeginDynamic` 上挂收尾器（2026-12-16 拍板 B，从原版 `Thing.DynamicDrawPhase` 收窄而来），只吞 `NullReferenceException`，其余原样抛；每 500 次记一条。**目标类型或方法签名探测不到就自动让路**（`HarmonyPrepare` 精确匹配 `BeginDynamic(Thing, DrawPhase)`） |
| 39 | 三处调试输出刷屏 | WeaponStats 每次算炮塔名就写一行、RimImmortal 的 `::Start` 每次进图刷一批、Character Editor - Skill Order Fix 的 `GetSkillIndex` 每刷一次技能页就按帧写一行（实测日志瞬间破万、TPS 掉到 0.0） | 前两处把 `call Log.Message` 换成 `pop`；第三处把「`string.Format` + `Log.Message`」整段抹成 `nop`（连字符串拼接一起省掉，不再白算），另留一道按前缀过滤的兜底。只动这三句，其余日志原样保留 |
| 40 | DeepProfiler 跟着「详细日志」一起跑 | 开了详细日志就顺带把 DeepProfiler 打开，内存与帧数双降 | 该项**默认关闭**；打开时会写一行说明，不会静默改行为 |
| 41 | 读档刷上百条 `/fixPawn` 报错 | 存档里那几条记录字段不全，空值被直接解引用 | 用 transpiler 把那次读取改成 null 安全，不动存档结构 |
| 42 | 同一台建筑挂了两个「可分配」组件 | `CompAssignableToPawn` 重复，分配界面出现两份、选中互相打架 | 前缀拦下重复登记，保留先注册的那一个 |
| 43 | ExtraWeapon2 额外武器击杀回调 | 它挂在 `Pawn_EquipmentTracker.Notify_KilledPawn` 的 postfix 里遍历额外武器、逐个调原版 `Notify_KilledPawn`；那个原版方法会遍历武器身上所有 comp，任一第三方 comp 抛异常就中断整条 postfix 链，后排的死亡处理（掉装备、尸体生成、记录与关系）全跳过，一次死亡停在半截 | 给那层 postfix 加一层 Finalizer：捕获、留日志、吞掉。不改 ExtraWeapon2 的任何逻辑 |
| 44 | 裸体评价（NMM）1.7 重构后的过期 comp | 它的 1.7 patch 仍在给 `BasePawn/comps` 追加 10 个旧架构的 `CompProperties_*`，而 1.7 的 dll 里那 10 个类型一个都不存在（作者已重构成单一 `CompProperties_NMM`）。`BasePawn` 是所有 pawn 的公共基类，而 comps 是整表解析 —— 一项解析失败就整只 def 被丢弃：实测 344 个 ThingDef 消失（含 Human 本人）、8,304 条 cross-reference 报错、连带 `[DefOf]` 绑定中断、主菜单每秒 1 次空引用持续 35 分钟 | **只删不补**：删掉那 10 个死引用，绝不往 `comps` 里加任何类型。⚠ v1.4.25 曾在这里顺手补过一个 `CompProperties_NMM`，它把用旧版 NMM 的玩家整片炸掉（`Could not find type named NudityMattersMore.CompProperties_NMM` → `BasePawn` 整表解析失败 → **所有 pawn 的 def 全丢**），v1.4.27 已把那个 Add 删掉。两处都带 `success=Always`，作者日后自己修好了会安静空转；**不改那个模组的任何原始文件** |

---
| 45 | 一个补丁类装不上会把同批全连坐 | Harmony 批量安装没有逐个兜底：只要有一个补丁类找不到目标方法，整批安装立刻中断，排在后面的全部不生效 —— 而模组通常把安装写在静态构造里，于是「一个方法改了签名」变成「整个模组几十个功能集体消失」，日志里却只有一条红字 | 在 Harmony 的错误边界上加一层拦截：坏掉的补丁类仍然不会生效（它本来就不可能生效），但会被单独点名报出来，同批其余补丁照常安装 |
| 46 | 淫妻与公牛：10 个关系 def 写了不存在的字段 | 10 个 `PawnRelationDef` 都写了一行 `inverse`，而游戏从来没有这个字段 —— 1.6 上也一样报错 | 删掉这 10 个节点；游戏行为一点不变，只是不再刷 10 条红字 |
| 47 | 淫妻与公牛：一个 JobDef 指向不存在的类 | 那个职业的 `driverClass` 写成了程序集里根本没有的类 | 改指向真实存在的那个类 —— 定义保留、存档安全、日志也不再报「找不到类型」 |
| 48 | RJW 的 Sex 技能缺排序扩展 | 「角色编辑器 - 技能排序修复」要求每个技能都带排序扩展，否则那条技能根本不进它的排序表；RJW 的性技能没有，于是每次启动刷一条红字、技能列表错位 | 按它自己的格式补一条，排在所有原版技能之后 |
| 49 | 无限精液工坊：两个储液桶写了不存在的组件 | 配置检查每次都报「找不到组件」 | 把那两条引用摘掉；桶本身照常能用 |
| 50 | RJW 生成失败被放大成世界生成崩溃 | RJW 给「生成角色」挂的后处理没判空：上游重试上百次后只能返回空，它照样对空对象动手，当场抛空引用；而这一抛发生在世界生成的派系步骤里 —— 轻则该派系没领袖，重则整个新档建不出来 | 在那一段外面套一层兜底：空引用吞掉、其余照常 |
| 51 | 机械师带宽面板每帧刷屏 | 带宽超过一百多之后排版会算出越界的格子，每帧往日志写一条错；不崩，但一直刷 —— 而引擎累计一万条后会把整个日志关掉，之后别人的报错你都看不到 | 把格子数钳在安全范围内，并把重复报错合并成一条 |
| 52 | 米莉拉服装贴图表里有重复条目 | 同一件衣服被登记两次，贴图加载会落到错的那条 | 摘掉重复的那一条，只留第一条 |
| 53 | 边缘仙路配方补丁在 DefOf 就绪前必崩 | 它用 try/catch 包住了逻辑，但收尾的 finally 里又去解引用同一个还没初始化的 DefOf 字段 —— finally 不归 catch 管，异常直接逃出去把玩法数据加载打断 | 在它前面加一道守卫：那个字段还是 null 时整段跳过 |
| 54 | 世界生成期装义体被误判死亡 | 原版装义体时有一句「恢复这个部位」，它默认会顺手做一次死亡判定；装配还没做完就判，于是领袖连生 120 次全败、顺带刷 720 条红字 | 只在「这只角色正在生成」时关掉那次多余判定（依据是引擎作者自己在装假体那条路径上就传了 `checkStateChange: false`） |
| 55 | 贞操科技的核心组件从来没被创建 | 构造函数写成无参形式，而引擎统一按「给你一个 Game 对象」去创建它 —— 参数对不上，创建失败，引擎 catch 掉只打一行红字；整套「高潮许可挑战」从此一天都没运行过 | 在引擎建完所有组件之后用作者那种无参构造补进去，并做幂等检查 |
| 56 | 帝国头衔生成时背景校验器崩了一次 | 它一边遍历集合、一边改动同一个集合，抛「Collection was modified」；上层把它 catch 掉记成一条，游戏继续跑 | 只摘这一种异常并合并成一条提示；别的异常原样上抛 |
| 57 | 世界生成刷 720 条「找不到玩家派系」 | 那句话是**引擎自己**打的：`Faction.OfPlayer` 的 getter 在找不到玩家派系时会打一条 Error，而世界生成时玩家派系本来就还没建立 —— 这是正常中间状态 | 在「还没进地图且确实没有玩家派系」时走引擎自带的静默版本；返回值与原先完全一致 |
| 58 | 餐厅前哨还在产已被上游合并掉的 8 种寿司 | 上游把 8 种寿司合并成 4 种并删了旧名，官方迁移定义只管存档引用、管不到模组 XML 之间的引用 | 按上游给出的合并关系把 8 条换成 4 条，数值照抄原文件 |
| 59 | 涅瓦莲两件收藏品显示成紫白方块 | 附加包自己不带任何贴图，贴图由本体提供，而它写的 texPath 比本体自己用的少了中间那一层目录 | 把两条 texPath 补全成真正存在的那一条（用的就是本体那份原件） |
| 60 | 一个整数字段被写成了小数 | 「第几天触发」在引擎里是**整数**字段，被写成 0.5；引擎不报错、截断成 0 再打一条警告，而那条补丁加在所有叙事者的父类上，于是每次加载刷 38 条 | 把那个值写成显式整数 0 —— 行为一点没变（它本来就被截断成 0） |
| 61 | UFC 派系的世界生成领袖一个都生不出来（那个派系开局没领袖） | 「[Kit] Just A Flesh Wound」重做了致命伤害：它把每条 MissingBodyPart 按「该部位最大生命值」折算成伤害、四肢还有倍率，从一份「韧性」里扣、扣光就判死。而**装义体本身就会产生一批 MissingBodyPart**（BionicLeg 替代原腿，引擎把原腿及其子部位标成缺失）——于是 UFC 那种全身义体化打手一次装 4 件义体，36 个部位变缺失、韧性当场扣光。 | 只在「这只角色正在被生成」时跳过它那一次重算；游戏内真实受伤与断肢时作者的逻辑一点不改。★ 依据：取证探头抓到 InjurySum=0、阈值 150，原版算法本该返回 false 而它返回 true，顺这条矛盾反编译到 JustAFleshWound 的 Postfix 里写着 `current is Hediff_MissingPart ? part.def.hitPoints * healthScale : Severity`。 |
| 64 | 发射井的「管子尺寸」与「开盖动画」一直是 0 | 「边缘弹道导弹:【地球科技】」把 141 个值写成了小数，而 `IRBM.SiloTube` 的 `size` 与 `coverMovementTicks` 都是 **Int32** —— 引擎用 `ParseIntPermissive` 悄悄截断成 0，再各打一条「Parsed 0.5 as int.」。`size` 默认是 1、`coverMovementTicks` 默认是 60，归一零就等于井盖不显示、开盖没动画。 | 按作者想表达的意思折算成整数：`size` 取 1（Int32 最小有效值=默认值），`coverMovementTicks` 按秒折算成 tick（0.5s→30、0.1s→6）。★ 每条 xpath 带值匹配，作者自己改对了就自动让路。 |
| 65 | 雪兔的分层建筑上层一直显示成紫块 | 「SnowRabbit」（工坊 3643594275）把贴图加载放在 `Comp_LayeredBuildingRenderer.Initialize()` 里，而读档时这个方法跑在 ScribeLoader 的**异步线程**上——Unity 的 Texture2D 必须在主线程加载，所以必然失败；更麻烦的是它的 `PostSpawnSetup` 里那句补加载写成 `if (!respawningAfterLoad)`，读档时该值为 true，于是**永远不补**。 | 把加载挪到第一次 `PostDraw`（一定在主线程）：非主线程时跳过原调用、主线程里发现 `upperGraphic` 还是 null 就补一次。★ **作者的代码一行没改**，只是把加载时机挪到了它本来就该在的线程上。 |
| 66 | 读档时仪式义务列表里可能少一条（`RitualObligation_0` 撞 ID） | 反编译 `RimWorld.RitualObligation`：`public int ID;` 默认就是 0，**只有带参数的构造函数**才调 `GetNextRitualObligationID()`，无参构造函数是空的。任何代码走无参构造 → ID 恒 0 → `GetUniqueLoadID()` 恒为 `RitualObligation_0` → `CrossRefHandler` 注册第二个时撞 ID、报错、拿不到引用。 | 在 `CrossRefHandler.ResolveAllCrossReferences` 的 Prefix 里扫一遍所有 Ideo 的 `activeObligations` / `completedObligations`，把 `ID <= 0` 的补成唯一 ID。★ 那是**注册前**的最后一站：更早拿不到完整的 IdeoManager，更晚报错已经发生。★ `ID` 本来就不该是 0，补它不改变任何游戏逻辑。 |
| 67 | 读档刷 12 条「Notify_NewLink ... already here」 | **报告里「设施加成失效」的推断不成立**——反编译原文显示发现重复时只 `Log.Error` 然后 `return`，**不会重复添加**，所以那份 `linkedFacilities` 一直是完整的；那 12 个工作台的加成没有失效，这只是多了一次多余调用产生的噪音。 | 重复时由我们自己返回（与原方法等价），少掉那条 Error，同时打一条**带 Label 的 Warning**（parent + facility）方便定位是谁在重复调用。★ 最多打 6 条明细，之后只静音不刷屏。 |
| 68 | 每次读档刷三条 `Debug:________isCustomSite / parentQuest / customQuests count` | `Debug:` 后面那串下划线说明这是作者准备事后删的。全库扫 5,505 个 dll + 132,043 个 xml （UTF-16LE 搜字符串），三个 needle **只在一个文件**里命中：`RatkinGeneExpanded.dll`（鼠族基因扩展，工坊 3043354134）。反编译 `CustomSiteComp.PostExposeData()` 看到三条 `Log.Warning` 夹在 `Scribe_*` 与 `TryInitializeCustomSite` 之间，不做判断、不改状态。 | 给 `Log.Warning(string)` 挂 Prefix，**按那 13 个字符的前缀过滤**。判据极窄（`StartsWith("Debug:________")`），正常日志里不可能出现；不依赖「哪个方法调用」，作者怎么改都还能拦住。 |

## 🔄 上游模组更新后，本补丁会不会帮倒忙？

**这是使用本补丁最该知道的一件事。**

本补丁包修的是**别人模组的 bug**。所以必然要回答一个问题：
**如果那些作者自己修好了，本补丁会不会反过来把已经正常的代码改坏？**

答案：**绝大多数会自动让路**。而且从 **v1.4.0** 起代码侧的修复都能在设置界面里单独关掉，**v1.4.10** 起 XML 补丁也能（现共 121 个开关）——
就算遇到这里没预料到的情况，你也可以自己把那一项关掉，不必等本补丁包更新。

### 三种「让路」机制

| 机制 | 什么意思 | 用在哪 |
|---|---|---|
| **① 条件不满足就不动手** | 补丁的判断里写着「只有在它还是坏的时候才匹配」。作者一改好，条件自然不成立，补丁静默跳过 | 多数 XML 补丁 |
| **② 先问原版，真需要才接管** | 代码里一大串 `return true`（= 让原版自己跑），只在确认「原版这条路会崩」时才插手 | 多数 C# 补丁 |
| **③ 主动探测原版是否已安全** | 自己检查那个缺陷还在不在，不在了就完全不动 | 第 5 项（乐器空间） |
| **④ 你手动关掉它** | 设置界面里每一项都有开关。关掉之后，那一项在下次启动时**根本不会被安装**（不是在运行时动态摘除） | **全部代码侧开关**（v1.4.0 起，现共 41 个） |

> **③ 是 v1.3.32 新加的，④ 是 v1.4.0 新加的。**
> 起因是复核时发现：第 5 项是唯一一个「替原版做判断」而不是「先问原版」的补丁 ——
> 万一 VFE Empire 日后改了那句判断的写法，它就会盖掉作者的改动。现在它自己会检测。
> v1.4.0 则把开关从 2 项扩展到全部 22 项（后续版本涨到 28 个）：
> **「自动让路」是治本**（我们判断得准），**「手动开关」是兜底**（我们判断不准时你还有办法）。

### 逐项对照表

| # | 修的是什么 | 涉及的上游 | 作者修好后 | 靠什么让路 |
|---|---|---|---|---|
| 3 | VFE Empire 爵位层级 | VFE Empire | ✅ 自动 | 按 packageId 定位「实际生效的 def」，逐条补回 |
| **5** | **VFE Empire 乐器空间** | **VFE Empire** | ✅ **自动 + 可手动关** | **探测原版是否还会崩（新增）** |
| 7 | RJW 动物动画悬空引用 | RJW / Rotti | ✅ 自动 | `success=Always`，找不到目标也不报错 |
| 8 | 被禁用房间要求连累的功能 | VFE | ✅ 自动 | 否定条件 xpath |
| 10 | 原版植入体「0 权重」崩溃 | **原版** | ✅ 自动 | 7 处放行、仅 1 处接管；该分支结果与原版「没装上」等价 |
| 12 / 14 | XmlExtensions 的 FindMod 判定 | XmlExtensions | ✅ 自动 | 按 packageId 末段再判一次 |
| 13 | 天鹰溪谷炮塔的已删类型 | TY2 Valley | ✅ 自动 | `success=Always` |
| 15 | 领袖头衔被重掷 | **原版** | ✅ 自动 + **开关** | 没有头衔就让原版生成；另有 `keepLeaderTitle` |
| 18 | 金鸢尾兰「沙皇」变智人 | OASFC | ✅ 自动 | `PatchOperationConditional` 的 `nomatch` 分支 |
| 19 | 雪兔纹身图标大小写 | SnowRabbit | ✅ 自动 | xpath 里带 `text()=` 内容匹配 |
| 24 | 三处配置自检噪音 | 原版 / 模组 | ✅ 自动 | `not(...)` 否定条件 |
| 24 | 动物遗传 defName 争用 | telanda + Mask | ✅ 自动 | 先 `IsModActive` 分场景，两个都不在就什么都不做 |
| 25 | SRCELib 渲染并发缺陷 | SRCELib | ✅ 自动 | 只加一把锁，不替代它的任何逻辑 |
| 26 | Guards For Me 的 DeepCopy | Guards For Me | ✅ 自动 | 两段式扫描：命中数 ≠ 1 就原样返回、一个字节都不改 |
| 28 | RJW PE 的残留 def | RJW PE（`rim.job.world.pe`） | ✅ 自动 | 判据是「类型现在是否存在」—— 作者把 `SoundReplacementDef` 加回 DLL 就什么都不做 |
| 29 | RI-Furniture 皇权自检 | RI-Furniture | ✅ 自动 | 拦它的日志入口且只认 `module == "RoyalCompat"`；模组不在场就跳过 |

**其余各项**（1、2、4、6、9、11、16、17、20、21、22）属于「本模组自己的功能」或「对已消失内容的清理」，
不涉及「上游作者修好」的情形，因此没有让路一说。

### 最需要留意的仍然是第 5 项（但它会自己让路，也能手动关）

第 5 项（VFE Empire 乐器空间）在 **v1.3.32 之前**是**无条件替代**原版那句判断：

```csharp
// 旧写法：不询问原版，直接给答案
__result = HasDanceFloorWorker(def);
return false;
```

它做的判断与原版**完全等价**（原版逻辑 + 一层 null 检查），所以作者只是「补个 null 检查」的话毫无问题。
但如果作者**改了判断逻辑本身**（例如让「跳舞地板」支持更多 worker 种类），旧写法会盖掉那个改进。

**v1.3.32 起改成：**

```csharp
// 新写法：先看用户是否关闭，再探测原版是否已经安全；两者任一成立就让路
if (!FeatureEnabled || OriginalPredicateIsSafe())
{
    return true;   // 交还原版
}
__result = HasDanceFloorWorker(def);
return false;
```

**探测的判据**（2026-10-12 修正后）：**读原版那句判断自己的 IL**，看它在
「读 `placeWorkers`」与「拿读到的值去调方法」之间，有没有一条**判空分支**。

> ⚠ 修正前的判据是「把全部 `ThingDef` 扫一遍，看还有没有 `placeWorkers` 为 `null` 的 def」。
> 那个判据**永远得不出「安全」这个结论**：`placeWorkers` 为 `null` 是绝大多数 ThingDef 的
> **正常状态**（实测原版 Core 的 997 个 ThingDef 里只有 85 处声明了它），所以它必然判「不安全」，
> 「自动让路」一次也没有触发过。根因是它测的是**数据**，而要回答的是**代码**。

原版没修的时候，IL 长这样（本机 VFE Empire 1.6 实测，22 字节 6 条指令）：

```
IL_0000: ldarg.1
IL_0001: ldfld     Verse.BuildableDef.placeWorkers   ← 读字段（注意：是字段，不是属性）
IL_0006: ldtoken   VFEEmpire.Placeworker_DanceFloorArea
IL_000B: call      System.Type.GetTypeFromHandle
IL_0010: callvirt  typespec.Contains                 ← 直接消费，中间没有任何分支
IL_0015: ret
```

作者补上判空之后，`ldfld` 与 `Contains` 之间会多出一条 `brfalse` / `brtrue`（`?.` 那种写法是 `dup` + `brtrue`）。
判据认的就是这条分支：

- **有分支** → 作者已经修好 → **本补丁什么都不做（让路）**；
- **没有分支** → 原版仍会崩 → 本补丁继续接管。

探测只做一次（结果缓存）。**只要探测本身有任何不确定**（找不到那个方法、IL 读不出来、判据抛异常），
一律当作「原版不安全」继续保护 —— 撤掉保护远比多保护一段危险。
启动日志会明确写出是三种结论里的哪一种：

```
[GNH LocalFixes] InstrumentSpace probe: the vanilla predicate is still not null-safe — so this fix stays active.
[GNH LocalFixes] InstrumentSpace probe: the vanilla predicate is already null-safe — VFE Empire appears to have fixed it, so this fix stands down and does nothing.
[GNH LocalFixes] InstrumentSpace probe: probe unavailable (InvalidOperationException: …) — probe could not answer, so this fix conservatively stays active.
```

判据本身的正确性有一组**离线测试**兜着（`工具\test-instrument-probe\`）：它直接编译
`源码\InstrumentSpaceProbe.cs` 这一份源文件，拿 10 个已知答案的小方法跑一遍，
其中包含「用 `Reflection.Emit` 逐条复刻上面那段真实 IL」的用例 —— 10/10 通过才算数。

---

## 🧩 兼容性一览

| 项目 | 情况 |
|---|---|
| **RimWorld 版本** | **1.6 / 1.7**（`About.xml` 里声明 `supportedVersions`：`<li>1.6</li>` 与 `<li>1.7</li>`；自 v1.4.2 起追加 1.7） |
| **必需前置** | Harmony |
| **冲突** | 无已知冲突 |
| **存档安全** | ✅ **不往存档里新增任何数据**，加装或移除都不需要重开新档。<br>唯一会动到存档的是【40】：它**跳过登记一条无效的 `null` 引用**（那条引用本来读档就会报错 `Could not load reference`），有效引用一个字节不改 —— 属于「清掉已经坏掉的」，不是「改本来还能用的」。<br>（2026-12-04 复核：源码里唯一的 `ExposeData` + `Scribe_*.Look` 是 `GNHLocalFixesSettings`，它是 `ModSettings`，存 `Config\ModSettings\`，**与游戏进度存档无关**。） |
| **多人游戏** | 未测试（所有玩家需装同样的模组） |
| **被修复模组未安装时** | 自动跳过那一项，不报错 |
| **只在原版 + Harmony 下** | ⚠ **已知限制**（2026-12-04 实测发现）：此时本模组**不会生效** —— 日志里会看到 `ReflectionTypeLoadException … Could not load type 'HarmonyLib.CodeInstruction'`。<br>原因是本模组编译时引用的 `0Harmony` 是 v2.4.3.0，而 1.7 下 Harmony 模组只加载 v3.0.0.0 那份，在「没有别的模组提供老版本」的极简环境里解析不到。<br>**这不影响实际游玩**：本模组是用来修**别的模组**的问题的，纯原版环境里没有可修对象。若你真遇到，装任意一个依赖 Harmony 的模组即可恢复正常。 |

---

<div align="center">

**如果你觉得它有用，去创意工坊点个赞 / 收藏 ⭐**

问题反馈：<https://github.com/1579486875/GNH-LocalFixes/issues>

</div>

---
---

# 📚 技术资料

> ⚠️ **以下内容是给开发者和排查者看的**：每一项修复的根因分析、反编译证据、
> 验证方法，以及本仓库的构建、审计与事故记录。
>
> **普通玩家不需要读这一部分。** 想快速了解修了什么，看上面的「修复速览」就够了。

## 多模组红字修复补丁（GNH.LocalFixes）

> **📦 下载**：[最新版本（Release）](https://github.com/1579486875/GNH-LocalFixes/releases/latest) —— 下载 zip，解压后放进 `Mods\` 目录即可（内含编译好的 dll，需要 Harmony）。

本机模组组合的修复合集。packageId `gnh.cn.cys.localfixes`。
部署目录名：`模组兼容修复补丁`（放进 RimWorld 的 `Mods\` 目录）

> 显示名与文件夹名**故意不同**：游戏内模组列表、模组设置标题显示的是
> **多模组红字修复补丁**（读 `About\About.xml` 的 `<name>`），而 `Mods\` 下的文件夹名
> 仍是 `模组兼容修复补丁`。这样做是为了不动 `Mod_<文件夹名>_LocalFixesMod.xml`
> 这个设置文件名 —— 改文件夹名会让玩家已调好的开关全部回到默认。

- 模组版本：**1.4.47**　·　适用版本：RimWorld **1.6 / 1.7**　·　依赖：**Harmony**

## 构建与部署

    dotnet build GNH.LocalFixes.csproj -c Release

构建完 `bin\Release\` 里就有**游戏运行所需的全部文件**：

    bin\Release\
      About\About.xml                ← 模组元数据
      About\Preview.png              ← 创意工坊封面图
      About\ModIcon.png              ← 游戏内模组列表的小图标
      Assemblies\GNH.LocalFixes.dll  ← RimWorld 只从这个目录加载程序集
      Patches\*.xml                  ← 纯 XML 补丁
      Languages\**\*.xml             ← 模组设置界面的简中 / 繁中 / 英翻译
      README.md
      GNH.LocalFixes.dll             ← 编译器在根目录留的那一份，RimWorld 不读它，可无视

> ⚠ 有**两份文档**不在构建输出里：`LICENSE` 与 `技术说明.md`。
> 它们不参与游戏运行，所以缺了也不影响功能；`工具\deploy.ps1` 会额外从**工程根目录**
> 把它们一起复制过去（见该脚本里的 `$rf` 循环）。若你手工复制 `bin\Release\`，
> 记得自己补上这两份。

整体复制到 `RimWorld\Mods\模组兼容修复补丁\` 即可。也可以直接用 `工具\deploy.ps1`
（备份旧文件后复制，并会先检查游戏是否正在运行）。

> **`Assemblies\` 那一层不能少。** RimWorld 不读模组根目录下的 dll ——
> 少了这层目录，模组会在列表里正常出现、进游戏也不报错，但补丁一个都不生效，
> 最容易被误判成「代码写错了」。v1.3.15 之前本工程的构建产物正是这个样子
> （dll 落在 `bin\Release\` 根下），现已由 csproj 里的 `GNHStageAssembliesFolder`
> 这个 Target 补齐。

`引用\` 下的引用 DLL 不会进入产物（所有 `<Reference>` 都有 `<Private>false</Private>`）；
`EnableDefaultNoneItems=false` 用于防止把 refs 误打包进模组。

> 从 1.3.15 起 `引用\` 里多了两个 Unity 模块（`UnityEngine.IMGUIModule.dll`、
> `UnityEngine.TextRenderingModule.dll`）—— 模组设置界面用到 `Widgets` 与 `Listing_Standard`，
> 它们的签名里出现 `GUIContent`，少这两个就编不过。`工具\sync-refs.ps1` 已经把它们
> 一起同步，csproj 里也加了「缺了就报错」的前置检查。

## 修复清单

一百二十二条编号修复互相独立，均为最小侵入。**代码侧 102 个开关 + XML 补丁 32 个开关**（诊断 7 + 崩溃 27 + 刷屏 21 + 兼容 43 + 行为 3 + 剖析 1 + XML 32 = 134）都能在设置界面里逐项开关
（**100 条编号全部有独立开关**，编号 1–100；另加 **12** 个不带编号的开关 —— 7 个诊断 + `deepProfilerQuiet` + 两个图集兜底 + SA 身体部位字段修复（原独立模组并入） + `xmlPatchGate` 总闸，共 **112** 个。）

> 最新的版本变化见《技术说明.md》开头的版本章节；下面这段起是**按版本倒序**保留的历史记录。

> **v1.3.31（2026-10-11）的重点变更 —— 新增第 26 项：Guards For Me 的 DeepCopy 类型转换错误**
>
> · **症状**：每次进游戏（Def 加载阶段）都留三条红字 ——
>   `Error while resolving references for def Nivarian_ThinkTree:
>   System.InvalidCastException: Specified cast is not valid.`，
>   `Nivarian_MechUnit_ThinkTree` 与 `PAS_PoweredApparelMaintenance` 同样。
>
> · **根因**：`GuardsForMe.dll`（**Guards For Me**，作者 aRandomKiwi，工坊 **1855885448**，
>   packageId `aRandomKiwi.GuardsForMe`，版本 3.0.10）里
>   `JobGiver_IdleCombat.DeepCopy` 是从原版 `JobGiver_Idle.DeepCopy`
>   **整段复制**来的 —— 连变量名都只把 `obj` 改成 `val`，
>   **唯独忘了把强转的目标类型一起改**。而它的直接基类其实是
>   `ThinkNode_JobGiver`（与 `JobGiver_Idle` 是**兄弟关系，不是父子关系**），
>   所以 `(JobGiver_Idle)base.DeepCopy(resolve)` **必然**抛 `InvalidCastException`。
>   更决定性的是原版 `ThinkNode.DeepCopy` 用的是
>   `Activator.CreateInstance(GetType())` —— `GetType()` 取运行时类型，
>   所以返回的实例**永远是** `JobGiver_IdleCombat`，这个强转没有任何成功可能。
>
> · **影响不只是日志噪音**：抛异常的位置在 `ResolveSubnodes`，
>   而它的职责正是**把 Subtree 引用的节点深拷贝进来**。
>   异常一抛，**整棵子树都没被复制成功** ——
>   这三棵行为树是残缺的，用到它们的种族（涅瓦莲、PasserRace）的
>   AI 行为会实实在在地缺失。
>
> · **修法**：用 **Transpiler 只替换两条 IL 指令的 operand**
>   （`castclass` 与 `stfld` 的目标类型），改完即等价于作者本想写的那份代码。
>   采用「**先整表扫描、两条都恰好命中一次才动手**」的两段式写法 ——
>   作者哪天真把这个 bug 修好了，本补丁会**自动退化为什么都不做**，
>   绝不会把已经正确的代码改坏。
>
> · **给作者的修复建议（源码级，改一个词）**：把 `DeepCopy` 里
>   `val` 的声明类型与强转类型从 `JobGiver_Idle` 换成 `JobGiver_IdleCombat`，其余一个字都不用动。
>
> **v1.3.30（2026-10-11）的重点变更 —— 新增第 25 项：雪兔系列公共库的渲染并发缺陷**
> 
> · **症状**：一局日志被刷到 **12.8 MB / 199,045 行**，其中
>   `System.IndexOutOfRangeException` **42,987** 次、`IndexOutOfRangeException` **28,655** 次，
>   另有 1531 条 `Exception drawing <角色名>`；屏幕上部分角色（人与动物都有）
>   每次绘制都抛异常、干脆不显示。
> 
> · **根因**：`SRCELib.dll`（由「雪兔商品扩展——花花兔子公司」提供，工坊 3748316169，
>   packageId `SnowRabbit.CommodityExpansionPB`）里，`HediffComp_ChangeBodyRatio` 用两个
>   **全游戏共享的静态容器**做缓存 —— 一个 `Dictionary<Pawn, …>`、一个 `HashSet<Pawn>`，
>   而 `TryGetComp()` 会在「首次遇到某个角色」时往它们里写，**全程没有任何锁**。
>   这个方法又被它自己的两个 Postfix 从**渲染路径**调用
>   （`PawnRenderNodeWorker.OffsetFor` / `ScaleFor`），并行渲染下两个线程同时扩容
>   同一个 `HashSet` 就会越界；`.NET` 甚至直接报了
>   `A concurrent update was performed on this collection and corrupted its state`。
> 
> · **为什么时有时无**：它只在「某角色第一次进入渲染管线」那一瞬间、两个线程恰好
>   同时决定要写它时才会撞上；写成功后都走只读路径。所以同一批角色会反复炸
>   （异常时 `Add` 没完成，下次还会重试），换一局换一批角色就可能完全安静。
> 
> · **修法**：在它外面套一把锁 —— Prefix 进锁、**Finalizer** 出锁。
>   用 Finalizer 而不是 Postfix 释放锁，是为了让「原方法抛异常时也一定解锁」，
>   否则会从「偶尔刷屏」恶化成「必然死锁」。
>   对第三方 dll **零编译期依赖**（类型名走字符串 + `AccessTools.TypeByName`），
>   SRCELib 不在场时只打一条 Message 就跳过。
> 
> · 前 24 项一字未动。

> **上一版（v1.3.29，2026-10-10）的重点变更 —— 撤回 v1.3.28 的「补类型」做法，改为分场景处理**
> 
> · **事故（v1.3.28 首次实测即卡死）**：日志精确停在第一个 `RJW_BGS.RaceGeneDef`
>   节点（Mask 的 `Muffalo`）本该报 `Type ... is not a Def type` 的那一行，此后
>   **24 分钟零输出**，内存却从 2.1 GB 一路涨到 4.3 GB，直到重启电脑才结束。
>   与 v1.3.27 的完整日志逐行对齐即可看清：两轮在同一位置（因新增两行自检而偏移
>   +26 行）分叉 —— v1.3.27 继续正常推进到 14745 行，v1.3.28 停在第 2365 行。
> 
> · **根因**：v1.3.28 为了消红字，给那两个类型名补了同名定义，于是那 25 个 def 从
>   「解析不了、被安全跳过」变成「真的被构造并塞进 `DefDatabase`」—— 两轮唯一的
>   行为差异就是这一处。
> 
> · **⚠ 一个关键认识**：**只把前置补丁改成「放行」是不够的**。
>   `GenTypes.GetTypeInAnyAssembly` 的原版实现会遍历**所有已加载程序集**，
>   只要本 DLL 里存在这个类型，它照样会被找到并解析成功。
>   所以必须让类型**真的不存在**。
> 
> · **修法（三步）**：
>   1. **删掉** `源码\RaceGeneDefCompat.cs`（那份兜底类型定义）—— 类型不再存在；
>   2. `Patch_GenTypes_PreferTelanda` 只保留「telanda 在场时定向到它的类型」，
>      telanda 缺席时**不兜底**，交还原版逻辑；
>   3. `Patch_LoadModXML_FilterTelandaGenes` 扩成两种场景 ——
>      **两个都在场** → 只剔 telanda 那 25 个重名的（原逻辑不变）；
>      **只有 Mask 在场** → 把它那批 `RJW_BGS.RaceGeneDef` **整批摘掉**。
> 
> · **为什么「不加载」才是对的**：那批数据在 telanda 缺席时**没有任何代码消费**
>   （已反编译核对：1.6 的 `Rjw-Genes.dll` 里 `RJW_BGS` 出现 **0 次**）——
>   让它们加载成功换不来任何功能，只会换来报错，以及这次的卡死。
>   顺带一提，Mask 自带的 `DefaultRJWGenesRemoval.xml` 用的是绝对路径 xpath
>   （`/Defs/RJW_BGS.RaceGeneDef[defName="Canine"]`）且**没有 FindMod 守卫**，
>   telanda 缺席时它删的其实是 **Mask 自己**的 6 个 def（第 7 条 `Racoon` 因拼写
>   错误从未命中）；一旦我们摘掉那些节点，它又会因「找不到节点」反过来刷红字 ——
>   所以把这个补丁文件的文档元素一并清空。
> 
> · **想要那个功能怎么办**：启用 `telanda.rjw.animalgeneinheritance` 即可 ——
>   那时走场景一，Mask 的改版数据胜出、双方独有内容一个不少。
>   只用 Mask 而不装 telanda 时，该功能**本来就不存在**：实现它的 6 个 Harmony
>   补丁全在 telanda 的 dll 里，那 25 份表只是给它准备的数据。
> 
> · **同期修掉的另一个隐藏 bug（packageId 大小写）**：本版实测发现
>   `IsModActive("Mask.ElToro.Patches")` **永远返回 false** ——
>   因为 RimWorld 会把 packageId 规范化成小写（ModsConfig.xml 里实际存的是
>   `mask.eltoro.patches`，而模组自己的 About.xml 写的是 `Mask.ElToro.Patches`）。
>   也就是说 **v1.3.28 那套「重名过滤」其实一次都没生效过**，
>   只因当时 telanda 一直关着才没暴露。排查线索很明确：启动日志里
>   **一条 `unloaded on purpose` 都没有**。
>   现已把常量改成小写、比较统一改用 `OrdinalIgnoreCase`。
> 
> · **验证**：
>   1. 新 dll 里 `RJW_BGS` 命名空间与 `RaceGeneDef` 类型均为 **0**（反编译核对），
>      日志中自检仍列出 `Patch_GenTypes_PreferTelanda` 与
>      `Patch_LoadModXML_FilterTelandaGenes` 两个补丁类；
>   2. **卡死点已实测越过**：v1.3.28 的日志停在 2365 行（`Parsed 0.5 as int.`）再无输出，
>      而 v1.3.29 在同一偏移下继续打印到 2367–2370 行（含那条 `not a Def type`），
>      与 v1.3.27 的正常日志逐行吻合；
>   3. 场景二生效后（packageId 修复），那条 `not a Def type` 也应随之消失 ——
>      判据是启动日志里出现 `Left Mask.ElToro.Patches' ... unloaded on purpose`。
> 
> · 第 24 项已按上述改写；前 23 项一字未动。

> **上一版（v1.3.28，2026-10-10）的重点变更 —— 新增第 24 项：两个动物遗传模组抢同一批 defName**
>
> ⚠ **注意：该版的「配套（双保险）」一段已被 v1.3.29 撤回** —— 补同名类型会让游戏卡死，
> 实测证据与新的做法见上面 v1.3.29 那一段。下面的「修法」一段（剔 telanda 重名节点）
> 仍然有效，且被 v1.3.29 原样保留为「场景一」。
> 
> · **症状**：同时启用「生物大师的ElToro Patches」与 telanda 的 RJW Animal Gene
>   Inheritance 后，日志刷 `Adding duplicate RJW_BGS.RaceGeneDef name: ...`。
> 
> · **根因（比"报个错"严重得多）**：RimWorld 遇到重名 def **不是忽略后者，而是给它改随机名** ——
>   `DefDatabase<T>.Add` 里是 `while (已存在同名) { def.defName += Rand(0..1000); }`。
>   于是那 25 个基因**每次启动名字都不同**，所有按名引用它们的地方（存档、其它模组的
>   XML）全部失配。
> 
> · **实测规模**：Mask 定义了 25 个，telanda 定义 39 个，**25 个完全重名**。
>   Mask 作者其实写了 `DefaultRJWGenesRemoval.xml` 想处理，但只列了 7 个、漏了 18 个，
>   而且其中一个 `Racoon` 还拼错了（telanda 写的是 `Raccoon`，两个 c）—— 那条从未命中。
> 
> · **修法**：hook `LoadedModManager.LoadModXML`，在 XML 合并成统一文档**之前**，
>   把 **telanda 一侧**、名字落在重名名单里的 `RJW_BGS.RaceGeneDef` 节点剔掉。
>   于是 25 个重名项只剩 Mask 那一份（它的改版数据生效），而 telanda 独有的 14 个
>   原样保留 —— 尤其是 `FallbackGenes`（它的代码里有一句
>   `GetNamed("FallbackGenes", true)`，第二个参数是找不到就报错，绝不能删）。
> 
> · **配套（双保险）**：还补了一份 `RJW_BGS.RaceGeneDef` /
>   `BestialityGeneInheritanceDef` 的类型定义 —— 万一 telanda 没启用，那些引用它的
>   XML（RJW-Genes 自己的 44 处 + Mask 的 25 处）也能正常加载、不再刷
>   `Type RJW_BGS.RaceGeneDef is not a Def type`。为避免"两个程序集同名类型"
>   导致解析到我们这份、反把 telanda 的 `DefDatabase<它的类型>` 变成空表，
>   另加一个 `GenTypes.GetTypeInAnyAssembly` 前置补丁：**只要 telanda 在场就一律用它的类型**。
> 
> · 前 23 项一字未动。

> **上一版（v1.3.27，2026-10-10）的重点变更 —— 新增第 23 项：三处「开发者模式专属」的配置自检噪音**
> 
> · **起因**：全量扫描日志时发现三条 `Config error`。它们只在开发者模式出现
>   （`DoPlayLoad` 里 `if (Prefs.DevMode)` 那段 `ErrorCheckAllDefs`），
>   本身不致命，却会把真正的问题埋在红字堆里。
> 
> · **三处，性质各不相同**：
>   1. **[BLD] Quantum Cooling Redux 的大型量子冷却器 / 加热器** ——
>      `passability=Impassable` 却 `fillPercent=0.50`。这一条**有实际玩法影响**：
>      子弹能穿过它打中后面的人，敌人也能隔着它看见你。同文件里另外三台
>      小型设备都是 `PassThroughOnly`，可见是「大型」这两台的疏漏。
>   2. **Amor Tentaculum 的 `softresin`** —— 它写的是
>      `ParentName="ResourceVerbBase"`，从**原版 Core** 的基类继承了
>      `equipmentType`，自己却没有任何 verbs / tools。而它实际是材料
>      （stuff，Woody）+ 植入体（techHediff），根本不是装备。
>   3. **`Sex_MC_UAP` 的 label** —— 原版字段是干净的 `vaginal`，
>      是**汉化**注入了 `面对面体位 [锁链牵颈]`。RimWorld 检查的是
>      **注入之后**的 label，所以原版看不出来、注入后才炸。
> 
> · **修法**：一律补上原版**自己提供**的豁免字段
>   （`disableImpassableShotOverConfigError` /
>   `ignoreIllegalLabelCharacterConfigError` / `equipmentType=None`），
>   **不碰翻译文本、不改游戏性**。每个 xpath 都带 `not(字段名)` 前置条件
>   保证幂等，且全部**平铺**而非套进 `PatchOperationSequence`
>   —— Sequence 的语义是「任一子操作失败即中止后续」，模组一旦没装，
>   第一条失败就会连累后面全部不执行。
> 
> · **顺带修掉 3 个翻译文件里的描述首尾空白**：`ROBTRG_Milkyo` 尾随 CRLF、
>   `RJW_Gastronomy_Bimbo_Icecream` 前导空格。这两处没法用 XML 补丁修 ——
>   `PatchOperation` 只能改 `<Defs>`，够不到 `Languages` 下的翻译文件。
> 
> · 前 22 项一字未动。

> **上一版（v1.3.26，2026-10-08）的重点变更 —— 新增第 22 项：一个通用的「类型清单」安全网**
> 
> · **起因**：日志里每次启动都有一条
>   `Exception in post-load event 'Apply final patches': ReflectionTypeLoadException`，
>   来自《近战动画》(Melee Animation) 的 `Patch_Verb_MeleeAttack_ApplyMeleeDamageToTarget.PatchAll()`。
>   它会遍历所有已加载的 dll、逐个调 `Assembly.GetTypes()`，挑出「继承了 `Verb_MeleeAttack`」的类
>   来打补丁，而那句 `GetTypes()` **不在它的 `try` 块里** —— 一抛异常，整个循环当场中断，
>   排在后面的 dll 全都不再扫。所以漏掉的不是「某一个补丁」，而是**一批**。
> 
> · **根因**：模组 **Geneva Checklist**（工坊 `3339044171`）把它的成就联动组件
>   `1.6\Assemblies\GenevaChecklistAchievements.dll` 放进了**无条件加载**的目录
>   （它 `loadfolders.xml` 里 `<li>1.6</li>` 这一项不带 `IfModActive` 条件），
>   而该组件引用的 `AchievementsExpanded` 程序集**并没有装**。于是每次启动都解析失败。
> 
> · **为什么一个模组的错会连累别人**：`GetTypes()` 的失败方式是「全有或全无」——
>   只要有一个类型确认不了（父类不在、字段类型不在），它**不会跳过那一个继续列**，
>   而是抛 `ReflectionTypeLoadException`，**整份清单一个都不给**。
> 
> · **本版的修法**（`AssemblyGetTypesFallbackFix.cs`）：给 `GetTypes()` 挂一个**收尾器**
>   （Harmony 的 `Finalizer`）—— 正常时什么都不做；只在「类型加载失败」时把确认不了的类剔掉、
>   把能用的那些交出去，于是「一整份清单作废」变成「少几个类但清单还能用」；
>   抛的是别的异常则原样抛出去，不掩盖问题。每次拦截都会打一条警告，写明跳过了几个类。
> 
> · **为什么遍历所有实现**：`GetTypes()` 是虚方法，Mono 里真正干活的是某个子类实现
>   （`RuntimeAssembly` / `MonoAssembly` 之类）。只给基类打补丁的话，派生类覆写的调用
>   不经过基类实现，补丁等于没装。所以代码遍历所有 `Assembly` 子类、
>   取「自己声明了这个方法」的逐个打，不依赖具体类型名。
> 
> · 本项是**通用安全网**，不针对某一个模组：将来任何模组犯同类错误都会被它挡住。
>   前 21 项一字未动。
> 
> ---
> 
> **上一版（v1.3.25，2026-10-08）的重点变更 —— 第 20 项重新定位**
> 
> · **v1.3.24 对第 20 项的诊断是错的，本版已改正。**
>   上一版说「`Allies are Helpful` 的两个静态缓存字段没被初始化、初值是 `null`」，
>   修法是「为 `null` 时填一个空列表」。把 IL 逐条读出来复核之后确认：
>   那个 `.cctor` 有 117 字节 / 29 条指令，**明确把两个字段初始化成了空列表**；
>   而它们唯一的赋值来源（`GetTendTargets` / `GetRescueTargets`）各只有一个 `return`，
>   返回的都是当场 `new` 出来的 `List`，**也永远不会是 `null`**。
>   也就是说：**上一版那个修复从装上那天起就是一个永不生效的空操作。**
> 
> · **真正的原因**：`Postfix` 里 `Job val = __instance.jobs?.curJob;` 之后，
>   守卫写的是 `val?.def != null` —— `curJob` 为 `null`（角色当前没有工作，这在游戏里很常见）时
>   它算出来是 `false`、**不会提前返回**，代码继续往下走，
>   在后文直接读 `val.def`，于是抛空引用。
> 
> · **本版的修法**：用转译器把那个方法体里每一次「读 `Job.def` 字段」
>   换成 `null` 安全的读取。两者在求值栈上完全等价（都是「吃进一个 `Job`、吐出一个 `JobDef`」），
>   区别只在 `job` 为 `null` 时 —— 原来抛异常，现在返回 `null`。
>   另挂一个收尾器兜底。补丁类改名为 `AlliesAreHelpfulCurJobNullFix`。
>   实测：转译器在真实 IL 上匹配到 **5 处**读取并全部改写。
> 
> · 顺手订正了 `LocalFixesMod` 里关于「`GetTypes()` 什么时候会整体失败」的一段注释 ——
>   原文说「卸载 RJW / ElToro 就会让 `GetTypes()` 失败」，用离线宿主实测**并不成立**
>   （对那两个模组的引用全在方法体内部，签名里没有），已改为实测准确的说明。
>   其余 20 项一字未动。
> 
> ---
> 
> **上一版（v1.3.24，2026-10-08）的重点变更**
> 
> · **新增第 20 项 —— 一开殖民地就刷 `NullReferenceException`。**
>   `Allies are Helpful`（盟友来帮忙）的 `PawnTendAndRescuePatch.Postfix`
>   在校验「缓存里有没有目标」时，把本该是 `||` 的地方写成了 `&&`，
>   而它的静态构造函数是空的、两个缓存字段从始至终都是 `null`；
>   于是**每个殖民者每次 tick 都抛一次空引用**。
>   本补丁在它的收尾函数前面垫一道「缓存为空就先塞空表」的保险，
>   **不改动它的任何判断逻辑**，它原本想做的那件事照旧。
> 
> · **新增第 21 项 —— 日志被 `[RJW-Genes] multipreg checks` 刷爆。**
>   RJW 基因核心在开发者模式下把同一句话打印了 **31,415 次**，
>   占掉整份日志的 65%（2.16 MB 里的约 1.4 MB），而且**每行都是一次磁盘写入** ——
>   这既是噪音也是实打实的性能负担。本补丁只拦这一句，其余日志一字不动；
>   并且**第一次拦截时会打印一句说明**，不静默吞掉。
> 
> ---
> 
> **上一版（v1.3.23，2026-10-07）的重点变更**
> 
> · **第 3 项 VFEE 爵位补丁已重写。** 旧版按 `defName` 定位，命中的是「被 VFE 改成抽象模板的那几个原版 def」；
>   真正生效的 def 没有 `defName`、靠 `ParentName` 继承出来，拿不到旧版写进去的值。
>   加上 `disroom.mashiro`（本机第 1130 位，晚于 VFE 的第 464 位）把这类爵位的 `modExtensions`
>   整体替换成 `<modExtensions Inherit="False" />` —— 而 `Inherit="False"` 的语义是
>   「清空继承来的内容、只留自己写的」，写空元素就等于把 VFE 的扩展整片抹掉。
>   净效果：**帝国所有爵位的层级人物退化成同一个等级**（不崩，但功能倒退）。
>   新版按「实际生效的 def」定位，把 15 个爵位的 `kindForHierarchy` / `iconPath` 逐条补回（第 16 个永远不命中，属防御性保留），
>   并用 .NET 真 XPath 引擎跑通了「VFE → disroom → 本补丁」的完整流水线模拟：**期望值不符 = 0**。
> 
> · **新增第 19 项**（雪兔纹身图标）—— 这一条其实早就修好了，但一直没写进文档，本次补上。
> 
> · **一批代码加固**：所有补丁安装路径上的日志调用改为「日志失败也不许抛」
>   （此前日志子系统一旦故障，异常会从 catch 块漏进 `LocalFixesMod` 的构造函数，
>   把「某个补丁没装上」升级成「Harmony 补丁叠层、越玩越卡」）；
>   `SteamWorkshopHookFix` 在「模组页每帧 × 全部模组」这条路径上去掉了每次反射取值；
>   `MusicManagerFadeoutFix` 在极热路径上先做引用比较再退化到类型判定；
>   `CrossPromotionUnpatch` 的每帧入口补了 try/catch。
> 
> · **文档口径订正**：修掉 9 处与代码不符的注释、删掉 2 个从未使用的 `using`、
>   把 2 处魔数提成具名常量。


| # | 内容 | 承载 |
| --- | --- | --- |
| 1 | ElToro「观看」任务类缺失（`JobDriver_BestialityInvite_Watching`） | `源码/JobDriver_BestialityInvite_Watching.cs` |
| 2 | CeleTech 智能切换武器在容器武器上取射程导致 NRE | `源码/Patch_VerbProperties_AdjustedRange.cs` |
| 3 | VFE Empire 爵位层级缺 `RoyalTitleDefExtension` | `Patches/VFEE_RoyalTitleExtFix.xml` |
| 4 | Vehicle Framework 开发者面板的「查不到就报错」兜底 | `源码/VehicleFrameworkDebugFix.cs` |
| 5 | VFE Empire「乐器空间」静态构造崩溃 | `源码/VFEEInstrumentSpaceFix.cs`（由 `源码/LocalFixesMod.cs` 安装） |
| 6 | **打开游戏「模组」页面即崩溃**（brrainz CrossPromotion 调用已废弃的 Steam API） | `源码/CrossPromotionUnpatch.cs` + `源码/SteamWorkshopHookFix.cs` |
| 7 | RJW 动物动画对 Rotti 的悬空引用 | `Patches/ElToroAnimsRottiRefFix.xml` |
| 8 | 补做被「显示名守卫」挡掉的 VFE 功能 | `Patches/VFEPianoFirepitRestore.xml` |
| 9 | CCOE 月经结算的 `TargetException`（`?.` 保护错了对象） | `源码/CcoeReflectionFix.cs` |
| 10 | 原版植入体生成的「0 权重」空引用崩溃（**两层**：前缀预判 + 收尾器兜底） | `源码/TechHediffsZeroBudgetFix.cs` |
| 11 | **每帧 `InvalidCastException`**：非乐器混进「乐器」分组（游戏被拖到约 2fps）；同时拦下「挂着配方却不是工作台」的脏对象 | `源码/MusicManagerFadeoutFix.cs` |
| 12 | **中文环境下 `<li>Royalty</li>` 永远匹配不上（原版路径）** —— 官方 DLC 的显示名会被语言包翻译，导致多个模组的补丁整块静默失效 | `源码/FindModLanguageFix.cs` |
| 13 | 天鹰溪谷联邦往炮塔 Def 塞入 VFE Security 1.6 已删除的类型，导致整个 Def 加载失败、一批炮塔消失 | `Patches/FixTY2ValleyLongRangeArtillery.xml` |
| 14 | **XmlExtensions 的 `FindMod` 同样败给翻译**（另一条独立路径）：它自己遍历 `RunningMods` 比名字，中文下判定 DLC 恒为 false，而且**连一句红字都不留** | `源码/XmlExtensionsFindModFix.cs` |
| 15 | **领袖头衔定好了会自己变回去**：改模因 / 点「随机符号」时，`IdeoFoundation.GenerateLeaderTitle()` 会把 `Ideo.leaderTitleMale` 无条件重新掷骰子；`<nameLocked>` 管不到它 | `源码/Patch_IdeoFoundation_KeepLeaderTitle.cs` + `源码/GNHLocalFixesSettings.cs` |
| 16 | **同一进程里连续开新局会卡死在殖民者生成**：`NudityMattersMore.CoverBody.UpdateIdeo` 的 tracker 参数被调用方写死传成 `null`，而它自己的静态字典跨局不清空、撞上同号残留后直接空引用（越开越容易炸） | `源码/NmmIdeoTrackerNullFix.cs`（由 `源码/LocalFixesMod.cs` 安装） |
| 17 | **Onahole 的 mimic 生成器刷「Could not find any RuleDef」**：模组把「1×1 小格子四边各内缩 2 格」得到的空矩形推给 `mimicSpawner` 符号，而 resolver 要求宽高 ≥ 1，于是必然拒绝。警告的字面意思（找不到 RuleDef）是误导的 —— 规则一直都在 | `源码/BaseGenMimicSpawnerQuietFix.cs`（由 `源码/LocalFixesMod.cs` 安装） |
| 18 | **金鸢尾兰「某不知名的沙皇」生成后变成智人**：`OASFC_BasePawn` 只写了 `race=Ratkin`、没有 `xenotypeSet`，生成时回退成默认的 Baseliner，鼠耳与尾巴全没了 | `Patches/OASFC_TsarXenotypeFix.xml` |
| 19 | **打开「意识形态」页面刷 `Could not load Texture2D` + NRE**：雪兔纹身 `SR_HuoShu_Tattoo_Slot1` 的 `iconPath` 写成大写 `S`，磁盘上却是小写 `s`；RimWorld 查贴图走的是启动时建的内存字典、精确匹配字符串，**不看文件系统**，所以大小写不一致照样 miss | `Patches/SnowRabbitTattooIconFix.xml` |
| 20 | **刷 `Exception ticking ...: NullReferenceException`**：`Allies are Helpful`（盟友来帮忙）的 `PawnTendAndRescuePatch.Postfix` 里，`Job val = __instance.jobs?.curJob;` 之后的守卫写成 `val?.def != null` —— 「角色当前没有工作」（`curJob` 为 `null`）时它算出来是 `false`、**不会提前返回**，代码继续往下走，在后文直接读 `val.def`，于是抛空引用并中断该角色那一次 `TickRare` | `源码/AlliesAreHelpfulCurJobNullFix.cs`（由 `源码/LocalFixesMod.cs` 安装） |
| 21 | **日志被 `[RJW-Genes] multipreg checks` 刷爆**：开发者模式下这一句打印了 **31,415 次**（占整份日志的 65%、约 1.4 MB），每行还各带一次磁盘写入 | `源码/RjwGenesSpamQuietFix.cs`（由 `源码/LocalFixesMod.cs` 安装） |

### 第 16 项：同一进程里连续开新局会卡死在殖民者生成（2026-10-06）

**症状**：同一个游戏进程里反复用 Quickstarter 开新局，开到第 8 次左右开始有概率卡死。
殖民者生成连抛 `NullReferenceException`，之后界面不再响应、日志也停了 ——
2026-10-06 实测第 8 次开新局连抛 4 次后彻底卡住（13:19:58 → 13:24:12 之间整整 5 分钟零日志），
玩家只能重开；第 9 次只抛 1 次，被 `PawnGenerator` 自己的重试兜住，地图正常生成。

**原因**（反编译 `NudityMattersMore.dll`，MVID `c7f1a2d25f9246cd94581be1c9ed2025`，
与出错堆栈里的那个完全一致）：

`NudityMattersMore.CoverBody.UpdateIdeo(Pawn pawn, PawnIdeoTracker tracker, int gameTick)`
的第二个参数被它的调用方硬编码传成 `null`：

    // NudityMattersMore.Patch_PawnGenerator_NMM.NMMPawnInitialization（HarmonyPostfix）
    CoverBody.UpdateIdeo(__result, null, 0);        ← 第二个实参写死 null

而方法内部只在「静态字典里还没有这个 thingIDNumber」时才会新建 tracker 并赋值：

    if (!PawnInteractionManager.ideoTrackers.ContainsKey(pawn.thingIDNumber))
    {
        PawnInteractionManager.ideoTrackers[pawn.thingIDNumber] = new PawnIdeoTracker();
        tracker = PawnInteractionManager.ideoTrackers[pawn.thingIDNumber];   ← 只有这条路径会赋值
    }
    ...
    tracker.lastCheckTick = gameTick;        ← 字典里已有记录时，这里就是对 null 解引用

堆栈里的偏移 `[0x00079]` 正是这一句，IL 是 `ldarg.1` / `ldarg.2` / `stfld lastCheckTick`。

关键在 `ideoTrackers` 是个 **`public static` 字段、跨局不清空**，而 RimWorld 每开一局都会
新建 `UniqueIDsManager`、`thingIDNumber` 从 1 重新数。于是新局里刚生成的殖民者会命中上一局
留下的同号记录 → `ContainsKey` 为 true → tracker 仍是 `null` → 崩。
这也解释了「越开越容易炸」：字典是累积的，撞号概率随开新局次数上升。

**修法**：给 `UpdateIdeo` 加前缀，只在「调用方传进来的 tracker 是 `null`，且字典里确实已有
同号记录」这一种组合下，把那条属于上一局的残留记录从字典里删掉 —— 原方法随即改走
「新建 tracker」分支，一切照旧。`CompTick` / `CoverCheck` 这些自己带 tracker 的调用点
原样放行，不受影响。另附一个收尾器，兜住同方法里 `memes` / `precepts` 两条 null 路径的空引用，
只吞 `NullReferenceException`、不静默（每次记 Warning，最多 8 条）。

**为什么走反射**：本补丁包必须能在 NMM 没装 / 被禁用时照常工作。一旦在编译期引用它的类型，
程序集里就会出现对该 dll 的依赖，运行库枚举类型时可能整批失败
（机制见 `LocalFixesMod.LoadAllTypesTolerantly` 的注释）。所以全部走 `AccessTools.TypeByName`，
字典用非泛型 `IDictionary` 操作 —— 既不认识 `PawnIdeoTracker`，也不需要认识。
找不到 NMM 时只打一条 Message 就跳过。

### 第 15 项：领袖头衔「改好了自己变回去」（2026-10-06）

**症状**：在 `.rid` 或文化界面里把领袖头衔定成「主席」，过一阵它自己变成了别的
（例如「游击队区域指挥官」）。改模因、点「随机符号」之后尤其必现。

**根因**（反编译 `RimWorld.IdeoFoundation.GenerateLeaderTitle` 得到）：

头衔存在 `Ideo.leaderTitleMale` / `leaderTitleFemale` 两个字段上。给它们赋值的几乎
只有 `IdeoFoundation.GenerateLeaderTitle()` 这一个方法，而它**从不读旧值，直接覆盖**：

    ideo.leaderTitleMale   = NameGenerator.GenerateName(request, null, false, "r_leaderTitle");
    ideo.leaderTitleFemale = ideo.leaderTitleMale;          // 男女强制同一个

该方法全游戏共 6 个调用点：`IdeoFoundation_Deity.Init`、`IdeoUIUtility.DoName`
（就是「随机符号」按钮）、`IdeoUIUtility.<>c__DisplayClass116_0`、
`Precept_Role.GenerateNameRaw`、`Dialog_ChooseMemes`（改模因）、`Dialog_ReformIdeo`。
最常撞上的是改模因那一条。

**为什么 `<nameLocked>` 救不了它**：那把锁只作用于 `Precept.name`
（`Ideo.RegenerateAllPreceptNames` 里明写 `if (precept.UsesGeneratedName && !precept.nameLocked)`）。
领袖头衔不是 Precept 的字段，是 `Ideo` 自己的两个字符串，完全不经过那把锁 ——
这就是它「怎么锁都锁不住」的原因。

**修法**：在方法最前面拦一道 ——

    头衔是空的 → 放行（新建文化的第一次生成还得靠原方法）
    头衔有内容 → 跳过原方法，谁也别想覆盖

`IdeoFoundation` 是**抽象类**，原版只有 `IdeoFoundation_Deity` 一个具体子类，
且该子类**没有重写**这个方法，所以补基类就覆盖了全部原版路径
（反编译核对 + 运行时反射复核，两条都过了）。

**开关**：模组设置里新增「保护自定义的领袖头衔」，**默认开**，关掉 = 完全恢复原版行为。
想给某个文化换个头衔时：临时关掉它，点一次「随机符号」，再打开。

**验证**（测试工程在 `E:\TAML\_work\gnh-localfixes-test\`）：

| 套件 | 跑法 | 结果 |
| --- | --- | --- |
| 判断逻辑离线测试 | `dotnet run -c Release` | **30 / 30 通过**（含 5 万次随机 fuzz） |
| 补丁运行时验证 | `powershell -ExecutionPolicy Bypass -File verify-patch-runtime.ps1` | **26 / 26 通过** |

运行时验证是在一个独立 PowerShell 进程里**真的**把补丁装进 `Assembly-CSharp`，
再真的调用一次 `GenerateLeaderTitle()` 对照行为：开关开着时头衔原样留下，
关掉之后原方法立刻把它清掉 —— 两个方向都验到了，而不是只看「补丁装上了」。
（该脚本必须保存为 **UTF-8 带 BOM**：PowerShell 5.1 读无 BOM 的 `.ps1` 会按 ANSI
解码，里面的中文注释会让解析器直接报 `Unexpected token`。）

### 第 12 项与第 14 项：同一个病，两条独立的路径

「找不到模组」这件事在游戏里有**两套互不相干的判定代码**，必须分别修：

| | 路径 | 判定依据 | 修在哪 |
| --- | --- | --- | --- |
| ① | `Verse.PatchOperationFindMod.ApplyWorker` → `ModLister.HasActiveModWithName` | `ModMetaData.Name`（DLC 取自 `ExpansionDef.label`，**会被翻译**） | 第 12 项 |
| ② | `XmlExtensions.FindMod.Patch` / `Boolean.FindMod.Evaluation` → 自己遍历 `LoadedModManager.RunningMods` | `ModContentPack.Name`（同样会被翻译） | 第 14 项 |

两者都比 `m.Name.ToLower() == mod.ToLower()`，而简体中文下 `Royalty` 的实际名字是「皇权」。

区别在于**失败时的表现**：路径 ① 会留下一行
`Patch operation Verse.PatchOperationFindMod(Royalty) failed`；
路径 ② 的布尔版本（`Boolean.FindMod.Evaluation`）只是把结果写进 `ref bool`，
**从不报错** —— 补丁整块不生效，日志里却一条痕迹都没有。

第 14 项的修法刻意「不绕过原逻辑」：只在**原本注定失败**时，把作者写的 DLC 短名
**临时替换**成它的实际显示名，让原代码自己跑完（`caseTrue` / `caseFalse` / `logic` /
`foundMod` 全部原样执行），判定结束后原地还原。
安全边界收得很紧：**只认 `Ludeon.RimWorld` 前缀**的官方模组 —— 否则「以 `.Core` 结尾的模组」
会让所有 `<li>Core</li>` 突然命中，那比原 bug 更糟。

> ⚠️ **副作用要说清楚**：第 14 项生效后，那些按「名字」判定 DLC 的第三方补丁会**真正开始执行**。
> 它们本来就该执行，但若年久失修，可能会冒出新的红字。权衡下来仍然选择修：
> 静默不生效比报错更难排查，玩家只会觉得「这个模组的内容怎么缺了一块」。
> （本机实测：112 处 `XmlExtensions.FindMod` 调用全部写了 `<packageId>true</packageId>`，
> 走的是不会被翻译的 packageId，所以目前**零处受影响**。）

### 第 8 项与第 12 项的「红字」是怎么回事（2026-10-04 查清，容易被误判）

装上第 12 项之后，日志里会**多出**四行：

```
[Blue Archive Furniture]                      Patch operation Verse.PatchOperationFindMod(Royalty) failed
[Vanilla Furniture Expanded]                  Patch operation Verse.PatchOperationFindMod(Royalty) failed
[华夏扩展 Chinese Comprehensive Expansion]     Patch operation Verse.PatchOperationFindMod(Royalty) failed
[Vanilla Furniture Expanded - Spacer Module]  Patch operation Verse.PatchOperationFindMod(Royalty) failed
```

**这不是新增的损坏，而是老问题第一次被如实报出来。** 完整因果链：

1. 反编译 `Verse.PatchOperationFindMod.ApplyWorker` 原文：
   `if (flag) { if (match != null) return match.Apply(xml); } … return true;`
   —— **判定失败时返回 `true`（安静跳过，不报错）**；只有 `<match>` 里的子操作失败，
   才会把 `false` 抛上来。
2. 而红字的打印条件是 `neverSucceeded`，它只在 `Apply` 返回 `false` 时被留下：

   ```csharp
   // Verse.PatchOperation.Apply
   bool flag = ApplyWorker(xml);
   if (success == Success.Always) flag = true; else if (…) …
   if (flag) neverSucceeded = false;      // ← 成功过一次就清掉标记
   return flag;

   // Verse.PatchOperation.Complete（红字就是这里打的）
   if (neverSucceeded)
       Log.Error($"[{modIdentifier}] Patch operation {this} failed\nfile: {sourceFile}");
   ```

   —— 所以：**红字出现，恰恰证明 `Royalty` 被找到了**（否则 `ApplyWorker` 会返回 `true`，
   标记被清掉，一行字都不会有）。出错的是 `<match>` 里那条 `PatchOperationAdd` 的 xpath。
3. 真正的元凶是 **`disroom.mashiro`**（工坊 `3297881350`，中文名 `disabledroomRequirements`，
   本机加载位次 **470**）：它用
   ```xml
   <Operation Class="PatchOperationReplace">
     <xpath>Defs/RoyalTitleDef[@ParentName = "BaseEmpireTitle"]/bedroomRequirements</xpath>
     <value><bedroomRequirements Inherit="False" /></value>
   </Operation>
   ```
   把所有帝国爵位的「卧室要求」整个换成空表。而报错的那批家具模组位次在 **687~722**，
   排在它后面，想往
   `…/bedroomRequirements/li[@Class="RoomRequirement_ThingAnyOf"]/things`
   里加床时，节点已经不存在了。
4. 在 v1.3.11 及更早，第 12 项还不存在 → `FindMod(Royalty)` 判定为 false → 整块 `<match>`
   被静默跳过 → **什么都没做，也什么都不报**。v1.3.12 修好判定后，`<match>` 终于执行，
   这才轮到它因为节点被清空而报错。

**这几行红字无害**：它们只想给「贵族卧室」多登记几张床，而卧室要求已被整个删掉，
登记与否都不影响游戏。真正有价值的连带损失（VFE 的钢琴 / 营火 / 石棺那 8 条）
已由第 8 项补做回来。

**想彻底消掉这四行红字**，最干净的办法是**调整加载顺序**：把 `disroom.mashiro`
挪到那批家具模组（工坊 `3491176484` / `1718190143` / `3221850511` / `2028381079`）之后。
它们先正常追加、`disroom.mashiro` 最后再统一清空，**最终游戏效果完全一样，红字不再出现**。


### 第 10 项：为什么最终必须再加一个收尾器（2026-10-04 19:12 实机日志）

起初这一项只有一个前缀，判断「预算上限 ≤ 0、没有必装植入体、原版确实会进入抽取循环」。
但 19:12 的日志证明**不够** —— 前缀被调用了、却放行了，原版照样崩：

```
ERROR: RandomElementByWeight with totalWeight=0 - use TryRandomElementByWeight.
ERROR: Error while generating pawn. Rethrowing. Exception: System.NullReferenceException
at RimWorld.PawnTechHediffsGenerator.GenerateTechHediffsFor (...) [0x001ac]
  - TRANSPILER ZuoYao.RavenRace.Harmony: ...Patch_FusangFluidImplantPreference:Transpiler
  - PREFIX     gnh.cn.cys.localfixes: GNH.LocalFixes.TechHediffsZeroBudgetFix:Prefix   ← 我们被调用了
```

于是把前缀改成「在候选里找一个**真正抽得中**的（市值 > 0、标签命中、未 disallow、
非暴力件而角色又禁暴力）」，找不到才跳过。**结果还是不够** —— 反编译原方法后原因很清楚：

```csharp
float partsMoney = pawn.kindDef.techHediffsMoney.RandomInRange;   // ← 每只 Pawn 随机抽一次
...
IEnumerable<ThingDef> source = DefDatabase<ThingDef>.AllDefs.Where(x =>
    x.isTechHediff
    && !tmpGeneratedTechHediffsList.Contains(x)      // ← 同一只角色装过的不要再挑
    && x.BaseMarketValue <= partsMoney               // ← 用**抽到的**值做门槛
    && ...);
if (source.Any()) {
    ThingDef thingDef = source.RandomElementByWeight(w => w.BaseMarketValue);
    partsMoney -= thingDef.BaseMarketValue;           // ← 崩在这里
    InstallPart(pawn, thingDef);                      // ← 还没执行到
}
```

前缀能看到的是 `techHediffsMoney` 的**范围**，看不到这一只 Pawn 抽到了多少；
而且 `tmpGeneratedTechHediffsList` 会把 `MaxAmount > 1` 时的第二轮候选掏空。
这两件事都**无法在前缀里可靠预测**（替它抽签会改变后面所有随机数，代价更大）。

**所以第二层做成收尾器（Finalizer）**：只在真的抛 `NullReferenceException` 时接管，
记一条写明 PawnKind 的 `Warning`（不静默），然后安静结束这次调用；其它异常原样抛出。

这样做之所以安全，是因为**崩溃点与「改坏东西」之间还隔着一步**：
NRE 发生在 `partsMoney -= thingDef.BaseMarketValue`（`thingDef` 为 null），
此时 `partsMoney` 没动、`InstallPart` 还没执行 —— **没有装到一半的残留**。
被兜住的结果与原版真正想要的语义（它自己的报错信息就在教人改用
`TryRandomElementByWeight`）完全一致：这次抽不中，不装这一个。

> 顺带说明：堆栈里那行 `TRANSPILER ZuoYao.RavenRace …` 不是它的锅。
> RavenRace 只是把同一个调用点换成了自己的 `ChooseImplant`，
> 而 `ChooseImplant` 最后一行 fallback 仍是原版那句 `source.RandomElementByWeight(weight)` ——
> 原版的边界缺陷被完整保留了下来。

### 第 11 项与第 8 项的关联（2026-10-04 实测案例，值得一读）

第 8 项的补丁会做一件 VFE 作者本来就想做的事：把 `Joy_Piano` 的
`ParentName` 改成 `MusicalInstrumentBase`，让它改用皇权的音乐系统。
副作用是这个 def 的 `thingClass` 变成了 `Building_MusicalInstrument`，
**而改动之前就已经摆在地图上的那架旧钢琴，它的对象真实类型仍然是 `Verse.Building`** ——
对象的类型是改不掉的。于是它就成了「def 说是乐器、对象却不是乐器」的脏对象：

- 游戏的分组判定（`Verse.ThingListGroupHelper.Includes`）**只看 `def`**，所以它被判进「乐器」分组；
- 而 `MusicManagerPlay.UpdateMusicFadeout` 会把分组里的东西**强行转成** `Building_MusicalInstrument`，
  于是每帧抛 `InvalidCastException`。每次异常都要抓堆栈并写日志，实测把游戏拖到**每秒约 2 帧**。

第 11 项的修法：给 `ListerThings.Add` 挂一个收尾器，在「登记进分组」的那一刻就把它拦下来，
从源头不让它进组；另有 `MusicManagerPlay.UpdateMusicFadeout` 上的收尾器作为兜底。

> ⚠️ **这里踩过一个坑，已改正，记录下来避免重犯**：
> 最初的做法是写一个 `Verse.MapComponent` 子类来定期清理。但反编译 `Verse.Map.ExposeComponents`
> 可以看到 `Scribe_Collections.Look(ref components, "components", LookMode.Deep, this)` ——
> **MapComponent 会被写进玩家的存档**。将来一旦卸载本模组，存档里那条
> `<li Class="GNH.LocalFixes.MusicGroupSanitizer" />` 就会变成
> `Can't load abstract class Verse.MapComponent` 这样的脏数据。
> 所以最终改成了**不新增任何会被存档记录的东西**的方案。


## 2026-10-06 全量审计与修正

对补丁包做了一次三路独立审计（XML/Def 引用、构建配置/依赖、源码注释与质量），下面是发现并已修正的问题。

### 功能修正

- **`CcoeReflectionFix` 覆盖不全**：CCOE 有**三个** Harmony 前缀写了同一个有缺陷的表达式
  （`ArchotechVaginaEnhance.Patch_CumOut`、`MenstruationCycleNotSealedA.Patch_BeforeCumOut`、
  `MenstruationCycleNotSealedC.Patch_AfterCumOut`），此前只修了第一个，另外两个照旧刷
  `TargetException`。实测日志（12:49）里本补丁自述「fix is working」的同一秒，
  紧接着就是一条来自 `Patch_BeforeCumOut` 的异常。现已三个全覆盖（逐个目标记录安装状态，
  已装的不重装、没装上的下次重试）。
- **删除 `Patches/MiliraPortableConsoleLayerFix.xml`**：审计证明它要修的问题**不存在** ——
  作者已经在真正生效的那个 `<apparel>` 节点里写了 `<layers>`，而补丁的 `[not(layers)]`
  命中的是同一个 ThingDef 里**另一个**不含 layers 的兄弟节点，等于往重复字段上写值。
  四条证据：磁盘 XML 实际内容、运行时 `apparel.layers` 非空（无补丁时的快照）、
  日志堆栈来自 Character Editor 主菜单而非意识形态页面、它声称修好的那个 NRE 至今仍在。
  （误删可从 `备份\` 取回。）
- **`LoadAllTypesTolerantly` 的兜底空洞**：原先遇到非 `ReflectionTypeLoadException`
  就返回 null，会让**所有**补丁一个都不装 —— 正是它想避免的「被拖死」。
  已改为退化到「按已知类名逐个取」，单个类坏掉不再拖垮整包。
- **`TechHediffsZeroBudgetFix` 去掉 LINQ**：该判断每个生成的 Pawn 都会跑，
  原先的 `.Any(tag => ...)` 会在循环内产生最多 6 次堆分配（lambda 捕获 + 枚举器装箱），
  已换成零分配的显式循环（新增 `TagListsOverlap`）。

### 注释修正（16 处，多为「代码改过、注释没跟上」）

`NmmIdeoTrackerNullFix`（开新局次数与耗时口径、调用点清单漏 `InfoHelper.IsUncaring`、
字段个数、把 600 tick 门槛误写成「每 tick」）· `LocalFixesMod`（那句与文件头反编译结论
正面矛盾的「每次打开模组管理器都会重新构造」）· `TechHediffsZeroBudgetFix`（两条互相打架的
过期判据）· `VFEEInstrumentSpaceFix`（「两个爵位」实为九个）· `FindModLanguageFix`
（症状归因错误，与同包 `XmlExtensionsFindModFix` 的结论相反）·
`VehicleFrameworkDebugFix`（「改名就注入不进去」说过头）。

### 构建与工具

- **`工具/sync-refs.ps1`**：原先只同步 3 个文件，而 csproj 硬性检查
  `UnityEngine.IMGUIModule.dll`，报错文案还指向这个补不齐的脚本 —— 叠加 `.gitignore`
  忽略 `引用\`，全新克隆会陷入「脚本补不齐 → 编译失败 → 报错又让你跑这个脚本」的死循环。
  已补齐 5 个游戏文件，并为 3 个模组来源文件加了缺失检查与出处提示。实测通过。
- **`工具/deploy.ps1`**：补上目标目录残留文件清理（避免「bin 里删了、部署目录还留着」）、
  退出码区分「没部署」与「部署了但哈希不符」、同秒重复备份的套娃问题、`-Configuration` 传错提示。
- **csproj**：`源码\*.cs` → `源码\**\*.cs`（子目录不再静默漏编译）；
  `LangVersion` 从 `latest` 钉死为 `9.0`（不再随 SDK 漂移）。

### 审计通过项（未改动）

> ⚠ **下面是 2026-10-06 那一轮审计的记录，数字是当时的（7 个 XML 补丁、8 个 refs DLL）。现在是 24 个 XML 补丁 —— 这里保留原样是为了留档，不代表当前状态。**

`引用\` 8 个 DLL 与游戏本体 **SHA256 全部一致**；7 个 XML 补丁的语法 / 编码 / 启停保护 /
部署一致性全部通过；**27 条 def/类型引用检查在 1.6 加载集内逐一确认可用**（注意：这是
2026-10-06 审计的「检查条数」，与上面《修复清单》里的「第 27 项修复」不是同一套编号）（含 `Rotti` 只在 1.5、
`VFESecurity.CompProperties_LongRangeArtillery` 只在 1.4/1.5 这类「按全版本扫会误判」的项）；
`NmmIdeoTrackerNullFix` 的性能经实测确认可忽略（`UpdateIdeo` 对每个 Pawn 最多每 600 tick 一次）。

### About.xml

`loadAfter` 补上了此前漏掉的 `vanillaexpanded.vfecore` 与 `eltoro.anims`
（前者是本补丁 `VFEPianoFirepitRestore.xml` 改的 Def 的宿主，原先能否正确「补做」
完全取决于 `disroom.mashiro` 恰好也排在后面）。


## 2026-10-07 重做：第 17 项（Onahole mimic 生成器）—— 前一版判断错了，这一版是实证的

**现象**：地图生成神殿/遗迹时刷

```
Could not find any RuleDef for symbol "mimicSpawner" with any resolver that could resolve rect=(...)
```

堆栈 `BaseGen.Resolve` ← `BaseGen.Generate` ← `GenStep_ScatterShrines.ScatterAt`。实测每次开局 **34 条**。

### ⚠ 先把错的说清楚

2026-10-06 那一版的结论是「**RuleDef 没能进入 `DefDatabase`，原因没写进日志，属模组自身问题**」，
并据此写了个「在 `Defs` 下追加同 symbol 的 RuleDef 兜底」的 XML 补丁。

**那个结论是错的，补丁也从原理上不可能生效**，已撤除（存档在 `_scratch\deprecated-patches\`）。
错在两处：

| 当时的判断 | 真相 |
|---|---|
| `CanResolve` 用基类默认实现，「恒为 true」 | 基类字段是 `public IntVec2 minRectSize = IntVec2.One;` —— **默认 `(1,1)`，不是 `(0,0)`**；`CanResolve` 要求宽高都 ≥ 1 |
| 那句警告 = 「规则没注册」 | `BaseGen.Resolve` 里「字典查不到」和「查到了但每个 resolver 都拒绝」**打印的是同一句话**，实际发生的是后者 |

### 真正的根因（运行时实证，非推测）

模组 `RJW_Onahole.Patches.SymbolResolver_Ancient_Patch` 里：

```csharp
resolveParams.rect = rp.rect.ContractedBy(2);      // 无条件四边各内缩 2 格
BaseGen.symbolStack.Push("mimicSpawner", resolveParams);
```

古代神殿会拿大量**只有 1×1 的子区域**去跑 resolver，收缩 2 格后就成了空矩形。
`CellRect.Width/Height` 的 getter 里有 `if (minX > maxX) return 0;`，所以空矩形的宽高是 **0**，
必然过不了 `minRectSize = (1,1)` 这道门 —— 于是 `tmpResolvers` 为空，打印那句措辞误导人的警告。

`verify-mimic-quiet.ps1` 把日志里的两组数字**逐字复现**了（这才是根因被钉死的证据）：

```
[PASS] ContractedBy(2) on it gives EXACTLY the logged text (51,238,47,234)
[PASS] its ContractedBy(2) gives EXACTLY the second logged shape (50,237,49,235)
```

### 处理

新增 `源码/BaseGenMimicSpawnerQuietFix.cs`，在 `BaseGen.Resolve` 之前拦一道：
**只拦「symbol 是 `mimicSpawner` 且矩形宽或高小于 1」的请求**。

这种请求原版本来就会拒绝、而且什么都不做，所以跳过它与原版**完全等价**，只是不再刷警告；
矩形正常时一律放行，模组功能（古代神殿里的 mimic 生成）完全不受影响。
不引用 Onahole 模组的任何类型，只比对字符串 —— 模组没装时它永远走不到跳过分支。

### 顺带修掉的两个真 bug（都是本轮验证抓出来的）

| 问题 | 说明 |
|---|---|
| **嵌套类型名写错，补丁静默失效** | `AccessTools.TypeByName("RimWorld.BaseGen.SymbolStack.Element")` **永远返回 null** —— .NET 里嵌套类型的规范名要用 `+`：`SymbolStack+Element`。第一版会因此只打一句「已跳过」就不干活。现在改成 `FindResolveMethod` 从方法签名反取参数类型，一个名字都不用拼 |
| **日志调用能连累判断结果** | 返回 `false` 之前调 `Log.Message`；万一 `Log` 自己抛异常，异常会穿出前缀 —— 而 Harmony 前缀抛异常会让**整个 `BaseGen.Resolve` 失败**，那就不是「少消一条警告」，而是毁掉整张地图的生成。现在日志单独包 `try/catch`，与判断结果彻底解耦 |

### 验证（可复现）

```powershell
cd E:\TAML\_work\gnh-localfixes-test
powershell -ExecutionPolicy Bypass -File verify-mimic-quiet.ps1
```

```
RESULT: 58 checks, 0 failed, 0 skipped
ALL RUNTIME CHECKS PASSED
```

覆盖：`CellRect` 语义实证（含 `FromLimits` 会规范化排序这个反直觉行为）、补丁依赖的
API 可见性、Harmony 真装补丁并读回账本、前缀决策表（该拦 5 种 / 该放行 7 种 /
防御分支 3 种）、端到端对照实验（装补丁→原方法不跑；卸补丁→原方法跑；
装补丁 + 正常矩形→原方法照跑，证明没有过度拦截）。

### ⚠ 两个宿主环境的坑（写这类验证脚本必看）

| 坑 | 现象 | 处置 |
|---|---|---|
| `Verse.Log` 在 PowerShell 宿主里不可用 | `Message/Warning/Error` 全抛 `SecurityException: ECall methods must be packaged into a system module.`（Unity 的 `Debug` 是 ECall） | 这是宿主限制，游戏里正常。脚本里把 `Install()` 的最后一记日志当成预期内异常；端到端改用「**会不会抛异常**」作判据 —— 原方法一跑就必然撞上它，反而成了天然探针 |
| 参数位置的括号表达式不能跨行 | `Write-Host ("..."` 换行接 `+ $x)` → `Missing closing ')'`，而且报错行号会指到别处 | 拼成一行。已做最小复现确认：同一段代码并成一行即通过 |


## 2026-10-07 全量复审（兼容性 / 完整性 / 性能 / 编译 / XML / 翻译 / Def 引用 / 构建配置 / 注释）

对补丁包做了一轮逐维度复审。结论：**除一处注释表述外全部通过，未发现功能缺陷。**

### 复审方法与结论（可复现）

| 维度 | 方法 | 结论 |
|---|---|---|
| 编译 | 清空 `NoWarn` 后 `dotnet build -c Release` 完整重编译 | **0 warning / 0 error** |
| XML | 7 个补丁逐文件解析 + 尖括号/注释标记配对 | 全部配对，解析通过 |
| XML 极端输入 | 用 .NET 原生 XPath 引擎（与 RimWorld 同源）把 20 条 xpath 跑在 4 种极端文档上 | **0 异常**，幂等场景识别正确 |
| Def 引用 | 18 个 `defName` + 3 个 `@Name` 与全库索引（98,499 项）比对 | 全部存在 |
| C# 类型引用 | 在 DLL 里按类型名检索 | 全部命中（`VFESecurity.CompProperties_LongRangeArtillery` 按设计**应当**不存在） |
| 性能 | 扫 tick 钩子 / 热路径 / 分配 / 反射缓存 | **0 个 tick 驱动代码**；3 个高频补丁均有早退 |
| 幂等性 | 检查 9 个安装点的守卫 | 全部达标（`HashSet` + `lock` + 先立标记） |
| 注释 | 16 个文件逐一核对文件头、根因说明、交叉引用 | 16/16 有文件头；密度 33%~79% |
| 翻译 | 检查新增内容是否含玩家可见文本 | 无需 `Languages\`（新增的 `RuleDef` 无 label） |
| 构建配置 | `csproj` / `工具\*.ps1` 结构与 BOM | 规范 |

### 极端场景实测（20 条 xpath × 4 种极端输入）

结果记为「匹配数 / 异常数」：

| 极端输入 | 结果 | 说明 |
|---|---|---|
| 空 `<Defs/>` | 1 / **0** | 仅「往根节点追加 Def」那条命中，符合预期 |
| 全无关 Def（目标全不存在） | 1 / **0** | 其余全部安静跳过 |
| **幂等场景**（`OASFC_BasePawn` 已有 `xenotypeSet`） | 4 / **0** | 内层 `Conditional` 正确走 `match` 分支 → **不会重复添加** |
| 结构畸形（空 `comps` / `modExtensions` / `building`） | 6 / **0** | 空容器被正确地视为「缺该字段」 |

### 性能要点（为什么它不拖慢游戏）

- **没有任何 `Tick()` / `TickRare()` / `TickLong()` 钩子** —— 补丁全部是「加载期一次性」或「事件触发型」。
- 三个挂在**高频方法**上的补丁都做了早退：
  - `VerbProperties.AdjustedRange`（每次瞄准/射击）→ 仅在 `attacker == null` 时介入，正常路径只多一次判空；
  - `ListerThings.Add`（每个对象登记）→ 三层廉价过滤，非建筑直接返回；
  - `UIRoot_Update`（每帧）→ 帧计数节流，完成后每帧只剩一次 bool 判断。
- 反射目标与 `Type` 均已缓存；日志有次数上限（`MaxDetailedLogs`）与去重（`ErrorOnce`）。

### 本次修正（唯 1 处）

`GNH.LocalFixes.csproj` 的 `NoWarn` 注释原文写着「CS0618 … **见下方说明**」，
但下方**并无**该说明（悬空引用，对读者是死路）。已改为直接说明理由，
并补记「2026-10-07 清空 `NoWarn` 实测 0 触发」这一事实。

该修正为**纯注释变更**：重建后 DLL 哈希与修改前**完全一致**，故**无需重新部署**。

### 复审中查清、但**不属于本补丁包**的问题

**`Tried 300 times to generate age for X`**（日志里 7 个模板，含「某不知名的沙皇」）。

机制已定位到 `Verse.PawnGenerator.GenerateRandomAge`：年龄抽样须连过 5 道关卡
（`min/maxGenerationAge` 区间、发育阶段 `AllowedDevelopmentalStages`、
包含/排除年龄区间）。鼠族自带 `ageGenerationCurve = (14,0)(18,50)(23,100)(30,20)(40,0)`、
`lifeExpectancy` 70，因此走的是鼠族自有曲线而非游戏默认曲线。

但按该曲线加权，沙皇的 `[20,25]` 窗口命中率约 **43%**，300 次全失败在概率上不成立；
**确切触发点需在游戏内实测才能定论**。已逐项排除：鼠族 `defName` 冲突
（`3497673755` 未启用）、`AllowedDevelopmentalStages` 默认值（确为 `Adult`）、
`ValidateAndFix` 干预、`lifeStageAges` 继承断裂、曲线首末点校验失败。

**与本补丁包无关**：本包对沙皇只补 `xenotypeSet`，完全不涉及年龄生成。

### 第二轮复审（同日，换角度复查：运行时与顺序）

第一轮偏重「文件级」检查，第二轮专查静态检查看不见的两面 —— **运行时真实行为**与**加载顺序**。

#### ★ 修正：`loadAfter` 漏了脚踩花糕（真实隐患，已修）

`Patches/OASFC_TsarXenotypeFix.xml` 用 `PatchOperationConditional` 的 xpath 去查
`Defs/PawnKindDef[@Name="OASFC_BasePawn"]`。**xpath 问的是「这个 Def 现在有没有」，
不是「那个模组装了没」**，所以补丁**必须**排在 `OASFC_BasePawn` 的定义者
（`ww.oberoniaaurea.steppedflowercake`，工坊 3379736801）**之后**。

而原来的 `loadAfter` **没有**这一条。实测当时位次：本包 **1133**、脚踩花糕 **561** ——
**碰巧**在后，所以功能是好的；但一旦重排加载顺序（RimCrow 自动排序、手动拖动），
本包可能被挪到前面，此时 xpath 匹配不到 → 补丁**静默不生效**、**日志里一条线索都没有**。

**另一个容易搞混的点**：该补丁的 `FindMod` 守卫写的是
「`[OA]Ratkin Faction: Oberonia aurea`」（金鸢尾兰帝国，位次 348），因为补丁用到的
`Ratkin_OA` 异种人定义在那边；**但要改的 Def 在脚踩花糕里**。
**守卫通过 ≠ 目标已加载**，两者是两件事。

已补入 `loadAfter` 并写好注释。这与 2026-10-06 漏掉 `vanillaexpanded.vfecore`
（当时注释写着「属于碰运气」）是**同一类问题：新增补丁时忘记配顺序**。

#### 复核通过项

| 项目 | 方法 | 结论 |
|---|---|---|
| **`引用\` 快照是否过期** | 8 个 DLL 与实际游戏/模组文件逐一比 SHA256 | **全部一致**（`Assembly-CSharp` 15777280 B；`0Harmony` 2.4.1.0，位于 `2009463077\Current\Assemblies\`；`ElToro_BAddon` 与 `RJW` 均为 1.6 版） |
| **运行时是否真的装上** | 从两份日志提取 `[GNH LocalFixes]` | **14 个安装点全部成功、0 失败** |
| **加载顺序** | 7 个补丁的目标 Def × 全库定义者 × `loadAfter` | 除上述 1 处外全部齐备 |
| **翻译策略** | 查设置界面文本与其注释 | 已改为**走语言键**（简中 / 繁中 / 英文三份，各 198 键）；目录名用不带括号的 legacy 名，反编译 `LoadedLanguage` 已确认可加载 —— 早期「有意写死中文」的结论已作废 |
| **测试套件** | 跑 `_work\gnh-localfixes-test\` | **单元 30/30、运行时 26/26 全通过** |

**补丁在实机上真正拦下的问题**（证明不是「装了但没生效」）：

- `已兜住 PawnTechHediffsGenerator 的「总权重 0」空引用（Empire_Royal_Yeoman / Empire_Royal_Stellarch）`
- `拦下一个「标签写错」的乐器 … 否则游戏会每帧抛 InvalidCastException`
- `拦下「挂着配方但不是工作台」的对象`，累计 **11 个**
- `CCOE CumOut fix is working: swallowed a TargetException`

日志节流（`MaxDetailedLogs`）与去重（`ErrorOnce`）均已在实机验证生效。

**测试套件内容**（`_work\gnh-localfixes-test\`，10 个文件：3 个原有套件 + 7 个本次新增的审计／基准脚本）：

- `LeaderTitlePolicyTests.csproj` + `Program.cs`：纯逻辑单测，含 NUL / 零宽空格 U+200B /
  BOM U+FEFF / 代理对残片 / 10000 字符长标题 等边界输入，外加 **50000 次随机 fuzz**
  与纯函数性验证。
- `verify-patch-runtime.ps1`（321 行）：**真的**加载 Unity + `Assembly-CSharp` + 刚编出的 DLL，
  **真的**用 Harmony 装上补丁，核对 Harmony 记录的补丁目标与优先级；再造空白对象
  **真的调用** `GenerateLeaderTitle()`，验证「有头衔 → 拦住」与「关开关 → 放行」
  **双向**行为。进程退出即失效，不写文件、不碰存档。

## ⚠️ 硬性规则（2026-10-02 事故教训，改本工程前必读）

1. **补丁安装必须幂等。** RimWorld 的 `LoadedModManager.CreateModClasses()` 一局之内会**被多次调用**
   （触发它的是开发者工具的**热重载**与**切换语言**；**不含**打开游戏内的「模组」页面 —— 已反编译核实）。因此**绝不能在 `Mod` 子类构造函数里做无保护的
   补丁安装** —— Harmony 补丁是叠加的，每次重入都会再套一层 prefix，
   表现为「越操作越卡」直至卡死崩溃。所有安装点都必须有静态标志守卫：
   `if (installed) return; installed = true;`

   **v1.3.10 起不再用 `Harmony.PatchAll` 一把梭**，改为「逐类隔离安装」
   （见 `源码/LocalFixesMod.cs` 里的 `InstallAllPatchClasses`）。改的原因有两条：

   - `PatchAll` 内部第一步是 `GetTypes()`，而本程序集里有一个类在**编译期**引用了
     `ElToro_BAddon.dll` 与 `RJW.dll`。用户一旦禁用这两个模组，`GetTypes()` 就会抛
     `ReflectionTypeLoadException` —— **整批类型都取不到，补丁包会一个都装不上**。
     现在改为兜住该异常，把能加载的那部分类型继续用完。
   - `PatchAll` 遇到任何一个补丁类失败就**整体中止**，排在后面的类全都不装。
     现在每个类单独 `try/catch`，失败只记一条 Error，不影响别的类，而且下次会单独重试。

   相应的，防重复标记也从「一个全局 bool」改成了「按补丁类记录的集合」：
   失败的类能单独重试，已经装好的那些绝不会被重复安装。

2. **`AccessTools.Method(type, name, parameters, generics)` 的最后一个参数是「泛型类型参数」，不是返回类型。**
   对非泛型方法必须传 `null`，否则抛 `InvalidOperationException: not a generic method definition`。
   需要按返回类型筛选时，拿到 `MethodInfo` 后自行比较 `ReturnType`。

3. **验证「时机正确」≠ 验证「调用次数」。** 把补丁或副作用挂到某个入口之前，除了确认它"足够早"，
   还必须确认它"只会跑一次"。RimWorld 中 `Mod` 构造函数、`[StaticConstructorOnStartup]`、
   `CreateModClasses` 的调用次数并不相同：静态构造受 CLR 保证只跑一次；
   `CreateModClasses()` 本身一局内会被多次调用，但它有一句
   `if (!runningModClasses.ContainsKey(type))` 去重（`runningModClasses` 是静态字段，只在
   `LoadedModManager` 的静态构造里创建一次、从不清空），所以正常路径下同一个 `Mod` 类只构造一次。
   **唯一的例外是「`Mod` 构造函数自己抛异常」**：`runningModClasses[type] = Activator.CreateInstance(...)`
   是「先构造、后赋值」，构造抛异常时字典里留不下记录，下次 `CreateModClasses()` 还会再构造一次。
   （已反编译核对：`runningModClasses` 全库只有 6 处引用，没有任何 `Clear`。）

4. **改完必看自检日志的时间戳。** 若自检日志出现时刻与预期加载阶段不符
   （例：游戏 18:45 启动，自检 19:06 才打印），说明该入口被推迟或重复触发，必须查清再收工。

5. **扫模组目录时必须「根 `About/` 优先」—— 不要 `os.walk` 找到第一个就 `break`。**
   RimWorld 模组目录里常同时躺着 `1.0/` `1.1/` … `1.7/` 多个版本子目录，
   **每个都可能带一份自己的 `About/About.xml`**：

   ```
   模组名\
       1.0\About\About.xml      ← os.walk 可能先走到这里
       1.1\About\About.xml
       …
       1.7\About\About.xml
       About\About.xml          ← 真正的（根 About，最后才走到）
   ```

   **`os.walk` 的子目录顺序按 `os.listdir`（不保证字母序）** ——
   实测 `Fluffy.FollowMe (GNH本地分支)` 就先走进了 `1.0\About\`，
   于是读的是 **1.0 版本**的 `About.xml`，**`packageId` 与根 `About` 的不同**
   → 扫描结果把「明明存在的模组」判成「找不到」（2026-12-03 踩到，误报 13 个）。

   **正确写法**：根 `About/` 优先，没有再按版本目录**从新到旧**：
   ```python
   cands = [os.path.join(mp, "About", "About.xml")]
   for v in sorted(version_dirs, reverse=True):
       cands.append(os.path.join(mp, v, "About", "About.xml"))
   ```

   **同一条规则适用于**：
   - 扫 `Defs` / `Patches` / `Textures` —— **只认「当前版本目录」或「根目录」**
   - 扫 `LoadFolders.xml` —— **它是根目录的配置，不要去版本目录里找**
   - **判断某个 def 存不存在** —— 路径里有版本段时**只认当前版本**（旧版本的 def 游戏根本不加载）

6. **换引擎版本时，「日志路径」与「配置路径」必须重新确认 —— 不能沿用旧版的假设。**
   **实测差异（2026-12-03）**：

   | 引擎 | `Player.log` 位置 |
   |---|---|
   | **1.6（Unity Mono）** | **`…\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`（根目录）** |
   | **1.7（Waylith）** | **`…\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`（子目录）** |

   **`Config\` 与 `Saves\` 是共用的**（两个引擎都读同一份 `ModsConfig.xml`），
   **但 `Player.log` 不是。**

   **症状**：跑 1.6 真机时按 1.7 的路径去看日志，20 分钟没动静 →
   **以为「1.6 卡住了」，实际它早在写自己的日志。**

   **判据**：
   - 换引擎版本时，**先 `find` 一遍 `Player*.log`**，不要假设路径；
   - 看「进程在不在」「CPU 涨不涨」「内存涨不涨」比「看旧路径的日志」可靠；
   - **1.6 与 1.7 不能同时跑**（`ModsConfig` 只有一份，后启动的会把前一个的配置改掉）。

## 事故记录

- **v1.2.0（已废弃）**：把 `PatchAll` 放进 `Mod` 构造函数且无幂等守卫，并且在同一个构造函数里
  调用 `AccessTools.Method` 时误用了 `generics` 参数 → 抛 `InvalidOperationException`。两件事叠加出事故：
  构造函数抛异常后 `runningModClasses` 里写不下这一项（先构造、后赋值），
  于是**每次** `CreateModClasses()`（打开游戏内模组管理器就会触发）都重新构造这个 `Mod` 类、
  重新跑一遍 `PatchAll` → Harmony 补丁层层叠加 → 游戏卡死崩溃；
  而那个异常被吞掉，导致第 5 项修复从未生效却没人知道。
- **v1.2.1**：加 `installed` 静态守卫（`LocalFixesMod` 与 `VFEEInstrumentSpaceFix` 双重），
  并将 `AccessTools.Method` 的 `generics` 改为 `null`。
- **v1.3.15 期间踩到的两个坑**（都不在运行逻辑里，但都会让人白折腾半天）：
  1. **`HarmonyLib.Priority` 的数值方向很容易记反。** 实测真值（从 `引用\0Harmony.dll`
     反射读出）是**数值越大越先执行**：
     `First=800, VeryHigh=700, High=600, HigherThanNormal=500, Normal=400,
     LowerThanNormal=300, Low=200, VeryLow=100, Last=0`。
     `Low` 是「靠后」而不是「靠前」—— 写之前先确认，别凭印象。
  2. **本仓库的 `.ps1` 脚本必须存成「UTF-8 带 BOM」。** Windows PowerShell 5.1 读无 BOM 的
     `.ps1` 会用系统 ANSI 代码页解码，脚本里的中文注释会变成乱码，甚至让解析器报出
     `Unexpected token '}'` 这种指向完全不相关行号的错（`verify-patch-runtime.ps1`
     就是这么先踩了一次）。`.cs` 文件不受影响：Roslyn 对无 BOM 的源文件按 UTF-8 解码，
     本工程所有 `.cs` 一直都是无 BOM 的。
  3. **部署备份绝不能留在 `Mods\` 目录里。** RimWorld 与 RimCrow 的扫法都是
     「`Mods\` 下每个子目录，只要有 `About\About.xml` 就算一个模组」。
     `工具\deploy.ps1` 的第一版把旧版本备份成
     `Mods\GNH-本地修复补丁.backup-<时间戳>\` —— 于是凭空多出一个**同 packageId 的
     第二个副本**，RimCrow 的「处理重复模组」界面立刻报冲突（一份 1.3.15 已启用、
     一份 1.3.14 未启用），还得手工去清。现已改为备份到工程目录下的 `备份\`，
     并加进 `.gitignore`。

---

## 关于本仓库

**许可**：[MIT](LICENSE)

**编译需自备 `引用\`**：本工程的 `<Reference>` 指向 `引用\` 下的程序集 —— 那些是游戏本体与第三方模组的 DLL，
版权不属于本项目，因此不纳入仓库。编译前请自行准备：

| 需要的 DLL | 来源 |
| --- | --- |
| `Assembly-CSharp.dll`、`UnityEngine.dll`、`UnityEngine.CoreModule.dll`、`UnityEngine.IMGUIModule.dll`、`UnityEngine.TextRenderingModule.dll` | RimWorld 安装目录 `RimWorldWin64_Data\Managed\` |
| `0Harmony.dll` | [Harmony 模组](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) 的 `Assemblies\` |
| `RJW.dll` | RimJobWorld 模组 |
| `ElToro_BAddon.dll` | ElToros Bestiality Addon 模组 |

放齐后：

```powershell
dotnet build GNH.LocalFixes.csproj -c Release
```

产物 `bin\Release\` 就是可直接部署的模组结构（About + Assemblies + Patches），整体复制到 `RimWorld\Mods\` 即可。

## 诊断工具（只读，不占修复编号）

设置界面最上面那一组是**只读取证工具**，它们不修任何东西，**也不算进修复条数**：

| 工具 | 查什么 |
|---|---|
| RJW 高潮取证 | 高潮节奏异常时三处链路的输入/结果取样 |
| 详细错误勘探 | transpiler 撞车（列出目标方法上的全部补丁及顺序） |
| 世界生成期死亡取证 | 派系领袖反复生成失败时的种族、Hediff 与死亡判据 |
| 定位「Parsed X as int」 | 哪个 XML 把小数值写进了整数字段 |
| 贴图图集断点探针 | 1.7 多图集贴图读取断在哪一环（资源就绪后只读检查一次） |
| 衣物层探针 | 明明无共同层却被判不能一起穿时，记录两件衣物的运行时层/干扰组 |

外加一个 **「全部诊断一起开」** 的总控：勾选它一键开启本组全部六个探针，取消它一键全部关闭；手动逐项全部打开时总控自动勾上，任意一项关闭时总控自动取消。

**这七个界面条目全部默认关闭**（包括衣物层探针）—— 没有排查需求时不该让日志多出任何一行。
