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
    // 【85】ElToro_BAddon 的 BestialLovers Postfix 未判 first.relations 为空 → S&D 机械族目击 NRE 16 条
    // ==========================================================================
    //
    // 【症状】（2026-12-27 13:30 全局扫描报告 §2 / §9；真实会话 PID 5812 日志快照）
    //   13:27:18（11 条）+ 13:29:39（5 条）= 16 条 ERROR：
    //     [S&D] Exposure's sighting handler failed in OnSeen ×4
    //     [S&D] Reaction SD_Reaction_SeenNaked / SD_Reaction_WatchedNaked failed ×2
    //     [S&D] ObservationRecorded subscriber failed ×4
    //     裸 NullReferenceException（Personal 链）×1
    //     [S&D] A waiting guest reaction failed for Mech_* ×3
    //     裸 NullReferenceException ×2
    //   栈顶全部是 ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers.Postfix（token 0x60000c1+0x15），
    //   样本 actor=机械飞螳、witness=机械蝎蝽、Mech_Pikeman2536 / Scyther2535 / Pikeman2538。
    //   同一秒日志有 `[GNH LocalFixes] 【82】首次拦截：…relations 为 null…安全返回 false` → 【82】本身工作正常。
    //
    // 【根因（反编译 + IL 实证）】
    //   第三方 Mods\RJW_玩法_ElToro的人兽杂交\1.7\Assemblies\ElToro_BAddon.dll（416,256 B，2026-12-06 18:42:12，
    //   MVID 40e6ff6acc004e8b8fef3738cfed84a7），类型 ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers：
    //     [HarmonyPatch(typeof(LovePartnerRelationUtility), "LovePartnerRelationExists")]
    //     public static void Postfix(Pawn first, Pawn second, ref bool __result)
    //     {
    //         if (!__result && first != null && first != null &&   // ← 作者把 second != null 写成了第二个 first != null
    //             (first.relations.DirectRelationExists(BestialLovers_MatingCompanion, second)
    //              || first.relations.DirectRelationExists(BestialLovers_ChosenPartner, second)
    //              || first.relations.DirectRelationExists(BestialLovers_LifePartner, second)))
    //             __result = true;
    //     }
    //   IL：IL_0015 `ldarg.0` → IL_0016 `ldfld Pawn::relations` → IL_001b~0021 直接 `DirectRelationExists`，
    //   中间没有任何 relations 判空分支。
    //   机械族等非社交 Pawn 没有 Pawn_RelationsTracker（relations == null，原版 SpawnSetup 自己就 if (relations != null)，
    //   是合法状态）。【82】的 Prefix 已让原版 LovePartnerRelationExists 不再解引用并返回 __result=false，
    //   但 Harmony 的 Postfix 链照常执行 ElToro 的这个 Postfix；它看到 !__result && first != null 就解引用 first.relations → NRE。
    //   也就是说【82】没失效，只是把同样的底层缺陷从原版方法推到了同一链上的第三方 Postfix。
    //   另外同程序集的 Patch_IsLovePartnerRelation_BestialLovers.Postfix 只比较 PawnRelationDef，不解引用 relations，无此问题。
    //
    // 【修法（保意图 · 零功能损失）】
    //   不改第三方 DLL/XML、不动【82】、不吞异常、不伪造关系。本项在 LocalFixes 构造期给 ElToro 的这个 Postfix 方法本身
    //   挂一个 Harmony Prefix（嵌套补丁：被守卫的方法是 ElToro 的 Postfix，而不是原版方法）：
    //     · first == null || second == null || first.relations == null → return false（跳过 ElToro Postfix 方法体）；
    //       不改 __result，让它保持【82】/原版/其它补丁已经算出的值（正常是 false）；首次命中写一条 INFO 留证。
    //     · first、second 非空且 first.relations != null → return true，原 Postfix 一字节不改照样执行；
    //       MatingCompanion / ChosenPartner / LifePartner 三种 BestialLovers 关系判定完全保留。
    //   对 second == null 也跳过，是作者原代码笔误想表达的 `second != null` 本意（避免其它不可预期 NRE）；
    //   对正常 Pawn 没有任何行为差别。
    //
    // 【自动让路／边界】
    //   · 只 patch ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers.Postfix 这一个方法；
    //     装配时校验类型/方法/参数类型与参数名（first、second、__result）完全匹配，否则写 INFO 跳过，不抛错。
    //   · 作者日后自己补了判空：本 Prefix 对正常输入返回 true 放行其新逻辑；对空输入返回 false，跳过的正是作者新逻辑也会
    //     直接返回/无事可做的路径，不会覆盖新逻辑（等效自动让路，与【82】同一边界）；若作者改名/移除该方法则装配时直接跳过。
    //   · ElToro_BAddon 未启用或缺失 → AccessTools.TypeByName 为 null，写 INFO 跳过；关闭本开关 → TryInstall 不调用 Install。
    //   · 时机：LocalFixes Mod 构造函数期立即安装。当前 activeMods LocalFixes 位次 1193 > ElToro.BAddon 1043，
    //     且 About.xml 的 loadAfter 早已登记 ElToro.BAddon；所有活跃模组程序集在 CreateModClasses 之前已加载，
    //     因此不依赖 ElToro 的 Harmony 外层补丁在本项之前还是之后挂上：即使 ElToro 的外层原版补丁已先生成，
    //     Harmony 外层 replacement 也是通过 MethodInfo token 直接调用 ElToro 的 Postfix（0Harmony 源码
    //     MethodCreator.AddPrefixes/AddPostfixes 发 Code.Call），而 PatchTools.DetourMethod 用 MonoMod
    //     DetourFactory.CreateDetour 作用在该 Postfix 方法入口，内层 Prefix 仍会生效。
    //     同仓库已有给第三方 Postfix 本身加守卫 Prefix 的先例：LHBodyTypesTextureScopeFix、RimefellerReloadThreadFix。
    //     运行期热路径只做 3 个空引用判断，无 LINQ/分配。
    // ==========================================================================

    /// <summary>
    /// 【85】给 ElToro_BAddon 的 BestialLovers Postfix 加前置空值守卫：
    /// 无 relations 的机械族或空参数跳过该 Postfix；有 relations 的正常 Pawn 照旧执行最佳伴侣关系判定。
    /// </summary>
    internal static class ElToroBestialLoversNullRelationsGuard
    {
        internal const string ToggleId = "eltoroBestialLoversNullRelationsGuard";
        private const string TargetTypeName = "ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers";
        private static bool installed;
        private static int loggedGuardHit;

        /// <summary>
        /// 反射定位 ElToro 的 BestialLovers Postfix 并挂空值守卫 Prefix。
        /// 目标缺失/参数签名或名称变化时写 INFO 自动让路；挂载失败或复核不到自己的 Prefix 时回滚并抛异常交 TryInstall 记 Failed。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            Type patchType = StartupTypeCache.FindType(TargetTypeName);
            if (patchType == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【85】未找到 ElToro_BAddon 的 BestialLovers Postfix 类型（ElToro.BAddon 未启用或作者已改结构），跳过 relations 空值守卫。");
                return;
            }
            MethodInfo postfix = AccessTools.Method(patchType, "Postfix");
            if (postfix == null || !postfix.IsStatic || postfix.ReturnType != typeof(void))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【85】ElToro_BAddon 的 BestialLovers Postfix 已不存在或签名/返回类型已变，跳过 relations 空值守卫。");
                return;
            }
            ParameterInfo[] ps = postfix.GetParameters();
            if (ps.Length != 3
                || ps[0].ParameterType != typeof(Pawn) || ps[0].Name != "first"
                || ps[1].ParameterType != typeof(Pawn) || ps[1].Name != "second"
                || ps[2].ParameterType != typeof(bool).MakeByRefType() || ps[2].Name != "__result")
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【85】ElToro_BAddon 的 BestialLovers Postfix 参数已不是 (Pawn first, Pawn second, ref bool __result)，参数绑定可能不兼容，跳过 relations 空值守卫。");
                return;
            }
            MethodInfo guardPrefix = AccessTools.Method(typeof(ElToroBestialLoversNullRelationsGuard), nameof(BestialLoversPostfixGuardPrefix));
            if (guardPrefix == null)
            {
                throw new MissingMethodException("【85】找不到 ElToroBestialLoversNullRelationsGuard.BestialLoversPostfixGuardPrefix");
            }
            HarmonyMethod hmPrefix = new HarmonyMethod(guardPrefix);
            bool patched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(postfix, hmPrefix, null, null, null);
                patched = true;
                // 复核：守卫 Prefix 必须出现在 ElToro Postfix 自身的补丁表里，防止 Harmony 静默失败。
                Patches info = Harmony.GetPatchInfo(postfix);
                bool present = false;
                if (info != null && info.Prefixes != null)
                {
                    for (int i = 0; i < info.Prefixes.Count; i++)
                    {
                        Patch p = info.Prefixes[i];
                        if (p != null && p.PatchMethod == guardPrefix)
                        {
                            present = true;
                            break;
                        }
                    }
                }
                if (!present)
                {
                    throw new InvalidOperationException("【85】守卫 Prefix 安装后复核未在 ElToro BestialLovers Postfix 补丁表找到自己");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(postfix, guardPrefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【85】安装 ElToro BestialLovers Postfix 空值守卫失败，已回滚，交由 FixReport 记 Failed", ex);
            }
            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【85】已给 ElToro_BAddon.Patch_LovePartnerRelationExists_BestialLovers.Postfix 挂上 relations/空参数守卫 Prefix：first/second 为空或 first.relations 为空（通常是机械族）时跳过该 Postfix，保留当前 __result；有 relations 的普通 Pawn 仍原样执行作者的 BestialLovers 三种关系判定。");
        }

        /// <summary>
        /// Harmony Prefix（挂在 ElToro 的 Postfix 方法上）：返回 false 跳过原作者 Postfix 方法体，返回 true 照常执行。
        /// 仅在 first/second 为空或 first.relations 为空时跳过；不修改 __result，不吞异常，不做任何分配。
        /// </summary>
        private static bool BestialLoversPostfixGuardPrefix(Pawn first, Pawn second)
        {
            if (first == null || second == null || first.relations == null)
            {
                LogGuardHitOnce();
                return false;
            }
            return true;
        }

        /// <summary>首次跳过 ElToro Postfix 时写一条 INFO 留证，之后不再刷日志；只写日志，不参与业务判断。</summary>
        private static void LogGuardHitOnce()
        {
            if (Interlocked.Exchange(ref loggedGuardHit, 1) == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【85】首次拦截：ElToro_BAddon 的 BestialLovers Postfix 收到 first/second 为空或 first.relations 为空的 Pawn（通常是机械族），已安全跳过该 Postfix，保留当前 __result；有 relations 的普通 Pawn 不受影响。");
            }
        }
    }
}
