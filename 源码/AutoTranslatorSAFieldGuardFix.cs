// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------
//
// ==========================================================================
// SA 自动翻译运行时防护：拦截 AutoTranslator 4.6 对 SizedApparel 结构字段的内存注入
// ==========================================================================
//
// 【症状与根因】
//   AutoTranslator 4.6（auto.aitranslation.core）会把云端译文通过 MemoryDrop 运行时
//   注入 Def 字段。它能过滤部分非字符串/枚举字段，但 SizedApparel 的玩家可见文本与
//   逻辑字段混在同一批 Def 上：BodyDef 的 partName / boneName / defaultHediffName /
//   bodyPartOf / customPath / defNameOverride，SkeletonDef 的 name，HediffDef 的
//   BodyPartOf / newHediffName，VariationDef 的 bodyPartName / hediffName / varName，
//   GeneDef 的 newHediffName 等。一旦这些字段被写成中文，SA 就会查找中文贴图目录或
//   找不到骨骼，最终部位贴图全部 -> none、偏移归零。
//
// 【修法】
//   不关闭 AutoTranslator，也不封杀 SA 的 label/description（玩家仍可享受机翻）。
//   反射挂 AutoTranslator_Core.AutoTranslatorScanner.ApplyDefBatch 的 Harmony Prefix：
//   在它消费内存译文队列前，只从 SizedApparel.* 的 DefTypeName 载荷里移除危险结构字段。
//   列表下标/中文值/其它字段保持原样；AutoTranslator 自己的危险字段拦截继续工作。
//   4.6 以后的版本如改了私有结构，反射失败只记一条警告并放行，不破坏 AutoTranslator。
//
// 【自动让路】
//   · 总开关 saBodyPartFieldRestore 关闭 → 不安装；
//   · AutoTranslator 未安装、类型/方法改名 → 安静跳过并记录；
//   · 每个 Prefix 都有 try/catch，单次失败不阻断原注入流程；
//   · 仅当 DefTypeName 以 "SizedApparel." 开头且末级结构字段命中黑名单才丢弃；
//     其余模组、SA 的 label/description 等显示字段零影响。
// ==========================================================================

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    /// <summary>
    /// AutoTranslator 4.6 内存注入的 SizedApparel 结构字段守卫。
    /// 与 SABodyPartFieldRestoreFix 的定时兜底互补：本类在注入入口拦截，外星星亦可受益。
    /// </summary>
    public static class AutoTranslatorSAFieldGuard
    {
        private static bool installed;
        private static bool warned;
        private static object lastSanitizedState;
        private static readonly HashSet<string> UnsafeLeafFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "partName", "boneName", "defaultHediffName", "bodyPartOf", "defNameOverride", "customPath",
            "bodyPartName", "hediffName", "newHediffName", "varName", "onlyOverrideHediff",
        };

        /// <summary>尝试安装反射 Harmony Prefix；任何一步失败都安静退场。</summary>
        public static void Install()
        {
            if (installed) return;
            installed = true;
            try
            {
                if (!GNH.LocalFixes.LocalFixesMod.IsFixEnabled("saBodyPartFieldRestore"))
                {
                    Log.Message("[GNH LocalFixes] SA 自动翻译运行时防护：总开关关闭，跳过。");
                    return;
                }
                Type scanner = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslatorScanner");
                if (scanner == null)
                {
                    Log.Message("[GNH LocalFixes] SA 自动翻译运行时防护：AutoTranslator 不在场，跳过。");
                    return;
                }
                MethodInfo apply = AccessTools.Method(scanner, "ApplyDefBatch", new Type[] { });
                if (apply == null)
                {
                    // Harmony 可按名字查找唯一方法，不依赖私有参数类型。
                    MethodInfo[] all = scanner.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i].Name == "ApplyDefBatch")
                        {
                            apply = all[i];
                            break;
                        }
                    }
                }
                if (apply == null)
                {
                    Log.Warning("[GNH LocalFixes] SA 自动翻译运行时防护：找不到 AutoTranslatorScanner.ApplyDefBatch，可能版本已改，跳过。");
                    return;
                }
                MethodInfo prefix = typeof(AutoTranslatorSAFieldGuard).GetMethod(nameof(ApplyDefBatchPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                GNH.LocalFixes.LocalFixesMod.HarmonyInstance.Patch(apply, prefix: new HarmonyMethod(prefix));
                Log.Message("[GNH LocalFixes] SA 自动翻译运行时防护已安装：仅拦截 SizedApparel.* 结构字段的内存注入，label/description 机翻保留。");
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] SA 自动翻译运行时防护安装失败，已让路：" + ex.Message);
            }
        }

        /// <summary>
        /// ApplyDefBatch 的 Prefix：在首批消费之前清洗 MemoryDrop 载荷。
        /// 同一 state 只扫描一次；其它字段/模组一个都不动。
        /// </summary>
        private static bool ApplyDefBatchPrefix(object __0)
        {
            try
            {
                object state = __0;
                if (state == null || ReferenceEquals(state, lastSanitizedState)) return true;
                lastSanitizedState = state;
                object payload = GetField(state, "Payload");
                if (payload == null) return true;
                object defsObj = GetField(payload, "DefsByType");
                IList defs = defsObj as IList;
                if (defs == null) return true;
                int removed = 0;
                List<string> examples = null;
                for (int i = 0; i < defs.Count; i++)
                {
                    object item = defs[i];
                    if (item == null) continue;
                    string typeName = GetField(item, "DefTypeName") as string;
                    if (string.IsNullOrEmpty(typeName) || !typeName.StartsWith("SizedApparel.", StringComparison.Ordinal)) continue;
                    IDictionary data = GetField(item, "Data") as IDictionary;
                    if (data == null) continue;
                    List<object> bad = null;
                    foreach (DictionaryEntry kv in data)
                    {
                        string key = kv.Key as string;
                        if (!IsBlockedPath(typeName, key)) continue;
                        if (bad == null) bad = new List<object>();
                        bad.Add(kv.Key);
                    }
                    if (bad == null) continue;
                    for (int k = 0; k < bad.Count; k++)
                    {
                        data.Remove(bad[k]);
                        removed++;
                        if (examples == null) examples = new List<string>();
                        if (examples.Count < 6) examples.Add(typeName + ":" + bad[k]);
                    }
                }
                if (removed > 0)
                {
                    Log.Message("[GNH LocalFixes] SA 自动翻译运行时防护：拦截 " + removed.ToString()
                        + " 个结构字段内存注入，例：" + string.Join(" | ", examples.ToArray()));
                }
            }
            catch (Exception ex)
            {
                if (!warned)
                {
                    warned = true;
                    Log.Warning("[GNH LocalFixes] SA 自动翻译运行时防护：结构探测失败，本次放行不改数据：" + ex.Message);
                }
            }
            return true;
        }

        /// <summary>仅命中 SizedApparel.* 的结构字段；显示用 label/description 不在名单。</summary>
        private static bool IsBlockedPath(string typeName, string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (UnsafeLeafFields.Contains(p)) return true;
                if (typeName == "SizedApparel.SkeletonDef" && p.Equals("name", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>按名称在实例类型及基类链上取字段值；结构探测用，找不到返回 null。</summary>
        private static object GetField(object inst, string name)
        {
            if (inst == null) return null;
            Type t = inst.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f.GetValue(inst);
                t = t.BaseType;
            }
            return null;
        }
    }
}
