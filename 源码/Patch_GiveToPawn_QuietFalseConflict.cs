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
    /// 【90】压制「假冲突」的服装报错 —— 两件衣服层相同、但干扰部位互不相交。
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
    /// ④ 自动让路：
    /// <list type="bullet">
    /// <item>找不到 <c>PossibleApparelSet</c> / <c>GiveToPawn</c> / <c>aps</c> 字段 → 不装；</item>
    /// <item>开关 <c>apparelFalseConflictQuiet</c> 关掉 → 直接 return true，走原版；</item>
    /// <item>Prefix 里出任何异常 → 打印一行后 return true，走原版。</item>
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

        /// <summary>拿不到目标就整组让路。</summary>
        private static bool Prepare()
        {
            System.Type t = AccessTools.TypeByName("RimWorld.PawnApparelGenerator+PossibleApparelSet");
            if (t == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【90】让路：找不到 PossibleApparelSet 类型。");
                return false;
            }
            if (AccessTools.Method(t, "GiveToPawn") == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【90】让路：找不到 PossibleApparelSet.GiveToPawn。");
                return false;
            }
            apsField = AccessTools.Field(t, "aps");
            if (apsField == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【90】让路：找不到 PossibleApparelSet.aps 字段。");
                return false;
            }
            return true;
        }

        /// <summary>把补丁挂到 PossibleApparelSet.GiveToPawn 上；类型解析不到就返回 null（等于不装）。</summary>
        private static MethodBase TargetMethod()
        {
            System.Type t = AccessTools.TypeByName("RimWorld.PawnApparelGenerator+PossibleApparelSet");
            return t == null ? null : AccessTools.Method(t, "GiveToPawn");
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
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【90】读 aps 失败，走原版：" + ex.GetType().Name);
                return true;
            }
            if (aps == null)
            {
                return true;
            }

            try
            {
                // ── ① 穿衣：逐行照抄原版 ──────────────────────────────
                for (int i = 0; i < aps.Count; i++)
                {
                    Apparel apparel = (Apparel)ThingMaker.MakeThing(aps[i].thing, aps[i].stuff);
                    PawnGenerator.PostProcessGeneratedGear(apparel, pawn);
                    if (ApparelUtility.HasPartsToWear(pawn, apparel.def))
                    {
                        pawn.apparel.Wear(apparel, dropReplacedApparel: false);
                    }
                }

                // ── ② 事后检查：只报真冲突 ────────────────────────────
                BodyDef body = pawn.RaceProps == null ? null : pawn.RaceProps.body;
                for (int j = 0; j < aps.Count; j++)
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
                            // ★ 假冲突：不报，继续查下一对
                            swallowed++;
                            if (swallowed == 1)
                            {
                                LocalFixesMod.SafeLogMessage(
                                    "[GNH LocalFixes] 【79】已开始压制「假冲突」服装报错（两件同层、但干扰部位无交集）。"
                                    + "首次样例：" + aps[j].thing.defName + " vs " + aps[k].thing.defName
                                    + "。真冲突（两边干扰部位有交集）仍照常报。");
                            }
                            continue;
                        }
                        // 真冲突：照原版报一次并停止
                        Log.Error(pawn + " generated with apparel that cannot be worn together: "
                                  + aps[j] + ", " + aps[k]);
                        return false;
                    }
                }
                return false;           // 全部是假冲突（或压根没冲突）→ 静默结束
            }
            catch (System.Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【90】执行出错，已回退让原版接管："
                                             + ex.GetType().Name);
                return true;            // 出岔子 → 退回原版（宁可多报，不可漏报）
            }
        }
    }
}
