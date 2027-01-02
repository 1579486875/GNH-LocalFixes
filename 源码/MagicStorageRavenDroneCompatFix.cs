// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【105】适配 Magic Storage 与渡鸦种族 v1.1.9 无人机物流签名变更
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机日志 L21593，启动报错 1 条且渡鸦无人机与魔法存储联动整体失效）
    //   · [MagicStorage] Failed to apply compatibility for RavenRace.Features.Drone.Hauling.DroneThingSourceUtility:
    //     System.InvalidOperationException: Raven drone logistics API has changed; no drone patches installed.
    //
    // 【根因（MagicStorage.dll + ZuoYao_RavenRace.dll v1.1.9 反编译实证）】
    //   渡鸦种族 v1.1.9 重构了 DroneHaulTaskFinder 与 DroneThingSourceUtility：
    //   1) 原 2 参 DroneHaulTaskFinder.IsIndexedPhysicalSourceValid(Thing, ThingDef) 改为
    //      DroneThingSourceUtility.IsPhysicalCandidate(Thing thing, Map map, ThingDef requiredDef)；
    //   2) 原 3 参 DroneHaulTaskFinder.VanillaStorageCapacity(IntVec3, ThingDef, int) 改为 5 参重载
    //      VanillaStorageCapacity(IntVec3 cell, ThingDef thingDef, int reserved, out int stackSpace, SlotGroup expectedGroup = null)；
    //   3) 其余 5 个被插桩方法（IncludeShelf/CheckPickup/3 处 IncludeReceiver Transpiler）签名与 IL 模式仍 100% 匹配。
    //   MagicStorage.RavenDroneCompatibility.Apply(Harmony) 检测不到旧 2 签名即整模块抛出并放弃安装全部 7 条补丁。
    //
    // 【修法（保意图、最小侵入、零热路径反射）】
    //   在 LocalFixesMod 构造期（早于 CompatibilityManager..cctor）对 RavenDroneCompatibility.Apply 挂 Prefix：
    //   仅当确认「旧 2 签名均不存在、Apply IL 仍引用旧方法名 IsIndexedPhysicalSourceValid、且新版 7 处目标与原静态辅助成员全部匹配」时，
    //   按原 Apply 初始化 sourceThing/taskKind/fillRequest 字段、复用原方法挂载 5 处未变补丁，并通过强类型静态委托分别适配
    //   IsPhysicalCandidate(Thing, Map, ThingDef)（将 __2 映射给 CheckCandidate）与 5 参 VanillaStorageCapacity（转发 LimitReceiverCapacity 并夹紧 __3）；
    //   任一步骤异常则按已挂清单精确 Unpatch 回滚并 return true 交回原逻辑。
    //
    // 【自动让路】
    //   · 独立开关 magicStorageRavenDroneV119Compat 关闭 → 不安装；
    //   · MagicStorage 或 ZuoYao.RavenRace 任一缺失、或旧 2 方法仍在（旧版渡鸦）、或 MagicStorage 自己已改版不再引用
    //     "IsIndexedPhysicalSourceValid" → 自动让路，绝不重复挂载或破坏原版更新。
    // ==========================================================================
    internal static class MagicStorageRavenDroneCompatFix
    {
        private delegate void CheckCandidateHandler(Thing thing, ThingDef requiredDef, ref bool result);
        private delegate void LimitReceiverHandler(Map map, IntVec3 cell, ThingDef thingDef, int reserved, ref int result);

        private static bool installed;

        private static Type taskType;
        private static FieldInfo sourceThingField;
        private static FieldInfo taskKindField;
        private static FieldInfo compatSourceField;
        private static FieldInfo compatKindField;
        private static FieldInfo fillRequestField;
        private static object fillRequestValue;

        private static MethodInfo isInPlayerStorageMethod;
        private static MethodInfo isPhysicalCandidateMethod;
        private static MethodInfo canCommitPickupTaskMethod;
        private static MethodInfo dispatchCanUseGroupMethod;
        private static MethodInfo finderCanUseGroupMethod;
        private static MethodInfo isDropoffValidMethod;
        private static MethodInfo vanillaStorageCapacity5Method;

        private static MethodInfo origIncludeShelfMethod;
        private static MethodInfo origCheckPickupMethod;
        private static MethodInfo origIncludeReceiverMethod;
        private static CheckCandidateHandler origCheckCandidate;
        private static LimitReceiverHandler origLimitReceiver;

        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type compatType = StartupTypeCache.FindType("MagicStorage.RavenDroneCompatibility");
            if (compatType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】未找到 MagicStorage.RavenDroneCompatibility（Magic Storage 未启用或已移除该兼容类），跳过。");
                return;
            }

            MethodInfo applyMethod = AccessTools.Method(compatType, "Apply", new[] { typeof(Harmony) }, null);
            if (applyMethod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】未找到 RavenDroneCompatibility.Apply(Harmony)，自动让路。");
                return;
            }

            Type utilityType = StartupTypeCache.FindType("RavenRace.Features.Drone.Hauling.DroneThingSourceUtility");
            Type finderType = StartupTypeCache.FindType("RavenRace.Features.Drone.Hauling.DroneHaulTaskFinder");
            Type dispatchType = StartupTypeCache.FindType("RavenRace.Features.Drone.Hauling.DroneDispatchIndex");
            Type managerType = StartupTypeCache.FindType("RavenRace.Features.Drone.Hauling.MapComponent_DroneManager");
            taskType = StartupTypeCache.FindType("RavenRace.Features.Drone.Hauling.DroneHaulTask");
            if (utilityType == null || finderType == null || dispatchType == null || managerType == null || taskType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】未检测到渡鸦无人机物流核心类型（ZuoYao.RavenRace 未启用或已大改），跳过。");
                return;
            }

            // 1. 让路判定：旧版两签名只要存在任一个，说明无需接管。
            MethodInfo legacyIsValid = AccessTools.DeclaredMethod(finderType, "IsIndexedPhysicalSourceValid", new[] { typeof(Thing), typeof(ThingDef) }, null);
            MethodInfo legacyCap3 = AccessTools.DeclaredMethod(finderType, "VanillaStorageCapacity", new[] { typeof(IntVec3), typeof(ThingDef), typeof(int) }, null);
            if (legacyIsValid != null || legacyCap3 != null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】检测到渡鸦仍提供旧版物流签名，自动让路交由 MagicStorage 原兼容执行。");
                return;
            }

            // 2. 让路判定：MagicStorage 作者若已自行去掉对 "IsIndexedPhysicalSourceValid" 的硬编码探测，说明上游已适配。
            if (!MethodUsesStringLiteral(applyMethod, "IsIndexedPhysicalSourceValid"))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】MagicStorage.RavenDroneCompatibility.Apply 已自行升级不再依赖旧签名，自动让路。");
                return;
            }

            // 3. 验证新版目标与 MagicStorage 原类静态辅助成员。
            if (!ResolveAllMembers(compatType, utilityType, finderType, dispatchType, managerType))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】渡鸦 v1.1.9 或 MagicStorage 兼容成员签名已再度变化，保守让路交给上游自处理。");
                return;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                applyMethod,
                prefix: new HarmonyMethod(typeof(MagicStorageRavenDroneCompatFix), nameof(ApplyPrefix)));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】已挂载 MagicStorage × 渡鸦无人机 v1.1.9 兼容接管前哨（待 CompatibilityManager 启动时应用）。");
        }

        /// <summary>解析并校验渡鸦 v1.1.9 新目标与 MagicStorage 原兼容类静态成员。</summary>
        private static bool ResolveAllMembers(Type compatType, Type utilityType, Type finderType, Type dispatchType, Type managerType)
        {
            sourceThingField = AccessTools.Field(taskType, "SourceThing");
            taskKindField = AccessTools.Field(taskType, "Kind");
            if (sourceThingField == null || sourceThingField.FieldType != typeof(Thing))
            {
                return false;
            }
            if (taskKindField == null || !taskKindField.FieldType.IsEnum || !Enum.IsDefined(taskKindField.FieldType, "FillRequest"))
            {
                return false;
            }
            fillRequestValue = Enum.Parse(taskKindField.FieldType, "FillRequest");

            FieldInfo finderMapField = AccessTools.Field(finderType, "map");
            if (finderMapField == null || finderMapField.FieldType != typeof(Map))
            {
                return false;
            }

            isInPlayerStorageMethod = AccessTools.DeclaredMethod(utilityType, "IsInPlayerStorage", new[] { typeof(Thing) }, null);
            isPhysicalCandidateMethod = AccessTools.DeclaredMethod(utilityType, "IsPhysicalCandidate", new[] { typeof(Thing), typeof(Map), typeof(ThingDef) }, null);
            canCommitPickupTaskMethod = AccessTools.DeclaredMethod(managerType, "CanCommitPickupTask", new[] { taskType }, null);
            dispatchCanUseGroupMethod = AccessTools.DeclaredMethod(dispatchType, "CanUseVanillaStorageGroup", new[] { typeof(SlotGroup) }, null);
            finderCanUseGroupMethod = AccessTools.DeclaredMethod(finderType, "CanUseVanillaStorageGroup", new[] { typeof(SlotGroup), typeof(ThingDef) }, null);
            isDropoffValidMethod = AccessTools.DeclaredMethod(managerType, "IsVanillaStorageDropoffValid", new[] { taskType, typeof(ThingDef) }, null);
            vanillaStorageCapacity5Method = FindFiveArgVanillaStorageCapacity(finderType);

            if (!ReturnsType(isInPlayerStorageMethod, typeof(bool))
                || !ReturnsType(isPhysicalCandidateMethod, typeof(bool))
                || !ReturnsType(canCommitPickupTaskMethod, typeof(bool))
                || !ReturnsType(dispatchCanUseGroupMethod, typeof(bool))
                || !ReturnsType(finderCanUseGroupMethod, typeof(bool))
                || !ReturnsType(isDropoffValidMethod, typeof(bool))
                || !ReturnsType(vanillaStorageCapacity5Method, typeof(int))
                || vanillaStorageCapacity5Method.IsStatic)
            {
                return false;
            }

            compatSourceField = AccessTools.Field(compatType, "sourceThing");
            compatKindField = AccessTools.Field(compatType, "taskKind");
            fillRequestField = AccessTools.Field(compatType, "fillRequest");
            if (compatSourceField == null || compatKindField == null || fillRequestField == null)
            {
                return false;
            }

            origIncludeShelfMethod = AccessTools.DeclaredMethod(compatType, "IncludeShelf", new[] { typeof(Thing), typeof(bool).MakeByRefType() }, null);
            origCheckPickupMethod = AccessTools.DeclaredMethod(compatType, "CheckPickup", new[] { typeof(object), typeof(bool).MakeByRefType() }, null);
            origIncludeReceiverMethod = AccessTools.DeclaredMethod(compatType, "IncludeReceiver", new[] { typeof(IEnumerable<CodeInstruction>) }, null);
            MethodInfo checkCandidateMethod = AccessTools.DeclaredMethod(compatType, "CheckCandidate", new[] { typeof(Thing), typeof(ThingDef), typeof(bool).MakeByRefType() }, null);
            MethodInfo limitReceiverMethod = AccessTools.DeclaredMethod(compatType, "LimitReceiverCapacity", new[] { typeof(Map), typeof(IntVec3), typeof(ThingDef), typeof(int), typeof(int).MakeByRefType() }, null);
            if (origIncludeShelfMethod == null || origCheckPickupMethod == null || origIncludeReceiverMethod == null
                || checkCandidateMethod == null || limitReceiverMethod == null)
            {
                return false;
            }

            try
            {
                origCheckCandidate = (CheckCandidateHandler)Delegate.CreateDelegate(typeof(CheckCandidateHandler), checkCandidateMethod);
                origLimitReceiver = (LimitReceiverHandler)Delegate.CreateDelegate(typeof(LimitReceiverHandler), limitReceiverMethod);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【105】绑定 MagicStorage 原委托失败：" + ex.Message);
                return false;
            }

            return true;
        }

        /// <summary>接管 RavenDroneCompatibility.Apply，桥接新版签名并在失败时全量回滚。</summary>
        private static bool ApplyPrefix(Harmony harmony)
        {
            if (!LocalFixesMod.IsFixEnabled("magicStorageRavenDroneV119Compat")
                || harmony == null
                || origCheckCandidate == null
                || origLimitReceiver == null
                || compatSourceField == null
                || compatKindField == null
                || fillRequestField == null)
            {
                return true;
            }

            List<KeyValuePair<MethodBase, MethodInfo>> applied = new List<KeyValuePair<MethodBase, MethodInfo>>();
            try
            {
                compatSourceField.SetValue(null, sourceThingField);
                compatKindField.SetValue(null, taskKindField);
                fillRequestField.SetValue(null, fillRequestValue);
                MethodInfo checkCandidateAdapter = AccessTools.Method(typeof(MagicStorageRavenDroneCompatFix), nameof(CheckCandidateV119), null, null);
                MethodInfo limitAdapter = AccessTools.Method(typeof(MagicStorageRavenDroneCompatFix), nameof(LimitReceiverCapacityV119), null, null);

                PatchWithRecord(harmony, applied, isPhysicalCandidateMethod, postfix: checkCandidateAdapter);
                PatchWithRecord(harmony, applied, canCommitPickupTaskMethod, postfix: origCheckPickupMethod);
                PatchWithRecord(harmony, applied, isInPlayerStorageMethod, postfix: origIncludeShelfMethod);
                PatchWithRecord(harmony, applied, vanillaStorageCapacity5Method, postfix: limitAdapter);
                PatchWithRecord(harmony, applied, dispatchCanUseGroupMethod, transpiler: origIncludeReceiverMethod);
                PatchWithRecord(harmony, applied, finderCanUseGroupMethod, transpiler: origIncludeReceiverMethod);
                PatchWithRecord(harmony, applied, isDropoffValidMethod, transpiler: origIncludeReceiverMethod);

                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【105】已完成 MagicStorage × 渡鸦无人机 v1.1.9 全 7 条物流兼容补丁挂载（IsPhysicalCandidate + 5 参 VanillaStorageCapacity 已桥接），消除兼容失败红字并恢复补给架/接收器联动。");
                return false;
            }
            catch (Exception ex)
            {
                for (int i = applied.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        harmony.Unpatch(applied[i].Key, applied[i].Value);
                    }
                    catch (Exception)
                    {
                        // 回滚单条解绑失败不阻断其余补丁继续清理。
                    }
                }
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【105】接管安装失败，已全量回滚并交回原兼容方法：" + ex.Message);
                return true;
            }
        }

        /// <summary>挂载单条 Harmony 补丁并记入已挂列表以便异常回滚。</summary>
        private static void PatchWithRecord(
            Harmony harmony,
            List<KeyValuePair<MethodBase, MethodInfo>> applied,
            MethodInfo target,
            MethodInfo postfix = null,
            MethodInfo transpiler = null)
        {
            harmony.Patch(
                target,
                postfix: postfix != null ? new HarmonyMethod(postfix) : null,
                transpiler: transpiler != null ? new HarmonyMethod(transpiler) : null);
            applied.Add(new KeyValuePair<MethodBase, MethodInfo>(target, postfix ?? transpiler));
        }

        /// <summary>将 IsPhysicalCandidate 的第 3 参数 requiredDef 映射回原 CheckCandidate。</summary>
        private static void CheckCandidateV119(Thing __0, ThingDef __2, ref bool __result)
        {
            if (__result && origCheckCandidate != null)
            {
                origCheckCandidate(__0, __2, ref __result);
            }
        }

        /// <summary>转发 5 参 VanillaStorageCapacity 至 LimitReceiverCapacity 并夹紧 out stackSpace。</summary>
        private static void LimitReceiverCapacityV119(Map ___map, IntVec3 __0, ThingDef __1, int __2, ref int __3, ref int __result)
        {
            if (__result > 0 && origLimitReceiver != null)
            {
                origLimitReceiver(___map, __0, __1, __2, ref __result);
                if (__3 > __result)
                {
                    __3 = __result;
                }
            }
        }

        /// <summary>精确查找渡鸦 v1.1.9 的 5 参实例方法 VanillaStorageCapacity。</summary>
        private static MethodInfo FindFiveArgVanillaStorageCapacity(Type finderType)
        {
            MethodInfo[] methods = finderType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (!string.Equals(m.Name, "VanillaStorageCapacity", StringComparison.Ordinal))
                {
                    continue;
                }
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 5)
                {
                    continue;
                }
                if (ps[0].ParameterType == typeof(IntVec3)
                    && ps[1].ParameterType == typeof(ThingDef)
                    && ps[2].ParameterType == typeof(int)
                    && ps[3].ParameterType == typeof(int).MakeByRefType()
                    && ps[4].ParameterType == typeof(SlotGroup))
                {
                    return m;
                }
            }
            return null;
        }

        /// <summary>检查方法非空且返回类型与预期一致。</summary>
        private static bool ReturnsType(MethodInfo m, Type expected)
        {
            return m != null && m.ReturnType == expected;
        }

        /// <summary>扫描方法 IL 判断是否仍包含指定字符串常量引用。</summary>
        private static bool MethodUsesStringLiteral(MethodBase method, string literal)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> insn in PatchProcessor.ReadMethodBody(method))
                {
                    if (insn.Key == OpCodes.Ldstr && string.Equals(insn.Value as string, literal, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【105】读取 Apply IL 时出错，保守让路：" + ex.Message);
            }
            return false;
        }
    }
}
