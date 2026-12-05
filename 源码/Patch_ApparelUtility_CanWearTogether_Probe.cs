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


        /// <summary>
        /// 只在判定「不能一起穿」（<c>__result == false</c>）时输出两件的运行时数据。
        /// 正常能穿的情况一条都不打，所以不会把日志刷满。
        ///
        /// ★ 2026-12-06 收窄（R42 实测后）：
        ///   第一版抓「所有 false」，结果 97 条**全部**是
        ///   <c>Precept_Role.GenerateNewApparelRequirements</c> 路径上的**头部装备正常冲突**
        ///   （两顶帽子都在 <c>Overhead</c> 层，本来就不该一起戴），把真正的目标淹没了。
        ///
        ///   现在按 <c>CanWearTogether</c> 自己的逻辑反过来用：
        ///   **它第一关就是「找共同层」，找不到就 return true。**
        ///   所以「**没有共同层却返回 false**」必然是异常 —— 这才是要抓的形态。
        ///   同时把调用方栈帧记下来，一眼能看出是 GiveToPawn 还是 Precept_Role。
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
                // ★ 核心收窄：CanWearTogether 的第一关是「找共同层」，找不到就 return true。
                //   ⇒ 「没有共同层却返回 false」必然是异常，这才是要抓的形态。
                //   （第一版不过滤，97 条全是 Precept_Role 路径上的帽子互斥，把真目标淹没了）
                bool haveCommonLayer = false;
                if (A != null && B != null && A.apparel != null && B.apparel != null
                    && A.apparel.layers != null && B.apparel.layers != null)
                {
                    for (int i = 0; i < A.apparel.layers.Count; i++)
                    {
                        if (B.apparel.layers.Contains(A.apparel.layers[i]))
                        {
                            haveCommonLayer = true;
                            break;
                        }
                    }
                }

                if (!haveCommonLayer)
                {
                    // ★ 这才是真正要报的：没有共同层，按代码该 return true 却返回了 false
                    Log.Warning("[衣物层探针] ★异常★ 没有共同层却判「不能一起穿」—— 这正是要找的形态"
                                + "\n  A = " + Dump(A, body)
                                + "\n  B = " + Dump(B, body)
                                + "\n  调用方 = " + Caller(3)
                                + "\n  （CanWearTogether 第一关是「找共同层」，找不到就该 return true，"
                                + "所以这一条无论来自哪条路径都是异常）");
                    return;
                }

                // 有共同层 → 正常的「同层互斥」，只在第一次和每次换层组合时记一条，不刷屏
                Log.Warning("[衣物层探针] CanWearTogether 判定为「不能一起穿」（有共同层，属正常互斥，仅记录）"
                            + "\n  A = " + Dump(A, body)
                            + "\n  B = " + Dump(B, body)
                            + "\n  调用方 = " + Caller(3));
            }
            catch
            {
                // 探针自己绝不许抛 —— 它在 Postfix 里，抛了会连累原方法。
            }
        }

        /// <summary>
        /// 从堆栈里取第一个「不属于 Harmony / Verse / RimWorld / 系统」的栈帧，
        /// 这样一眼能看出是谁在调 <c>CanWearTogether</c>
        /// （<c>PawnApparelGenerator.GiveToPawn</c>？还是 <c>Precept_Role</c>？）。
        /// </summary>
        private static string Caller(int skip)
        {
            try
            {
                var st = new System.Diagnostics.StackTrace();
                for (int i = skip; i < st.FrameCount; i++)
                {
                    var m = st.GetFrame(i)?.GetMethod();
                    if (m == null)
                    {
                        continue;
                    }
                    string dt = m.DeclaringType == null ? "?" : m.DeclaringType.FullName;
                    if (dt.StartsWith("System.") || dt.StartsWith("HarmonyLib.")
                        || dt.StartsWith("Verse.") || dt.StartsWith("RimWorld.")
                        || dt.StartsWith("UnityEngine.") || dt.StartsWith("GNH.LocalFixes."))
                    {
                        continue;
                    }
                    return dt + "." + m.Name;
                }
            }
            catch
            {
            }
            return "（非模组代码）";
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
