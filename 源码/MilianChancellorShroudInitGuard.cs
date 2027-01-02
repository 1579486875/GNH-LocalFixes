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
    // 【84】MilianChancellor（Milian Prototype: Regent Queen 代行者）初始化中断：
    //       新版 AriandelLibrary 把 AL_ShroudPower.CanCast 改为继承成员，Harmony 3 拒绝补丁
    //       → RegentImperium.Initialize 抛 ArgumentException → Compatibility 静态构造半途失败
    // ==========================================================================
    //
    // 【症状】（2026-12-27 06:14 Steam 自动更新 AriandelLibrary/MiliraImperium 后）
    //   正常/quicktest 启动到 StaticConstructorOnStartupUtility.CallAll() 阶段：
    //     Error in static constructor of MilianChancellor.Compatibility:
    //       System.TypeInitializationException
    //       ---> System.ArgumentException: You can only patch implemented methods/constructors.
    //            Patch the declared method virtual Verse.AcceptanceReport
    //            AriandelLibrary.Spell.LegacyShroudAbility::get_CanCast() instead.
    //       at HarmonyLib.PatchProcessor.Patch()
    //       at MilianChancellor.RegentImperium.Initialize()
    //       at MilianChancellor.Compatibility..cctor()
    //   随后生成殖民者/调用技能时再次抛 TypeInitializationException（因为 Compatibility 静态构造已失败，
    //   CLR 会缓存失败），代行者的其余兼容初始化（RegentCombat / RegentDefaults / RegentWork / 检查
    //   DefDatabase 里的 Milian_Mechanoid_Chancellor 等）全部被跳过，还可能阻断快速测试开局。
    //
    // 【根因（反编译实证）】
    //   · 旧 MilianChancellor.dll（0.9.17，2026-10-11，119,296 B，workshop 3805398647）的
    //     `MilianChancellor.Compatibility..cctor()` 依次调用
    //       Harmony("eddie.milianchancellor").PatchAll() → RegentImperium.Initialize()
    //       → RegentCombat.Initialize() → RegentDefaults.Initialize() → RegentWork.Enable()
    //       → DefDatabase 校验。
    //     `RegentImperium.Initialize()` 第 59–75 行：
    //       Type type2 = AccessTools.TypeByName("AriandelLibrary.AL_ShroudPower");
    //       MethodInfo methodInfo7 = AccessTools.PropertyGetter(type2, "CanCast");
    //       if (methodInfo7 != null) val.Patch(methodInfo7, RequireShroudOwner, null, RelayShroudTracker, null);
    //   · 2026-12-27 06:14:18 自动更新的 AriandelLibrary 1.7（3,303,424 B）里
    //     `AriandelLibrary.AL_ShroudPower : AL_Ability : LegacyShroudAbility` 自己不再声明 CanCast，
    //     `AccessTools.PropertyGetter(AL_ShroudPower, "CanCast")` 返回的是从
    //     `AriandelLibrary.Spell.LegacyShroudAbility` 继承来的 getter。
    //   · Harmony 3 的 `PatchProcessor.Patch` 用 `IsDeclaredMember()` 校验：
    //     目标方法必须是声明类型自身声明的方法；继承来的 getter 被拒并抛上述 ArgumentException。
    //     （这属于作者旧代码与新 AriandelLibrary 的接口不兼容；不是 MilianChancellor 的种族/技能数据损坏。）
    //   · 原方法没有 try/catch，异常一路冒到 CLR 的静态构造包装，导致整个 Compatibility 类型初始化失败。
    //
    // 【修法（最小让步 · 只拦精确的这一个异常）】
    //   本项不改第三方 DLL/XML、不改 MilianChancellor 的任何数据或玩法定义；只给它内部
    //   `MilianChancellor.RegentImperium.Initialize()` 挂一个普通 Harmony Finalizer：
    //     · 没有异常 → 原样返回 null；
    //     · 异常类型是 System.ArgumentException，且消息同时包含
    //       "You can only patch implemented methods/constructors" 与
    //       "AriandelLibrary.Spell.LegacyShroudAbility::get_CanCast" → 记一次 INFO，返回 null 吞掉该异常，
    //       让 cctor 继续执行后续 RegentCombat/RegentDefaults/RegentWork/DefDatabase 校验；
    //     · 其他任何异常原样返回，不改变任何其他失败语义。
    //   ⚠ 让步范围（逐字写明）：异常从 Initialize 中间抛出，方法内排在失败点之后的其余 ShroudPower
    //     相关挂载（GizmoDisabled / Activate 的重载）不会执行；这个子功能原本就因崩溃而不可用，
    //     本项没有让它比崩溃时更差，但不声称恢复了它——要等 AriandelLibrary 或 MilianChancellor 上游修复。
    //     已成功挂上的其它初始化与 Compatibility.IsChancellor 等后续成员会恢复可用。
    //
    // 【自动让路】
    //   Install 时反射：MilianChancellor.Compatibility / RegentImperium / AriandelLibrary.AL_ShroudPower
    //   任一不存在 → 写说明日志跳过；AL_ShroudPower 自己重新声明 CanCast（或 getter 找不到）→ 旧冲突已消失，
    //   写说明日志自动让路不挂 Finalizer。即使作者以后用别的方式绕过、异常不再出现，Finalizer 也只空转放行。
    //   安装时先查本项开关（由 LocalFixesMod.TryInstall 统一 IsFixEnabled 判定），关闭即完全不触 Harmony。
    //
    // 【时机】
    //   LocalFixesMod 构造函数里由 TryInstall 立即安装：此时所有模组程序集已加载，而 Compatibility 的
    //   [StaticConstructorOnStartup] 要到更晚的 CallAll() 才执行，Finalizer 一定先就位（不能等到 LateInstaller）。
    //   一个 target 上只挂一次（TryInstall 仅在 Mod 类构造函数成功返回时执行一次；本类仍保留静态 installed 守卫）。
    // ==========================================================================

    /// <summary>
    /// 【84】MilianChancellor 的 RegentImperium.Initialize 精确异常守卫：只吞掉新版 AriandelLibrary
    /// 下 CanCast 继承 getter 导致的 Harmony ArgumentException，恢复 Compatibility 后续初始化。
    /// </summary>
    internal static class MilianChancellorShroudInitGuardFix
    {
        internal const string ToggleId = "milianChancellorShroudInitGuard";
        private const string HarmonyImplementedOnly = "You can only patch implemented methods/constructors";
        private const string MissingDeclaredGetter = "AriandelLibrary.Spell.LegacyShroudAbility::get_CanCast";

        private static bool installed;
        private static int reported;

        /// <summary>安装入口（由 LocalFixesMod.TryInstall 在 Mod 构造函数阶段调用，早于任何 [StaticConstructorOnStartup]）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type compatibilityType = StartupTypeCache.FindType("MilianChancellor.Compatibility");
            Type imperiumType = StartupTypeCache.FindType("MilianChancellor.RegentImperium");
            if (compatibilityType == null || imperiumType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】未找到 MilianChancellor.Compatibility / RegentImperium（模组未启用或作者已改结构），跳过。");
                return;
            }
            MethodInfo target = AccessTools.Method(imperiumType, "Initialize", Type.EmptyTypes, null);
            if (target == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】未找到 MilianChancellor.RegentImperium.Initialize，跳过。");
                return;
            }

            Type shroudType = StartupTypeCache.FindType("AriandelLibrary.AL_ShroudPower");
            if (shroudType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】未找到 AriandelLibrary.AL_ShroudPower（AriandelLibrary 未启用或类型已改名），跳过。");
                return;
            }
            PropertyInfo canCast = shroudType.GetProperty("CanCast", BindingFlags.Public | BindingFlags.Instance);
            MethodInfo getter = canCast == null ? null : canCast.GetGetMethod(true);
            if (getter == null || getter.DeclaringType == shroudType)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】AriandelLibrary.AL_ShroudPower 已自行声明 CanCast、或不再提供该属性：MilianChancellor 的继承 getter 冲突已不存在，自动让路跳过。");
                return;
            }

            MethodInfo finalizer = AccessTools.Method(typeof(MilianChancellorShroudInitGuardFix), nameof(Finalizer));
            if (finalizer == null || finalizer.ReturnType != typeof(Exception))
            {
                throw new MissingMethodException("MilianChancellorShroudInitGuardFix.Finalizer 未找到或签名不符");
            }
            LocalFixesMod.HarmonyInstance.Patch(target, null, null, null, new HarmonyMethod(finalizer));

            // 复核我们的 Finalizer 确实挂在目标上，避免异常被 Harmony 静默吞掉或补丁未生效。
            Patches info = Harmony.GetPatchInfo(target);
            bool present = false;
            if (info != null && info.Finalizers != null)
            {
                for (int i = 0; i < info.Finalizers.Count; i++)
                {
                    Patch p = info.Finalizers[i];
                    if (p != null && p.PatchMethod == finalizer)
                    {
                        present = true;
                        break;
                    }
                }
            }
            if (!present)
            {
                throw new InvalidOperationException("【84】Finalizer 安装后复核未在 RegentImperium.Initialize 补丁表找到自己");
            }
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】已为 MilianChancellor.RegentImperium.Initialize 挂上精确 Finalizer：新版 AriandelLibrary 的 AL_ShroudPower.CanCast getter 现由基类 " + getter.DeclaringType.FullName + " 继承，Harmony 3 拒绝补丁继承成员；仅在捕获该精确 ArgumentException 时放行，让 Compatibility 其余初始化继续。");
        }

        /// <summary>
        /// Harmony Finalizer：仅吞掉“AL_ShroudPower 的 CanCast 继承 getter 被 Harmony 3 拒绝”这一个异常，
        /// 其它异常原样返回。返回 null 表示异常已处理、继续执行调用方后续语句。
        /// </summary>
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception == null)
            {
                return null;
            }
            if (__exception is ArgumentException && IsKnownInheritedGetterFailure(__exception.Message))
            {
                if (Interlocked.Exchange(ref reported, 1) == 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【84】已拦下 MilianChancellor.RegentImperium.Initialize 的 Harmony 继承 getter 异常，Compatibility 其余静态初始化得以继续；ShroudPower 相关后续挂载保持未应用，待上游修复。原始异常：" + __exception.Message);
                }
                return null;
            }
            return __exception;
        }

        /// <summary>判断异常消息是否精确指向新版 AriandelLibrary.AL_ShroudPower 的 CanCast 继承 getter 被 Harmony 3 拒绝这一已知故障。</summary>
        private static bool IsKnownInheritedGetterFailure(string message)
        {
            return message != null
                && message.IndexOf(HarmonyImplementedOnly, StringComparison.Ordinal) >= 0
                && message.IndexOf(MissingDeclaredGetter, StringComparison.Ordinal) >= 0;
        }
    }
}
