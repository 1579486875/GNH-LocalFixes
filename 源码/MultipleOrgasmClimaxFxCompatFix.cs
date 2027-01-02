// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【119】修复 MultipleOrgasm 与 ClimaxFX 冲突导致高潮条卡 100 及每秒 60 次无限喷水
    // ==========================================================================
    //
    // 【症状】（2027-01-01 群友实机反馈与群聊图实证）
    //   当 vegapnk.multipleorgasm（RJW多重高潮）与 fio.rjwclimaxfx（高潮特效）同时启用时，
    //   女性高潮后会触发"超级大喷"：高潮条长期卡在 100 / 100 不降，喷水动画每帧无限循环。
    //
    // 【根因（反编译两模组源码实证）】
    //   1) RJW 原版 SetupOrgasmTicks() 将 orgasmstick 固定设为 180；当 sex_ticks <= orgasmstick 时，
    //      JobDriver_Sex.SexTick() 会在每一 Tick 调用 Orgasm()，同时 OrgasmProgress = 1.0 (100/100)；
    //   2) MultipleOrgasm 的 Patch_HeatedUp.HeatUpPawn(pawn, sexInstance) 默认将
    //      MultipleOrgasmsSettings.min_ticks_to_orgasm 设为 180f，把 sex_ticks 缩放并钳底至 180
    //      （刚好等于 orgasmstick），却未同步更新 orgasmStartTick。结果：每 Tick 进入 Orgasm() ->
    //      SetupOrgasmTicks() 刚算新值 -> Postfix 再次钳回 180 -> 下一 Tick 继续 Orgasm() -> 卡 100 死循环；
    //   3) ClimaxFX.RJWHook.Orgasm_Prefix / Orgasm_Postfix 仅判断 sex_ticks <= orgasmstick 就无条件
    //      ClimaxEffects.Play(...)，没有任何同角色帧间隔节流，从而被连环重入放大为每秒 60 次喷水。
    //
    // 【修法（保意图，双端独立闭环）】
    //   1) MultipleOrgasm 端（若在场）：接管 HeatUpPawn 与 DrainPawn（若原逻辑自身已含 >= orgasmstick + 1
    //      保底则自动让路）。完整保留 mo_heated_up / mo_drained 严重度增量及男女扶他加速/减速设置，
    //      仅改按"距高潮阈值的有效行程 (sex_ticks - orgasmstick)"缩放后加回 orgasmstick，保底不低于
    //      Math.Max((int)min_ticks_to_orgasm, orgasmstick + 30)，并同步更新 orgasmStartTick = Math.Max(orgasmStartTick, sex_ticks)，
    //      既保留多重高潮加速快感（最快 0.5 秒一次），又彻底根除卡 100 死循环与负进度；
    //   2) ClimaxFX 端（若在场）：在 ClimaxFX.RJWHook.Orgasm_Prefix 上挂载高顺位 Postfix，记录每个
    //      pawn.thingIDNumber 上次放行播放特效的 TicksGame；同角色距离上次特效 < 30 ticks（0.5 秒）时
    //      强制将 __state 置为 false 并清空 RJWHook.current，防止任何未知来源高频触发 Orgasm() 时喷爆画面；
    //      真实高潮间隔 >= 30 ticks 时 100% 原样播放高潮与喷水特效。
    //
    // 【自动让路】
    //   · 独立开关 multipleOrgasmClimaxFxCompat 关闭 → 不安装，补丁内亦二次核对开关；
    //   · 两个模组各自独立探测：未启用的一侧自动跳过，任意一侧改版移除对应符号即安静让路。
    // ==========================================================================
    internal static class MultipleOrgasmClimaxFxCompatFix
    {
        private const int SafeMinTicksAboveThreshold = 30;
        private const int MinClimaxFxIntervalTicks = 30;
        private const int RecentTickCachePruneLimit = 512;

        private static bool installed;
        private static readonly LocalFixesMod.FastToggle s_toggle =
            new LocalFixesMod.FastToggle("multipleOrgasmClimaxFxCompat");

        // MultipleOrgasm 端缓存
        private static FieldInfo s_moSexTicksField;
        private static FieldInfo s_moOrgasmStickField;
        private static FieldInfo s_moOrgasmStartTickField;
        private static FieldInfo s_moOrgasmsField;
        private static FieldInfo s_moMinTicksField;
        private static FieldInfo s_moHeatUpStepField;
        private static FieldInfo s_moDrainStepField;
        private static MethodInfo s_getHeatedUpMethod;
        private static MethodInfo s_getDrainedMethod;

        // ClimaxFX 端缓存（使用并发字典防 RimMT 等并行链路下多角色同时高潮竞态）
        private static FieldInfo s_cfxCurrentField;
        private static readonly ConcurrentDictionary<int, int> s_lastCfxPlayTick = new ConcurrentDictionary<int, int>();

        /// <summary>安装 MultipleOrgasm 卡 100 修复与 ClimaxFX 喷水节流护栏（幂等）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            bool hookedMo = TryInstallMultipleOrgasmGuard();
            bool hookedCfx = TryInstallClimaxFxThrottle();

            if (!hookedMo && !hookedCfx)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】未检测到 MultipleOrgasm 或 ClimaxFX 对应目标，跳过（自动让路）。");
            }
        }

        private static bool TryInstallMultipleOrgasmGuard()
        {
            Type patchType = StartupTypeCache.FindType("Multipleorgasm.Patches.Patch_HeatedUp");
            if (patchType == null)
            {
                return false;
            }
            Type settingsType = StartupTypeCache.FindType("Multipleorgasm.Settings.MultipleOrgasmsSettings");
            Type sexType = StartupTypeCache.FindType("rjw.JobDriver_Sex");
            if (settingsType == null || sexType == null)
            {
                return false;
            }

            s_moSexTicksField = AccessTools.Field(sexType, "sex_ticks");
            s_moOrgasmStickField = AccessTools.Field(sexType, "orgasmstick");
            s_moOrgasmStartTickField = AccessTools.Field(sexType, "orgasmStartTick");
            s_moOrgasmsField = AccessTools.Field(sexType, "orgasms");
            s_moMinTicksField = AccessTools.Field(settingsType, "min_ticks_to_orgasm");
            s_moHeatUpStepField = AccessTools.Field(settingsType, "heatup_severity_increase_per_orgasm");
            s_moDrainStepField = AccessTools.Field(settingsType, "drained_severity_increase_per_orgasm");
            s_getHeatedUpMethod = AccessTools.Method(patchType, "GetHeatedUpHediff", new[] { typeof(Pawn) });
            s_getDrainedMethod = AccessTools.Method(patchType, "GetDrainedHediff", new[] { typeof(Pawn) });

            MethodInfo mHeatUp = AccessTools.Method(patchType, "HeatUpPawn", new[] { typeof(Pawn), sexType });
            MethodInfo mDrain = AccessTools.Method(patchType, "DrainPawn", new[] { typeof(Pawn), sexType });

            if (s_moSexTicksField == null || s_moOrgasmStickField == null || s_moOrgasmStartTickField == null
                || s_moOrgasmsField == null || s_moMinTicksField == null || s_moHeatUpStepField == null
                || s_moDrainStepField == null || s_getHeatedUpMethod == null || s_getDrainedMethod == null
                || mHeatUp == null || mDrain == null
                || !s_moMinTicksField.IsStatic || !s_moHeatUpStepField.IsStatic || !s_moDrainStepField.IsStatic)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】Multipleorgasm 字段或方法签名已变更，跳过 MultipleOrgasm 端（自动让路）。");
                return false;
            }

            if (AlreadyHandlesOrgasmStickInHeatUp(mHeatUp))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】检测到上游 Multipleorgasm.HeatUpPawn 已自带 orgasmstick/orgasmStartTick 处理，自动让路。");
                return false;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                mHeatUp,
                prefix: new HarmonyMethod(typeof(MultipleOrgasmClimaxFxCompatFix), "HeatUpPawn_Prefix"));
            LocalFixesMod.HarmonyInstance.Patch(
                mDrain,
                prefix: new HarmonyMethod(typeof(MultipleOrgasmClimaxFxCompatFix), "DrainPawn_Prefix"));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】已接管 MultipleOrgasm 加速/减速高潮算法（保持 sex_ticks > orgasmstick 且同步校准 orgasmStartTick，消除卡 100 死循环）。");
            return true;
        }

        private static bool TryInstallClimaxFxThrottle()
        {
            Type rjwHookType = StartupTypeCache.FindType("ClimaxFX.RJWHook");
            if (rjwHookType == null)
            {
                return false;
            }

            s_cfxCurrentField = AccessTools.Field(rjwHookType, "current");
            MethodInfo mOrgasmPrefix = AccessTools.Method(rjwHookType, "Orgasm_Prefix");
            if (s_cfxCurrentField == null || !s_cfxCurrentField.IsStatic || mOrgasmPrefix == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】ClimaxFX.RJWHook.Orgasm_Prefix 签名已变更，跳过 ClimaxFX 端（自动让路）。");
                return false;
            }

            ParameterInfo[] ps = mOrgasmPrefix.GetParameters();
            if (ps == null || ps.Length < 2 || !ps[1].ParameterType.IsByRef || ps[1].ParameterType.GetElementType() != typeof(bool))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】ClimaxFX.RJWHook.Orgasm_Prefix 参数签名不符预期，跳过（自动让路）。");
                return false;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                mOrgasmPrefix,
                postfix: new HarmonyMethod(typeof(MultipleOrgasmClimaxFxCompatFix), "ClimaxFxOrgasmPrefix_GuardPostfix"));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【119】已安装 ClimaxFX 高潮特效帧间隔节流（同角色 < 30 ticks 不重复播放，杜绝 60 FPS 无限喷水）。");
            return true;
        }

        /// <summary>扫描上游 HeatUpPawn 的 IL 指令，确认其尚未访问 orgasmstick/orgasmStartTick；若已处理则自动让路。</summary>
        private static bool AlreadyHandlesOrgasmStickInHeatUp(MethodInfo mHeatUp)
        {
            try
            {
                List<CodeInstruction> il = PatchProcessor.GetCurrentInstructions(mHeatUp);
                if (il == null)
                {
                    return false;
                }
                for (int i = 0; i < il.Count; i++)
                {
                    OpCode op = il[i].opcode;
                    if ((op == OpCodes.Ldfld || op == OpCodes.Ldflda || op == OpCodes.Stfld)
                        && (ReferenceEquals(il[i].operand, s_moOrgasmStickField)
                            || ReferenceEquals(il[i].operand, s_moOrgasmStartTickField)))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // 探测失败时不阻断修复安装
            }
            return false;
        }

        /// <summary>检查 119 号开关是否启用（走无锁热路径缓存）；关闭时保持双模组原样逻辑。</summary>
        private static bool IsEnabled()
        {
            return s_toggle.IsEnabled();
        }

        /// <summary>安全替代 HeatUpPawn：按有效高潮行程缩放并确保严格高于 orgasmstick，同步校准起点。</summary>
        private static bool HeatUpPawn_Prefix(Pawn pawn, object sexInstance)
        {
            if (!IsEnabled() || pawn == null || sexInstance == null)
            {
                return true;
            }

            try
            {
                Hediff hediff = s_getHeatedUpMethod.Invoke(null, new object[] { pawn }) as Hediff;
                if (hediff == null)
                {
                    return true;
                }

                int orgasms = (int)s_moOrgasmsField.GetValue(sexInstance);
                if (orgasms > 0 && hediff.Severity < 1f)
                {
                    float step = (float)s_moHeatUpStepField.GetValue(null);
                    hediff.Severity += step;
                }

                int orgasmStick = (int)s_moOrgasmStickField.GetValue(sexInstance);
                int curSexTicks = (int)s_moSexTicksField.GetValue(sexInstance);
                int startTick = (int)s_moOrgasmStartTickField.GetValue(sexInstance);
                float minSetting = (float)s_moMinTicksField.GetValue(null);

                float mult = Math.Max(1f - hediff.Severity, 0.25f);
                int span = Math.Max(curSexTicks - orgasmStick, SafeMinTicksAboveThreshold);
                int scaledTicks = orgasmStick + (int)(span * mult);

                // 确保绝对严格大于 orgasmstick，同时若玩家把最小 tick 调大于阈值+30 也一并尊重
                int floorTicks = Math.Max((int)minSetting, orgasmStick + SafeMinTicksAboveThreshold);
                if (scaledTicks < floorTicks)
                {
                    scaledTicks = floorTicks;
                }

                s_moSexTicksField.SetValue(sexInstance, scaledTicks);
                int minStart = Math.Max(scaledTicks, orgasmStick + 1);
                if (startTick < minStart)
                {
                    s_moOrgasmStartTickField.SetValue(sexInstance, minStart);
                }
                return false;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【119】HeatUpPawn 兼容计算异常，回退原实现：" + ex.Message);
                return true;
            }
        }

        /// <summary>安全替代 DrainPawn：拉长 sex_ticks 时同步抬高 orgasmStartTick，防止高潮进度跌成负数。</summary>
        private static bool DrainPawn_Prefix(Pawn pawn, object sexInstance)
        {
            if (!IsEnabled() || pawn == null || sexInstance == null)
            {
                return true;
            }

            try
            {
                Hediff hediff = s_getDrainedMethod.Invoke(null, new object[] { pawn }) as Hediff;
                if (hediff == null)
                {
                    return true;
                }

                int orgasms = (int)s_moOrgasmsField.GetValue(sexInstance);
                if (orgasms > 0 && hediff.Severity < 1f)
                {
                    float step = (float)s_moDrainStepField.GetValue(null);
                    hediff.Severity += step;
                }

                int orgasmStick = (int)s_moOrgasmStickField.GetValue(sexInstance);
                int curSexTicks = (int)s_moSexTicksField.GetValue(sexInstance);
                int startTick = (int)s_moOrgasmStartTickField.GetValue(sexInstance);

                float mult = 1f + hediff.Severity;
                int span = Math.Max(curSexTicks - orgasmStick, SafeMinTicksAboveThreshold);
                int scaledTicks = orgasmStick + (int)(span * mult);

                s_moSexTicksField.SetValue(sexInstance, scaledTicks);
                if (startTick < scaledTicks)
                {
                    s_moOrgasmStartTickField.SetValue(sexInstance, scaledTicks);
                }
                return false;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【119】DrainPawn 兼容计算异常，回退原实现：" + ex.Message);
                return true;
            }
        }

        /// <summary>拦截 ClimaxFX.RJWHook.Orgasm_Prefix：同一角色 30 ticks 内不可重复播放特效。</summary>
        private static void ClimaxFxOrgasmPrefix_GuardPostfix(JobDriver __0, ref bool __1)
        {
            if (!IsEnabled() || !__1 || __0 == null || __0.pawn == null)
            {
                return;
            }
            if (s_cfxCurrentField != null && s_cfxCurrentField.GetValue(null) == null)
            {
                // Orgasm_Prefix 已自行判断无需播放（如戴套/屏蔽/未选模式）
                return;
            }

            TickManager tm = Find.TickManager;
            if (tm == null)
            {
                return;
            }
            int now = tm.TicksGame;
            int pawnId = __0.pawn.thingIDNumber;

            int prev;
            if (s_lastCfxPlayTick.TryGetValue(pawnId, out prev))
            {
                int delta = now - prev;
                if (delta >= 0 && delta < MinClimaxFxIntervalTicks)
                {
                    __1 = false;
                    if (s_cfxCurrentField != null)
                    {
                        s_cfxCurrentField.SetValue(null, null);
                    }
                    return;
                }
                // 若读档或新开局导致 TicksGame 回退（delta < 0），清理旧局残留以免误判
                if (delta < 0)
                {
                    s_lastCfxPlayTick.Clear();
                }
            }

            if (s_lastCfxPlayTick.Count > RecentTickCachePruneLimit)
            {
                s_lastCfxPlayTick.Clear();
            }
            s_lastCfxPlayTick[pawnId] = now;
        }
    }
}
