// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    /// <summary>
    /// 【衣物层探针】记录 ApparelUtility.CanWearTogether 判定「不能一起穿」时的**运行时**数据。
    ///
    /// <para>
    /// 为什么需要它（2026-12-05）：
    /// 日志里出现 41 条
    /// <c>generated with apparel that cannot be worn together: 围裙 …, 短裙 …</c>，
    /// 但磁盘上 <c>VAE_Apparel_Apron</c> 的 <c>layers</c> 是 <c>['Middle']</c>、
    /// <c>VAE_Apparel_Skirt</c> 是 <c>['OnSkin']</c> —— 按 <c>CanWearTogether</c> 的逻辑，
    /// 第一关「找共同层」找不到就 <c>return true</c>，**根本不该报**。
    /// 而且整条继承链（ApparelMakeableBase → ApparelBase → ApparelNoQualityBase）
    /// 都没有 <c>layers</c> 节点，不存在「继承污染」。
    /// </para>
    ///
    /// <para>
    /// 所以**运行时的值一定和磁盘上的不一样**，而日志只打了 label（「围裙」「短裙」），
    /// 看不到 defName、layers、bodyPartGroups。本探针就是把这几样打到日志里。
    /// </para>
    ///
    /// <para>
    /// ★ 为什么默认开启：这件事**只在世界生成阶段发生**（-quicktest 一次性生成大量派系领袖），
    /// 用户只遇到过一次，万一没开就错过现场了。而它**只在判定失败时才输出**，
    /// 那本身就是罕见事件（一局 41 次），不会刷屏。
    /// 排查完可以在设置里关掉，或直接把本项删掉。
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(ApparelUtility), nameof(ApparelUtility.CanWearTogether))]
    internal static class Patch_ApparelUtility_CanWearTogether_Probe
    {
        private const string ToggleId = "apparelLayerProbe";

        private static bool reported;

        /// <summary>
        /// 只在判定「不能一起穿」（<c>__result == false</c>）时输出两件的运行时数据。
        /// 正常能穿的情况一条都不打，所以不会把日志刷满。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(ThingDef A, ThingDef B, BodyDef body, bool __result)
        {
            // 只在「判定不能一起穿」时输出 —— 正常能穿的情况一条都不打。
            if (__result)
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled(ToggleId))
            {
                return;
            }

            try
            {
                Log.Warning("[衣物层探针] CanWearTogether 判定为「不能一起穿」，运行时数据如下："
                            + "\n  A = " + Dump(A, body)
                            + "\n  B = " + Dump(B, body)
                            + "\n  （磁盘上 VAE_Apparel_Apron 的 layers 是 Middle、"
                            + "VAE_Apparel_Skirt 是 OnSkin，按代码不该判 false；"
                            + "如果上面打出来两者 layers 有交集，就是运行时被改过）");

                if (!reported)
                {
                    reported = true;
                    Log.Warning("[衣物层探针] 以上为本次启动的第一条样本；后续同样情况只输出同类信息，"
                                + "排查完请在设置里关掉「衣物层探针」，或告知作者移除本项。");
                }
            }
            catch
            {
                // 探针自己绝不许抛 —— 它在 Postfix 里，抛了会连累原方法。
            }
        }

        /// <summary>
        /// 把一件衣服的 defName / label / layers / bodyPartGroups / interfering 拼成一行。
        /// <c>GetInterferingBodyPartGroups</c> 单独 try 住 —— 它对某些异常 BodyDef 可能抛，
        /// 而探针自己绝不能因为内部异常把原方法带崩。
        /// </summary>
        private static string Dump(ThingDef def, BodyDef body)
        {
            if (def == null)
            {
                return "(null)";
            }
            ApparelProperties ap = def.apparel;
            if (ap == null)
            {
                return def.defName + " (apparel == null)";
            }

            string layers = ap.layers == null || ap.layers.Count == 0
                ? "(空)"
                : string.Join(", ", ap.layers.Select(x => x == null ? "null" : x.defName).ToArray());

            string groups = ap.bodyPartGroups == null || ap.bodyPartGroups.Count == 0
                ? "(空)"
                : string.Join(", ", ap.bodyPartGroups.Select(x => x == null ? "null" : x.defName).ToArray());

            string interfering;
            try
            {
                BodyPartGroupDef[] arr = ap.GetInterferingBodyPartGroups(body);
                interfering = arr == null || arr.Length == 0
                    ? "(空)"
                    : string.Join(", ", arr.Select(x => x == null ? "null" : x.defName).ToArray());
            }
            catch (System.Exception e)
            {
                interfering = "(异常: " + e.GetType().Name + ")";
            }

            return string.Format("{0}（{1}）｜layers=[{2}]｜bodyPartGroups=[{3}]｜interfering=[{4}]",
                def.defName, def.label, layers, groups, interfering);
        }
    }
}
