// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【100】Ariandel Library「启灵调和」把整段描述误填进 shortDescOverride
    // ==========================================================================
    //
    // 【症状】
    //   共产主义文化列表里的「启灵调和」第一行被撑成整段 50 字描述；
    //   tooltip 标题里又重复同一段长文，看起来像「名字变成了描述」。
    //
    // 【根因（反编译 RimWorld 1.7.5041 + 诊断报告 2026-12-28 实证）】
    //   1) Ariandel Library（3665997350）的 RitualPatternDef
    //      AL_RitualPattern_PsylinkAttunement 把 shortDescOverride（列表第一行的短标题）
    //      写成了与 descOverride / ritualExpectedDesc 完全相同的整段描述；
    //      英文、简体、繁体三套语言与 Defs 内联文本都是如此，属上游数据错误，不是汉化错误。
    //   2) VEF 的 VanillaExpandedFramework_Ideo_ExposeData_Patch.CheckIfCanAdd
    //      在加载文化时自动补回缺失的隐藏仪式 Precept_Ritual；
    //      Ideo.AddPrecept → RitualPatternDef.Fill 会把 pattern.shortDescOverride
    //      原样拷进仪式的 shortDescOverride。
    //   3) 原版 Precept_Ritual.UIInfoFirstLine / TipLabel / ShortDescOverrideCap
    //      都优先读取这个短描述；已写入 .rid / .rws 的旧值又会经 ExposeData 持久化。
    //   4) 继承自 Precept 的 description（本应显示在 tooltip 正文）即 descOverride，
    //      是正常的长描述，不动。
    //
    // 【修法（保意图、最小侵入）】
    //   只在内存中对目标仪式 AL_Ritual_PsylinkAttunement 做归一：
    //   · 当 shortDescOverride 仍是「被污染的长描述」——长度超过短标题上限，或与
    //     descOverride / ritualExpectedDesc 完全相同——把它换成规范短标题
    //     「灵能调和」/「Psylink Attunement」/「靈能調和」（按当前语言取 Keyed，
    //     缺译时回落到原版 def.LabelCap，绝不写死英文长文）；
    //   · 同时清空私有缓存 shortDescOverrideCap 与 tipLabelCached，让 UI 立即重算。
    //   · 静音期（如 NoRandomIdeologies 读入 .rid 期间临时置 PreventLogging=true）照常归一但不消耗
    //     首条可见日志标记 announced，切语言时随 LanguageDatabase.activeLanguage 自动重取短标题。
    //   · 挂两个 Postfix：RitualPatternDef.Fill（新生成/VEF 自动补回的新实例）
    //     与 Precept_Ritual.ExposeData（读取旧 .rid / .rws 中已写坏的值）。
    //   · 不改第三方模组文件，不改受保护的 共产主义.rid，不碰真实存档文件；
    //     内存归一后，游戏下次正常保存时会自然写回正常短标题。
    //
    // 【自动让路】
    //   · 独立开关 ariandelPsylinkShortDescGuard 关闭 → 不安装；
    //   · AriandelLib 未启用，或目标类型/字段签名变化 → 安静跳过；
    //   · 上游把 shortDescOverride 修成规范短标题（长度正常且不等于两段长描述）→
    //     判定为未污染，绝不覆盖作者的短标题；
    //   · 其它仪式 / 其它 Def 一律不碰；descOverride 与 outcomeEffect.Description 不动。
    // ==========================================================================
    internal static class AriandelPsylinkShortDescGuardFix
    {
        private const string TargetPackageId = "Ariandel.AriandelLibrary";
        private const string TargetPreceptDefName = "AL_Ritual_PsylinkAttunement";
        private const string TargetPatternDefName = "AL_RitualPattern_PsylinkAttunement";
        private const string ShortTitleKey = "GNH_LocalFixes_PsylinkShortTitle";
        private const int ShortTitleMaxLength = 32;
        private const string HarmonyId = "gnh.cn.cys.localfixes.ariandelpsylinkshortdesc";

        private static readonly object stateLock = new object();
        private static readonly string[] KnownOwnShortTitles = { "灵能调和", "Psylink Attunement", "靈能調和" };

        private static bool installed;
        private static bool announced;
        private static bool errorAnnounced;
        private static FieldInfo shortDescCapField;
        private static FieldInfo tipLabelCachedField;
        private static MethodInfo preventLoggingGetter;
        private static FieldInfo reachedMaxMessagesField;
        private static LoadedLanguage resolvedLanguage;
        private static string resolvedShortTitle;

        /// <summary>仅当 Ariandel Library 启用且 1.7 目标类型/字段齐全时挂载短描述归一守卫。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            installed = true;
            if (!IsPackageActive(TargetPackageId))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【100】Ariandel Library 未启用，跳过「启灵调和」短描述归一。");
                return;
            }

            MethodInfo fill = AccessTools.Method(typeof(RitualPatternDef), nameof(RitualPatternDef.Fill), new[] { typeof(Precept_Ritual) });
            MethodInfo expose = AccessTools.Method(typeof(Precept_Ritual), nameof(Precept_Ritual.ExposeData), Type.EmptyTypes);
            shortDescCapField = AccessTools.Field(typeof(Precept_Ritual), "shortDescOverrideCap");
            tipLabelCachedField = AccessTools.Field(typeof(Precept_Ritual), "tipLabelCached");
            if (fill == null || expose == null || shortDescCapField == null || tipLabelCachedField == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【100】未找到 RitualPatternDef.Fill / Precept_Ritual.ExposeData / 短描述缓存字段，跳过短描述归一。");
                return;
            }

            MethodInfo fillPostfix = typeof(AriandelPsylinkShortDescGuardFix).GetMethod(nameof(FillPostfix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo exposePostfix = typeof(AriandelPsylinkShortDescGuardFix).GetMethod(nameof(ExposeDataPostfix), BindingFlags.Static | BindingFlags.NonPublic);
            if (fillPostfix == null || exposePostfix == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【100】找不到归一 Postfix 方法，跳过。");
                return;
            }

            preventLoggingGetter = AccessTools.PropertyGetter(typeof(Log), "PreventLogging");
            reachedMaxMessagesField = AccessTools.Field(typeof(Log), "reachedMaxMessagesLimit");

            Harmony harmony = new Harmony(HarmonyId);
            bool fillPatched = false;
            try
            {
                harmony.Patch(fill, postfix: new HarmonyMethod(fillPostfix));
                fillPatched = true;
                harmony.Patch(expose, postfix: new HarmonyMethod(exposePostfix));
            }
            catch
            {
                if (fillPatched)
                {
                    try { harmony.Unpatch(fill, fillPostfix); }
                    catch (Exception) { /* 回滚首补丁失败时安静放弃，继续向上报错。 */ }
                }
                throw;
            }
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【100】「启灵调和」短描述归一已挂接（Fill + ExposeData）。");
        }

        /// <summary>新生成 / VEF 自动补回：Fill 把上游坏值拷进仪式后，立即归一成短标题。</summary>
        private static void FillPostfix(RitualPatternDef __instance, Precept_Ritual ritual)
        {
            try
            {
                if (__instance == null || ritual == null)
                {
                    return;
                }
                if (!string.Equals(__instance.defName, TargetPatternDefName, StringComparison.Ordinal))
                {
                    return;
                }
                if (ritual.def == null || !string.Equals(ritual.def.defName, TargetPreceptDefName, StringComparison.Ordinal))
                {
                    return;
                }
                Normalize(ritual, "Fill");
            }
            catch (Exception ex)
            {
                if (TryClaimErrorAnnouncement())
                {
                    LocalFixesMod.SafeLogError("[GNH LocalFixes] 【100】Fill 短描述归一异常（仅跳过本次归一，不影响仪式）：" + ex);
                }
            }
        }

        /// <summary>读取旧的 .rid / .rws：ExposeData 把写坏的长文读回来后，立即归一成短标题。</summary>
        private static void ExposeDataPostfix(Precept_Ritual __instance)
        {
            try
            {
                if (Scribe.mode != LoadSaveMode.LoadingVars && Scribe.mode != LoadSaveMode.PostLoadInit)
                {
                    return;
                }
                if (__instance == null || __instance.def == null)
                {
                    return;
                }
                if (!string.Equals(__instance.def.defName, TargetPreceptDefName, StringComparison.Ordinal))
                {
                    return;
                }
                Normalize(__instance, "ExposeData");
            }
            catch (Exception ex)
            {
                if (TryClaimErrorAnnouncement())
                {
                    LocalFixesMod.SafeLogError("[GNH LocalFixes] 【100】ExposeData 短描述归一异常（仅跳过本次归一，不影响读档）：" + ex);
                }
            }
        }

        /// <summary>对被污染的长描述做归一；若当前已是本补丁写入的预设短标题且语言切换，则随新语言刷新。</summary>
        private static void Normalize(Precept_Ritual ritual, string source)
        {
            string current = ritual.shortDescOverride;
            if (string.IsNullOrEmpty(current))
            {
                return;
            }
            bool polluted = LooksPolluted(ritual, current);
            if (!polluted && !IsKnownOwnShortTitle(current))
            {
                return;
            }

            string title = ResolveShortTitle(ritual);
            if (!polluted && string.Equals(current.Trim(), title, StringComparison.Ordinal))
            {
                return;
            }

            ritual.shortDescOverride = title;
            shortDescCapField.SetValue(ritual, null);
            tipLabelCachedField.SetValue(ritual, null);
            if (polluted && TryClaimFirstAnnouncement())
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【100】已把「启灵调和」被误填为整段描述的短描述归一为「" + title + "」（入口 " + source
                    + "；仅内存归一，不改第三方文件 / .rid / .rws，下次正常保存自动写回）。");
            }
        }

        /// <summary>
        /// 只有「被污染」的长描述才处理：长度超过短标题上限，或与同仪式的完整描述逐字相同。
        /// 上游哪天改成正常短标题（如「灵能调和」「Psylink Attunement」）后，这里返回 false 自动让路。
        /// </summary>
        private static bool LooksPolluted(Precept_Ritual ritual, string current)
        {
            string value = current.Trim();
            if (value.Length == 0)
            {
                return false;
            }
            if (value.Length > ShortTitleMaxLength)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(ritual.descOverride) && string.Equals(value, ritual.descOverride.Trim(), StringComparison.Ordinal))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(ritual.ritualExpectedDesc) && string.Equals(value, ritual.ritualExpectedDesc.Trim(), StringComparison.Ordinal))
            {
                return true;
            }
            return false;
        }

        /// <summary>判定当前值是否属于本补丁预设的三语短标题之一（切语重算且绝不覆盖上游自定义标题）。</summary>
        private static bool IsKnownOwnShortTitle(string current)
        {
            string value = current.Trim();
            for (int i = 0; i < KnownOwnShortTitles.Length; i++)
            {
                if (string.Equals(value, KnownOwnShortTitles[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>在日志未处于静音状态时原子认领首次成功归一日志输出权，锁外再打日志。</summary>
        private static bool TryClaimFirstAnnouncement()
        {
            lock (stateLock)
            {
                if (announced || IsLoggingSuppressed())
                    return false;
                announced = true;
                return true;
            }
        }

        /// <summary>在日志未处于静音状态时原子认领首次异常日志输出权，防止异常静默或重复刷屏。</summary>
        private static bool TryClaimErrorAnnouncement()
        {
            lock (stateLock)
            {
                if (errorAnnounced || IsLoggingSuppressed())
                    return false;
                errorAnnounced = true;
                return true;
            }
        }

        /// <summary>分别以独立 try/catch 探测 Verse.Log 静音属性与上限字段，避免前者异常短路兜底。</summary>
        private static bool IsLoggingSuppressed()
        {
            try
            {
                if (preventLoggingGetter != null && preventLoggingGetter.Invoke(null, null) is bool b)
                    return b;
            }
            catch (Exception)
            {
                /* 探测 PreventLogging 失败时继续降级查 reachedMaxMessagesLimit 字段。 */
            }
            try
            {
                if (reachedMaxMessagesField != null && reachedMaxMessagesField.GetValue(null) is bool r)
                    return r;
            }
            catch (Exception)
            {
                /* 探测 reachedMaxMessagesLimit 失败时视作未静音以保底输出可见日志。 */
            }
            return false;
        }

        /// <summary>按当前语言取 Keyed 短标题「灵能调和 / Psylink Attunement / 靈能調和」，线程安全缓存。</summary>
        private static string ResolveShortTitle(Precept_Ritual ritual)
        {
            LoadedLanguage activeLang = LanguageDatabase.activeLanguage;
            lock (stateLock)
            {
                if (resolvedLanguage == activeLang && !string.IsNullOrEmpty(resolvedShortTitle))
                    return resolvedShortTitle;
            }
            string translated = ShortTitleKey.Translate().ToString();
            string chosen;
            if (!string.IsNullOrEmpty(translated) && !string.Equals(translated, ShortTitleKey, StringComparison.Ordinal))
            {
                chosen = translated;
            }
            else
            {
                string fallback = ritual.def != null ? ritual.def.LabelCap.ToString() : "启灵调和";
                chosen = string.IsNullOrEmpty(fallback) ? "启灵调和" : fallback;
            }
            lock (stateLock)
            {
                resolvedLanguage = activeLang;
                resolvedShortTitle = chosen;
                return resolvedShortTitle;
            }
        }

        /// <summary>判断目标模组的 packageId 是否在当前启用列表中（兼容 Steam 版后缀）。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }
    }
}
