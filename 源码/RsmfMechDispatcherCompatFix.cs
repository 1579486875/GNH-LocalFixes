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
    // 【108】兼容 RSMFInventoryGoodsFilter 与 SimManagementLib 机械体派工新签名
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机日志 L19430，触发【44】Harmony 隔离警告，补货机械体工作模式判断未挂载）
    //   · 补丁类：RSMFInventoryGoodsFilter.Patches.MechRestockWorkTypePatches+MechDispatcher_ShouldTryDispatch_Patch
    //   · 原因：Exception: Parameter "now" not found in static System.Boolean
    //     SimManagementLib.SimMapComp.MapComponent_MechShopStaffDispatcher::ShouldTryDispatch(Verse.Pawn pawn)
    //
    // 【根因（RSMFInventoryGoodsFilter.dll + SimManagementLib.dll 反编译实证）】
    //   新版 SimManagementLib 将 MapComponent_MechShopStaffDispatcher.ShouldTryDispatch 改为单参 (Pawn pawn)，
    //   移除了旧的 int now 参数；RSMFInventoryGoodsFilter 对应补丁子类的 Postfix 仍声明 (Pawn pawn, int now, ref bool __result)
    //   （实际上它体内从未用到 now），导致 Harmony 解析参数失败并被【44】隔离。
    //
    // 【修法（保意图、零破坏、热路径零反射零 GC）】
    //   在 LocalFixesMod 构造期（早于 CallAll 中 InventoryGoodsFilterStartup..cctor）：
    //   1) 确认 ShouldTryDispatch 为单参 (Pawn) 返回 bool，且原 Postfix 仍为 3 参 (Pawn, int, ref bool)；
    //   2) 通过 Delegate.CreateDelegate 静态绑定原类三个辅助方法（MechRestockEnabled / IsHaulerColonyMechStaff /
    //      IsMechWorkModeAllowingShopWork），无任何循环或逐帧分配；
    //   3) 给原坏补丁子类 Prepare() 挂 Postfix 置 __result = false（彻底阻止 Harmony.PatchAll 撞错并消零【44】告警），
    //      同时把等价的 2 参 Postfix(Pawn pawn, ref bool __result) 直接挂到 ShouldTryDispatch(Pawn) 恢复原始逻辑。
    //
    // 【自动让路】
    //   · 独立开关 rsmfMechDispatcherCompatFix 关闭 → 不安装；
    //   · 任一目标模组未启用、ShouldTryDispatch 仍带 now 参数、或原 Postfix 已改掉 now 参数 → 自动让路。
    // ==========================================================================
    internal static class RsmfMechDispatcherCompatFix
    {
        private static bool installed;
        private static Func<bool> mechRestockEnabled;
        private static Func<Pawn, bool> isHaulerColonyMechStaff;
        private static Func<Pawn, bool> isMechWorkModeAllowingShopWork;
        private static bool runtimeErrorLogged;

        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type dispatcherType = StartupTypeCache.FindType("SimManagementLib.SimMapComp.MapComponent_MechShopStaffDispatcher");
            Type outerPatchesType = StartupTypeCache.FindType("RSMFInventoryGoodsFilter.Patches.MechRestockWorkTypePatches");
            Type badNestedType = StartupTypeCache.FindType("RSMFInventoryGoodsFilter.Patches.MechRestockWorkTypePatches+MechDispatcher_ShouldTryDispatch_Patch");
            if (dispatcherType == null || outerPatchesType == null || badNestedType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】RSMFInventoryGoodsFilter 或 SimManagementLib 未同时启用，跳过机械体派工签名兼容修复。");
                return;
            }

            // 确认 SimManagementLib 已是单参且不存在带 int 参数的旧版本。
            MethodInfo singleArgDispatch = AccessTools.DeclaredMethod(dispatcherType, "ShouldTryDispatch", new[] { typeof(Pawn) }, null);
            MethodInfo twoArgDispatch = AccessTools.DeclaredMethod(dispatcherType, "ShouldTryDispatch", new[] { typeof(Pawn), typeof(int) }, null);
            if (twoArgDispatch != null || singleArgDispatch == null || !singleArgDispatch.IsStatic || singleArgDispatch.ReturnType != typeof(bool))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】SimManagementLib.ShouldTryDispatch 签名不符或仍保留旧双参重载，自动让路。");
                return;
            }

            // 确认原 Postfix 仍声明了失效的 int now 参数。
            MethodInfo badPostfix = AccessTools.DeclaredMethod(
                badNestedType,
                "Postfix",
                new[] { typeof(Pawn), typeof(int), typeof(bool).MakeByRefType() },
                null);
            if (badPostfix == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】RSMFInventoryGoodsFilter 原 Postfix 已移除 now 参数完成自愈，自动让路。");
                return;
            }

            MethodInfo badPrepare = AccessTools.DeclaredMethod(badNestedType, "Prepare", Type.EmptyTypes, null);
            if (badPrepare == null || !badPrepare.IsStatic || badPrepare.ReturnType != typeof(bool))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】未找到原补丁 Prepare() 方法，保守跳过。");
                return;
            }

            MethodInfo getEnabledMethod = AccessTools.PropertyGetter(outerPatchesType, "MechRestockEnabled");
            MethodInfo isHaulerMethod = AccessTools.DeclaredMethod(outerPatchesType, "IsHaulerColonyMechStaff", new[] { typeof(Pawn) }, null);
            MethodInfo isWorkModeMethod = AccessTools.DeclaredMethod(outerPatchesType, "IsMechWorkModeAllowingShopWork", new[] { typeof(Pawn) }, null);
            if (getEnabledMethod == null || isHaulerMethod == null || isWorkModeMethod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】RSMFInventoryGoodsFilter 内部辅助成员缺失，保守跳过。");
                return;
            }

            try
            {
                mechRestockEnabled = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getEnabledMethod);
                isHaulerColonyMechStaff = (Func<Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, bool>), isHaulerMethod);
                isMechWorkModeAllowingShopWork = (Func<Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, bool>), isWorkModeMethod);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【108】绑定 RSMF 机械体判定委托失败：" + ex.Message);
                return;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                badPrepare,
                postfix: new HarmonyMethod(typeof(RsmfMechDispatcherCompatFix), nameof(BadPreparePostfix)));

            LocalFixesMod.HarmonyInstance.Patch(
                singleArgDispatch,
                postfix: new HarmonyMethod(typeof(RsmfMechDispatcherCompatFix), nameof(ShouldTryDispatchPostfix)));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【108】已屏蔽 RSMFInventoryGoodsFilter 失效的 now 参数 Postfix，并挂载无分配等价兼容到 ShouldTryDispatch(Pawn)。");
        }

        /// <summary>屏蔽原失效 3 参补丁的 Prepare，消除【44】隔离报错。</summary>
        private static void BadPreparePostfix(ref bool __result)
        {
            __result = false;
        }

        /// <summary>接管机械体派工工作模式判定，语义等价于原 RSMF 补丁但省略无效 now 参数。</summary>
        private static void ShouldTryDispatchPostfix(Pawn __0, ref bool __result)
        {
            if (!__result || __0 == null)
            {
                return;
            }
            try
            {
                if (!mechRestockEnabled())
                {
                    return;
                }
                if (isHaulerColonyMechStaff(__0) && !isMechWorkModeAllowingShopWork(__0))
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                if (!runtimeErrorLogged)
                {
                    runtimeErrorLogged = true;
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【108】机械体派工工作模式判定异常（仅首报）：" + ex.Message);
                }
            }
        }
    }
}
