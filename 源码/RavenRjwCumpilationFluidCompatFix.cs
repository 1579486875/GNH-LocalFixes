// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【107】修复渡鸦 RJWCompat 与新版 Cumpilation 体液收集 3 参签名失配
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机日志 L34886，触发【44】Harmony 隔离警告，渡鸦体液收集兼容未生效）
    //   · 补丁类：RavenRace.RJWCompat.Patch_Cumpilation_RavenFluidGathering
    //   · 原因：TargetInvocationException -> MissingMethodException (Cumpilation.Gathering.GatheringUtility.HandleFluidGatherer)
    //
    // 【根因（RJWCompat.dll + Cumpilation.dll 反编译实证）】
    //   新版 Cumpilation 将 GatheringUtility.HandleFluidGatherer 扩展为 3 参（带默认值）：
    //     public static void HandleFluidGatherer(Building gatherer, SexProps props, int numberOfOtherBuildings = 0)
    //   而渡鸦 RJWCompat 补丁的 TargetMethod() 仍按旧 2 参 (Building, SexProps) 通过 RequireMethod 严格查找，
    //   抛出 MissingMethodException 导致该补丁被【44】隔离。反编译证实原 Prefix(Building __0, SexProps __1)
    //   按位置参数读取并拦截返回值，与 3 参新签名 100% 兼容。
    //
    // 【修法（保意图、零破坏）】
    //   在 LocalFixesMod 构造期（早于 CallAll 中 RavenRaceNsfwStartup..cctor），探测确认
    //   2 参 HandleFluidGatherer 不存在且 3 参签名 (Building, SexProps, int) 存在后，
    //   给 Patch_Cumpilation_RavenFluidGathering.TargetMethod() 挂载 Finalizer：
    //   仅当原 TargetMethod() 因找不到旧 2 参抛出 MissingMethodException 时吞掉该异常并将返回值设为 3 参 MethodInfo；
    //   原方法正常返回（作者已自行修好）时零干预直出。
    //
    // 【自动让路】
    //   · 独立开关 ravenRjwCumpilationFluidFix 关闭 → 不安装；
    //   · 任一目标模组未启用、旧 2 参方法仍在、或新 3 参方法不存在 → 安静跳过；
    //   · 渡鸦 RJWCompat 升级后 TargetMethod() 不再抛异常 → Finalizer __exception == null 直接放行。
    // ==========================================================================
    internal static class RavenRjwCumpilationFluidCompatFix
    {
        private static bool installed;
        private static MethodInfo threeArgTargetMethod;
        private static bool redirectAnnounced;

        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type patchType = StartupTypeCache.FindType("RavenRace.RJWCompat.Patch_Cumpilation_RavenFluidGathering");
            Type gatheringType = StartupTypeCache.FindType("Cumpilation.Gathering.GatheringUtility");
            Type sexPropsType = StartupTypeCache.FindType("rjw.SexProps");
            if (patchType == null || gatheringType == null || sexPropsType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】渡鸦 RJWCompat 或 Cumpilation 未同时启用，跳过体液收集签名兼容修复。");
                return;
            }

            MethodInfo legacyTwoArg = AccessTools.DeclaredMethod(
                gatheringType,
                "HandleFluidGatherer",
                new[] { typeof(Building), sexPropsType },
                null);
            if (legacyTwoArg != null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】Cumpilation 仍存在 2 参 HandleFluidGatherer，自动让路。");
                return;
            }

            MethodInfo candidateThreeArg = AccessTools.DeclaredMethod(
                gatheringType,
                "HandleFluidGatherer",
                new[] { typeof(Building), sexPropsType, typeof(int) },
                null);
            if (candidateThreeArg == null || candidateThreeArg.ReturnType != typeof(void))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】未找到 HandleFluidGatherer(Building, SexProps, int) 目标签名，保守跳过。");
                return;
            }

            MethodInfo targetMethodGetter = AccessTools.DeclaredMethod(patchType, "TargetMethod", Type.EmptyTypes, null);
            if (targetMethodGetter == null || !targetMethodGetter.IsStatic || targetMethodGetter.ReturnType != typeof(MethodBase))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】未找到 Patch_Cumpilation_RavenFluidGathering.TargetMethod()，保守跳过。");
                return;
            }

            threeArgTargetMethod = candidateThreeArg;
            LocalFixesMod.HarmonyInstance.Patch(
                targetMethodGetter,
                finalizer: new HarmonyMethod(typeof(RavenRjwCumpilationFluidCompatFix), nameof(TargetMethodFinalizer)));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】已挂载渡鸦 Cumpilation 体液收集 3 参签名重定向守卫（待 RJWCompat 初始化时生效）。");
        }

        /// <summary>捕获旧 2 参查找引发的 MissingMethodException 并重定向至 3 参目标。</summary>
        private static Exception TargetMethodFinalizer(Exception __exception, ref MethodBase __result)
        {
            if (__exception == null || __result != null)
            {
                return __exception;
            }

            MissingMethodException mme = __exception as MissingMethodException;
            if (mme == null && __exception is TargetInvocationException tie)
            {
                mme = tie.InnerException as MissingMethodException;
            }
            if (mme == null || threeArgTargetMethod == null)
            {
                return __exception;
            }

            __result = threeArgTargetMethod;
            if (!redirectAnnounced)
            {
                redirectAnnounced = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【107】已将 Patch_Cumpilation_RavenFluidGathering.TargetMethod 从缺失的 2 参旧签名重定向至 3 参 HandleFluidGatherer(Building, SexProps, int)，消除【44】隔离并恢复体液收集。");
            }
            return null;
        }
    }
}
