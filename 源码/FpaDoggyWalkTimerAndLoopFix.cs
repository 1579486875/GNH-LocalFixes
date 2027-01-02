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
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【118】修复 FantasyPornAnimation 边走边做负高潮计数、动画乒乓重置与高潮后无限续命
    // ==========================================================================
    //
    // 【症状】（2027-01-01 玩家实机截图 + 4 小时流程实证）
    //   1) 边走边做或靠墙做爱时高潮计数跌成负数（如 -14 / -22 / 100）；
    //   2) 伴侣走动停下若切换至其他性爱动画，高潮计数立刻被清零重来且随即被拉回 FPA，乒乓循环；
    //   3) 未开启 RJW 右上角「超频做爱（无限做爱）」按钮时，主导方高潮结束后依旧不停直到人倒地。
    //
    // 【根因（反编译 FPA 0.4.1 与 RJW 1.7 实证）】
    //   1) DoggyUtility.Keep / GameComponent_DoggyWalk.SetClimaxTimers 向上拉高 sex_ticks 时，
    //      未同步提升 orgasmStartTick，导致 OrgasmProgress = 1 - (sex_ticks - orgasmstick)/(orgasmStartTick - orgasmstick) < 0；
    //   2) TickIdle 每 250 ticks 有最高 60% 概率触发 WalkMode.Wander 自动漫游并再次重置 sex_ticks 为 2700；
    //   3) StopWalking -> TrySwitchToOtherPose 先 Remove(pair) 再启动其他动画，不仅调 SetRJWTimers(..., true)
    //      将 ticks_left / sex_ticks / orgasmStartTick / duration 全部重置归零，且 Patch_StartGroupAnimation ->
    //      Notify_AnimationStarted 因 HornyTracker 3000 ticks 缓存把同场性爱再次拉回 Doggy；
    //   4) 高潮触发后 RJW SetupOrgasmTicks 重算出下一轮长 sex_ticks；随后 TickClimax 若 ticks_left > 450
    //      退出 climaxing 回到 TickIdle，TickIdle 首行 KeepJobAlive 又用新版 sex_ticks 反向拔高 ticks_left，
    //      循环续命直到一方倒地。同时 RJW SexGizmo 按钮仅改主导方 neverendingsex，不可干扰超频模式。
    //
    // 【修法（保意图 + 100% 保护超频做爱模式）】
    //   1) IsOverdriveActive(a, b) 实时读取双方 RJW JobDriver_Sex.neverendingsex：
    //      · 超频模式开启时：绝不拦截 KeepJobAlive、Wander、ToWall 与 Notify_AnimationStarted，
    //        仅同步修正 Keep / SetClimaxTimers / TickClimax 的 orgasmStartTick 防负高潮显示；
    //   2) 普通模式（未开超频）下：
    //      · Keep / SetClimaxTimers / TickClimax 同步令 orgasmStartTick = Math.Max(orgasmStartTick, sex_ticks)，
    //        消除负数进度；
    //      · 以每个主导方 JobDriver 实例为键跟踪单场状态（新开性爱自然清零）：
    //        一旦主导方 orgasms > 0（已高潮）或已触发过一次自动漫游（showMessages == false），
    //        禁止再次自动 Wander / KeepJobAlive 反向延长 ticks_left；
    //      · 处于 climaxing 收尾期且主导方已达高潮时，收敛双方过长 ticks_left 至最多 420 ticks（约 7 秒），
    //        留出完整高潮后动画播完即按 RJW 正常退出，不再被拉回 TickIdle 续命；
    //      · TrySwitchToOtherPose 切换姿势时保留当前 ticks_left / sex_ticks / orgasmStartTick / duration
    //        （不重置高潮计数），并标记该场 Job 已主动切出，阻止 Notify_AnimationStarted 再拉回乒乓循环。
    //
    // 【自动让路】
    //   · 独立开关 fpaDoggyWalkTimerAndLoopFix 关闭 → 不安装，钩子内亦二次核对开关；
    //   · 未装 FPA 或 RJW 或核心方法签名已改版 → 缺失成员时仅放行对应模块并在启动日志说明。
    // ==========================================================================
    internal static class FpaDoggyWalkTimerAndLoopFix
    {
        private sealed class SessionState
        {
            internal int AutoWanderCount;
            internal bool SwitchedOutOfFpa;
            internal bool ClimaxEndingLocked;
        }

        private static bool installed;
        private static readonly LocalFixesMod.FastToggle s_toggle =
            new LocalFixesMod.FastToggle("fpaDoggyWalkTimerAndLoopFix");

        [ThreadStatic]
        private static bool s_inTrySwitchToOtherPose;

        private static readonly ConditionalWeakTable<JobDriver, SessionState> s_sessions =
            new ConditionalWeakTable<JobDriver, SessionState>();

        // 静态缓存全部 RJW 与 FPA 反射成员（零热路径反射查找、零 LINQ 分配）
        private static Type s_jobDriverSexType;
        private static Type s_jobDriverInitiatorType;
        private static FieldInfo s_ticksLeftField;
        private static FieldInfo s_sexTicksField;
        private static FieldInfo s_orgasmStickField;
        private static FieldInfo s_orgasmStartTickField;
        private static FieldInfo s_durationField;
        private static FieldInfo s_orgasmsField;
        private static FieldInfo s_neverendingField;

        private static FieldInfo s_pairTopField;
        private static FieldInfo s_pairBottomField;
        private static FieldInfo s_pairClimaxingField;
        private static FieldInfo s_pairOrgasmsAtClimaxField;

        // 编译后零装箱委托（构建失败时自动回退 FieldInfo）
        private static Func<object, int> s_getTicksLeft;
        private static Action<object, int> s_setTicksLeft;
        private static Func<object, int> s_getSexTicks;
        private static Func<object, int> s_getOrgasmStick;
        private static Func<object, int> s_getOrgasmStartTick;
        private static Action<object, int> s_setOrgasmStartTick;
        private static Func<object, int> s_getOrgasms;
        private static Func<object, bool> s_getNeverending;
        private static Func<object, Pawn> s_getPairTop;
        private static Func<object, Pawn> s_getPairBottom;
        private static Action<object, bool> s_setPairClimaxing;
        private static Func<object, int> s_getPairOrgasmsAtClimax;

        /// <summary>安装 FPA 定时器、循环控制与超频模式共存护栏（幂等）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type gcType = StartupTypeCache.FindType("FantasyPornAnimation.GameComponent_DoggyWalk");
            Type utilType = StartupTypeCache.FindType("FantasyPornAnimation.DoggyUtility");
            Type pairType = StartupTypeCache.FindType("FantasyPornAnimation.DoggyPair");
            if (gcType == null || utilType == null || pairType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【118】未检测到 FantasyPornAnimation 边走边做核心类型，跳过（自动让路）。");
                return;
            }

            if (!BindRjwAndPairReflection(pairType))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【118】RJW JobDriver_Sex 或 FPA DoggyPair 字段签名已变更，跳过（自动让路）。");
                return;
            }

            int hooked = 0;

            MethodInfo mKeep = AccessTools.Method(utilType, "Keep");
            if (mKeep != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mKeep,
                    postfix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "Keep_Postfix"));
                hooked++;
            }

            MethodInfo mSetClimaxTimers = AccessTools.Method(gcType, "SetClimaxTimers");
            if (mSetClimaxTimers != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mSetClimaxTimers,
                    postfix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "SetClimaxTimers_Postfix"));
                hooked++;
            }

            MethodInfo mKeepAlive = AccessTools.Method(utilType, "KeepJobAlive", new[] { typeof(Pawn), typeof(Pawn) });
            if (mKeepAlive != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mKeepAlive,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "KeepJobAlive_Prefix"));
                hooked++;
            }

            MethodInfo mTryBegin = AccessTools.Method(gcType, "TryBegin");
            if (mTryBegin != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mTryBegin,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TryBegin_Prefix"));
                hooked++;
            }

            MethodInfo mTrySwitch = AccessTools.Method(gcType, "TrySwitchToOtherPose");
            if (mTrySwitch != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mTrySwitch,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TrySwitchToOtherPose_Prefix"),
                    postfix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TrySwitchToOtherPose_Postfix"),
                    finalizer: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TrySwitchToOtherPose_Finalizer"));
                hooked++;
            }

            MethodInfo mSetTimers = AccessTools.Method(utilType, "SetRJWTimers");
            if (mSetTimers != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mSetTimers,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "SetRJWTimers_Prefix"));
                hooked++;
            }

            MethodInfo mTickClimax = AccessTools.Method(gcType, "TickClimax");
            if (mTickClimax != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mTickClimax,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TickClimax_Prefix"),
                    postfix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "TickClimax_Postfix"));
                hooked++;
            }

            MethodInfo mNotifyStarted = AccessTools.Method(gcType, "Notify_AnimationStarted");
            if (mNotifyStarted != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    mNotifyStarted,
                    prefix: new HarmonyMethod(typeof(FpaDoggyWalkTimerAndLoopFix), "NotifyAnimationStarted_Prefix"));
                hooked++;
            }

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【118】已安装 FantasyPornAnimation 边走边做定时器与循环护栏（挂载 "
                + hooked + " 处）：消除负高潮计数、切姿势重置循环与非超频无限续命，同时 100% 保护超频做爱按钮。");
        }

        /// <summary>一次性反射绑定 RJW JobDriver_Sex 与 FPA DoggyPair 全部所需字段，任一缺失返回 false。</summary>
        private static bool BindRjwAndPairReflection(Type pairType)
        {
            s_jobDriverSexType = StartupTypeCache.FindType("rjw.JobDriver_Sex");
            s_jobDriverInitiatorType = StartupTypeCache.FindType("rjw.JobDriver_SexBaseInitiator");
            if (s_jobDriverSexType == null || s_jobDriverInitiatorType == null)
            {
                return false;
            }

            s_ticksLeftField = AccessTools.Field(s_jobDriverSexType, "ticks_left");
            s_sexTicksField = AccessTools.Field(s_jobDriverSexType, "sex_ticks");
            s_orgasmStickField = AccessTools.Field(s_jobDriverSexType, "orgasmstick");
            s_orgasmStartTickField = AccessTools.Field(s_jobDriverSexType, "orgasmStartTick");
            s_durationField = AccessTools.Field(s_jobDriverSexType, "duration");
            s_orgasmsField = AccessTools.Field(s_jobDriverSexType, "orgasms");
            s_neverendingField = AccessTools.Field(s_jobDriverSexType, "neverendingsex");

            s_pairTopField = AccessTools.Field(pairType, "top");
            s_pairBottomField = AccessTools.Field(pairType, "bottom");
            s_pairClimaxingField = AccessTools.Field(pairType, "climaxing");
            s_pairOrgasmsAtClimaxField = AccessTools.Field(pairType, "orgasmsAtClimax");

            bool ok = s_ticksLeftField != null
                && s_sexTicksField != null
                && s_orgasmStickField != null
                && s_orgasmStartTickField != null
                && s_durationField != null
                && s_orgasmsField != null
                && s_neverendingField != null
                && s_pairTopField != null
                && s_pairBottomField != null
                && s_pairClimaxingField != null
                && s_pairOrgasmsAtClimaxField != null;
            if (!ok)
            {
                return false;
            }

            s_getTicksLeft = BuildGetter<int>(s_ticksLeftField);
            s_setTicksLeft = BuildSetter<int>(s_ticksLeftField);
            s_getSexTicks = BuildGetter<int>(s_sexTicksField);
            s_getOrgasmStick = BuildGetter<int>(s_orgasmStickField);
            s_getOrgasmStartTick = BuildGetter<int>(s_orgasmStartTickField);
            s_setOrgasmStartTick = BuildSetter<int>(s_orgasmStartTickField);
            s_getOrgasms = BuildGetter<int>(s_orgasmsField);
            s_getNeverending = BuildGetter<bool>(s_neverendingField);
            s_getPairTop = BuildGetter<Pawn>(s_pairTopField);
            s_getPairBottom = BuildGetter<Pawn>(s_pairBottomField);
            s_setPairClimaxing = BuildSetter<bool>(s_pairClimaxingField);
            s_getPairOrgasmsAtClimax = BuildGetter<int>(s_pairOrgasmsAtClimaxField);
            return true;
        }

        /// <summary>将指定实例字段一次性编译为强类型只读委托，消除热路径反射装箱。</summary>
        private static Func<object, TVal> BuildGetter<TVal>(FieldInfo field)
        {
            try
            {
                ParameterExpression targetParam = Expression.Parameter(typeof(object), "target");
                UnaryExpression typedTarget = Expression.Convert(targetParam, field.DeclaringType);
                MemberExpression fieldAccess = Expression.Field(typedTarget, field);
                Expression resultExpr = typeof(TVal) == field.FieldType
                    ? (Expression)fieldAccess
                    : Expression.Convert(fieldAccess, typeof(TVal));
                return Expression.Lambda<Func<object, TVal>>(resultExpr, targetParam).Compile();
            }
            catch (Exception)
            {
                return target => (TVal)field.GetValue(target);
            }
        }

        /// <summary>将指定实例字段一次性编译为强类型写入委托，消除热路径反射装箱。</summary>
        private static Action<object, TVal> BuildSetter<TVal>(FieldInfo field)
        {
            try
            {
                ParameterExpression targetParam = Expression.Parameter(typeof(object), "target");
                ParameterExpression valueParam = Expression.Parameter(typeof(TVal), "value");
                UnaryExpression typedTarget = Expression.Convert(targetParam, field.DeclaringType);
                MemberExpression fieldAccess = Expression.Field(typedTarget, field);
                Expression valExpr = typeof(TVal) == field.FieldType
                    ? (Expression)valueParam
                    : Expression.Convert(valueParam, field.FieldType);
                BinaryExpression assign = Expression.Assign(fieldAccess, valExpr);
                return Expression.Lambda<Action<object, TVal>>(assign, targetParam, valueParam).Compile();
            }
            catch (Exception)
            {
                return (target, value) => field.SetValue(target, value);
            }
        }

        /// <summary>检查 118 号开关是否启用（走无锁热路径缓存）；未启用时直接放行不干扰原版行为。</summary>
        private static bool IsEnabled()
        {
            return s_toggle.IsEnabled();
        }

        /// <summary>获取角色当前正在执行的 RJW 性爱 JobDriver 实例；不匹配时返回 null。</summary>
        private static JobDriver GetSexDriver(Pawn p)
        {
            JobDriver cur = p?.jobs?.curDriver;
            if (cur != null && s_jobDriverSexType.IsInstanceOfType(cur))
            {
                return cur;
            }
            return null;
        }

        /// <summary>从配对双方中查找发起方 JobDriver_SexBaseInitiator；均不存在返回 null。</summary>
        private static JobDriver GetInitiatorDriver(Pawn a, Pawn b)
        {
            JobDriver d1 = a?.jobs?.curDriver;
            if (d1 != null && s_jobDriverInitiatorType.IsInstanceOfType(d1))
            {
                return d1;
            }
            JobDriver d2 = b?.jobs?.curDriver;
            if (d2 != null && s_jobDriverInitiatorType.IsInstanceOfType(d2))
            {
                return d2;
            }
            return null;
        }

        /// <summary>按发起方驱动实例获取或创建隔离的会话追踪状态；传入 null 返回 null。</summary>
        private static SessionState GetSession(JobDriver initiator)
        {
            if (initiator == null)
            {
                return null;
            }
            return s_sessions.GetOrCreateValue(initiator);
        }

        /// <summary>检查任一方当前 Job 是否开启了 RJW 超频做爱（neverendingsex）。</summary>
        private static bool IsOverdriveActive(Pawn a, Pawn b)
        {
            JobDriver d1 = GetSexDriver(a);
            if (d1 != null && s_getNeverending(d1))
            {
                return true;
            }
            JobDriver d2 = GetSexDriver(b);
            if (d2 != null && s_getNeverending(d2))
            {
                return true;
            }
            return false;
        }

        /// <summary>读取驱动当前的 orgasms 累计高潮次数；驱动为 null 时返回 0。</summary>
        private static int GetOrgasms(JobDriver sexDriver)
        {
            return sexDriver == null ? 0 : s_getOrgasms(sexDriver);
        }

        /// <summary>确保 orgasmStartTick 不小于 sex_ticks（及至少大于 orgasmstick），杜绝负高潮显示。</summary>
        private static void ClampOrgasmStartTick(JobDriver sexDriver)
        {
            if (sexDriver == null)
            {
                return;
            }
            int sexTicks = s_getSexTicks(sexDriver);
            int startTick = s_getOrgasmStartTick(sexDriver);
            int orgasmStick = s_getOrgasmStick(sexDriver);
            int minRequired = Math.Max(sexTicks, orgasmStick + 1);
            if (startTick < minRequired)
            {
                s_setOrgasmStartTick(sexDriver, minRequired);
            }
        }

        /// <summary>从 FPA DoggyPair 实例提取上位与下位角色；pair 为 null 时双方均输出 null。</summary>
        private static void GetPairPawns(object pair, out Pawn top, out Pawn bottom)
        {
            top = pair == null ? null : s_getPairTop(pair);
            bottom = pair == null ? null : s_getPairBottom(pair);
        }

        /// <summary>DoggyUtility.Keep 提升 sex_ticks 后同步校准 orgasmStartTick（所有模式均适用）。</summary>
        private static void Keep_Postfix(object __0)
        {
            if (!IsEnabled())
            {
                return;
            }
            JobDriver driver = __0 as JobDriver;
            if (driver != null && s_jobDriverSexType.IsInstanceOfType(driver))
            {
                ClampOrgasmStartTick(driver);
            }
        }

        /// <summary>SetClimaxTimers 设置 420+orgasmstick 后同步校准双方 orgasmStartTick（防止瞬间跳负）。</summary>
        private static void SetClimaxTimers_Postfix(object __0)
        {
            if (!IsEnabled() || __0 == null)
            {
                return;
            }
            GetPairPawns(__0, out Pawn top, out Pawn bottom);
            ClampOrgasmStartTick(GetSexDriver(top));
            ClampOrgasmStartTick(GetSexDriver(bottom));
        }

        /// <summary>
        /// 仅在非超频模式且主导方已达高潮（或进入高潮收尾锁定）时，阻止 KeepJobAlive 用新一轮
        /// sex_ticks 把双方 ticks_left 再度拉高无限续命；超频模式完整放行并额外保证不因时间偏小意外提前结束。
        /// </summary>
        private static bool KeepJobAlive_Prefix(Pawn a, Pawn b)
        {
            if (!IsEnabled())
            {
                return true;
            }
            if (IsOverdriveActive(a, b))
            {
                // 保持 KeepJobAlive 原逻辑运行，但确认双方不会变负高潮
                ClampOrgasmStartTick(GetSexDriver(a));
                ClampOrgasmStartTick(GetSexDriver(b));
                return true;
            }

            JobDriver initiator = GetInitiatorDriver(a, b);
            if (initiator == null)
            {
                return true;
            }
            SessionState session = GetSession(initiator);
            if (GetOrgasms(initiator) > 0 || (session != null && session.ClimaxEndingLocked))
            {
                // 主导方已经高潮过了：放任 ticks_left 自然递减至 0 收尾，不再反向续命。
                return false;
            }
            return true;
        }

        /// <summary>
        /// 非超频模式下：禁止主导方已高潮后再次漫游；自动漫游（showMessages==false）同一场最多允许 1 次，
        /// 防止每 250 ticks 抽中散步不停重置为 2700 导致永远不到高潮。玩家主动命令与超频模式全部放行。
        /// </summary>
        private static bool TryBegin_Prefix(object pair, int mode, bool showMessages, ref bool __result)
        {
            if (!IsEnabled() || pair == null)
            {
                return true;
            }
            GetPairPawns(pair, out Pawn top, out Pawn bottom);
            if (IsOverdriveActive(top, bottom))
            {
                return true;
            }

            JobDriver initiator = GetInitiatorDriver(top, bottom);
            if (initiator == null)
            {
                return true;
            }
            SessionState session = GetSession(initiator);
            int orgasms = GetOrgasms(initiator);

            // WalkMode: Ordered=0, ToBed=1, Wander=2, ToWall=3
            bool isAutoBackgroundMove = !showMessages && (mode == 1 || mode == 2);
            bool endingLocked = session != null && session.ClimaxEndingLocked;
            if (endingLocked || (!showMessages && orgasms > 0))
            {
                // 若玩家未锁死收尾且手动点选按钮（showMessages==true）则尊重玩家控制；
                // 对自动巡游或已锁定收尾后的请求，仅高潮瞬间自发 ToWall(3) 且未锁定时才放行。
                if (mode != 3 || endingLocked)
                {
                    __result = false;
                    return false;
                }
            }

            if (isAutoBackgroundMove && session != null)
            {
                if (session.AutoWanderCount >= 1)
                {
                    __result = false;
                    return false;
                }
                session.AutoWanderCount++;
            }

            return true;
        }

        /// <summary>进入动画切换前标记线程重入标志，并为非超频会话锁定已切离边走边做状态（始终放行原方法）。</summary>
        private static void TrySwitchToOtherPose_Prefix(object pair)
        {
            if (!IsEnabled())
            {
                return;
            }
            s_inTrySwitchToOtherPose = true;
            if (pair != null)
            {
                GetPairPawns(pair, out Pawn top, out Pawn bottom);
                if (!IsOverdriveActive(top, bottom))
                {
                    JobDriver initiator = GetInitiatorDriver(top, bottom);
                    SessionState session = GetSession(initiator);
                    if (session != null)
                    {
                        session.SwitchedOutOfFpa = true;
                    }
                }
            }
        }

        /// <summary>动画切换调用正常返回后复位线程内重入标记。</summary>
        private static void TrySwitchToOtherPose_Postfix()
        {
            s_inTrySwitchToOtherPose = false;
        }

        /// <summary>确保即使动画切换内部抛异常也复位重入标记，并将原异常原样透传。</summary>
        private static Exception TrySwitchToOtherPose_Finalizer(Exception __exception)
        {
            s_inTrySwitchToOtherPose = false;
            return __exception;
        }

        /// <summary>
        /// 阻止停步切换其他动画时把 RJW 全部计时器（含 sex_ticks/orgasmStartTick/duration）归零重启：
        /// 超频模式下跳过硬重置以保护已有进度不被清零并维持持续做爱；非超频模式仅保证进行中的场次至少有收尾余量。
        /// </summary>
        private static bool SetRJWTimers_Prefix(Pawn a, Pawn b, int ticks, bool alsoDuration)
        {
            if (!IsEnabled() || !s_inTrySwitchToOtherPose)
            {
                return true;
            }
            if (IsOverdriveActive(a, b))
            {
                // 超频模式下跳过 SetRJWTimers 避免切姿势时将当前高潮计数清零，持续做爱仍由 neverendingsex 驱动
                ClampOrgasmStartTick(GetSexDriver(a));
                ClampOrgasmStartTick(GetSexDriver(b));
                return false;
            }

            // 普通模式从走动停下切去其他动画时，保留双方原有的 ticks_left / sex_ticks / orgasmStartTick / duration；
            // 仅保证还在进行中的未高潮场次不会短于 120 ticks 瞬间突兀断开。
            JobDriver dA = GetSexDriver(a);
            JobDriver dB = GetSexDriver(b);
            if (dA != null)
            {
                int tl = s_getTicksLeft(dA);
                if (tl < 120 && ticks > tl)
                {
                    s_setTicksLeft(dA, Math.Min(ticks, 240));
                }
                ClampOrgasmStartTick(dA);
            }
            if (dB != null)
            {
                int tl = s_getTicksLeft(dB);
                if (tl < 120 && ticks > tl)
                {
                    s_setTicksLeft(dB, Math.Min(ticks, 240));
                }
                ClampOrgasmStartTick(dB);
            }
            return false;
        }

        /// <summary>
        /// 防止 TrySwitchToOtherPose 切到其他动画后，Patch_StartGroupAnimation -> Notify_AnimationStarted
        /// 因 HornyTracker 缓存再次把同场非超频性爱强行切回 Doggy 形成乒乓循环。
        /// </summary>
        private static bool NotifyAnimationStarted_Prefix(List<Pawn> actors)
        {
            if (!IsEnabled() || actors == null || actors.Count != 2)
            {
                return true;
            }
            Pawn a = actors[0];
            Pawn b = actors[1];
            if (IsOverdriveActive(a, b))
            {
                return true;
            }
            JobDriver initiator = GetInitiatorDriver(a, b);
            if (initiator == null)
            {
                return true;
            }
            SessionState session = GetSession(initiator);
            if (session != null && (session.SwitchedOutOfFpa || session.ClimaxEndingLocked || GetOrgasms(initiator) > 0))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// TickClimax 核心防护：
        /// 原版在主导方高潮（val.orgasms &gt; pair.orgasmsAtClimax）后，若 ticks_left &gt; 450 会把
        /// climaxing 设回 false 退回 TickIdle，结果 TickIdle 首行 KeepJobAlive 把 ticks_left
        /// 拉成刚被 SetupOrgasmTicks 重算出的长 sex_ticks 无限续命！
        /// 修法（仅当未开超频时）：在主导方高潮触发后的 TickClimax 阶段，不退出到 TickIdle，
        /// 而是把过长的 ticks_left 温柔收拢在最多 420 ticks（~7 秒播完高潮余韵动画）自然完成本次性爱，
        /// 同时防止收尾 7 秒内再次高潮或出现负高潮条；超频模式则 100% 照常续做。
        /// </summary>
        private static bool TickClimax_Prefix(object pair, out int __state)
        {
            __state = 0;
            if (!IsEnabled() || pair == null)
            {
                return true;
            }
            GetPairPawns(pair, out Pawn top, out Pawn bottom);
            if (IsOverdriveActive(top, bottom))
            {
                return true;
            }

            JobDriver initiator = GetInitiatorDriver(top, bottom);
            if (initiator == null)
            {
                return true;
            }
            int orgasms = GetOrgasms(initiator);
            int orgasmsAtClimax = s_getPairOrgasmsAtClimax(pair);
            if ((orgasmsAtClimax >= 0 && orgasms > orgasmsAtClimax) || orgasms > 0)
            {
                SessionState session = GetSession(initiator);
                if (session != null)
                {
                    session.ClimaxEndingLocked = true;
                }
                JobDriver dTop = GetSexDriver(top);
                JobDriver dBot = GetSexDriver(bottom);
                CapEndingTicksLeft(dTop, 420);
                CapEndingTicksLeft(dBot, 420);
                __state = 1;
            }
            return true;
        }

        /// <summary>高潮倒计时后置：同步校准高潮起点防负数，且对进入结尾的非超频配对保持 climaxing 锁定以正常结束。</summary>
        private static void TickClimax_Postfix(object pair, int __state)
        {
            if (!IsEnabled() || pair == null)
            {
                return;
            }
            GetPairPawns(pair, out Pawn top, out Pawn bottom);
            JobDriver dTop = GetSexDriver(top);
            JobDriver dBot = GetSexDriver(bottom);
            ClampOrgasmStartTick(dTop);
            ClampOrgasmStartTick(dBot);

            if (__state == 1 && !IsOverdriveActive(top, bottom))
            {
                // 确保绝对不会因任何分支被翻回 idle 再无限续做
                s_setPairClimaxing(pair, true);
            }
        }

        /// <summary>将非超频模式下虚高延期的 ticks_left 压低至上限之内，确保高潮动画结束后按时收尾。</summary>
        private static void CapEndingTicksLeft(JobDriver sexDriver, int maxTicks)
        {
            if (sexDriver == null)
            {
                return;
            }
            int cur = s_getTicksLeft(sexDriver);
            if (cur > maxTicks)
            {
                s_setTicksLeft(sexDriver, maxTicks);
            }
        }
    }
}
