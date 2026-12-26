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
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【82】ShameAndDesire 遇到无社交关系追踪器的机械族 → 原版关系工具空引用
    // ==========================================================================
    //
    // 【症状】（2026-12-26 20:35 全局日志扫描报告 §2；本机日志快照可复现）
    //   游戏运行中机械族（机械静螳、机械蝎蝽、Mech_Pikeman、Mech_Lancer 等）作为
    //   目击者／宾客参与 S&D 的目击与互动时，一次性刷出 19 条 ERROR：
    //     · [S&D] Exposure's sighting handler failed in OnSeen ×4
    //     · [S&D] Reaction SD_Reaction_SeenNaked / SD_Reaction_WatchedNaked failed ×2
    //     · [S&D] Encounter sighting signal failed ×4
    //     · [S&D] ObservationRecorded subscriber failed ×4
    //     · [S&D] A waiting guest reaction failed for Mech_* ×3
    //     · 裸 System.NullReferenceException（Encounters.Personal 链）×2
    //   19 条栈顶统计：15 条落在 LovePartnerRelationUtility.LovePartnerRelationExists，
    //   4 条落在 LovePartnerRelationUtility.HasAnyLovePartner；全部经 S&D 的
    //   SightingReaction.Decide / ReactionSystem.LawFor / InfidelitySystem.PartnerExposed /
    //   InfidelityFluids.OnSighting / Encounters.Personal 等入口。
    //
    // 【根因】
    //   RimWorld 里机械族等非社交 Pawn 没有 Pawn_RelationsTracker（pawn.relations == null），
    //   原版 Pawn.SpawnSetup 自己就写着 `if (relations != null)`，说明这是合法状态。
    //   原版 LovePartnerRelationUtility 的几个查询方法默认传入的 Pawn 一定有 relations：
    //     · LovePartnerRelationExists(first, second)：直接 first.relations.DirectRelationExists(...)
    //     · ExLovePartnerRelationExists(first, second)：同样直接 first.relations.DirectRelationExists(...)
    //     · HasAnyLovePartner(pawn, allowDead)：转调 ExistingLovePartner → pawn.relations.DirectRelations
    //   ShameAndDesire（eagleowl.sd.*，本机核心/不忠/暴露/后宫/癖好 DLL 均 2026-12-22 20:39 版）
    //   在这些入口只判了 other != null / pawn != null，没有判其 relations。机械族没有恋人关系表，
    //   从语义上说就是「没有恋人、没有前任」；直接调用原版工具即 NRE，把整条目击反应链打断。
    //   我们对 S&D 五件套全量反编译统计：LovePartnerRelationExists 147 处、HasAnyLovePartner 17 处、
    //   ExLovePartnerRelationExists 1 处（ShameAndDesire.Detection.PawnBackstory.cs:319，与前者 || 短路相连，
    //   若只堵第一个，机械族会在第二个方法接着炸），没有调用其它会解引用 relations 的 LovePartner 方法。
    //
    // 【修法】
    //   不改 S&D 本体、不吞异常、不伪造关系。给原版 LovePartnerRelationUtility 的上述三个查询方法各挂
    //   一个 Harmony Prefix：
    //     · relations == null（或 pawn/first/second 为 null）→ __result = false，跳过原方法；
    //     · relations != null 的正常 Pawn → return true，原方法一字节不改地照常执行。
    //   「没有关系追踪器 = 没有恋人/前任」与游戏语义一致；仅读 first.relations（不额外要求
    //   second.relations 非空），与三个原方法的读取范围一致。前缀只做空引用判断，零分配；
    //   首次拦截时写一条 INFO 日志留证，之后不再刷日志。
    //
    // 【自动让路／边界】
    //   · 原版 1.6 与 1.7 的这三个方法签名完全一致（均为 public static bool，参数为 Pawn[, Pawn|bool]）；
    //     目标方法缺失（未来游戏重构）→ 写一条日志安静跳过，不抛错、不假装修好。
    //   · ShameAndDesire 作者日后自己补了判空：本前缀只多一次空引用判断，正常 Pawn 仍走原逻辑，
    //     不会覆盖新逻辑；若其改调别的方法则自然不再经过这三个入口。
    //   · 玩家关闭本开关 → TryInstall 不调用 Install，零 Harmony 改动。
    //   · 只影响「调用者把 relations 为 null 的 Pawn 传进这三个原版查询」这一种异常输入；
    //     不改变任何正常殖民者、动物或已有恋人关系的结果，不拦截 Finalizer，不吞真实异常。
    // ==========================================================================

    /// <summary>
    /// 【82】给原版 LovePartnerRelationUtility 的三个关系查询加 relations 空值守卫：
    /// 无社交关系追踪器的机械族按「没有恋人／前任」返回 false；正常 Pawn 一律放行原方法。
    /// </summary>
    internal static class LovePartnerNullRelationsGuard
    {
        private static bool installed;
        private static int loggedGuardHit;

        /// <summary>
        /// 解析并给 LovePartnerRelationExists / ExLovePartnerRelationExists / HasAnyLovePartner
        /// 挂 Prefix。目标方法不存在时写日志后安静让路；前缀解析失败则抛异常交 TryInstall 记 Failed。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            Type utility = typeof(LovePartnerRelationUtility);
            MethodInfo loveExists = AccessTools.Method(utility, "LovePartnerRelationExists", new[] { typeof(Pawn), typeof(Pawn) }, null);
            MethodInfo exLoveExists = AccessTools.Method(utility, "ExLovePartnerRelationExists", new[] { typeof(Pawn), typeof(Pawn) }, null);
            MethodInfo hasAny = AccessTools.Method(utility, "HasAnyLovePartner", new[] { typeof(Pawn), typeof(bool) }, null);

            if (loveExists == null || exLoveExists == null || hasAny == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【82】未找到原版 LovePartnerRelationUtility 的三个关系查询方法（游戏版本可能已重构），跳过 relations 空值守卫。");
                return;
            }

            if (loveExists.ReturnType != typeof(bool) || exLoveExists.ReturnType != typeof(bool) || hasAny.ReturnType != typeof(bool))
            {
                throw new MissingMemberException("LovePartnerRelationUtility 的关系查询方法返回类型已不是 bool，【82】不安装");
            }

            // Prefix 带 Pawn / ref __result 等参数，必须按「名称」查（参数表传 null），不能传 Type.EmptyTypes，
            // 否则 AccessTools.Method 因签名不匹配返回 null。离线单测捕获此接线错误，已订正。
            MethodInfo lovePrefix = AccessTools.Method(typeof(LovePartnerNullRelationsGuard), nameof(LovePartnerRelationExistsPrefix));
            MethodInfo exLovePrefix = AccessTools.Method(typeof(LovePartnerNullRelationsGuard), nameof(ExLovePartnerRelationExistsPrefix));
            MethodInfo hasAnyPrefix = AccessTools.Method(typeof(LovePartnerNullRelationsGuard), nameof(HasAnyLovePartnerPrefix));
            if (lovePrefix == null || exLovePrefix == null || hasAnyPrefix == null)
            {
                throw new MissingMethodException("内部错误：找不到 LovePartnerNullRelationsGuard 的 Prefix 方法");
            }
            HarmonyMethod pLove = new HarmonyMethod(lovePrefix);
            HarmonyMethod pExLove = new HarmonyMethod(exLovePrefix);
            HarmonyMethod pHasAny = new HarmonyMethod(hasAnyPrefix);

            // 红队 Kimi 2026-12-26 修订：三个 Patch 逐个记账；任一抛异常就把此前已挂上的前缀撤回，避免半安装。
            // 回滚后 installed 仍为 false，异常交给 TryInstall 记 Failed（不会把半套守卫当成功）。
            bool lovePatched = false;
            bool exLovePatched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(loveExists, pLove, null, null, null);
                lovePatched = true;
                LocalFixesMod.HarmonyInstance.Patch(exLoveExists, pExLove, null, null, null);
                exLovePatched = true;
                LocalFixesMod.HarmonyInstance.Patch(hasAny, pHasAny, null, null, null);
            }
            catch (Exception ex)
            {
                if (exLovePatched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(exLoveExists, exLovePrefix); } catch (Exception) { }
                }
                if (lovePatched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(loveExists, lovePrefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【82】安装 LovePartner 空值守卫 Prefix 失败，已回滚此前已安装的部分，交由 FixReport 记 Failed", ex);
            }
            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【82】已给原版 LovePartnerRelationUtility.LovePartnerRelationExists / ExLovePartnerRelationExists / HasAnyLovePartner 挂 relations 空值守卫：无社交关系追踪器的机械族按「没有恋人」返回 false，正常 Pawn 走原逻辑。");
        }

        /// <summary>LovePartnerRelationExists(first, second)：first 没有 relations → 没有恋人，返回 false。</summary>
        private static bool LovePartnerRelationExistsPrefix(Pawn first, Pawn second, ref bool __result)
        {
            if (first == null || second == null || first.relations == null)
            {
                __result = false;
                LogGuardHitOnce();
                return false;
            }
            return true;
        }

        /// <summary>ExLovePartnerRelationExists(first, second)：first 没有 relations → 没有前任，返回 false。</summary>
        private static bool ExLovePartnerRelationExistsPrefix(Pawn first, Pawn second, ref bool __result)
        {
            if (first == null || second == null || first.relations == null)
            {
                __result = false;
                LogGuardHitOnce();
                return false;
            }
            return true;
        }

        /// <summary>HasAnyLovePartner(pawn, allowDead)：pawn 没有 relations → 没有任何恋人，返回 false。</summary>
        private static bool HasAnyLovePartnerPrefix(Pawn pawn, bool allowDead, ref bool __result)
        {
            if (pawn == null || pawn.relations == null)
            {
                __result = false;
                LogGuardHitOnce();
                return false;
            }
            return true;
        }

        /// <summary>首次拦截时写一条 INFO 日志留证，之后不再刷日志；只写日志，不参与业务判断。</summary>
        private static void LogGuardHitOnce()
        {
            if (Interlocked.Exchange(ref loggedGuardHit, 1) == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【82】首次拦截：有 Pawn（通常是机械族）的 relations 为 null 时被查询恋人关系，已按「没有恋人／前任」安全返回 false。");
            }
        }
    }
}
