// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【76】贴图断链的根治：清 Waylith 的目录解析缓存
    // ==========================================================================
    //
    // 【问题】
    //
    //   1.7（Waylith 引擎）上，有一批「一目录多贴图」的图形会变成洋红方块：
    //   污渍（Things/Filth/Spatter 44 次、PoolSoft 24 次…）、雕塑（Sculpture*）、
    //   废墟（AncientSpacerCrate 等）、光效（Things/Special/Fire、Darklight）。
    //
    //   实测 181 条 `Collection cannot init: No textures found at path ...`，48 个不同路径。
    //
    // 【根因（反编译 Waylith.dll 逐行走出来的，不是猜）】
    //
    //   `ContentFinder<Texture2D>.GetAllInFolder(path)`
    //     └─ `Resources.LoadAll<Texture2D>("Textures/" + path)`
    //           └─ `Waylith.Resources.EnumerateResourcePathsUnder(root, path, extensions)`
    //                 ├─ text  = ResourceFiles.NormalizePath(path)          // "\" → "/"
    //                 ├─ text2 = Path.Combine(root, text)                   // ★ 混合斜杠
    //                 ├─ text3 = ResourceFiles.TryResolveCaseInsensitive(text2, expectFile: false)
    //                 │            └─ ResolvedDirectories.GetOrAdd(text2, ResolveCaseInsensitive)
    //                 │                 ★ GetOrAdd **会把 null 也缓存**
    //                 ├─ if (text3 != null) { 正常枚举; yield break; }
    //                 └─ 回退：在父目录里**非递归找文件**，文件名 == Path.GetFileName(text)
    //                          ★ 但 `Ash` 是**目录**不是文件 → 回退必然失败
    //
    //   而 `ResolvedDirectories` 只在 `AddVirtualFiles()` 里被 `Clear()`，
    //   **`AddVirtualFiles` 只在 ContentPack.Mount / MountLoadFolder 时调用 —— 加载结束后再也不调。**
    //
    //   所以：**只要在某个时刻（某条路径解析失败过一次），它的 `null` 就永久留在字典里**，
    //   之后 `GetAllInFolder` 对那条路径永远返回 0。
    //
    // 【为什么两个「图集兜底」项（【图集兜底】/【墙与门】）只救回一部分】
    //
    //   【图集兜底】`GraphicCollectionEmptyFolderFallback` 的实测统计是「成功 169 / 跳过（枚举为空）0」——
    //   它的枚举从来没失败过（因为它直接喂路径给 `ResourceFiles.EnumerateFiles`，绕过了解析缓存）。
    //   但那 181 条 `Collection cannot init` 里，169 条被它兜住了，**剩 12 条没兜住**：
    //   它们走的是 `Graphic_Random.GetColoredVersion` → `GraphicDatabase.Get<Graphic_Random>`
    //   → **新建实例 → `Init` 又失败**（实测 19:22:00 那条 SteleLarge 的堆栈就是这条）。
    //
    //   **兜底是「治标」：能绕过坏掉的那条链，但每一个新建立的图形都要再兜一次，**
    //   **而且兜底代码自己要拿对路径 —— 链条本身坏着，就总有绕不过去的角落。**
    //
    // 【本项的修法：把链条修好，而不是继续绕】
    //
    //   Waylith 提供了 **`ResourceFiles.ForgetListings()`（public）**：
    //
    //       public static void ForgetListings()
    //       {
    //           Listings.Clear();
    //           ResolvedDirectories.Clear();     // ★ 把那些 null 全清掉
    //       }
    //
    //   **`find_callers` 在 Waylith.dll 内部搜到 0 个调用者 —— 它是留给外部（模组）用的 API。**
    //
    //   四步：
    //     ① 调 `ForgetListings()` —— 清掉目录解析缓存里的 null
    //     ② 把「Def 上已固化的坏图形」的 `cachedGraphic` 置 null
    //        （`GraphicData.cachedGraphic` 是 private 字段；`get_Graphic()` 会在它为 null 时重新 `Init()`）
    //     ③ 把「地图上已存在的实例」的图形缓存也清掉
    //        （`Thing.graphicInt` / `styleGraphicInt` 是 private 字段。**这一步 2026-12-03 补**：
    //         反编译 `Verse.Thing.get_DefaultGraphic()` 可见，实例第一次读 `Graphic` 时就把
    //         `def.graphicData.GraphicColoredFor(this)` 的结果存进了自己的 `graphicInt`，
    //         所以**只清 Def 上的缓存，已经生成在地图上的污渍/雕塑依然是洋红**。
    //         用 `Notify_ColorChanged()` 清——反编译确认它同时做 `graphicInt = null`、
    //         `styleGraphicInt = null`、以及 `MapMeshDirty(Position, MapThings)`，
    //         也就是说它连「重画」都替我们标好了。）
    //     ④ `GraphicDatabase.Clear()` —— 清 `allGraphics`，让 `Get` 重新建
    //
    //   **⚠ 不动 `FileBackedResourceCache`** —— 交接文档已用反转实验证明「清它会大面积回退贴图」。
    //
    // 【时机（2026-12-03 重做，原因是外审的 3 条意见经反编译全部成立）】
    //
    //   原方案挂在 `Map.FinalizeInit` 的 Postfix，有三个问题：
    //     ⓐ **顺序错**：`FinalizeInit` 自己就把 `mapDrawer.RegenerateEverythingNow()`
    //        排进了 `LongEventHandler.ExecuteWhenFinished` 队列，而 Postfix 在它之后执行。
    //        于是「先重画、后清缓存」——重画用的还是坏图形，等于白做。
    //     ⓑ **线程错**：`FinalizeInit` 跑在长事件的工作线程上
    //        （证据：它内部要清 `ToExecuteWhenFinished` 队列才能碰 Unity API），
    //        在里面清普通 `Dictionary`（`GraphicDatabase.allGraphics`）、重建 Material，
    //        都可能与主线程冲突。
    //     ⓒ **这个判断是错的**：原以为「`GameComponent` 靠反射注册拿不到」，
    //        反编译 `Verse.Game.FillComponents()` 可见它遍历
    //        `typeof(GameComponent).AllSubclassesNonAbstract()` 并 `Activator.CreateInstance` ——
    //        **我们那个 `GameComponent_SecondHeal` 会被游戏无条件创建**，
    //        结果就是「玩家关掉开关，它照样在 60 tick 后执行清理」。
    //
    //   **现在的时机**：`Map.FinalizeInit` 的 Postfix 只做一个标记（`MarkPending`），
    //   真正干活放在 `MapDrawer.RegenerateEverythingNow` 的 **Prefix**：
    //     · 它在主线程（由 `ExecuteWhenFinished` 直接调用）→ 线程问题消失；
    //     · 它在重画**之前** → 重画用的是新图形 → 顺序问题消失；
    //     · Prefix 满足「开关关掉就什么都不做」→ 开关问题消失；
    //     · `GameComponent_SecondHeal` 整个删掉 → 不再有「关不掉的组件」。
    //
    // 【自证：探针】
    //
    //   光看「置空了 N 个」不能证明链路修好了（外审第 1 条：如果 null 是「必然解析失败」，
    //   清掉缓存再解析还是 null，整个补丁就是空转）。所以 `Heal` 前后各量一次
    //   `ContentFinder<Texture2D>.GetAllInFolder(路径)` 的返回条数，直接打在日志里：
    //     · 清前 0 → 清后 >0：链路真的修好了；
    //     · 清前 0 → 清后 0：清理无效，说明 null 不是缓存问题（要看 nextStep）；
    //     · 清前 >0           ：这条路径本来就没坏，探针无效，换一条。
    //
    // 【与【图集兜底】【墙与门】的关系】
    //
    //   **不冲突，是叠加**：
    //     - 本项【76】先把链条修好（根治）
    //     - 【图集兜底】【墙与门】继续留着（万一还有漏网的，它们仍然能兜）
    //   **关掉本项【76】就回到「只靠兜底」的旧状态。**
    internal static class TextureChainHealFix
    {
        private const string LogTag = "[GNH LocalFixes] 【断链修复】";

        /// <summary>本开关在 <see cref="FixToggles"/> 里的 id。</summary>
        internal const string ToggleId = "textureChainHeal";

        /// <summary>用于自证的探针路径 —— 实测失败次数最多的三条（44 / 24 / 4 次）。</summary>
        private static readonly string[] ProbePaths =
        {
            "Things/Filth/Spatter",
            "Things/Filth/PoolSoft",
            "Things/Building/Art/SculptureSmall",
        };

        // ------------------------------------------------------------------
        // 状态机（2026-12-04 从「两个 bool」改成「一个 int 三态」）
        // ------------------------------------------------------------------
        //
        // 【为什么必须改】旧写法是两个普通 static bool：
        //     private static bool _pending;   // MarkPending 在【工作线程】写
        //     private static bool _done;      // HealBeforeRegenerate 在【主线程】读写
        // MarkPending() 里是 `_pending = true; _done = false;` 这样**顺序写两个变量**，
        // 而两个线程之间没有任何同步/内存栅栏 —— 主线程完全可能读到「新的 _pending」
        // 但「旧的 _done=true」，于是第一行 `if (_done) return;` 直接返回，
        // **错过本张地图唯一的一次重画时机**（RegenerateEverythingNow 在一次进图里
        // 未必只调一次，但即使调多次，「该干活而没干」仍然是错的）。
        //
        // 【改法】合并成**一个** volatile 三态变量。单一变量不存在「两个变量看到不同时刻的值」
        // 这种撕裂；volatile 保证写入立即可见且不被编译器/CPU 重排到相邻语句之后。
        // 没有用 Interlocked.CAS：本场景的并发只有「工作线程写一次 → 主线程读若干次」，
        // 不存在两个线程同时改的窗口，CAS 带来的复杂度不值得。
        //
        // 【状态含义】
        //   Idle    —— 本次地图初始化还没跑完（等同于旧 `_pending == false && _done == false`）
        //   Pending —— 地图初始化完毕，等下一次重画前干活（旧 `_pending == true`）
        //   Done    —— 本张地图已经处理过（旧 `_done == true`）
        private const int State_Idle = 0;
        private const int State_Pending = 1;
        private const int State_Done = 2;

        /// <summary>
        /// 本张地图的清理状态，取值见 <see cref="State_Idle"/> / <see cref="State_Pending"/> / <see cref="State_Done"/>。
        /// <para>**跨线程访问**：`MarkPending()` 在 `Map.FinalizeInit` 的工作线程写，
        /// `HealBeforeRegenerate()` 在主线程读 —— 所以必须 volatile。</para>
        /// </summary>
        private static volatile int _state = State_Idle;

        /// <summary>
        /// 本张地图已经尝试过几次清理。
        /// <para>用途是**给失败封顶**：`Heal` 失败时保留 `Pending` 让它下次重画再试，
        /// 但 `RegenerateEverythingNow` 会被玩家改显示设置、切地图等操作反复调用，
        /// 不封顶就会变成「每次重画都重跑一遍全图遍历 + 每次都刷一条 Warning」。
        /// 到顶后判 `Done` 并打一条说明，保证日志里能看出「放弃了」而不是「安静地没做」。</para>
        /// </summary>
        private static volatile int _attempts;

        /// <summary>本张地图内最多尝试清理几次（含第一次）。取 3 是「够容错、又不刷屏」的折中。</summary>
        private const int MaxAttempts = 3;

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 由开关 `textureChainHeal`（【76】）控制的安装入口，由 `LocalFixesMod` 在补丁安装阶段调用。
        /// <para>这里故意什么都不做：真正的动作挂在 `Map.FinalizeInit`（只做标记）与
        /// `MapDrawer.RegenerateEverythingNow`（真正清理）两个 Postfix/Prefix 上。
        /// 保留这个方法是为了让开关表能按统一约定记录「本项已安装」，日志里也好对账。</para>
        /// </summary>
        internal static void Install()
        {
            // 见上一个会话留下的约定：Install 留空，动作在 Harmony 补丁里。
        }

        /// <summary>
        /// `Map.FinalizeInit` 的 Postfix 调用：只做标记，说明「地图已经生成完毕」。
        /// <para>为什么不在这里直接干活：`FinalizeInit` 跑在长事件的工作线程上，
        /// 而且它自己排了一个「重画」任务在队列里。在这里干活 = 线程不安全 + 顺序反了。</para>
        /// <para>**同时重置 `_done`**（2026-12-03 补，起因是独立复核指出的读档场景）：
        /// `_done` 原本是整个进程只生效一次，于是「开第二张地图 / 读另一个存档」时
        /// 不会再清理 —— 而每张新地图都可能带着自己的一批坏图形。改成「每张地图各清一次」，
        /// 代价是每次进地图多一趟万级遍历（几十毫秒，一次性），换来的是行为一致。</para>
        /// </summary>
        internal static void MarkPending()
        {
            // 顺序是「先重置计数、再置 Pending」：反过来的话，主线程可能在
            // `_state` 已经是 Pending 的瞬间读到上一次地图残留的 `_attempts` 达到上限，
            // 于是直接判 Done 而不再重试。
            _attempts = 0;
            _state = State_Pending;

            // ⚠ 2026-12-04 加两道「日志消音」，起因是独立代码复核指出
            // 「MarkPending 无论开关是否关闭都会每次 FinalizeInit 打一条」：
            //
            // ① 不是 Waylith 引擎（1.6 及以下）→ **不排队、不打日志**。
            //    本项在那边 100% 用不上（`Heal` 里也会判同一个条件后直接返回），
            //    每进一张地图多一条 Message 纯属噪音，而且会让人误以为「它在旧版上也想干活」。
            // ② 开关关着 → **状态照置，但不打日志**。
            //    状态必须照置：玩家中途把开关打开时，下一次重画就能补上（
            //    `HealBeforeRegenerate` 里「开关关着不改状态」是同一个设计意图）。
            //    但玩家已经明确关掉了这一项，日志里不该还留一行「已排队」。
            if (StartupTypeCache.FindType("Waylith.Utils.ResourceFiles") == null)
            {
                return;
            }
            if (!IsToggleOn())
            {
                return;
            }

            // ⚠ 2026-12-04 加：**运行时自证**。
            //
            // 起因（R30 追查发现的真问题）：这个方法是 `Map.FinalizeInit` 的 Postfix，
            // 原先一行日志都不打。于是「它到底有没有被调用」在日志里完全看不出来 ——
            // 实测 2026-12-04 12:34 那次进地图，`Map.FinalizeInit` 装了（installed 日志有），
            // 但 `【断链修复】` 一条都没有（Heal 一旦跑就会无条件打「第 N 次清理」）。
            // 两种可能分不清：① 这个 Postfix 没被调用；② 被调用了但 Heal 的守卫拦住了。
            //
            // 加这一条之后，三种状态都能一眼分开：
            //   · 有「已排队」但没有「第 N 次清理」 → 是 Heal 的守卫拦住了（_state / 开关 / 时机）
            //   · 连「已排队」都没有                   → 是 Postfix 没挂上 / Map.FinalizeInit 没跑
            //   · 两条都有                             → 正常生效
            //
            // 用 Message 不用 Warning：这是设计内的正常路径，不该出现在「红字」里。
            Log.Message(LogTag + "已排队：下一次地图重画前会清理一次目录解析缓存"
                + "（等 MapDrawer.RegenerateEverythingNow 的 Prefix 触发）。");
        }

        /// <summary>
        /// `MapDrawer.RegenerateEverythingNow` 的 Prefix 调用：在**重画之前**把链路修好。
        /// <para>这是唯一真正执行清理的入口。三个守卫：开关关着不做、还没进过地图不做、
        /// 本局已经做过不再做。</para>
        /// </summary>
        internal static void HealBeforeRegenerate()
        {
            // 守卫顺序按「从便宜到贵」排（2026-12-03 调整）：
            // `MapDrawer.RegenerateEverythingNow` 会被玩家改地图显示设置、切地图等操作反复调用，
            // 这条 Prefix 是**热路径**（每次重画都跑）。所以第一行必须是「一次 int 读」，
            // 而不是「读设置字典」—— 本张地图处理完之后，后续调用只花一次字段读取。
            //
            // 一个 `!= State_Pending` 同时覆盖两种「不该干活」：
            //   State_Idle（还没进过地图，例如加载期/读档恢复期被调用）
            //   State_Done（本张地图已经处理过）
            int state = _state;
            if (state != State_Pending)
            {
                return;
            }
            if (!IsToggleOn())
            {
                // 开关关着：**刻意不改状态**。玩家中途把开关打开后，下一次重画就能补上，
                // 不会因为「关着的时候正好错过了重画」而永久失效。
                return;
            }

            // 失败封顶：Heal 失败会保留 Pending 等下次重试，但不能无限重试 ——
            // RegenerateEverythingNow 一次进图可能被调几十次，不封顶就是几十趟全图遍历。
            if (_attempts >= MaxAttempts)
            {
                _state = State_Done;
                Log.Warning(LogTag + "本次地图已连续失败 " + MaxAttempts
                    + " 次，停止重试（不影响游戏，只是本项在地图上没生效）。"
                    + "如果反复出现，请把这条日志连同上下文反馈给作者。");
                return;
            }
            _attempts++;

            // ⚠ 2026-12-04 订正（独立代码复核发现的真缺陷）：
            // 旧写法是**先**无条件写 `_done = true; _pending = false;` **再**调 `Heal(...)`。
            // 于是 Heal 一旦在中途抛异常并被它自己的 catch 吞掉，状态已经消费掉了 ——
            // 本张地图永久不再重试，而日志里只有一条「清理失败」，看不出「再也不会试」。
            // 现在改成「Heal 报告已了结才提交 Done」，失败保留 Pending 走上面的重试封顶。
            bool settled = Heal("进地图后首次重画（MapDrawer.RegenerateEverythingNow 之前）");
            if (settled)
            {
                _state = State_Done;
            }
        }

        /// <summary>
        /// 执行一次「修链条」：清解析缓存 → 清 Def 上的坏图形 → 清地图实例上的坏图形 → 清 GraphicDatabase。
        /// <para><b>返回值</b>：<c>true</c> = 这件事**已经了结**（成功，或「本引擎用不上、永久不适用」），
        /// 调用方应把状态判成 Done；<c>false</c> = **暂时失败、值得重试**，调用方保留 Pending。</para>
        /// <para>⚠ 2026-12-04 订正：这里原先的注释写「每一步都单独 try/catch：任何一步失败都不影响其它步」，
        /// 但实现是**整段一个 try** —— 任一步抛异常，后面的 ③④⑤ 全部被跳过。注释与实现相反
        /// 比单纯的缺陷更危险（读代码的人会据此得出错误结论），所以这一版把注释改成实情，
        /// 并把「可重试的失败」显式表达成返回值，而不是靠调用方去猜。</para>
        /// <para>至于「某一步因为引擎没提供这个 API 而失败」—— 那不算异常，是**设计内的自动让路**，
        /// 由各 <c>Try*</c> 方法自己返回 false 表达，不会抛到这里来。</para>
        /// </summary>
        /// <returns>已了结返回 true；可重试的失败返回 false。</returns>
        private static bool Heal(string reason)
        {
            try
            {
                // ⓪ 先确认引擎：**不是 Waylith 就整项让路**
                //
                // 为什么把这一步提到最前（2026-12-03 自查发现的缺陷）：
                // 原写法里 TryForgetListings() 失败（1.6 没有这个 API）之后，
                // 仍然会继续走 ②③④ —— 而 ④ 是 GraphicDatabase.Clear()，
                // 它会让**所有**图形对象重建。在 1.6 上洋红方块本来就不存在，
                // 这一遍纯属白花性能。所以「引擎不对」必须整体跳过，不是只跳过第①步。
                //
                // 返回 true 而不是 false：这是「永久不适用」，不是「暂时失败」——
                // 判成可重试的话，1.6 上每次重画都会再走一遍这个方法、再打一遍这条日志。
                if (StartupTypeCache.FindType("Waylith.Utils.ResourceFiles") == null)
                {
                    Log.Message(LogTag + "跳过（" + reason + "）：找不到 Waylith.Utils.ResourceFiles —— "
                        + "本项只适用于 Waylith 引擎（1.7+），当前引擎用不上，属于设计内的自动让路。"
                        + "不做任何清理动作，零开销。");
                    return true;
                }

                // ① 探针：清之前先量一次（这是「清缓存到底有没有用」的唯一硬判据）
                int[] before = CountProbes();

                // ② 清 Waylith 的目录解析缓存（public API，不需要反射取值）
                bool forgot = TryForgetListings();

                // ③ 把「Def 上已固化的坏图形」的 cachedGraphic 置 null
                int badDefs = ClearBadCachedGraphics();

                // ④ 把「地图上已存在的实例」的图形缓存也清掉（2026-12-03 新增，见文件头 ③）
                int badThings = ClearBadThingGraphics();

                // ⑤ 清 GraphicDatabase 的 allGraphics
                bool cleared = TryClearGraphicDatabase();

                // ⑥ 探针：清之后再量一次
                int[] after = CountProbes();

                Log.Message(LogTag + "第 " + (_healCount + 1) + " 次清理（" + reason + "）："
                    + "ForgetListings=" + (forgot ? "✅" : "❌ 方法在但调用失败")
                    + " / 置空 Def 上的坏图形=" + badDefs
                    + " / 置空地图实例上的坏图形=" + badThings
                    + " / GraphicDatabase.Clear=" + (cleared ? "✅" : "❌")
                    + "。" + DescribeProbes(before, after));
                _healCount++;

                if (!forgot)
                {
                    // 这一步失败**不重试**：`TryForgetListings` 内部已经把异常降级成 false，
                    // 说明是「类型/方法不存在」或「反射调用抛了」，两种情况重试一次也不会变好。
                    // 其余四步已经跑完，本项的主体作用（清 Def / Thing / GraphicDatabase）已经生效。
                    Log.Warning(LogTag + "ForgetListings 调用失败（类型在、方法在，但反射调用抛异常）—— "
                        + "可能是 Waylith 内部状态异常。本项这一步没生效，其余步骤已完成。");
                }
                return true;
            }
            catch (Exception ex)
            {
                // 走到这里说明是**意料之外**的异常（上面每一步都该自己兜住）。
                // 返回 false：保留 Pending，让下一次重画再试一次（有 MaxAttempts 封顶）。
                Log.Warning(LogTag + "清理失败（不影响游戏，本项没生效，会在下次重画时重试）："
                    + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>清了几次 —— 只用于日志里的序号。</summary>
        private static int _healCount;

        // ------------------------------------------------------------------
        // ① Waylith.Utils.ResourceFiles.ForgetListings()
        // ------------------------------------------------------------------

        /// <summary>
        /// 调 Waylith 的 `ResourceFiles.ForgetListings()`，清掉目录解析缓存里的 null 条目。
        /// <para>成功返回 true；**失败返回 false 而不是抛异常** —— 调用方拿 false 只用来决定日志里
        /// 显示 ✅ 还是 ❌，不能因为「引擎没提供这个 API」就把整项修复变成一次崩溃。
        /// 三种失败情形：① 类型 `Waylith.Utils.ResourceFiles` 找不到（不是 Waylith 引擎，比如 1.6）；
        /// ② 类型在但方法名变了（引擎升级改了名）；③ 反射调用本身抛异常。
        /// 三种都属于「本项该自动让路」的范畴。</para>
        /// </summary>
        private static bool TryForgetListings()
        {
            // ⚠ 2026-12-04 订正（独立代码复核发现的真缺陷）：
            //
            // 旧写法的注释声称「失败返回 false 而不是抛异常」，但**实现里没有任何 try/catch** ——
            // `AccessTools.Method(t, "ForgetListings")` 在存在同名重载时会抛
            // `AmbiguousMatchException`，`m.Invoke` 会抛 `TargetInvocationException`。
            // 这两个异常会一路冒到 `Heal` 的总 catch：结果不只是「这一步没生效」，
            // 而是**后面的 ③④⑤ 步全部被跳过**，并且因为调用方当时已经先写了 `_done`，
            // 本张地图**永久不再重试**。注释与实现相反，是最难查的一类缺陷。
            //
            // 两处改动：
            //   ① 整段包 try/catch，异常一律降级成 false（这才是文档承诺的行为）；
            //   ② `AccessTools.Method` 显式传 `Type.EmptyTypes` 精确匹配**无参**重载，
            //      从源头上避开 `AmbiguousMatchException`（工作区守则里记过这条坑）。
            try
            {
                Type t = StartupTypeCache.FindType("Waylith.Utils.ResourceFiles");
                if (t == null)
                {
                    return false;
                }
                MethodInfo m = AccessTools.Method(t, "ForgetListings", Type.EmptyTypes, null);
                if (m == null)
                {
                    return false;
                }
                m.Invoke(null, null);
                return true;
            }
            catch (Exception)
            {
                // 反射调用失败属于「本项该自动让路」的范畴，不是游戏的错，不该刷红字。
                return false;
            }
        }

        // ------------------------------------------------------------------
        // ② 把 Def 上「已固化的坏图形」置 null
        // ------------------------------------------------------------------

        /// <summary>
        /// 遍历 `DefDatabase&lt;ThingDef&gt;.AllDefs`，对每个 `graphicData`：
        /// 若其 `cachedGraphic` 是「坏的 Graphic_Collection」（subGraphics 为 null / 空 / 全是 BadGraphic），
        /// 就把 `cachedGraphic` 置 null —— 下次访问 `graphicData.Graphic` 会自动重新 `Init()`。
        ///
        /// <para>**只置空坏的，好的一个都不动** —— 这是「不破坏原有功能」的底线。</para>
        /// </summary>
        private static int ClearBadCachedGraphics()
        {
            FieldInfo cachedField = AccessTools.Field(typeof(GraphicData), "cachedGraphic");
            FieldInfo subField = AccessTools.Field(typeof(Graphic_Collection), "subGraphics");
            if (cachedField == null || subField == null)
            {
                Log.Warning(LogTag + "找不到 GraphicData.cachedGraphic 或 Graphic_Collection.subGraphics —— 跳过第②步");
                return 0;
            }

            int n = 0;
            List<ThingDef> all = DefDatabase<ThingDef>.AllDefsListForReading;
            if (all == null)
            {
                return 0;
            }
            for (int i = 0; i < all.Count; i++)
            {
                ThingDef def = all[i];
                if (def == null)
                {
                    continue;
                }
                GraphicData gd = def.graphicData;
                if (gd == null)
                {
                    continue;
                }
                Graphic g = null;
                try
                {
                    g = cachedField.GetValue(gd) as Graphic;
                }
                catch (Exception)
                {
                    continue;
                }
                Graphic_Collection gc = g as Graphic_Collection;
                if (gc == null)
                {
                    continue;   // 不是多图集，不管
                }
                if (!IsBadCollection(gc, subField))
                {
                    continue;   // 好的，绝不动
                }
                try
                {
                    cachedField.SetValue(gd, null);
                    n++;
                }
                catch (Exception)
                {
                    // 单个失败不影响其它
                }
            }
            return n;
        }

        // ------------------------------------------------------------------
        // ③ 把地图上「已存在的实例」的图形缓存清掉（2026-12-03 新增）
        // ------------------------------------------------------------------

        /// <summary>
        /// 遍历每张地图上的所有 `Thing`，把「图形是坏 Graphic_Collection」的实例调一次
        /// `Notify_ColorChanged()`。
        ///
        /// <para>**为什么必须做这一步**：反编译 `Verse.Thing.get_DefaultGraphic()` 可见，
        /// 实例第一次读 `Graphic` 时就把 `def.graphicData.GraphicColoredFor(this)` 的结果
        /// 存进了自己的 `graphicInt`。所以只清 Def 上的缓存，**已经生成在地图上的污渍、雕塑、
        /// 废墟依然是洋红**，要等它被销毁重建才好转。</para>
        ///
        /// <para>**为什么用 `Notify_ColorChanged()`**：反编译确认它一次做三件事 ——
        /// `graphicInt = null`、`styleGraphicInt = null`、
        /// `Map.mapDrawer.MapMeshDirty(Position, MapMeshFlagDefOf.Things)`。
        /// 也就是说它连「这块地图网格要重画」都替我们标好了，不用自己去碰 MapMesh。</para>
        ///
        /// <para>**性能**：一次性遍历，1181 模组的主环境实测地图上 Thing 数量在万级，
        /// 单次遍历是毫秒级；而且本项一局只跑一次。</para>
        /// </summary>
        private static int ClearBadThingGraphics()
        {
            FieldInfo subField = AccessTools.Field(typeof(Graphic_Collection), "subGraphics");
            if (subField == null)
            {
                return 0;
            }
            List<Map> maps = Find.Maps;
            if (maps == null)
            {
                return 0;
            }
            int n = 0;
            for (int mi = 0; mi < maps.Count; mi++)
            {
                Map map = maps[mi];
                if (map == null || map.listerThings == null)
                {
                    continue;
                }
                List<Thing> things = map.listerThings.AllThings;
                if (things == null)
                {
                    continue;
                }
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed)
                    {
                        continue;
                    }
                    Graphic g;
                    try
                    {
                        g = t.Graphic;
                    }
                    catch (Exception)
                    {
                        continue;   // 这个 Thing 自己读图形就失败，跳过（别人会兜）
                    }
                    Graphic_Collection gc = g as Graphic_Collection;
                    if (gc == null)
                    {
                        continue;   // 单图 / 其它类型，不管
                    }
                    if (!IsBadCollection(gc, subField))
                    {
                        continue;   // 好的，绝不动（清它反而会让它重新建一次，白花性能）
                    }
                    try
                    {
                        t.Notify_ColorChanged();
                        n++;
                    }
                    catch (Exception)
                    {
                        // 单个失败不影响其它
                    }
                }
            }
            return n;
        }

        /// <summary>判据：subGraphics 为 null / 空 / 全是 BadGraphic。</summary>
        private static bool IsBadCollection(Graphic_Collection gc, FieldInfo subField)
        {
            try
            {
                Graphic[] subs = subField.GetValue(gc) as Graphic[];
                if (subs == null || subs.Length == 0)
                {
                    return true;
                }
                for (int i = 0; i < subs.Length; i++)
                {
                    if (subs[i] != null && subs[i] != BaseContent.BadGraphic)
                    {
                        return false;   // 至少有一张好的 → 不算坏
                    }
                }
                return true;
            }
            catch (Exception)
            {
                return false;   // 读不到就当好的，不冒险
            }
        }

        // ------------------------------------------------------------------
        // ④ GraphicDatabase.Clear()
        // ------------------------------------------------------------------

        /// <summary>
        /// 调 `GraphicDatabase.Clear()` 清掉 `allGraphics`，让后续 `Get` 重新建图形对象。
        /// <para>成功返回 true；**失败返回 false** —— 拿不到方法或反射调用抛异常都不影响游戏，
        /// 只是「已经固化的坏图形」要等下一次自然重建才会好转。这一步是第②③步的补充：
        /// 那两步只处理 `graphicData.cachedGraphic` 与 `Thing.graphicInt` 两条引用，
        /// `GraphicDatabase` 里另有一份自己的缓存。</para>
        /// </summary>
        private static bool TryClearGraphicDatabase()
        {
            try
            {
                // 显式传 Type.EmptyTypes：只要「无参」那个重载，避免同名重载抛
                // AmbiguousMatchException（本文件另一处 `TryForgetListings` 是同一条纪律）。
                MethodInfo m = AccessTools.Method(typeof(GraphicDatabase), "Clear", Type.EmptyTypes, null);
                if (m == null)
                {
                    return false;
                }
                m.Invoke(null, null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 自证探针
        // ------------------------------------------------------------------

        /// <summary>
        /// 量一次三条探针路径各能取到几张贴图。**返回 -1 表示这条路径查询时抛了异常**。
        /// <para>这是「清缓存有没有真的修好链路」的唯一直接证据 —— 不看它，
        /// 只知道「置空了 N 个坏图形」，不知道清完之后能不能取到图。</para>
        /// </summary>
        private static int[] CountProbes()
        {
            int[] r = new int[ProbePaths.Length];
            for (int i = 0; i < ProbePaths.Length; i++)
            {
                try
                {
                    // ⚠ 2026-12-04 订正：原写法是 `got == null ? -1 : got.Count`，
                    // 但 `Enumerable.ToList()` **永不返回 null**（拿不到就抛异常，已由下面的 catch 变成 -1），
                    // 所以那个 null 分支是死代码 —— 会让判据看起来比实际复杂。
                    List<Texture2D> got = ContentFinder<Texture2D>.GetAllInFolder(ProbePaths[i]).ToList();
                    r[i] = got.Count;
                }
                catch (Exception)
                {
                    r[i] = -1;
                }
            }
            return r;
        }

        /// <summary>
        /// 把前后两次探针结果拼成一句人话，直接写进日志。
        /// <para>每条都会标出「0 → 6（修好）」「0 → 0（没修好）」「6 → 6（本来就没坏）」，
        /// 让看日志的人不用自己算。</para>
        /// </summary>
        private static string DescribeProbes(int[] before, int[] after)
        {
            if (before == null || after == null || before.Length != after.Length)
            {
                return "";
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder(" ｜ 探针（清前→清后）：");
            for (int i = 0; i < before.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append("；");
                }
                int b = before[i], a = after[i];
                string verdict;
                if (b == 0 && a > 0)
                {
                    verdict = "✅ 修好";
                }
                else if (b == 0 && a == 0)
                {
                    verdict = "❌ 仍取不到（说明这条路径不是缓存问题）";
                }
                else if (b > 0 && a > 0)
                {
                    verdict = "— 本来就没坏";
                }
                else
                {
                    verdict = "⚠ 取数异常";
                }
                sb.Append(ProbePaths[i]).Append(' ').Append(b).Append("→").Append(a)
                  .Append('（').Append(verdict).Append('）');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 读本项开关。**Settings 为 null 时按「开」处理** —— 与 `GNHLocalFixesSettings.IsOn`
        /// 的默认口径一致（查不到就按开启）；但读开关本身抛异常时按「关」处理，
        /// 宁可本项不生效，也不要在异常状态下乱清缓存。
        /// </summary>
        private static bool IsToggleOn()
        {
            try
            {
                GNHLocalFixesSettings st = LocalFixesMod.Settings;
                return st == null || st.IsOn(ToggleId);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    // ==========================================================================
    // 【76】的入口之一：`Map.FinalizeInit` 之后只做标记
    // ==========================================================================
    //
    // 这里**不干活**，只把「地图已经生成完了」这件事记下来。
    // 真正干活在下面那个 `MapDrawer.RegenerateEverythingNow` 的 Prefix ——
    // 那里在主线程、而且在重画之前，顺序和线程都对。

    // ⚠ 2026-12-04 加固（独立代码复核提出，虽非当前缺陷但是真实隐患）：
    //
    // 旧写法是 `[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]` —— 不带守卫。
    // 那种写法下，Harmony 在**安装期**自己去解析目标方法；解析不到就抛
    // `ArgumentException: Undefined target method for patch method ...`，
    // 而中央安装器 `LocalFixesMod.InstallPatchClass` 会把它记成一条
    // `SafeLogError("Patch class ... failed to install ...")` —— **那是 Error 级，会刷红字**。
    //
    // 实测确认（2026-12-04，反编译 1.6.9676.17735 的 Assembly-CSharp）：
    // `Verse.Map.FinalizeInit` 与 `Verse.MapDrawer.RegenerateEverythingNow` 在 1.6 里
    // **都存在、都是 public、都是无参**，所以当前版本不会触发。
    // 但只要将来某个版本改名/移除，或有人把这个 dll 放到比 1.6 更旧的运行时上，
    // 就会在**安装阶段**刷红字 —— 这与本模组「旧版安静跳过」的硬要求直接冲突。
    //
    // 修法：改成「无目标的 `[HarmonyPatch]` + 自己解析 `TargetMethod()` + `Prepare()` 判定」。
    // `Prepare()` 返回 false 时 Harmony 会整类跳过、**不抛异常**，
    // 于是安装器看到的是「0 个目标方法」，只留一条安装日志，没有红字。
    [HarmonyPatch]
    internal static class Patch_Map_FinalizeInit_HealTextureChain
    {
        /// <summary>
        /// 解析目标方法：`Verse.Map.FinalizeInit()`（无参）。
        /// <para>显式传 `Type.EmptyTypes` 是为了避开同名重载导致的
        /// `AmbiguousMatchException`（本文件另一处 `TryForgetListings` 是同一条纪律）。</para>
        /// <para>返回 null 是**合法信号**：表示这个方法在当前运行时里不存在，
        /// 由 <see cref="Prepare"/> 接手安静跳过。</para>
        /// </summary>
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(Map), nameof(Map.FinalizeInit), Type.EmptyTypes, null);
        }

        /// <summary>
        /// Harmony 在安装前调用：目标方法不存在就返回 false，整个类不安装。
        /// <para>**为什么不在这里打日志**：`Prepare` 在加载阶段跑，此时 `Log` 子系统刚起来、
        /// 而且这条对 1.6 及更旧版本来说是**设计内的正常路径**，打出来纯属噪音。
        /// 真正的「本项没生效」由重画入口那边的让路日志负责说明（一条，且带原因）。</para>
        /// </summary>
        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// `Map.FinalizeInit` 之后跑：只设一个「待清理」标记，不做任何实际动作。
        /// <para>它是 Postfix 且**无返回值**（void），所以不影响原方法 —— 即使这里抛异常，
        /// 地图生成也照常完成；整段包在 try/catch 里，异常只落一条 Warning。</para>
        /// <para>为什么不在这里清理：① `FinalizeInit` 跑在长事件的工作线程上；
        /// ② 它自己把重画任务排进了 `ExecuteWhenFinished` 队列，这里清理会让「重画用旧图形」。</para>
        /// </summary>
        private static void Postfix()
        {
            try
            {
                TextureChainHealFix.MarkPending();
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] 【断链修复】MarkPending 异常："
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    // ==========================================================================
    // 【76】的入口之二：重画之前把链路修好（真正干活的地方，2026-12-03 新增）
    // ==========================================================================

    /// <summary>
    /// 在 `MapDrawer.RegenerateEverythingNow` 之前执行清理。
    /// <para>挂这里的三条理由（都有反编译依据）：</para>
    /// <para>① **主线程**：`Map.FinalizeInit` 是通过 `LongEventHandler.ExecuteWhenFinished`
    /// 把重画排进队列的，队列由主线程执行 —— 所以本 Prefix 一定在主线程，
    /// 清普通 `Dictionary`、重建 Material 都安全。</para>
    /// <para>② **顺序对**：Prefix 在原方法之前，所以重画时拿到的是清理后重新解析的图。</para>
    /// <para>③ **能关掉**：Prefix 第一行就是开关判断，玩家关掉本项后它直接返回、什么都不做。</para>
    /// </summary>
    // 加固理由与上一个入口完全相同（详见那里的大段说明），此处只重复一句：
    // 不带守卫的特性写法在目标方法消失时会于**安装期**抛异常 → 中央安装器打 Error 红字。
    [HarmonyPatch]
    internal static class Patch_MapDrawer_RegenerateEverythingNow_HealTextureChain
    {
        /// <summary>
        /// 解析目标方法：`Verse.MapDrawer.RegenerateEverythingNow()`（无参）。
        /// <para>这是**真正干活的地方**：它由 `LongEventHandler.ExecuteWhenFinished` 在主线程执行，
        /// 所以本 Prefix 一定在主线程，且排在重画之前。目标不在时返回 null，由
        /// <see cref="Prepare"/> 让整个类不安装。</para>
        /// </summary>
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.RegenerateEverythingNow),
                Type.EmptyTypes, null);
        }

        /// <summary>目标方法不存在就不安装本类（旧版本安静跳过，不留红字）。</summary>
        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// 重画之前尝试清理一次。**返回 void（不返回 bool）** —— 所以永远不阻断原方法，
        /// 无论清理成功、失败还是抛异常，原版的 `RegenerateEverythingNow` 都照常执行。
        /// </summary>
        private static void Prefix()
        {
            try
            {
                TextureChainHealFix.HealBeforeRegenerate();
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] 【断链修复】重画前清理异常（不影响重画）："
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
