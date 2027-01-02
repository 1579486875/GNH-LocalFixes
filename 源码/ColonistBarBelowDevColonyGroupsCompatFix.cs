// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【122】修复 ColonistBarBelowDev 与新版 LTO Colony Groups (1.7) 签名失配红字
    // ==========================================================================
    //
    // 【症状】（2027-01-02 1.7 主菜单实机日志 L14650）
    //   同时启用 Foxy.ColonistBarBelowDev 与 DerekBickley.LTOColonyGroupsFinal (1.7) 时，
    //   游戏启动阶段抛出红字：
    //     Error in static constructor of ColonistBarBelowDev.Static:
    //     System.TypeInitializationException -> System.NullReferenceException:
    //     Null method for Foxy.ColonistBarBelowDev
    //       at HarmonyLib.PatchProcessor.Patch()
    //       at ColonistBarBelowDev.Patch_Mod_LTOColonyGroupsFinal.Patch_CalculateDrawLocs(Harmony h)
    //
    // 【根因（ColonistBarBelowDev.dll 与 1.6/1.7 TacticalGroups.dll 反编译实证）】
    //   1) ColonistBarBelowDev 最后更新停留在 1.6，其兼容模块在 Static..cctor 内查找：
    //        TacticalGroups.ColonistBarDrawLocsFinder:CalculateDrawLocs(List<Rect>, float, bool, int)
    //      并用 Transpiler 把其中读取 TacticalGroupsSettings.ColonistBarPositionY 的指令替换为
    //      GetColonistBarPositionY()（调用 Helper.AdjustY，按设置页 Offset 下移殖民者栏）。
    //   2) LTO Colony Groups 的 1.7 版（TacticalGroups.dll 1.41 MB）已将该方法重构为 2 参版本：
    //        public void CalculateDrawLocs(List<Rect> outDrawLocs, out float scale)
    //      同时新增了 Portrait 旁的 PlaceBesidePortraits(...) 布局分支；两处仍直接读取静态字段
    //      TacticalGroupsSettings.ColonistBarPositionY。由于旧 4 参方法已消失，原模组直接把 null
    //      传入 Harmony.Patch 触发 NullReferenceException 并中断 Static..cctor。
    //
    // 【修法（保意图，无缝重定向）】
    //   在 LocalFixesMod 构造期间（早于 [StaticConstructorOnStartup] CallAll）探测两模组类型与签名：
    //   仅当旧 4 参 CalculateDrawLocs 已不存在、而新版 2 参 CalculateDrawLocs(List<Rect>, out float)
    //   与 ColonistBarPositionY 静态字段均存在且原 Patch_CalculateDrawLocs 仍写死旧 4 参查询时，
    //   为 Patch_CalculateDrawLocs(Harmony h) 挂载 Prefix：
    //   基于传入的 Harmony 实例挂载安全 SafeTranspiler（原地改写保留原指令 labels/blocks，
    //   并以 Expression 强类型委托无装箱读取 ColonistBarPositionY 并调用 Helper.AdjustY）至
    //   新版 2 参 CalculateDrawLocs；PlaceBesidePortraits 布局分支采用独立 try/catch 隔离，绝不连坐主流程，
    //   输出中文日志并拦截原崩溃调用。
    //   1.7 TacticalGroups 自带的 lastDev ? 44f : 0f 保底继续生效，玩家在 ColonistBarBelowDev
    //   设置页调高 Offset 时也能照常往下推移。
    //
    // 【自动让路】
    //   · 独立开关 colonistBarBelowDevColonyGroupsCompat 关闭 → 不安装，Prefix 亦二次核对开关；
    //   · 1.6 或旧版 LTO Colony Groups（4 参 CalculateDrawLocs 仍存在）→ 完全不介入，自动让路；
    //   · ColonistBarBelowDev 上游升级（Patch_CalculateDrawLocs IL 不再硬编码 4 参查询）→ 自动让路；
    //   · LTO 再度大改版移除新版 2 参方法或 ColonistBarPositionY 字段 → 不干预并自动让路。
    // ==========================================================================
    internal static class ColonistBarBelowDevColonyGroupsCompatFix
    {
        private static bool installed;
        private static bool targetsPatched;

        private static MethodInfo s_transpilerMethod;
        private static MethodInfo s_safeTranspilerMethod;
        private static MethodInfo s_safeHelperMethod;
        private static MethodInfo s_oldCalcMethod;
        private static MethodInfo s_newCalcMethod;
        private static MethodInfo s_placeBesideMethod;
        private static FieldInfo s_positionYField;
        private static Func<float> s_readPositionY;
        private static Func<float, float> s_adjustY;

        /// <summary>由开关 colonistBarBelowDevColonyGroupsCompat 控制，安装 ColonistBarBelowDev 与 LTO 1.7 兼容重定向。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            Type cbbCompatType = StartupTypeCache.FindType("ColonistBarBelowDev.Patch_Mod_LTOColonyGroupsFinal");
            Type cbbHelperType = StartupTypeCache.FindType("ColonistBarBelowDev.Helper");
            Type finderType = StartupTypeCache.FindType("TacticalGroups.ColonistBarDrawLocsFinder");
            Type settingsType = StartupTypeCache.FindType("TacticalGroups.TacticalGroupsSettings");
            if (cbbCompatType == null || cbbHelperType == null || finderType == null || settingsType == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】未同时检测到 ColonistBarBelowDev 与 LTO Colony Groups，跳过（自动让路）。");
                return;
            }

            // 先检查旧 4 参签名是否存在：若存在（1.6 或旧版 LTO）则原补丁可正常运行，无需介入。
            s_oldCalcMethod = AccessTools.Method(
                finderType,
                "CalculateDrawLocs",
                new Type[] { typeof(List<Rect>), typeof(float), typeof(bool), typeof(int) });
            if (s_oldCalcMethod != null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】检测到旧版 4 参 CalculateDrawLocs 仍存在，无需重定向（自动让路）。");
                return;
            }

            MethodInfo origPatchCalc = AccessTools.Method(
                cbbCompatType,
                "Patch_CalculateDrawLocs",
                new Type[] { typeof(Harmony) });
            s_transpilerMethod = AccessTools.Method(
                cbbCompatType,
                "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            MethodInfo adjustYMethod = AccessTools.Method(
                cbbHelperType,
                "AdjustY",
                new Type[] { typeof(float) });
            s_positionYField = AccessTools.Field(settingsType, "ColonistBarPositionY");
            s_newCalcMethod = AccessTools.Method(
                finderType,
                "CalculateDrawLocs",
                new Type[] { typeof(List<Rect>), typeof(float).MakeByRefType() });

            if (origPatchCalc == null || s_transpilerMethod == null || adjustYMethod == null
                || !adjustYMethod.IsStatic || adjustYMethod.IsGenericMethodDefinition || adjustYMethod.ReturnType != typeof(float)
                || s_positionYField == null || !s_positionYField.IsStatic || s_positionYField.FieldType != typeof(float)
                || s_newCalcMethod == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】目标类型或方法签名不匹配，跳过（自动让路）。");
                return;
            }

            if (ShouldYieldByCallerIL(origPatchCalc))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】检测到 ColonistBarBelowDev 已自行更新兼容逻辑，自动让路。");
                return;
            }

            if (!MethodReadsField(s_newCalcMethod, s_positionYField))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】新版 CalculateDrawLocs 不再读取 ColonistBarPositionY，跳过（自动让路）。");
                return;
            }

            s_safeTranspilerMethod = typeof(ColonistBarBelowDevColonyGroupsCompatFix).GetMethod(
                nameof(SafeTranspiler), BindingFlags.Static | BindingFlags.Public);
            s_safeHelperMethod = typeof(ColonistBarBelowDevColonyGroupsCompatFix).GetMethod(
                nameof(GetAdjustedColonistBarPositionY), BindingFlags.Static | BindingFlags.Public);
            if (s_safeTranspilerMethod == null || s_safeHelperMethod == null)
            {
                throw new MissingMethodException("【122】找不到 SafeTranspiler 或 GetAdjustedColonistBarPositionY");
            }

            // 预编译零装箱静态读取与 AdjustY 强类型委托，消除每次 UI 重绘时的装箱与反射开销
            s_readPositionY = Expression.Lambda<Func<float>>(Expression.Field(null, s_positionYField)).Compile();
            ParameterExpression origParam = Expression.Parameter(typeof(float), "original");
            s_adjustY = Expression.Lambda<Func<float, float>>(Expression.Call(adjustYMethod, origParam), origParam).Compile();

            // PlaceBesidePortraits 属于可选的 RethemedBar 布局分支；仅在唯一匹配且确实读取 ColonistBarPositionY 时顺带兼容
            MethodInfo placeBeside = FindSingleMethodByName(finderType, "PlaceBesidePortraits");
            if (placeBeside != null && MethodReadsField(placeBeside, s_positionYField))
            {
                s_placeBesideMethod = placeBeside;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                origPatchCalc,
                prefix: new HarmonyMethod(typeof(ColonistBarBelowDevColonyGroupsCompatFix), nameof(PatchCalculateDrawLocsPrefix)));

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【122】已挂载 ColonistBarBelowDev × LTO Colony Groups 1.7 签名重定向守卫（将在 Static 初始化时接管）。");
        }

        /// <summary>无装箱读取 LTO ColonistBarPositionY 并套用 ColonistBarBelowDev Offset 调整。</summary>
        public static float GetAdjustedColonistBarPositionY()
        {
            if (s_readPositionY == null || s_adjustY == null)
            {
                return 0f;
            }
            return s_adjustY(s_readPositionY());
        }

        /// <summary>原地改写读取 ColonistBarPositionY 的 ldsfld 指令，100% 保留原 IL 指令的 labels 与异常块边界。</summary>
        public static IEnumerable<CodeInstruction> SafeTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            if (s_positionYField == null || s_safeHelperMethod == null)
            {
                return list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ci = list[i];
                if (ci.opcode == OpCodes.Ldsfld && Equals(ci.operand, s_positionYField))
                {
                    ci.opcode = OpCodes.Call;
                    ci.operand = s_safeHelperMethod;
                }
            }
            return list;
        }

        /// <summary>在命名类型下按名称查找唯一非泛型方法，存在重载、泛型或参数未封闭时保守返回 null。</summary>
        private static MethodInfo FindSingleMethodByName(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                return null;
            }
            MethodInfo found = null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (string.Equals(m.Name, name, StringComparison.Ordinal)
                    && !m.IsGenericMethodDefinition && !m.ContainsGenericParameters)
                {
                    if (found != null)
                    {
                        return null;
                    }
                    found = m;
                }
            }
            return found;
        }

        /// <summary>检查原 Patch_CalculateDrawLocs 是否仍硬编码无条件 4 参 CalculateDrawLocs 查询；上游判空或改版时返回 true 让路。</summary>
        private static bool ShouldYieldByCallerIL(MethodInfo origPatchCalc)
        {
            try
            {
                List<CodeInstruction> il = PatchProcessor.GetCurrentInstructions(origPatchCalc);
                if (il == null || il.Count == 0)
                {
                    return true;
                }
                bool sawTargetString = false;
                bool sawFourArgs = false;
                for (int i = 0; i < il.Count; i++)
                {
                    CodeInstruction ci = il[i];
                    if (ci.opcode == OpCodes.Brfalse || ci.opcode == OpCodes.Brfalse_S
                        || ci.opcode == OpCodes.Brtrue || ci.opcode == OpCodes.Brtrue_S)
                    {
                        return true;
                    }
                    if (ci.opcode == OpCodes.Ldstr
                        && string.Equals(ci.operand as string, "TacticalGroups.ColonistBarDrawLocsFinder:CalculateDrawLocs", StringComparison.Ordinal))
                    {
                        sawTargetString = true;
                    }
                    else if (ci.opcode == OpCodes.Ldc_I4_4)
                    {
                        sawFourArgs = true;
                    }
                    else if (ci.operand is MethodInfo mi
                        && (string.Equals(mi.Name, "MakeByRefType", StringComparison.Ordinal)
                            || string.Equals(mi.Name, "Patch_CalculateDrawLocsV17", StringComparison.Ordinal)))
                    {
                        return true;
                    }
                }
                return !(sawTargetString && sawFourArgs);
            }
            catch (Exception)
            {
                // 无法解析上游 IL 时保守自动让路，避免误拦未知新版补丁
                return true;
            }
        }

        /// <summary>检查目标方法 IL 是否实际读取指定的静态字段（支持 Ldsfld）。</summary>
        private static bool MethodReadsField(MethodInfo method, FieldInfo field)
        {
            if (method == null || field == null)
            {
                return false;
            }
            try
            {
                List<CodeInstruction> il = PatchProcessor.GetCurrentInstructions(method);
                if (il == null)
                {
                    return false;
                }
                for (int i = 0; i < il.Count; i++)
                {
                    if (il[i].opcode == OpCodes.Ldsfld && Equals(il[i].operand, field))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        /// <summary>检查目标方法上是否已挂过来自同一 Transpiler 的补丁，避免重复叠层。</summary>
        private static bool HasTranspilerPatch(MethodBase target, MethodInfo transpiler)
        {
            if (target == null || transpiler == null)
            {
                return false;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
            if (info == null || info.Transpilers == null)
            {
                return false;
            }
            for (int i = 0; i < info.Transpilers.Count; i++)
            {
                if (Equals(info.Transpilers[i].PatchMethod, transpiler))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 拦截失效的 4 参 Patch_CalculateDrawLocs(Harmony h)：
        /// 仅在旧 4 参缺失且开关启用时，挂载保留 labels/blocks 的零装箱 SafeTranspiler 至新版 2 参 CalculateDrawLocs（可选分支 PlaceBesidePortraits 独立 try/catch 隔离，绝不连坐主流程）并返回 false 阻止崩溃；
        /// 否则返回 true 交还原始逻辑。
        /// </summary>
        public static bool PatchCalculateDrawLocsPrefix([HarmonyArgument(0)] Harmony h)
        {
            if (!LocalFixesMod.IsFixEnabled("colonistBarBelowDevColonyGroupsCompat"))
            {
                return true;
            }
            if (targetsPatched)
            {
                return false;
            }
            if (s_oldCalcMethod != null || s_newCalcMethod == null || s_safeTranspilerMethod == null)
            {
                return true;
            }

            Harmony harmony = h ?? LocalFixesMod.HarmonyInstance;
            int patchedCount = 0;
            try
            {
                if (!HasTranspilerPatch(s_newCalcMethod, s_safeTranspilerMethod)
                    && !HasTranspilerPatch(s_newCalcMethod, s_transpilerMethod))
                {
                    harmony.Patch(s_newCalcMethod, transpiler: new HarmonyMethod(s_safeTranspilerMethod));
                    patchedCount++;
                }
                targetsPatched = true;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【122】重定向挂载新版 CalculateDrawLocs 时异常，已放弃干预并交回原方法：" + ex);
                return true;
            }

            bool patchedPlaceBeside = false;
            if (s_placeBesideMethod != null)
            {
                try
                {
                    if (!HasTranspilerPatch(s_placeBesideMethod, s_safeTranspilerMethod)
                        && !HasTranspilerPatch(s_placeBesideMethod, s_transpilerMethod))
                    {
                        harmony.Patch(s_placeBesideMethod, transpiler: new HarmonyMethod(s_safeTranspilerMethod));
                        patchedPlaceBeside = true;
                        patchedCount++;
                    }
                }
                catch (Exception ex)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【122】可选分支 PlaceBesidePortraits 挂载失败已跳过（不影响主重定向）：" + ex);
                }
            }

            LocalFixesMod.SafeLogMessage(string.Format(
                "[GNH LocalFixes] 【122】已将 ColonistBarBelowDev 的 LTO Colony Groups 偏移补丁重定向至新版 2 参 CalculateDrawLocs{0}（挂载 {1} 处），消除 Static..cctor 红字并保留 Offset 设置控制。",
                patchedPlaceBeside ? " 与 PlaceBesidePortraits" : string.Empty,
                patchedCount));
            return false;
        }
    }
}
