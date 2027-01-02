// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    /// <summary>
    /// 【79】压制「假冲突」的服装报错 —— 两件衣服层相同、但干扰部位互不相交。
    ///
    /// <para>
    /// ① 症状：日志里刷
    /// <c>某某 generated with apparel that cannot be worn together: 短裙 …, 围裙 …</c>
    /// 2026-12-06 实测一局 43 条，形态完全一致。
    /// </para>
    ///
    /// <para>
    /// ② 根因（反编译 1.7.5028.893 + 运行时探针，两样都已取证）：
    /// 原版 <c>PawnApparelGenerator</c> 里有 <b>两套互不等价</b>的判据 ——
    /// <list type="bullet">
    /// <item>生成阶段 <c>PossibleApparelSet.PairOverlapsAnything</c>
    ///   比「新项的 (layer, interfering) 是否已在 lgps 里」，
    ///   实际等价于 <b>interfering ∩ interfering</b>；</item>
    /// <item>穿完后 <c>PossibleApparelSet.GiveToPawn</c> 的事后检查用
    ///   <c>ApparelUtility.CanWearTogether</c>：先找共同 layer，
    ///   再比 <b>A.bodyPartGroups 是否落在 B.interfering 里</b>。</item>
    /// </list>
    /// 探针实测（<c>ChSkirt</c> vs <c>VAE_Apparel_Apron</c>）：
    /// <code>
    /// Apron  : layers=[Middle] bodyPartGroups=[Neck,Torso,Feet]
    ///          interfering=[Torso,Neck,Feet,ChestBPG,GenitalsBPG,AnusBPG]
    /// ChSkirt: layers=[Middle] bodyPartGroups=[Legs,Feet]
    ///          interfering=[Legs,GonadsBPG]
    /// </code>
    /// 两边 <c>interfering</c> <b>无交集</b> → 生成阶段放过；
    /// 但 <c>Feet ∈ ChSkirt.bodyPartGroups</c> 且 <c>Feet ∈ Apron.interfering</c>
    /// → <c>CanWearTogether</c> 判 false → 事后报错。
    /// 而 <c>GiveToPawn</c> <b>只 Log.Error、不回滚</b>（衣服已经在身上了）。
    /// </para>
    ///
    /// <para>
    /// ③ 修法（⚠ 让步：<b>只少报日志，穿衣与数值一律照原版</b>）：
    /// 用 Prefix 接管 <c>GiveToPawn</c>，逐行照抄原版（MakeThing →
    /// PostProcessGeneratedGear → HasPartsToWear → Wear），
    /// 只把事后检查改成：<b>两边 interfering 无交集的「假冲突」不报，真冲突照报</b>。
    /// 因为原版这里是「发现第一个冲突就 return」，我改成「假冲突跳过、继续查」，
    /// 有真冲突时仍然照原版报一次并停止 —— 所以<b>真问题一条都不会被藏起来</b>。
    /// </para>
    ///
    /// <para>
    /// ④ <b>三段式：先预算、后提交（2026-12-06 由 GPT 复审指出后重写）</b>：
    /// 早先的版本把「穿衣」放在前面、把「冲突分类」放在后面，
    /// 一旦后者抛异常就 <c>return true</c> 让原版重跑 —— 但那时衣服已经穿上了，
    /// 原版会再 <c>MakeThing</c> + <c>Wear</c> 一遍，小人身上就多出一批。
    /// 现在把「所有可能抛的」都挪到穿衣之前：
    /// <list type="bullet">
    /// <item>预算阶段抛 → <c>return true</c>（此刻还没做任何事，安全）；</item>
    /// <item>提交阶段抛 → <c>return false</c>（绝不能让原版重跑，否则重复着装）。</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// ⑤ 自动让路：
    /// <list type="bullet">
    /// <item>找不到 <c>PossibleApparelSet</c> / <c>GiveToPawn(Pawn)</c> / <c>aps</c> 字段 → 不装；</item>
    /// <item>开关 <c>apparelFalseConflictQuiet</c> 关掉 → 直接 return true，走原版；</item>
    /// <item>预算阶段出异常 → 打印一行后 return true，走原版（安全）；</item>
    /// <item>提交阶段出异常 → 打印一行后 return false（不重跑，避免重复着装）。</item>
    /// </list>
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_GiveToPawn_QuietFalseConflict
    {
        internal const string ToggleId = "apparelFalseConflictQuiet";

        private static FieldInfo apsField;

        /// <summary>本次启动累计压掉了多少条假冲突日志（只在第一次打一行 INFO 自证）。</summary>
        private static int swallowed;

        /// <summary>
        /// 把补丁挂到 <c>PossibleApparelSet.GiveToPawn(Pawn)</c> 上。
        /// <para>
        /// ★ 用显式签名（<c>new[] { typeof(Pawn) }</c>）而不是两参数的模糊查找：
        ///   一旦某个版本给 <c>GiveToPawn</c> 加了同名重载，<c>AccessTools.Method(t, "GiveToPawn")</c>
        ///   会抛 <c>AmbiguousMatchException</c>，那时连 Prepare 自己都崩了，谈不上「安静让路」。
        ///   2026-12-06 由 GPT 复审指出。
        /// </para>
        /// </summary>
        private static MethodBase TargetMethod()
        {
            System.Type t = StartupTypeCache.FindType("RimWorld.PawnApparelGenerator+PossibleApparelSet");
            if (t == null)
            {
                return null;
            }
            return AccessTools.Method(t, "GiveToPawn", new[] { typeof(Pawn) }, null);
        }

        /// <summary>拿不到目标就整组让路。</summary>
        private static bool Prepare()
        {
            System.Type t = StartupTypeCache.FindType("RimWorld.PawnApparelGenerator+PossibleApparelSet");
            if (t == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【79】让路：找不到 PossibleApparelSet 类型。");
                return false;
            }
            if (AccessTools.Method(t, "GiveToPawn", new[] { typeof(Pawn) }, null) == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【79】让路：找不到 PossibleApparelSet.GiveToPawn(Pawn)。");
                return false;
            }
            apsField = AccessTools.Field(t, "aps");
            if (apsField == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【79】让路：找不到 PossibleApparelSet.aps 字段。");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 判断这一对是不是「假冲突」：<c>CanWearTogether</c> 判 false，但两边 interfering 无交集。
        /// 任何一边拿不到干扰集，一律按<b>真冲突</b>处理（宁可多报，不可漏报）。
        /// </summary>
        private static bool IsFalseConflict(ThingStuffPair a, ThingStuffPair b, BodyDef body)
        {
            if (body == null || a.thing == null || b.thing == null)
            {
                return false;
            }
            ApparelProperties pa = a.thing.apparel;
            ApparelProperties pb = b.thing.apparel;
            if (pa == null || pb == null)
            {
                return false;
            }
            if (ApparelUtility.CanWearTogether(a.thing, b.thing, body))
            {
                return false;       // 原版也判能穿，本来就不会报
            }
            BodyPartGroupDef[] ia = pa.GetInterferingBodyPartGroups(body);
            BodyPartGroupDef[] ib = pb.GetInterferingBodyPartGroups(body);
            if (ia == null || ib == null || ia.Length == 0 || ib.Length == 0)
            {
                return false;       // 拿不到干扰集 → 按真冲突处理
            }
            for (int i = 0; i < ia.Length; i++)
            {
                for (int j = 0; j < ib.Length; j++)
                {
                    if (ia[i] == ib[j])
                    {
                        return false;   // 有交集 = 真冲突
                    }
                }
            }
            return true;            // 无交集 = 假冲突
        }

        /// <summary>
        /// 接管 <c>GiveToPawn</c>：穿衣逻辑逐行照抄原版，只改事后检查的报错条件。
        /// 返回 false 表示不执行原方法（我们自己已经做完了）。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(object __instance, Pawn pawn)
        {
            if (!LocalFixesMod.IsFixEnabled(ToggleId))
            {
                return true;        // 开关关着 → 走原版
            }
            if (__instance == null || pawn == null || apsField == null)
            {
                return true;
            }

            List<ThingStuffPair> aps;
            try
            {
                aps = apsField.GetValue(__instance) as List<ThingStuffPair>;
            }
            catch (System.Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【79】读 aps 失败，走原版：" + ex.GetType().Name);
                return true;
            }
            if (aps == null)
            {
                return true;
            }

            // ══════════════════════════════════════════════════════════════════
            // 三段式：先预算、后提交
            //
            // 【为什么必须拆】早先的写法把「穿衣」放前面、「冲突分类」放后面，
            //   后段一抛就 return true 让原版重跑 —— 但那时衣服已经穿上了，
            //   原版会再 MakeThing + Wear 一遍，小人身上就多出一批。
            //   这是「非事务式回退」，2026-12-06 由 GPT 复审指出。
            // ══════════════════════════════════════════════════════════════════

            BodyDef body = pawn.RaceProps == null ? null : pawn.RaceProps.body;

            // ── ① 预算：算出第一个真冲突的下标对（**无副作用**）─────────────
            //    这里会反射调 GetInterferingBodyPartGroups，可能抛 ——
            //    但此刻还没做任何事，退回原版是安全的。
            int conflictJ = -1;
            int conflictK = -1;
            try
            {
                bool found = false;
                for (int j = 0; j < aps.Count && !found; j++)
                {
                    for (int k = 0; k < aps.Count; k++)
                    {
                        if (j == k)
                        {
                            continue;
                        }
                        if (ApparelUtility.CanWearTogether(aps[j].thing, aps[k].thing, body))
                        {
                            continue;
                        }
                        if (IsFalseConflict(aps[j], aps[k], body))
                        {
                            continue;       // 假冲突：不算冲突
                        }
                        conflictJ = j;
                        conflictK = k;
                        found = true;
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                // 此刻还没穿衣，退回原版是安全的
                LocalFixesMod.SafeLogWarning(
                    "[GNH LocalFixes] 【79】冲突预算失败，交回原版（尚未穿衣，安全）：" + ex.GetType().Name);
                return true;
            }

            // ── ② 提交：穿衣（逐行照抄原版；此处出错**绝不能让原版重跑**）────
            try
            {
                for (int i = 0; i < aps.Count; i++)
                {
                    Apparel apparel = (Apparel)ThingMaker.MakeThing(aps[i].thing, aps[i].stuff);
                    PawnGenerator.PostProcessGeneratedGear(apparel, pawn);
                    if (ApparelUtility.HasPartsToWear(pawn, apparel.def))
                    {
                        pawn.apparel.Wear(apparel, dropReplacedApparel: false);
                    }
                }
            }
            catch (System.Exception ex)
            {
                // 已经改过 pawn.apparel 了。这时 return true 会让原版再穿一遍，
                // 结果是重复的衣物 —— 所以一律 return false，并把异常记下来。
                LocalFixesMod.SafeLogWarning(
                    "[GNH LocalFixes] 【79】穿衣阶段异常，已中止（不重跑原版以免重复着装）：" + ex.GetType().Name);
                return false;
            }

            // ── ③ 按预算结果收尾（**不抛**）────────────────────────────────
            if (conflictJ >= 0)
            {
                // 真冲突：照原版报一次
                try
                {
                    Log.Error(pawn + " generated with apparel that cannot be worn together: "
                              + aps[conflictJ] + ", " + aps[conflictK]);
                }
                catch (System.Exception)
                {
                    // 日志自己坏了也只能算了
                }
                return false;
            }

            // 全部是假冲突（或压根没冲突）：静默结束
            try
            {
                swallowed++;
                if (swallowed == 1)
                {
                    LocalFixesMod.SafeLogMessage(
                        "[GNH LocalFixes] 【79】已开始压制「假冲突」服装报错（两件同层、但干扰部位无交集）。"
                        + "首批样例共 " + aps.Count + " 件。真冲突（两边干扰部位有交集）仍照常报。");
                }
            }
            catch (System.Exception)
            {
                // 统计与日志失败不影响结果
            }
            return false;
        }
    }
}
