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
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【86】AutoTranslator 4.6 旧版 UI 测量拦截在世界生成加载界面的模组摘要窗内触发原生崩溃
    // ==========================================================================
    //
    // 【症状】（2026-12-27 19:44 崩溃分析报告；用户补充「生成世界时有概率崩，之前也遇到过几次」）
    //   进程级崩溃 0xC0000005 STATUS_ACCESS_VIOLATION，非托管异常；主/UI 线程（tid 0x3870）：
    //     AutoTranslator_Core.LanguageDetector.NormalizeChineseVariant (IL 0x8b)
    //     ← UIInterceptor.TryNormalizeCachedTranslation
    //     ← ResolveLegacyTextForMeasurement.Prefix(object[] __args)
    //     ← Verse.Text.CalcSize(string)
    //     ← Verse.ModSummaryWindow+<>c__DisplayClass17_3.<DrawContents>b__7(Rect)
    //     ← ModSummaryWindow.DrawContents / DrawWindow / LongEventHandler.LongEventsOnGUI / Root.OnGUI
    //   12-17、12-18、12-19、12-23、12-27 共 5 份 crash.dmp.crashreport.json 的崩溃线程栈全部包含
    //   AutoTranslator_Core.LegacyInterception.ResolveLegacyTextForMeasurement.Prefix → Text.CalcSize →
    //   ModSummaryWindow.DrawContents（每次 AV 落点不同：NormalizeChineseVariant / EqualityComparer /
    //   ConcurrentDictionary / Regex / RhpGcAlloc，全在 UIInterceptor 内的纯托管只读操作）。
    //   世界生成是 LongEvent；LongEventsOnGUI 在 Current.Game != null && !UseStandardWindow && showExtraUIInfo
    //   时绘制 ModSummaryWindow（1206+ 个模组条目），每行文字高频调用 Text.CalcSize；AutoTranslator 的
    //   ResolveLegacyTextForMeasurement 全局拦截 Text/GenUI/GUIStyle 的 CalcSize/CalcHeight/GetWidthCached，
    //   命中 UIInterceptor 的旧版缓存/规范化/正则路径时发生原生 AV，与任何 Def/装备/红字无关。
    //
    // 【本项修法（尽量保作者意图：只在已知崩溃窗口临时让路）】
    //   不改 AutoTranslator DLL/配置，不全局关闭作者的「旧版 UI 拦截」，不动其它 AutoTranslator 功能。
    //   1) 给原版私有静态 `Verse.ModSummaryWindow.DrawContents(Rect)` 挂最薄的绘制作用域：
    //      Harmony Prefix 把 [ThreadStatic] summaryDrawDepth 加一，Finalizer（无论正常返回或异常，
    //      都在同一线程末尾执行）把它减一；热路径只是一个 int 自增/自减，无分配、无 LINQ、无线程锁。
    //   2) 给 AutoTranslator 的 `AutoTranslator_Core.LegacyInterception.ResolveLegacyTextForMeasurement.Prefix(object[] __args)`
    //      方法本身再挂一个嵌套 Harmony Prefix（与【85】同机制，0Harmony 通过 MethodInfo token 调用 Postfix、
    //      MonoMod 对 Postfix 方法入口做 detour）：仅当 summaryDrawDepth > 0（当前正处在 ModSummaryWindow.DrawContents
    //      的调用栈里）时返回 false，跳过 AutoTranslator 这条旧版测量 Prefix；其余任何时候返回 true，作者的
    //      原 Prefix 一字节不改地执行。
    //   结果：ModSummaryWindow 绘制期间的文本度量回到游戏原版，不再进入 UIInterceptor 的崩溃链；
    //   DrawContents 结束后（普通游戏界面、提示、工具提示、其它加载画面文字等）AutoTranslator 旧版 UI
    //   测量的实时拦截照常工作。作者的设置（EnableLegacyUIInterceptor/UseLegacyUIInterception/TargetLang）全不改。
    //
    // 【让步（必须逐字写明）】
    //   ModSummaryWindow（世界生成/读档加载画面下方的模组摘要与警告列表）绘制期间，若某条文字已被 AutoTranslator
    //   旧版拦截缓存了译文，其量宽/量高按原文而不是译文计算；该窗口文字可能出现轻微宽度偏差/截断/留白，
    //   仅限加载画面该窗口，且随离开加载界面立即结束；不改变字符串显示/翻译内容本身，不影响任何存档数据。
    //   边界（如实声明，不夸大）：原生 AV 的确切根因（UIInterceptor 数据竞争 / GC 堆损坏 / 注入副作用等）
    //   尚未由 AutoTranslator 作者确证，本项是按崩溃栈做的症状级规避，不是修复 UIInterceptor 根本缺陷；
    //   历史 5 份 dump 都落在此窗口，但同一 DLL 在其它高频 CalcSize 界面理论上仍可能触发同类 AV，
    //   本项只关闭已定位的 ModSummaryWindow 路径，不保证其它界面或其它根因不再崩；需长期实机观察。
    //
    // 【自动让路／边界】
    //   · 只对已知受影响二进制生效：检查 AutoTranslator 目标类型所在程序集 MVID（ModuleVersionId）必须在
    //     AffectedMvids 清单中；当前仅 `1a8778a5db434dcaa7fd873846d34878`
    //     （1.7 RimWorld_Auto_AI_Translation_Core.dll，2,771,456 B，2026-12-21 19:26:03）。
    //     作者一旦更新/修复该 DLL，MVID 必变 → 本项写一条 INFO「版本不在已知受影响范围，自动让路」后完全不挂任何补丁。
    //     ⚠ 保守边界：不覆盖同版本号但不同构建来源/跨平台的其它 MVID；也不对未知新版本自动生效。
    //     若作者更新后生成世界仍出现同类崩溃，玩家可反馈新 Player.log + 新 MVID，维护者人工确认后把新 MVID 追加进清单。
    //     让路日志只写一次（装配期），需要用户更新后留意生成世界是否仍崩，不代表作者新版本必然已修复。
    //   · AutoTranslator 未启用/类型不存在，或 `Prefix(object[])` 不再是 private static void，或
    //     `Verse.ModSummaryWindow.DrawContents(Rect)` 缺失/签名改变 → 写 INFO 安静跳过，不抛错。
    //   · 安装后分别复核两个目标方法的 Harmony.GetPatchInfo：拒绝无提示的静默失败；任一复核失败回滚已挂的两处并抛异常，
    //     由 LocalFixesMod.TryInstall 的 FixReport 记 Failed，不影响其它补丁。
    //   · 独立开关 autoTranslatorLegacyMeasureSummaryGuard；关闭后 TryInstall 不调用 Install，零 Harmony 改动。
    //   · 只有 DrawContents 作用域内才会跳过 AutoTranslator 旧版测量 Prefix；平时 summaryDrawDepth==0，
    //     多一次 int 读取后原样放行，不缓存译文、不写缓存、不改作者任何设置或行为。
    // ==========================================================================

    /// <summary>
    /// 【86】在 ModSummaryWindow.DrawContents 绘制期间临时跳过 AutoTranslator 旧版 UI 测量拦截，避免世界生成/加载界面
    /// 的模组摘要窗在高频 Text.CalcSize 路径上进入 UIInterceptor 原生 AV 崩溃链；其余时刻作者原拦截照常。
    /// </summary>
    internal static class AutoTranslatorLegacyMeasureSummaryGuard
    {
        internal const string ToggleId = "autoTranslatorLegacyMeasureSummaryGuard";
        private const string TargetTypeName = "AutoTranslator_Core.LegacyInterception.ResolveLegacyTextForMeasurement";
        private const string TargetMethodName = "Prefix";
        // 已知受原生 AV 影响的 AutoTranslator 二进制 MVID 清单（保守 allowlist；未来经人工确认的新受影响版本可追加）。
        private static readonly string[] AffectedMvids = new string[]
        {
            "1a8778a5db434dcaa7fd873846d34878"
        };
        private const string SummaryWindowTypeName = "Verse.ModSummaryWindow";
        private const string SummaryDrawMethodName = "DrawContents";

        [ThreadStatic]
        private static int summaryDrawDepth;

        private static bool installed;
        private static int loggedSkipHit;

        /// <summary>
        /// 校验 AutoTranslator 精确受影响 MVID 与两个目标签名后挂载：DrawContents 作用域 + AutoTranslator 测量 Prefix 的嵌套守卫。
        /// 版本变化/缺失自动让路；挂载或复核失败时回滚并抛出异常交 TryInstall 记 Failed；可重复调用但只执行一次。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            Type autoType = StartupTypeCache.FindType(TargetTypeName);
            if (autoType == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】未找到 AutoTranslator 的 ResolveLegacyTextForMeasurement 类型（AutoTranslator 未启用或作者已改结构），跳过旧版 UI 测量崩溃守卫。");
                return;
            }

            Guid mvid = autoType.Assembly.ManifestModule.ModuleVersionId;
            string mvidText = mvid.ToString("N");
            if (!IsAffectedMvid(mvidText))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】AutoTranslator 程序集 MVID=" + mvidText + " 不在已知受原生 AV 影响的版本清单（" + string.Join(", ", AffectedMvids) + "）内，本守卫自动让路、不挂载。若作者更新后生成世界仍出现同类崩溃，请反馈新版本日志与 MVID 供人工确认。");
                return;
            }

            MethodInfo autoPrefix = AccessTools.Method(autoType, TargetMethodName, new Type[] { typeof(object[]) });
            if (autoPrefix == null || !autoPrefix.IsStatic || autoPrefix.ReturnType != typeof(void))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】AutoTranslator 的 ResolveLegacyTextForMeasurement.Prefix(object[]) 已缺失或不再是 static void，跳过旧版 UI 测量崩溃守卫。");
                return;
            }

            Type summaryType = StartupTypeCache.FindType(SummaryWindowTypeName);
            MethodInfo summaryDraw = (summaryType == null) ? null : AccessTools.Method(summaryType, SummaryDrawMethodName, new Type[] { typeof(Rect) });
            if (summaryDraw == null || !summaryDraw.IsStatic || summaryDraw.ReturnType != typeof(void))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】原版 Verse.ModSummaryWindow.DrawContents(Rect) 已缺失或签名改变，跳过旧版 UI 测量崩溃守卫。");
                return;
            }

            MethodInfo guardPrefix = AccessTools.Method(typeof(AutoTranslatorLegacyMeasureSummaryGuard), nameof(AutoTranslatorMeasurementGuardPrefix));
            MethodInfo scopePrefix = AccessTools.Method(typeof(AutoTranslatorLegacyMeasureSummaryGuard), nameof(SummaryDrawScopePrefix));
            MethodInfo scopeFinalizer = AccessTools.Method(typeof(AutoTranslatorLegacyMeasureSummaryGuard), nameof(SummaryDrawScopeFinalizer));
            if (guardPrefix == null || scopePrefix == null || scopeFinalizer == null)
            {
                throw new MissingMethodException("【86】找不到 AutoTranslatorLegacyMeasureSummaryGuard 的守卫/作用域方法");
            }

            bool patchedGuard = false;
            bool patchedScope = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(autoPrefix, new HarmonyMethod(guardPrefix), null, null, null);
                patchedGuard = true;
                if (!HasPatch(autoPrefix, guardPrefix, isFinalizer: false))
                {
                    throw new InvalidOperationException("【86】AutoTranslator 测量 Prefix 复核失败：其补丁表里没有本守卫 Prefix");
                }

                LocalFixesMod.HarmonyInstance.Patch(summaryDraw, new HarmonyMethod(scopePrefix), null, null, new HarmonyMethod(scopeFinalizer));
                patchedScope = true;
                if (!HasPatch(summaryDraw, scopePrefix, isFinalizer: false) || !HasPatch(summaryDraw, scopeFinalizer, isFinalizer: true))
                {
                    throw new InvalidOperationException("【86】ModSummaryWindow.DrawContents 复核失败：补丁表里缺少本项的作用域 Prefix/Finalizer");
                }
            }
            catch (Exception ex)
            {
                if (patchedScope)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(summaryDraw, scopePrefix); } catch (Exception) { }
                    try { LocalFixesMod.HarmonyInstance.Unpatch(summaryDraw, scopeFinalizer); } catch (Exception) { }
                }
                if (patchedGuard)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(autoPrefix, guardPrefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【86】挂载 AutoTranslator 旧版 UI 测量崩溃守卫失败，已回滚，交由 FixReport 记 Failed", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】已挂上 AutoTranslator 旧版 UI 测量崩溃守卫：仅在 Verse.ModSummaryWindow.DrawContents（世界生成/读档加载界面的模组摘要窗）绘制期间临时跳过作者 ResolveLegacyTextForMeasurement.Prefix，文本度量回到游戏原版；绘制结束后作者原旧版 UI 测量拦截照常。仅针对 AutoTranslator 4.6 已知受影响 MVID " + string.Join(", ", AffectedMvids) + "，作者更新后自动让路。本项为症状级规避，不保证其它界面或其它根因不再崩。");
        }

        /// <summary>判断程序集 MVID（32 位十六进制字符串）是否在已知受影响 allowlist 中（大小写不敏感）。</summary>
        private static bool IsAffectedMvid(string mvid)
        {
            for (int i = 0; i < AffectedMvids.Length; i++)
            {
                if (string.Equals(mvid, AffectedMvids[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>判断目标方法的 Harmony 补丁表中是否包含指定补丁方法（Prefix 或 Finalizer）。</summary>
        private static bool HasPatch(MethodBase target, MethodInfo patchMethod, bool isFinalizer)
        {
            Patches info = Harmony.GetPatchInfo(target);
            if (info == null)
            {
                return false;
            }
            System.Collections.Generic.IList<Patch> list = isFinalizer ? info.Finalizers : info.Prefixes;
            if (list == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                Patch p = list[i];
                if (p != null && p.PatchMethod == patchMethod)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 挂在 ModSummaryWindow.DrawContents 的 Harmony Prefix：进入绘制作用域，线程局部深度加一。
        /// 只做一次 [ThreadStatic] int 自增，无分配、无异常路径、无业务副作用。
        /// </summary>
        private static void SummaryDrawScopePrefix()
        {
            summaryDrawDepth++;
        }

        /// <summary>
        /// 挂在 ModSummaryWindow.DrawContents 的 Harmony Finalizer：无论正常返回还是异常退出都在同线程将深度减一，
        /// 原样返回 __exception（Harmony 成功路径以 __exception=null 调用，非 null 时重抛；返回 null 即吞异常，
        /// 此处只原样返回入参、绝不返回自定义异常对象、不吞异常、不掩盖任何游戏自身错误）。
        /// </summary>
        private static Exception SummaryDrawScopeFinalizer(Exception __exception)
        {
            if (summaryDrawDepth > 0)
            {
                summaryDrawDepth--;
            }
            return __exception;
        }

        /// <summary>
        /// 挂在 AutoTranslator ResolveLegacyTextForMeasurement.Prefix 方法本身上的嵌套 Harmony Prefix：
        /// 只有在 ModSummaryWindow.DrawContents 作用域内返回 false 跳过作者旧版测量拦截；其余任何时候返回 true 放行原逻辑。
        /// </summary>
        private static bool AutoTranslatorMeasurementGuardPrefix()
        {
            if (summaryDrawDepth > 0)
            {
                LogSummarySkipOnce();
                return false;
            }
            return true;
        }

        /// <summary>首次在摘要窗绘制期间跳过 AutoTranslator 旧版测量 Prefix 时写一条 INFO 留证，之后不再刷日志。</summary>
        private static void LogSummarySkipOnce()
        {
            if (Interlocked.Exchange(ref loggedSkipHit, 1) == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【86】首次拦截：正在绘制 ModSummaryWindow.DrawContents（世界生成/读档加载界面的模组摘要窗），已临时跳过 AutoTranslator 的旧版 UI 测量拦截，文本度量回到游戏原版；DrawContents 结束后即恢复作者原有拦截，普通界面不受影响。");
            }
        }
    }
}
