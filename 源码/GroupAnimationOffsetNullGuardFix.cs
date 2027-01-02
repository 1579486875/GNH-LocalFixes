// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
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
    // 【111】Rimworld-Animations 缺 offsetDefs 动画触发空引用导致任务中断
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机日志 L2861 / L2875）
    //   1) 播放未配置 <offsetDefs> 的组动画（如 FPA FantasyPornAnimation、精液射手等）时，
    //      JobDriver_RandomRape / GameComponent_DoggyWalk.GameComponentTick 必抛空引用：
    //        System.NullReferenceException: Object reference not set to an instance of an object.
    //          at Rimworld_Animations.GroupAnimationDef.GetOffset(Int32 actor, Pawn pawn, Nullable`1& position, Nullable`1& rotation) [0x71]
    //          at Rimworld_Animations.CompExtendedAnimator.PlayGroupAnimation(...)
    //          at Rimworld_Animations.AnimationUtility.StartGroupAnimation(...)
    //      直接导致强奸/性行为任务异常中断或 DoggyWalk 每帧刷红字报错。
    //
    // 【根因（Rimworld-Animations.dll 反编译 + IL 实证）】
    //   GroupAnimationDef.GetOffset 的 IL（0x003C~0x0052）为：
    //     ldarg.0 -> ldfld offsetDefs -> ldarg.1 -> callvirt get_Item
    //     -> ldarg.2 -> ldloca.s V_1 -> callvirt AnimationOffsetDef.FindOffset
    //     -> stloc.2 -> ldloc.2 -> brfalse.s <skipLabel>
    //   对仅在默认位置播放而不写 <offsetDefs> 的 2,310 个 GroupAnimationDef（含 FPA 绝大多数动画），
    //   反序列化后 offsetDefs 为 null；或当 offsetDefs.Count <= actor 或对应 AnimationOffsetDef.offsets 为 null 时，
    //   FindOffset 内部直接 foreach offsets，立刻抛出 NullReferenceException。
    //
    // 【修法（精确 4 条 IL 注入、零破坏、100% 兼容 DynamicAnimationOffsets）】
    //   使用 Harmony Transpiler 在 GetOffset 访问 offsetDefs[actor].FindOffset 之前注入一次判空校验：
    //     ldarg.0 / ldarg.1 / call SafeHasValidOffsetDef(object, int) / brfalse <skipLabel>
    //   当 offsetDefs 为空、actor 越界、条目为 null 或 AnimationOffsetDef.offsets 为空时，直接跳到 FindOffset
    //   后面的分支（skipLabel），使 position/rotation 保持默认 null 并继续执行后半段的玩家手动偏移与
    //   DynamicAnimationOffsets 的 Prefix/Postfix 锚点缩放逻辑。
    //
    // 【自动让路】
    //   · 独立开关 rjwAnimGroupOffsetNullGuard 关闭 → 不安装；
    //   · 未启用 c0ffee.rimworld.animations → 安静跳过；
    //   · 若上游未来自行在 ldfld offsetDefs 与 get_Item 之间加入分支判空，或方法结构不匹配 →
    //     Transpiler 原样返回指令流并记录日志自动让路。
    // ==========================================================================
    public static class GroupAnimationOffsetNullGuardFix
    {
        private static bool installed;
        private static FieldInfo offsetDefsField;
        private static FieldInfo offsetsField;
        private static Func<object, IList> getOffsetDefsDelegate;
        private static Func<object, IList> getInnerOffsetsDelegate;
        private static bool transpilerSucceeded;

        /// <summary>由开关 rjwAnimGroupOffsetNullGuard 控制，安装 GroupAnimationDef.GetOffset 精确 IL 判空守卫。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;
            transpilerSucceeded = false;

            Type groupAnimType = StartupTypeCache.FindType("Rimworld_Animations.GroupAnimationDef");
            Type animOffsetDefType = StartupTypeCache.FindType("Rimworld_Animations.AnimationOffsetDef");
            if (groupAnimType == null || animOffsetDefType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未检测到 c0ffee.rimworld.animations，跳过 GroupAnimationDef.GetOffset 空引用守卫。");
                return;
            }

            offsetDefsField = AccessTools.Field(groupAnimType, "offsetDefs");
            offsetsField = AccessTools.Field(animOffsetDefType, "offsets");
            if (offsetDefsField == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未找到 GroupAnimationDef.offsetDefs 字段，保守让路。");
                return;
            }

            MethodInfo getOffsetMethod = FindTargetGetOffsetMethod(groupAnimType);
            if (getOffsetMethod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未匹配到 GroupAnimationDef.GetOffset 目标签名，保守让路。");
                return;
            }

            getOffsetDefsDelegate = CompileListFieldGetter(groupAnimType, offsetDefsField);
            if (offsetsField != null)
            {
                getInnerOffsetsDelegate = CompileListFieldGetter(animOffsetDefType, offsetsField);
            }

            MethodInfo transpilerMethod = AccessTools.Method(
                typeof(GroupAnimationOffsetNullGuardFix),
                nameof(Transpiler),
                null,
                null);
            if (transpilerMethod == null)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【111】未找到内部 Transpiler 方法，保守跳过。");
                return;
            }

            try
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    getOffsetMethod,
                    transpiler: new HarmonyMethod(transpilerMethod));
                if (transpilerSucceeded)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】已为 Rimworld_Animations.GroupAnimationDef.GetOffset 注入 offsetDefs/offsets IL 判空守卫；缺失或越界时跳过查询并保留后续动态偏移。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【111】挂载 GroupAnimationDef.GetOffset Transpiler 失败：" + ex.Message);
            }
        }

        /// <summary>精确查找 4 参无返回值的 GroupAnimationDef.GetOffset 方法；签名不符时返回 null。</summary>
        private static MethodInfo FindTargetGetOffsetMethod(Type groupAnimType)
        {
            MethodInfo candidate = AccessTools.Method(
                groupAnimType,
                "GetOffset",
                new[]
                {
                    typeof(int),
                    typeof(Pawn),
                    typeof(Vector3?).MakeByRefType(),
                    typeof(int?).MakeByRefType()
                },
                null);
            if (candidate == null || candidate.ReturnType != typeof(void))
            {
                return null;
            }
            ParameterInfo[] ps = candidate.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType != typeof(int)
                || ps[1].ParameterType != typeof(Pawn)
                || !ps[2].ParameterType.IsByRef
                || ps[2].ParameterType.GetElementType() != typeof(Vector3?)
                || !ps[3].ParameterType.IsByRef
                || ps[3].ParameterType.GetElementType() != typeof(int?))
            {
                return null;
            }
            return candidate;
        }

        /// <summary>为实例字段编译 IList 读取委托，热路径免反射；编译失败时回退到 FieldInfo.GetValue。</summary>
        private static Func<object, IList> CompileListFieldGetter(Type ownerType, FieldInfo field)
        {
            try
            {
                ParameterExpression instParam = Expression.Parameter(typeof(object), "inst");
                Expression fieldAccess = Expression.Field(Expression.Convert(instParam, ownerType), field);
                Expression asList = Expression.TypeAs(fieldAccess, typeof(IList));
                return Expression.Lambda<Func<object, IList>>(asList, instParam).Compile();
            }
            catch
            {
                return obj => field.GetValue(obj) as IList;
            }
        }

        /// <summary>Harmony Transpiler：定位 ldfld offsetDefs 与 FindOffset 后的 brfalse，在其前方注入 4 条 IL 判空指令；未匹配时原样返回以自动让路。</summary>
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            if (offsetDefsField == null)
            {
                return codes;
            }

            MethodInfo safeHelper = AccessTools.Method(
                typeof(GroupAnimationOffsetNullGuardFix),
                nameof(SafeHasValidOffsetDef),
                new[] { typeof(object), typeof(int) },
                null);
            if (safeHelper == null)
            {
                return codes;
            }

            int loadIdx = -1;
            for (int i = 0; i < codes.Count - 1; i++)
            {
                if (codes[i].opcode == OpCodes.Ldarg_0
                    && codes[i + 1].opcode == OpCodes.Ldfld
                    && Equals(codes[i + 1].operand as FieldInfo, offsetDefsField))
                {
                    loadIdx = i;
                    break;
                }
            }

            if (loadIdx < 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未找到 ldfld offsetDefs 指令模式（上游可能已重写 GetOffset），自动让路。");
                return codes;
            }

            // 检查 offsetDefs 读取后至 FindOffset 调用之间是否已包含条件跳转判空；若有则让路。
            int findCallIdx = -1;
            int scanEnd = Math.Min(codes.Count, loadIdx + 16);
            for (int j = loadIdx + 2; j < scanEnd; j++)
            {
                OpCode op = codes[j].opcode;
                if (op == OpCodes.Brfalse || op == OpCodes.Brfalse_S || op == OpCodes.Brtrue || op == OpCodes.Brtrue_S)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】检测到上游 GetOffset 已自带分支判空，自动让路。");
                    return codes;
                }
                if ((op == OpCodes.Callvirt || op == OpCodes.Call)
                    && codes[j].operand is MethodInfo mi
                    && string.Equals(mi.Name, "FindOffset", StringComparison.Ordinal))
                {
                    findCallIdx = j;
                    break;
                }
            }

            if (findCallIdx < 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未在 offsetDefs 后定位到 FindOffset 调用（可能上游已重构），自动让路。");
                return codes;
            }

            Label? skipLabel = null;
            int branchEnd = Math.Min(codes.Count, findCallIdx + 6);
            for (int k = findCallIdx + 1; k < branchEnd; k++)
            {
                OpCode op = codes[k].opcode;
                if ((op == OpCodes.Brfalse || op == OpCodes.Brfalse_S) && codes[k].operand is Label lbl)
                {
                    skipLabel = lbl;
                    break;
                }
            }

            if (!skipLabel.HasValue)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【111】未找到 FindOffset 后的 brfalse 跳过标签，自动让路。");
                return codes;
            }

            CodeInstruction guardEntry = new CodeInstruction(OpCodes.Ldarg_0);
            guardEntry.MoveLabelsFrom(codes[loadIdx]);
            guardEntry.MoveBlocksFrom(codes[loadIdx]);

            List<CodeInstruction> injected = new List<CodeInstruction>(4)
            {
                guardEntry,
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, safeHelper),
                new CodeInstruction(OpCodes.Brfalse, skipLabel.Value)
            };

            codes.InsertRange(loadIdx, injected);
            transpilerSucceeded = true;
            return codes;
        }

        /// <summary>IL 跨程序集调用的判空辅助方法：确认 offsetDefs 非空、actor 未越界且内部 offsets 非空；任一项不满足则返回 false。</summary>
        public static bool SafeHasValidOffsetDef(object groupDef, int actor)
        {
            if (groupDef == null || actor < 0)
            {
                return false;
            }

            IList list = getOffsetDefsDelegate != null
                ? getOffsetDefsDelegate(groupDef)
                : offsetDefsField?.GetValue(groupDef) as IList;
            if (list == null || actor >= list.Count)
            {
                return false;
            }

            object offsetDef = list[actor];
            if (offsetDef == null)
            {
                return false;
            }

            if (getInnerOffsetsDelegate != null)
            {
                IList inner = getInnerOffsetsDelegate(offsetDef);
                if (inner == null || inner.Count == 0)
                {
                    return false;
                }
            }
            else if (offsetsField != null)
            {
                IList inner = offsetsField.GetValue(offsetDef) as IList;
                if (inner == null || inner.Count == 0)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
