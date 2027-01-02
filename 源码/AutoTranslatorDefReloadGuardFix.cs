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
using System.Threading;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【98】AutoTranslator 启动内存 Def 重载对占位符/重复键的容错守卫与明细记录
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #31，1 条）
    //   [AutoTranslationCore] Startup translation loading failed:
    //   System.InvalidOperationException: Translation memory reload failed.
    //
    // 【根因（反编译 RimWorld_Auto_AI_Translation_Core.dll + Assembly-CSharp.dll 实证）】
    //   1) AutoTranslatorScanner.ApplyChangedDefBatch(state, original, batch, reportMissingDefs) 会调用
    //      batch.InjectIntoDefs(reportMissingDefs) → DefInjectionPackage.SetDefFieldAtPath(...)；
    //   2) 当遇上第三方翻译包中的 TODO 占位符（isPlaceholder=true，如 !Translation_AI_Pack 含 3 条 TODO）
    //      或重复 DefInjected 键（SetDefFieldAtPath 置 loadErrors 并返回 false）时，
    //      entry.injected 保持 false；但 InspectRuntimeDefPath 对「Def 存在且路径合法」会返回
    //      missingDef=false, reason=null → RecordUnavailableRuntimeDef 返回 false →
    //      ApplyChangedDefBatch 将 state.InjectionFailed 置为 true；
    //   3) FinishMemoryDropApply 据此置 _memoryDropCycleSucceeded = false，致使启动异步加载收尾抛出
    //      Translation memory reload failed（即便其余两万八千余条 Keyed 与合法 Def 均已成功注入），
    //      且具体失败条目仅记入内存级 AddWarningLog，Player.log 看不到任何定位线索。
    //
    // 【修法（保意图）】
    //   不修改 AutoTranslator 或 !Translation_AI_Pack 任何文件；反射挂 ApplyChangedDefBatch Prefix + Postfix：
    //   仅当无真异常且 state.InjectionFailed 在本批内从 false 变为 true 时：
    //   · 统计 batch.injections 中未成功注入（!injected）的具体条目与 batch.loadErrors 摘要并打入 Player.log；
    //   · 将该批条目计入 state.UnavailableDefPaths，并把 state.InjectionFailed 复位为 false，
    //     让有效译文周期正常完成并消除启动红字误报。
    //
    // 【自动让路】
    //   · 独立开关 autoTranslatorDefReloadGuard 关闭 → 不安装；
    //   · auto.aitranslation.core 未启用或私有方法/字段签名改变 → 安静跳过；
    //   · 原方法抛真实异常（__exception != null）或本批所有条目均注入成功 → 绝不干预；
    //   · 作者日后修复占位符/重复键统计后 InjectionFailed 不再置位 → 零写入自动让路。
    // ==========================================================================
    internal static class AutoTranslatorDefReloadGuardFix
    {
        private const string AutoTranslatorPackageId = "auto.aitranslation.core";

        private static bool installed;
        private static Func<object, bool> getInjectionFailed;
        private static Action<object, bool> setInjectionFailed;
        private static Func<object, int> getUnavailableDefPaths;
        private static Action<object, int> setUnavailableDefPaths;
        private static int loggedBatchCount;
        private static int totalDemotedEntries;

        /// <summary>仅当 AutoTranslatorCore 启用且 ApplyChangedDefBatch 签名匹配时挂载容错守卫。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            if (!IsPackageActive(AutoTranslatorPackageId))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】AutoTranslatorCore 未启用，跳过启动 Def 注入容错守卫。");
                return;
            }

            Type scannerType = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslatorScanner");
            if (scannerType == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】未找到 AutoTranslatorScanner 类型，跳过启动 Def 注入容错守卫。");
                return;
            }

            MethodInfo target = FindApplyChangedDefBatch(scannerType);
            if (target == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】AutoTranslatorScanner.ApplyChangedDefBatch 签名不匹配或已移除，跳过容错守卫。");
                return;
            }

            Type stateType = target.GetParameters()[0].ParameterType;
            if (!BuildStateAccessors(stateType))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】MemoryDropApplyState.InjectionFailed 或 UnavailableDefPaths 成员已变化，跳过容错守卫。");
                return;
            }

            MethodInfo prefix = typeof(AutoTranslatorDefReloadGuardFix).GetMethod(
                nameof(ApplyBatchPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(AutoTranslatorDefReloadGuardFix).GetMethod(
                nameof(ApplyBatchPostfix), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || postfix == null)
            {
                throw new MissingMethodException("【98】找不到 ApplyBatchPrefix 或 ApplyBatchPostfix");
            }

            bool patched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(target, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                patched = true;
                Patches info = Harmony.GetPatchInfo(target);
                if (!ContainsPatchMethod(info == null ? null : info.Prefixes, prefix)
                    || !ContainsPatchMethod(info == null ? null : info.Postfixes, postfix))
                {
                    throw new InvalidOperationException("【98】ApplyChangedDefBatch 补丁安装后复核未找到自身");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(target, prefix); } catch (Exception) { }
                    try { LocalFixesMod.HarmonyInstance.Unpatch(target, postfix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【98】挂载 AutoTranslator 启动 Def 注入容错守卫失败，已回滚", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】已安装 AutoTranslator 启动 Def 重载容错守卫：将占位符/重复键等未注入条目记入 UnavailableDefPaths 并在日志列出明细，阻止整轮重载误判失败。");
        }

        /// <summary>精确查找 4 参静态方法 ApplyChangedDefBatch(MemoryDropApplyState, DefInjectionPackage, DefInjectionPackage, bool)。</summary>
        private static MethodInfo FindApplyChangedDefBatch(Type scannerType)
        {
            MethodInfo[] methods = scannerType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (!string.Equals(m.Name, "ApplyChangedDefBatch", StringComparison.Ordinal))
                {
                    continue;
                }
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 4
                    && ps[1].ParameterType == typeof(DefInjectionPackage)
                    && ps[2].ParameterType == typeof(DefInjectionPackage)
                    && ps[3].ParameterType == typeof(bool))
                {
                    return m;
                }
            }
            return null;
        }

        /// <summary>为 MemoryDropApplyState 的 InjectionFailed 与 UnavailableDefPaths 构建强类型委托。</summary>
        private static bool BuildStateAccessors(Type stateType)
        {
            if (stateType == null)
            {
                return false;
            }
            if (!BuildMemberAccessors<bool>(stateType, "InjectionFailed", out getInjectionFailed, out setInjectionFailed))
            {
                return false;
            }
            if (!BuildMemberAccessors<int>(stateType, "UnavailableDefPaths", out getUnavailableDefPaths, out setUnavailableDefPaths))
            {
                return false;
            }
            return true;
        }

        /// <summary>兼容字段或可读写属性构建读写委托。</summary>
        private static bool BuildMemberAccessors<TVal>(Type ownerType, string name, out Func<object, TVal> getter, out Action<object, TVal> setter)
        {
            getter = null;
            setter = null;
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            ParameterExpression objParam = Expression.Parameter(typeof(object), "state");
            ParameterExpression valParam = Expression.Parameter(typeof(TVal), "value");
            UnaryExpression typedObj = Expression.Convert(objParam, ownerType);

            FieldInfo f = ownerType.GetField(name, flags);
            if (f != null && f.FieldType == typeof(TVal) && !f.IsInitOnly)
            {
                MemberExpression fieldExpr = Expression.Field(typedObj, f);
                getter = Expression.Lambda<Func<object, TVal>>(fieldExpr, objParam).Compile();
                setter = Expression.Lambda<Action<object, TVal>>(Expression.Assign(fieldExpr, valParam), objParam, valParam).Compile();
                return true;
            }

            PropertyInfo p = ownerType.GetProperty(name, flags);
            if (p != null && p.PropertyType == typeof(TVal) && p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
            {
                MemberExpression propExpr = Expression.Property(typedObj, p);
                getter = Expression.Lambda<Func<object, TVal>>(propExpr, objParam).Compile();
                setter = Expression.Lambda<Action<object, TVal>>(Expression.Assign(propExpr, valParam), objParam, valParam).Compile();
                return true;
            }
            return false;
        }

        /// <summary>进入批次前记录本批之前 InjectionFailed 尚为 false 的观察标记。</summary>
        private static void ApplyBatchPrefix(object __0, DefInjectionPackage __2, bool __3, out bool __state)
        {
            __state = false;
            try
            {
                if (__0 != null && __2 != null && __3 && LocalFixesMod.IsFixEnabled("autoTranslatorDefReloadGuard"))
                {
                    __state = !getInjectionFailed(__0);
                }
            }
            catch (Exception)
            {
                __state = false;
            }
        }

        /// <summary>若无真异常且本批将 InjectionFailed 置为 true，输出明细并将未注入条数归入 UnavailableDefPaths。</summary>
        private static void ApplyBatchPostfix(object __0, DefInjectionPackage __2, bool __3, bool __state, Exception __exception)
        {
            if (__exception != null || !__state || __0 == null || __2 == null || !__3)
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled("autoTranslatorDefReloadGuard"))
            {
                return;
            }

            try
            {
                if (!getInjectionFailed(__0))
                {
                    return;
                }

                int uninjectedCount = 0;
                List<string> examples = null;
                string typeLabel = __2.defType == null ? "UnknownDef" : __2.defType.Name;

                if (__2.injections != null)
                {
                    foreach (KeyValuePair<string, DefInjectionPackage.DefInjection> kv in __2.injections)
                    {
                        DefInjectionPackage.DefInjection inj = kv.Value;
                        if (inj != null && !inj.injected)
                        {
                            uninjectedCount++;
                            if (examples == null)
                            {
                                examples = new List<string>(8);
                            }
                            if (examples.Count < 8)
                            {
                                string reasonTag = inj.isPlaceholder ? "(placeholder)" : "(notInjected)";
                                examples.Add(typeLabel + "/" + kv.Key + reasonTag);
                            }
                        }
                    }
                }

                if (uninjectedCount <= 0)
                {
                    return;
                }

                int prevUnavailable = getUnavailableDefPaths(__0);
                setUnavailableDefPaths(__0, prevUnavailable + uninjectedCount);
                setInjectionFailed(__0, false);

                int totalNow = Interlocked.Add(ref totalDemotedEntries, uninjectedCount);
                int batchIdx = Interlocked.Increment(ref loggedBatchCount);
                if (batchIdx <= 5)
                {
                    List<string> errSamples = null;
                    if (__2.loadErrors != null && __2.loadErrors.Count > 0)
                    {
                        errSamples = new List<string>(5);
                        for (int i = 0; i < __2.loadErrors.Count && i < 5; i++)
                        {
                            string e = __2.loadErrors[i] ?? string.Empty;
                            if (e.Length > 140)
                            {
                                e = e.Substring(0, 140) + "...";
                            }
                            errSamples.Add(e);
                        }
                    }
                    string keySummary = examples == null ? string.Empty : string.Join(", ", examples.ToArray());
                    string errText = errSamples == null ? "无 loadErrors" : string.Join(" | ", errSamples.ToArray());
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【98】AutoTranslator 批处理出现 " + uninjectedCount
                        + " 条安全跳过的未注入 Def 条目（DefType=" + typeLabel + "，累计=" + totalNow
                        + "），已归入 UnavailableDefPaths 并阻止整轮重载误判失败。样本键=[" + keySummary
                        + "]；原版 loadErrors=[" + errText + "]");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【98】处理 AutoTranslator 批处理容错时异常：" + ex.Message);
            }
        }

        /// <summary>检查 Harmony 补丁列表是否包含指定方法。</summary>
        private static bool ContainsPatchMethod(IList<Patch> patches, MethodInfo method)
        {
            if (patches == null)
            {
                return false;
            }
            for (int i = 0; i < patches.Count; i++)
            {
                if (patches[i] != null && patches[i].PatchMethod == method)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>判断指定 packageId 是否已启用（兼容 _steam 后缀）。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }
    }
}
