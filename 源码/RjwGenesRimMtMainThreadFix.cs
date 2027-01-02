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
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【121】解决 RimMT 并行执行 RJW_Genes 催情信息素基因 Tick 越界访问 MapPawns
    // ==========================================================================
    //
    // 【症状】（2027-01-01 基线 Player.log L62679 实机 ERROR）
    //   [RimMT] Pawn 并行异常 娜塔莉娅: System.Exception: Accessing map pawns off main thread -
    //   this is never allowed due to list pooling and will result in modification exceptions elsewhere in code.
    //   at Verse.MapPawns.get_AllPawnsUnspawned() <- RJW_Genes.Gene_Aphrodisiac_Pheromones.AffectedPawns()
    //
    // 【根因（反编译 Rjw-Genes.dll 与 RimMT.dll 实证）】
    //   1) RJW_Genes.Gene_Aphrodisiac_Pheromones.Tick() 每 1250 ticks（可由 TickIntervalExtension 配置）
    //      通过 AffectedPawns() 访问 map.mapPawns.AllPawns 遍历同图角色，再调用 GenSight 与 AddHediff；
    //   2) RimMT 将 Pawn_GeneTracker.GeneTrackerTick() 放入 ExecuteParallelPhase() 并行执行，
    //      而原版 MapPawns.get_AllPawnsUnspawned() 禁止在非主线程访问。
    //      同时 RimMT 自带 MainThreadInvoker.Enqueue(Action)，并在每帧并行阶段结束立刻在主线程
    //      调用 MainThreadInvoker.FlushAll() 清空队列。
    //
    // 【修法（保意图 + 零高频分配）】
    //   在 RJW_Genes.Gene_Aphrodisiac_Pheromones.Tick() 上挂 Prefix(Gene __instance)：
    //     · 已在主线程（UnityData.IsInMainThread == true）→ 直接返回 true 原样执行；
    //     · 在并行线程中：先做零分配快速预筛（pawn == null / Map == null / 未命中哈希间隔 tick
    //       直接 return false —— 反编译确认 1.6/1.7 基类 Verse.Gene.Tick() 为空方法 {}）；
    //     · 仅在每 1250 ticks 真正命中触发的那 1 帧，将其入队 RimMT.MainThreadInvoker.Enqueue，
    //       在本帧并行结束后立刻由主线程原样重放 __instance.Tick()，既消除跨线程报错又 100%
    //       保留催情信息素散发、燃气面罩过滤与目光判定。
    //
    // 【自动让路】
    //   · 独立开关 rjwGenesPheromoneMainThread 关闭 → 不安装，Prefix 内亦二次核对开关；
    //   · 未同时启用 RJW_Genes 与 RimMT、或目标方法/Enqueue 缺失 → 安静跳过；
    //   · 通过 IL 扫描检测目标方法体内若已加入 get_IsInMainThread 主线程守卫 → 上游已修复，自动让路。
    // ==========================================================================
    internal static class RjwGenesRimMtMainThreadFix
    {
        private const int DefaultPheromoneInterval = 1250;

        private static bool installed;
        private static readonly LocalFixesMod.FastToggle s_toggle =
            new LocalFixesMod.FastToggle("rjwGenesPheromoneMainThread");
        private static Action<Action> s_enqueueMainThread;
        private static Type s_extType;
        private static FieldInfo s_extIntervalField;
        private static readonly ConcurrentDictionary<GeneDef, int> s_intervalByDef = new ConcurrentDictionary<GeneDef, int>();

        /// <summary>安装 RJW_Genes 催情信息素基因与 RimMT 主线程调度桥接护栏（幂等）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type geneType = StartupTypeCache.FindType("RJW_Genes.Gene_Aphrodisiac_Pheromones");
            Type invokerType = StartupTypeCache.FindType("RimMT.MainThreadInvoker");
            if (geneType == null || invokerType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【121】未同时检测到 RJW_Genes 与 RimMT 目标类型，跳过（自动让路）。");
                return;
            }

            MethodInfo mTick = AccessTools.DeclaredMethod(geneType, "Tick");
            MethodInfo mEnqueue = AccessTools.Method(invokerType, "Enqueue", new[] { typeof(Action) });
            if (mTick == null || mEnqueue == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【121】RJW_Genes.Gene_Aphrodisiac_Pheromones.Tick 或 RimMT.MainThreadInvoker.Enqueue 签名变更，跳过（自动让路）。");
                return;
            }

            if (AlreadyChecksMainThread(mTick))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【121】检测到上游 Gene_Aphrodisiac_Pheromones.Tick 已自带主线程判定，自动让路。");
                return;
            }

            try
            {
                s_enqueueMainThread = (Action<Action>)Delegate.CreateDelegate(typeof(Action<Action>), mEnqueue);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【121】绑定 RimMT.MainThreadInvoker.Enqueue 委托失败，跳过：" + ex.Message);
                return;
            }

            s_extType = StartupTypeCache.FindType("RJW_Genes.TickIntervalExtension");
            if (s_extType != null)
            {
                s_extIntervalField = AccessTools.Field(s_extType, "tickInterval");
            }

            LocalFixesMod.HarmonyInstance.Patch(
                mTick,
                prefix: new HarmonyMethod(typeof(RjwGenesRimMtMainThreadFix), "Tick_Prefix"));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【121】已安装 RJW_Genes 催情信息素与 RimMT 主线程分流桥接（零高频分配，消除并行 MapPawns 红字并保留完整效果）。");
        }

        /// <summary>反汇编检查上游目标方法是否已自带 UnityData.IsInMainThread 判定；已自带则返回 true 以便自动让路。</summary>
        private static bool AlreadyChecksMainThread(MethodInfo target)
        {
            try
            {
                MethodInfo getter = AccessTools.PropertyGetter(typeof(UnityData), "IsInMainThread");
                if (getter == null)
                {
                    return false;
                }
                List<CodeInstruction> il = PatchProcessor.GetCurrentInstructions(target);
                if (il == null)
                {
                    return false;
                }
                for (int i = 0; i < il.Count; i++)
                {
                    if ((il[i].opcode == OpCodes.Call || il[i].opcode == OpCodes.Callvirt)
                        && ReferenceEquals(il[i].operand, getter))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // 探测失败不阻断补丁安装
            }
            return false;
        }

        /// <summary>按 GeneDef 读取并并发缓存催情信息素基因的触发周期（TickInterval），def 为空或读取失败时返回默认值。</summary>
        private static int ResolveTickInterval(Gene gene)
        {
            GeneDef def = gene == null ? null : gene.def;
            if (def == null)
            {
                return DefaultPheromoneInterval;
            }

            int cached;
            if (s_intervalByDef.TryGetValue(def, out cached))
            {
                return cached;
            }

            int interval = DefaultPheromoneInterval;
            try
            {
                if (s_extType != null && s_extIntervalField != null && def.modExtensions != null)
                {
                    for (int i = 0; i < def.modExtensions.Count; i++)
                    {
                        DefModExtension ext = def.modExtensions[i];
                        if (ext != null && s_extType.IsInstanceOfType(ext))
                        {
                            int val = (int)s_extIntervalField.GetValue(ext);
                            interval = val > 0 ? val : 1;
                            break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                interval = DefaultPheromoneInterval;
            }

            s_intervalByDef[def] = interval;
            return interval;
        }

        /// <summary>非主线程时先零分配跳过非触发帧，仅命中触发帧排回 RimMT 主线程（返回 false 阻止工作线程越权执行，主线程返回 true 正常执行）。</summary>
        private static bool Tick_Prefix(Gene __instance)
        {
            if (UnityData.IsInMainThread)
            {
                return true;
            }
            if (!s_toggle.IsEnabled())
            {
                return true;
            }

            Pawn pawn = __instance == null ? null : __instance.pawn;
            if (pawn == null || pawn.Map == null || s_enqueueMainThread == null)
            {
                return false;
            }

            int interval = ResolveTickInterval(__instance);
            if (!pawn.IsHashIntervalTick(interval))
            {
                // 在非触发帧里基类 Gene.Tick() 为空实现，直接零分配返回即可。
                return false;
            }

            Gene captured = __instance;
            s_enqueueMainThread(delegate
            {
                if (captured != null && captured.Active && captured.pawn != null
                    && !captured.pawn.Dead && !captured.pawn.Destroyed && captured.pawn.Map != null)
                {
                    captured.Tick();
                }
            });
            return false;
        }
    }
}
