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
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【112】HugsLib 快速测试硬编码 5% 球面致多派系基地选址饱和报错
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机通过 HugsLib 快速测试开局时）
    //   使用 HugsLib「Quickstarter / 快速测试」生成测试世界与地图时，一次性连续刷出
    //   19 条红字：
    //     Failed to find faction base tile for 红松联盟 / 安保-突击与合围军事承包商 / ...
    //     Failed to find faction base tile for   （来自道路生成阶段 faction=null）
    //   紧接着这些无法分配合法定居点的派系及道路节点全部错误退回 new PlanetTile(0, layer)。
    //
    // 【根因（HugsLib.dll + Assembly-CSharp.dll 反编译实证）】
    //   1) HugsLib.Quickstart.QuickstartController.ApplyQuickstartConfiguration()
    //      （IL offset 84..104）没有在 QuickstartSettings 提供星球覆盖率选项，而是硬编码向
    //      WorldGenerator.GenerateWorld(...) 传入 planetCoverage = 0.05f（5% 极微型球面），
    //      同时传入 factions = null 以生成全部已启用模组的非隐藏派系。
    //   2) 原版 TileFinder.IsValidTileForNewSettlement 要求每个定居点必须位于可建基地陆地、
    //      且周围不能与已有定居点紧邻（!AnySettlementBaseAtOrAdjacent）。
    //   3) 在千余模组、数十个初始派系的重度模组环境下，5% 球面的可建陆地与不紧邻容量极小，
    //      InitializeFactions 尚未摆完所有非隐藏派系首府便已将合法陆地格 100% 占满，随后
    //      排在后面的派系与 WorldGenStep_Roads.GenerateRoadEndpoints（传 faction=null）必报
    //      19 条 Failed to find faction base tile。
    //
    // 【修法（精准 IL 守卫 + 按需自适应覆盖率）】
    //   使用 Harmony Transpiler 在 ApplyQuickstartConfiguration 把字面量 0.05f 压栈传给
    //   WorldGenerator.GenerateWorld 前，插入对 ResolveSafeCoverage(float) 的调用：
    //   · 沿 FactionGenerator.InitializeFactions 同款口径统计当前已启用非隐藏初始派系定居点总数；
    //   · 原版/轻度环境（初始定居点基数 <= 15 个）原样保留 0.05f，不改变原有快速加载行为；
    //   · 重度多派系环境（> 15 个）按 Mathf.Clamp(Mathf.Max(0.30f, requiredBases * 0.006f), original, 1.0f)
    //     自适应上调本次测试球面覆盖率，从源头保证多派系首府与道路节点拥有充足合法陆地格。
    //
    // 【自动让路】
    //   · 独立开关 hugsQuickstartCoverageCompat 关闭 → 不安装；
    //   · 未启用 UnlimitedHugs.HugsLib（未找到 QuickstartController）→ 安静跳过；
    //   · 若上游 HugsLib 改用大于等于 0.30f 的覆盖率或改为从配置读取而非硬编码 0.05f
    //     紧邻 GenerateWorld 调用，Transpiler 命中数 != 1 → 原样返回指令流并记日志自动让路。
    // ==========================================================================
    public static class HugsQuickstartCoverageCompatFix
    {
        private static bool installed;
        private static bool s_transpilerYielded;
        private static bool s_loggedAdjustment;

        private static readonly MethodInfo s_resolveSafeCoverageMethod = AccessTools.Method(
            typeof(HugsQuickstartCoverageCompatFix),
            nameof(ResolveSafeCoverage),
            new Type[] { typeof(float) });

        /// <summary>由开关 hugsQuickstartCoverageCompat 控制，为 HugsLib 快速测试安装球面覆盖率自适应守卫。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;
            s_transpilerYielded = false;
            s_loggedAdjustment = false;

            Type controllerType = GenTypes.GetTypeInAnyAssembly("HugsLib.Quickstart.QuickstartController");
            if (controllerType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【112】未检测到 UnlimitedHugs.HugsLib（QuickstartController），跳过快速测试球面兼容。");
                return;
            }

            MethodInfo target = AccessTools.Method(controllerType, "ApplyQuickstartConfiguration", Type.EmptyTypes);
            if (target == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【112】未找到 QuickstartController.ApplyQuickstartConfiguration()，保守自动让路。");
                return;
            }

            if (s_resolveSafeCoverageMethod == null)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【112】未能解析 ResolveSafeCoverage 方法引用，保守自动让路。");
                return;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                target,
                transpiler: new HarmonyMethod(typeof(HugsQuickstartCoverageCompatFix), nameof(Transpiler)));

            if (!s_transpilerYielded)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【112】HugsQuickstartCoverageCompatFix 已启用：仅在多派系环境下为 HugsLib 快速测试自适应上调 5% 测试球面覆盖率。");
            }
        }

        /// <summary>定位向 WorldGenerator.GenerateWorld 传入硬编码 0.05f 覆盖率的参数栈位点，并在其后调用 ResolveSafeCoverage。</summary>
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int matchIndex = -1;
            int matchCount = 0;

            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ci = list[i];
                if (ci.opcode != OpCodes.Ldc_R4 || !(ci.operand is float fv) || Math.Abs(fv - 0.05f) >= 0.001f)
                {
                    continue;
                }

                int limit = Math.Min(list.Count - 1, i + 12);
                bool followedByGenerateWorld = false;
                for (int j = i + 1; j <= limit; j++)
                {
                    CodeInstruction callCi = list[j];
                    if ((callCi.opcode == OpCodes.Call || callCi.opcode == OpCodes.Callvirt)
                        && callCi.operand is MethodInfo mi
                        && string.Equals(mi.Name, "GenerateWorld", StringComparison.Ordinal)
                        && mi.DeclaringType != null
                        && string.Equals(mi.DeclaringType.FullName, "RimWorld.Planet.WorldGenerator", StringComparison.Ordinal))
                    {
                        followedByGenerateWorld = true;
                        break;
                    }
                }

                if (followedByGenerateWorld)
                {
                    matchIndex = i;
                    matchCount++;
                }
            }

            if (matchCount != 1 || matchIndex < 0)
            {
                s_transpilerYielded = true;
                LocalFixesMod.SafeLogMessage(string.Format(
                    "[GNH LocalFixes] 【112】ApplyQuickstartConfiguration 中硬编码 0.05f -> GenerateWorld 匹配数={0}（预期 1），上游可能已改写，自动让路。",
                    matchCount));
                return list;
            }

            list.Insert(matchIndex + 1, new CodeInstruction(OpCodes.Call, s_resolveSafeCoverageMethod));
            return list;
        }

        /// <summary>在世界生成传入 0.05f 时统计当前激活非隐藏初始派系定居点数，轻度环境原样保留 0.05f，多派系环境自适应上调。</summary>
        public static float ResolveSafeCoverage(float originalCoverage)
        {
            try
            {
                if (originalCoverage >= 0.30f)
                {
                    return originalCoverage;
                }

                int requiredBases = CountRequiredInitialSettlements();
                if (requiredBases <= 15)
                {
                    return originalCoverage;
                }

                float target = Mathf.Clamp(Mathf.Max(0.30f, requiredBases * 0.006f), originalCoverage, 1.0f);
                target = (float)Math.Round(target, 2);

                if (!s_loggedAdjustment)
                {
                    s_loggedAdjustment = true;
                    LocalFixesMod.SafeLogMessage(string.Format(
                        "[GNH LocalFixes] 【112】检测到当前启用模组含 {0} 个初始非隐藏派系定居点基数，5% 极微球面不足以容纳；已将 HugsLib 快速测试星球覆盖率由 {1:0.00} 自适应调整为 {2:0.00}。",
                        requiredBases, originalCoverage, target));
                }

                return target;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【112】计算安全星球覆盖率时出现异常，已回退原值：" + ex.Message);
                return originalCoverage;
            }
        }

        /// <summary>按与原版 FactionGenerator.InitializeFactions 一致的口径统计所有非隐藏、非玩家初始派系应生成的起始定居点数量。</summary>
        private static int CountRequiredInitialSettlements()
        {
            List<FactionDef> all = DefDatabase<FactionDef>.AllDefsListForReading;
            if (all == null || all.Count == 0)
            {
                return 0;
            }

            int total = 0;
            int count = all.Count;
            for (int i = 0; i < count; i++)
            {
                FactionDef fac = all[i];
                if (fac == null || fac.isPlayer || fac.hidden || fac.requiredCountAtGameStart <= 0)
                {
                    continue;
                }

                bool replaced = false;
                for (int j = 0; j < count; j++)
                {
                    FactionDef other = all[j];
                    if (other != null && other != fac && other.requiredCountAtGameStart > 0 && other.replacesFaction == fac)
                    {
                        replaced = true;
                        break;
                    }
                }

                if (!replaced)
                {
                    total += fac.requiredCountAtGameStart;
                }
            }

            return total;
        }
    }
}
