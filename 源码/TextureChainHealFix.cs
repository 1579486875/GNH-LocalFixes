// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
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
    //   所以：**只要在某个时刻（多半是加载早期 VirtualRoots 还没齐时）某条路径解析失败过一次，
    //   它的 `null` 就永久留在字典里**，之后 `GetAllInFolder` 对那条路径永远返回 0。
    //
    // 【为什么两个「图集兜底」项只救回一部分】
    //
    //   【图集兜底】`GraphicCollectionEmptyFolderFallback` 的实测统计是「成功 169 / 跳过（枚举为空）0」——
    //   它的枚举从来没失败过（因为它直接喂路径给 `ResourceFiles.EnumerateFiles`，绕过了解析缓存）。
    //   但那 181 条 `Collection cannot init` 里，169 条被它兜住了，**剩 12 条没兜住**：
    //   它们走的是 `Graphic_Random.GetColoredVersion` → `GraphicDatabase.Get<Graphic_Random>`
    //   → **新建实例 → `Init` 又失败**（实测 19:22:00 那条 SteleLarge 的堆栈就是这条）。
    //
    //   **兜底是「治标」：【墙与门】的「单张直取」能绕过坏掉的那条链，但每一个新建立的图形都要再兜一次，
    //   而且兜底代码自己要拿对路径 —— 链条本身坏着，就总有绕不过去的角落。**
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
    //   三步：
    //     ① 调 `ForgetListings()` —— 清掉目录解析缓存里的 null
    //     ② 把「已固化的坏图形」的 `cachedGraphic` 置 null —— 下次访问自动 `Init()` 重建
    //        （`GraphicData.cachedGraphic` 是 private 字段；`Init()` 是 private，但
    //          `get_Graphic()` 会在 `cachedGraphic == null` 时自动调 `Init()`）
    //     ③ `GraphicDatabase.Clear()` —— 清 `allGraphics`，让 `Get` 重新建
    //
    //   **⚠ 不动 `FileBackedResourceCache`** —— 交接文档已用反转实验证明「清它会大面积回退贴图」。
    //
    // 【为什么「清一次」就够】
    //
    //   清完之后，`TryResolveCaseInsensitive` 会重新解析 —— 此时 `VirtualRoots` 已经齐了
    //   （我们在 `Map.FinalizeInit` 之后才跑，那时加载早就结束了），所以解析会成功。
    //   之后这条路径再被查就是正常的缓存值，不会再变回 null。
    //
    // 【时机】
    //
    //   - `Map.FinalizeInit` 的 Postfix：进地图那一刻（181 条里 162 条就爆发在这附近）
    //   - 再延迟 60 tick 清第二次：覆盖「进地图后早期」的枚举（防第一次清完又被写进 null）
    //
    //   **只跑一次**（`_done` 守卫）—— 每张地图都清一次没必要，而且会拖慢。
    //
    // 【与两个兜底项的关系】
    //
    //   **不冲突，是叠加**：
    //     - 本项【76】先把链条修好（根治）
    //     - 【图集兜底】【墙与门】继续留着（万一还有漏网的，它们仍然能兜）
    //   **关掉本项【76】就回到「只靠兜底」的旧状态。**
    internal static class TextureChainHealFix
    {
        private const string LogTag = "[GNH LocalFixes] 【断链修复】";

        /// <summary>第二次清理是否已排期。</summary>
        private static bool _secondScheduled;

        /// <summary>清了几次、每次清掉多少个坏图形 —— 供日志用。</summary>
        private static int _healCount;
        private static int _badGraphicCount;

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 由开关 `textureChainHeal`（【76】）控制的安装入口，由 `LocalFixesMod` 在补丁安装阶段调用。
        /// <para>这里故意什么都不做：真正的动作挂在 `Map.FinalizeInit` 的 Postfix 上（见本文件末尾），
        /// 因为「清缓存」必须在资源全部就绪之后才有意义。保留这个方法是为了让开关表能按统一约定
        /// 记录「本项已安装」，日志里也好对账。</para>
        /// </summary>
        internal static void Install()
        {
            // 由 LocalFixesMod 在补丁安装阶段调用（见 InstallAllPatchClasses 的登记）
            // 这里不需要做别的 —— 真正的工作在 Patch 的 Postfix 里
        }

        /// <summary>
        /// 执行一次「修链条」：
        /// ① ForgetListings()（清 Waylith 的目录解析缓存）
        /// ② 反射把坏图形的 cachedGraphic 置 null
        /// ③ GraphicDatabase.Clear()
        /// </summary>
        internal static void Heal(string reason)
        {
            try
            {
                // ① 清 Waylith 的目录解析缓存（public API，不需要反射取值）
                bool forgot = TryForgetListings();

                // ② 把「已固化的坏图形」的 cachedGraphic 置 null
                int bad = ClearBadCachedGraphics();

                // ③ 清 GraphicDatabase 的 allGraphics
                bool cleared = TryClearGraphicDatabase();

                _healCount++;
                _badGraphicCount += bad;

                Log.Message(LogTag + "第 " + _healCount + " 次清理（" + reason + "）："
                    + "ForgetListings=" + (forgot ? "✅" : "❌ 找不到方法")
                    + " / 置空的坏图形=" + bad
                    + " / GraphicDatabase.Clear=" + (cleared ? "✅" : "❌")
                    + "。这条链是「GetAllInFolder → Resources.LoadAll → TryResolveCaseInsensitive」"
                    + "把 null 永久缓存导致的；清完之后解析会重新走一遍（此时 VirtualRoots 已齐，会成功）。"
                    + "★ 这是本补丁包第一次真正修「洋红方块」的根，而不是绕过去兜底。");
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "清理失败（不影响游戏，只是本项没生效）："
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // ① Waylith.Utils.ResourceFiles.ForgetListings()
        // ------------------------------------------------------------------

        /// <summary>
        /// 调 Waylith 的 `ResourceFiles.ForgetListings()`，清掉目录解析缓存里的 null 条目。
        /// <para>成功返回 true；**失败返回 false 而不是抛异常** —— 调用方拿 false 只用来决定日志里
        /// 显示 ✅ 还是 ❌，不能因为「引擎没提供这个 API」就把整项修复变成一次崩溃。
        /// 两种失败情形：① 类型 `Waylith.Utils.ResourceFiles` 找不到（不是 Waylith 引擎，比如 1.6）；
        /// ② 类型在但方法名变了（引擎升级改了名）。两种都属于「本项该自动让路」的范畴。</para>
        /// </summary>
        private static bool TryForgetListings()
        {
            Type t = AccessTools.TypeByName("Waylith.Utils.ResourceFiles");
            if (t == null)
            {
                return false;
            }
            MethodInfo m = AccessTools.Method(t, "ForgetListings");
            if (m == null)
            {
                return false;
            }
            m.Invoke(null, null);
            return true;
        }

        // ------------------------------------------------------------------
        // ② 把坏图形的 cachedGraphic 置 null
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
        // ③ GraphicDatabase.Clear()
        // ------------------------------------------------------------------

        /// <summary>
        /// 调 `GraphicDatabase.Clear()` 清掉 `allGraphics`，让后续 `Get` 重新建图形对象。
        /// <para>成功返回 true；**失败返回 false** —— 拿不到方法或反射调用抛异常都不影响游戏，
        /// 只是「已经固化的坏图形」要等下一次自然重建才会好转。这一步是第②步的补充：
        /// 第②步只处理 `graphicData.cachedGraphic` 这条引用，`GraphicDatabase` 里另有一份自己的缓存。</para>
        /// </summary>
        private static bool TryClearGraphicDatabase()
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(GraphicDatabase), "Clear");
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
        // 第二次清理的排期（延迟 60 tick）
        // ------------------------------------------------------------------

        /// <summary>在 `Map.FinalizeInit` 里调一次，排一个 60 tick 后的第二次清理。</summary>
        internal static void ScheduleSecondPass()
        {
            if (_secondScheduled)
            {
                return;
            }
            _secondScheduled = true;
            try
            {
                // 用 TickManager 的 delay 机制：挂一个一次性 ticker
                // （不引入新的 Harmony 补丁，避免多挂一层）
                GameComponent_SecondHeal.EnsureCreated();
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "排期第二次清理失败（不影响第一次的效果）：" + ex.Message);
            }
        }
    }

    // ==========================================================================
    // 【76】的 `Map.FinalizeInit` 入口
    // ==========================================================================

    [HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
    internal static class Patch_Map_FinalizeInit_HealTextureChain
    {
        private const string LogTag = "[GNH LocalFixes] 【断链修复】";

        /// <summary>
        /// 只跑一次（第一张地图）。
        /// <para>为什么不在每张地图都清：`ClearBadCachedGraphics` 要遍历上万个 `ThingDef`，
        /// 每张地图跑一次没必要地拖慢；而「缓存 null」是一次性的 —— 清过一次之后解析就正常了。</para>
        /// </summary>
        private static bool _done;

        /// <summary>
        /// `Map.FinalizeInit` 之后跑：进地图那一刻清一次链，并排一次 60 tick 后的补清。
        /// <para>它是 Postfix 且**无返回值**（void），所以不影响原方法 —— 即使这里抛异常，
        /// 地图生成也照常完成；整段包在 try/catch 里，异常只落一条 Warning。</para>
        /// <para>`_done` 守卫保证「一局只跑一次」：每张地图都遍历上万个 ThingDef 没有必要，
        /// 而「缓存 null」本身是一次性的 —— 清过一次之后解析就正常了。</para>
        /// </summary>
        private static void Postfix()
        {
            if (_done)
            {
                return;
            }
            _done = true;
            try
            {
                // ① 进地图那一刻清一次
                TextureChainHealFix.Heal("进地图 Map.FinalizeInit");
                // ② 再排一次，60 tick 后
                TextureChainHealFix.ScheduleSecondPass();
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "Postfix 异常：" + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    // ==========================================================================
    // 【76】的第二次清理：一个极轻的 GameComponent，只做一次就自毁
    // ==========================================================================

    /// <summary>
    /// 为什么用 `GameComponent` 而不是再挂一个 Harmony 补丁：
    /// 二次清理只需要「进地图后 60 tick 跑一次」，用 `GameComponentTick` 最直接，
    /// 而且**不会**在别的地方被误触发。它自己不占 Def 数据，靠 `GameComponent` 的
    /// 反射式注册（`GameComponentUtility`）拿不到 —— 所以用 `Game.Current.components` 手动加。
    /// </summary>
    internal sealed class GameComponent_SecondHeal : GameComponent
    {
        private int _ticksLeft = 60;
        private bool _fired;

        public GameComponent_SecondHeal(Game game)
        {
        }

        /// <summary>
        /// 把 `GameComponent_SecondHeal` 挂到 `Current.Game.components` 上，用来做 60 tick 后的第二次清理。
        /// <para>**幂等**：先扫一遍现有组件，已经有同类型就直接返回 —— 否则每次进地图都会多挂一个，
        /// 组件越积越多。没有游戏 / 组件表为空时安静返回（例如在主菜单被调用）。</para>
        /// </summary>
        internal static void EnsureCreated()
        {
            Game game = Current.Game;
            if (game == null)
            {
                return;
            }
            List<GameComponent> comps = game.components;
            if (comps == null)
            {
                return;
            }
            for (int i = 0; i < comps.Count; i++)
            {
                if (comps[i] is GameComponent_SecondHeal)
                {
                    return;   // 已经有了
                }
            }
            comps.Add(new GameComponent_SecondHeal(game));
        }

        /// <summary>
        /// 每 tick 递减计数，到 0 时执行第二次清理并自毁（`_fired` 永久置真）。
        /// <para>为什么用 tick 计数而不是定时器：`GameComponentTick` 由游戏主循环驱动，
        /// 暂停/加速都自然跟随，不会在暂停时偷偷跑。60 tick = 正常速度下 1 秒。</para>
        /// </summary>
        public override void GameComponentTick()
        {
            if (_fired)
            {
                return;
            }
            _ticksLeft--;
            if (_ticksLeft > 0)
            {
                return;
            }
            _fired = true;
            PlayerLogOnce();
            try
            {
                TextureChainHealFix.Heal("进地图后 60 tick（第二次）");
            }
            catch (Exception)
            {
                // 二次清理失败不影响游戏
            }
        }

        private static bool _logged;

        /// <summary>
        /// 第二次清理开始时打一行说明日志，全程只打一次（`_logged` 守卫）。
        /// <para>为什么不并在 `Heal` 的日志里：`Heal` 每次都打「第 N 次清理」的汇总行，
        /// 而这一行要单独交代「这次覆盖的是进地图后又写进字典的 null」，方便对着日志判断
        /// 第二次到底有没有跑到。</para>
        /// </summary>
        private static void PlayerLogOnce()
        {
            if (_logged)
            {
                return;
            }
            _logged = true;
            Log.Message("[GNH LocalFixes] 【断链修复】第二次清理开始（进地图 60 tick 后）—— "
                + "这次覆盖「进地图后早期」又写进字典的 null。");
        }
    }
}
