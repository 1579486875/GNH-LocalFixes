// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与人类作者（大赢经直插白皮赢道）决定。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【81】Rimefeller 的 HugsLib 重载回调在后台线程刷新建筑师面板
    // ==========================================================================
    //
    // 【症状】
    //   每次启动到 03:03:18 左右（主菜单初始化、加载长事件收尾时）一次性刷出：
    //     · 12 条 ERROR：Tried to get a resource "…" from a different thread.
    //       All resources must be loaded in the main thread.
    //       资源是 UI/Designators/Deconstruct ×6 与 6 个管线／乳管拆除设计器贴图；
    //     · 1 条 ERROR：[BAM Tab Manager] Effective list error: TargetInvocationException
    //       （内层是 DesignationCategoryDef.get_ResolvedAllowedDesignators 的空引用）。
    //
    // 【根因】
    //   Rimefeller（工坊 1321849735，1.7 的 Rimefeller.dll）在 RimefellerMod 构造函数里
    //   用 Harmony 给 HugsLib.HugsLibController.LoadReloadInitialize 挂了一个名为 Postfix
    //   的后置补丁；HugsLib 把这个长事件通过 LongEventHandler.QueueLongEvent(...,
    //   doAsynchronously: true) 丢到后台线程执行，于是 RimefellerMod.Postfix() 也在后台线程跑。
    //   它最后一句 `((MainTabWindow_Architect)MainButtonDefOf.Architect.TabWindow).CacheDesPanels();`
    //   会把建筑师面板的缓存重建一遍 → BamTabMover 的 CacheDesPanelsPostfix 反射调用
    //   BetterArchitect.EditModeSelectionOverrides.GetDefaultDesignatorsFor → 触发
    //   DesignationCategoryDef.ResolvedAllowedDesignators 懒加载 → VEF 与 PipeSystem 的
    //   Postfix 在该懒加载里 new Designator_DeconstructPipe / Designator_Deconstruct → 构造期
    //   ContentFinder<Texture2D>.Get("…") 在非主线程被拒（返回 null，图标丢失并报错）。
    //   现场实测：13 条 ERROR 同刻（03:03:18.074 / .089），12 条跨线程错误全部带同一条
    //   RimefellerMod.Postfix → CacheDesPanels 栈。
    //   ⚠ 2026-12-24 主线程重放后的实测订正：12 条跨线程贴图报错全部消失，但 BAM 那条
    //   TargetInvocationException 仍出现 1 次——它内层 NRE 来自 get_ResolvedAllowedDesignators
    //   第一次 MoveNext 里的 Current.Game.Rules（启动期 Current.Game 为 null），
    //   是「无游戏时不该刷新建筑师面板」的上游独立根因，不是后台线程造成的，本项不承诺消除它。
    //
    // 【修法】
    //   不改 Rimefeller 本体、不改 HugsLib。只给 RimefellerMod.Postfix 挂一个 Prefix：
    //     · 若已在主线程：返回 true，原方法照常执行；
    //     · 若在后台线程：`Interlocked` 防重后把本次调用排进 LongEventHandler.ExecuteWhenFinished，
    //       等当前加载长事件结束后在主线程原样重放一遍，然后返回 false 跳过这次后台执行。
    //   如此 Rimefeller 原本的「把 ThingDef 归到 Rimefeller 分类 + 刷新建筑师面板」工作照做，
    //   只是不再从后台线程触发受主线程限制的贴图加载。其它挂在 HugsLib.LoadReloadInitialize
    //   上的 Postfix 完全不受影响。BAM 反射异常（1 条）不在本项修复范围，另案记录。
    //
    // 【自动让路】
    //   · Rimefeller 未启用/被改名：Rimefeller.RimefellerMod 找不到 → 写一条日志并安静跳过；
    //   · 作者改掉了 Postfix 的签名（不再是无参静态 void）：安装失败进入 FixReport 的 Failed 账本；
    //   · 作者将来把整段逻辑挪回主线程：UnityData.IsInMainThread 为 true → 直接放行原方法，不改变行为；
    //   · 玩家关闭本开关：TryInstall 不调用 Install，零 Harmony 改动。
    // ==========================================================================

    /// <summary>
    /// 【81】把 Rimefeller 的 HugsLib 重载回调从后台线程延后到主线程原样重放，
    /// 消除建筑师面板缓存重建引起的 12 条跨线程贴图报错。
    /// 实测订正：同链的 [BAM Tab Manager] TargetInvocationException（1 条）是独立根因
    /// （启动期 Current.Game 为 null 时枚举 ResolvedAllowedDesignators 取 Rules 空引用），
    /// 主线程重放后仍存在，不在本项承诺内。
    /// </summary>
    internal static class RimefellerReloadThreadFix
    {
        private const string TargetTypeName = "Rimefeller.RimefellerMod";
        private const string TargetMethodName = "Postfix";

        private static bool installed;
        private static MethodInfo targetPostfix;
        private static int replayScheduled;
        private static int loggedDeferred;
        private static int loggedReplayError;
        private static int loggedGuardError;

        /// <summary>
        /// 解析 Rimefeller.RimefellerMod.Postfix() 并挂主线程守卫。
        /// Rimefeller 未启用时安静跳过；类型在但签名不符时抛异常交给 TryInstall 记账为失败。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            Type type = StartupTypeCache.FindType(TargetTypeName);
            if (type == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【81】未找到 Rimefeller.RimefellerMod（模组未启用或已改名），跳过后台线程重载回调修复。");
                return;
            }

            MethodInfo target = AccessTools.Method(type, TargetMethodName, Type.EmptyTypes, null);
            if (target == null || !target.IsStatic || target.ReturnType != typeof(void))
            {
                throw new MissingMemberException(TargetTypeName + "." + TargetMethodName + "() 不存在或已不是无参静态 void，Rimefeller 可能已重构 HugsLib 重载逻辑");
            }

            MethodInfo prefix = AccessTools.Method(typeof(RimefellerReloadThreadFix), nameof(PostfixPrefix), Type.EmptyTypes, null);
            if (prefix == null)
            {
                throw new MissingMethodException("内部错误：找不到 RimefellerReloadThreadFix.PostfixPrefix");
            }

            LocalFixesMod.HarmonyInstance.Patch(target, new HarmonyMethod(prefix), null, null, null);
            targetPostfix = target;
            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【81】已给 Rimefeller 的 HugsLib 重载回调（RimefellerMod.Postfix）挂主线程守卫：后台线程触发时延后到主线程原样重放。");
        }

        /// <summary>
        /// 挂在 RimefellerMod.Postfix() 前。主线程返回 true 放行原方法；
        /// 后台线程只排一次主线程重放并返回 false 跳过本次后台执行。
        /// </summary>
        private static bool PostfixPrefix()
        {
            try
            {
                if (UnityData.IsInMainThread)
                {
                    return true;
                }

                if (Interlocked.Exchange(ref replayScheduled, 1) == 0)
                {
                    if (Interlocked.Exchange(ref loggedDeferred, 1) == 0)
                    {
                        LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【81】Rimefeller 的 HugsLib 重载回调运行在后台线程；已改为主线程收尾时重放（不再从后台线程刷新建筑师面板）。");
                    }
                    LongEventHandler.ExecuteWhenFinished(ReplayOnMainThread);
                }
                return false;
            }
            catch (Exception ex)
            {
                // 2026-12-24 红队修订：排程失败时绝不回退到后台线程直接执行原体（那会让跨线程贴图报错复现）。
                // 清掉占位标志，跳过本次后台执行并留一条警告；若之后还有回调可重新尝试排程。
                Interlocked.Exchange(ref replayScheduled, 0);
                if (Interlocked.Exchange(ref loggedGuardError, 1) == 0)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【81】延后 Rimefeller 重载回调失败，已跳过本次后台执行（不回退到跨线程路径）：" + ex.GetType().Name + ": " + ex.Message);
                }
                return false;
            }
        }

        /// <summary>
        /// 主线程重放：重新走一遍被 Harmony 标记的 RimefellerMod.Postfix()（此时 IsInMainThread 为 true，原方法本体执行）。
        /// 只允许排一次；任何异常只记一次警告，不向外抛到 LongEventHandler 的主线程收尾循环。
        /// 2026-12-26 起：若重放时仍处于启动期（Current.Game == null，尚无进行中的游戏），跳过本次重放。
        /// </summary>
        private static void ReplayOnMainThread()
        {
            Interlocked.Exchange(ref replayScheduled, 0);

            // 2026-12-26【81-P2】无游戏时不刷新建筑师面板：
            // HugsLib 的 LoadReloadInitialize 在启动加载长事件收尾执行，此时 Current.Game 为 null。继续调用原
            // Postfix 的 CacheDesPanels()，会走到 BamTabMover.CacheDesPanelsPostfix → BetterArchitect 反射
            // → DesignationCategoryDef.ResolvedAllowedDesignators 首行 Current.Game.Rules → 空引用（BAM 的
            // 1 条 TargetInvocationException，2026-12-26 20:11:00 实测仍在）。
            // 实测 Rimefeller 1.2.2086（1.7 定义）：47 个非抽象 ThingDef 中 30 个本来就继承 Rimefeller 分类
            // （与目标相同，原循环不碰），16 个分类为 null（原循环也跳过），唯一会被原循环改写的是油污
            // Filth_OilSlick（不可拆除的地面类油污，designationCategory 写成空串）。无游戏时既不建
            // 建筑师面板也不需要暴露该油污；跳过整段重放不会丢失任何正常建筑的分类归属。
            // 若以后在运行中的游戏里发生定义重载（Current.Game != null），下面的原 Postfix 仍照常重放，
            // 保留作者「归类 + 刷新建筑师面板」的原逻辑；玩家关闭【81】时本类根本不安装。
            if (Current.Game == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【81】重放时尚无进行中的游戏（Current.Game == null）：跳过 Rimefeller 重载回调，避免无游戏时刷新建筑师面板触发 BAM 启动期空引用；其建筑分类已由 Rimefeller 定义自带。");
                return;
            }

            try
            {
                MethodInfo method = targetPostfix;
                if (method != null)
                {
                    method.Invoke(null, null);
                }
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref loggedReplayError, 1) == 0)
                {
                    Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【81】主线程重放 Rimefeller 重载回调出错（仅记录一次）：" + inner.GetType().Name + ": " + inner.Message);
                }
            }
        }
    }
}
