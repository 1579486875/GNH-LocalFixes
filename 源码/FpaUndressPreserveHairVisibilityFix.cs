// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【117】保护 FantasyPornAnimation 脱衣状态下的头发/头饰露发设置不被覆写为光头
    // ==========================================================================
    //
    // 【症状】（2027-01-01 玩家实机截图反馈）
    //   女方正常戴头饰且设置了露发（HAT / 头饰遮挡控制已清掉 Hair 跳过位），平时头发正常显示；
    //   进入 FantasyPornAnimation 性爱脱衣期间突然变光头，动画结束穿回衣服后头发又恢复。
    //
    // 【根因（反编译实证）】
    //   ab.hatweaker（HeadApparelTweaker.HarmonyPatchA5.TranAdjustParms）通过 Transpiler 改写了
    //   原版 PawnRenderTree.AdjustParms，去掉了原版对 UpperHead -> RenderSkipFlagDefOf.Hair 的
    //   固定强制写入，并按设置保留头发渲染位。
    //   然而 FantasyPornAnimation.Patch_Undress_AdjustParms.Postfix 直接手抄了一套未经 HAT
    //   Transpiler 处理的原版循环逻辑，并在脱衣状态（Undress.IsUndressing(pawn)）下执行整字段覆盖
    //   parms.skipFlags = num;，将原版未脱掉的头饰按旧规则强行置位 Hair，覆盖了头饰露发设置。
    //
    // 【修法（保意图）】
    //   使用数学单调子集律在 FantasyPornAnimation.Patch_Undress_AdjustParms.Postfix 外侧套挂一对
    //   Prefix / Postfix：
    //     · Prefix 记录脱衣重算前由原版 + HAT/头饰兼容模组算出的 __state = parms.skipFlags；
    //     · Postfix 执行 parms.skipFlags &= __state; —— 脱衣只能清除被脱掉衣物原本贡献的遮挡位，
    //       绝不允许给原本就不遮挡（包括 HAT/DubsApparelTweaks 已设置露发）的部位凭空新增跳过位。
    //   注意：若头饰本身被脱掉、原版算出了 Hair=1 而 FPA 将其脱衣清除为 0，0 & 1 = 0 同样正确露发；
    //   若 HAT 原本就清掉了 Hair（__state Hair=0），1 & 0 = 0 也保持正常露发。
    //
    // 【自动让路】
    //   · 独立开关 fpaUndressPreserveHairVisibility 关闭 → 不安装，钩子内亦二次核对开关；
    //   · 未安装 FPA 或找不到 Patch_Undress_AdjustParms.Postfix（ref PawnDrawParms）→ 安静跳过并留日志；
    //   · 上游日后改用仅做位清除而不重新置位 Hair → parms.skipFlags 原本即满足 __state 子集，零副作用让路。
    // ==========================================================================
    internal static class FpaUndressPreserveHairVisibilityFix
    {
        private static bool installed;
        private static readonly LocalFixesMod.FastToggle s_toggle =
            new LocalFixesMod.FastToggle("fpaUndressPreserveHairVisibility");

        /// <summary>安装 FPA 脱衣期保留头饰露发位的单调子集护栏（幂等）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type patchType = StartupTypeCache.FindType("FantasyPornAnimation.Patch_Undress_AdjustParms");
            if (patchType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【117】未检测到 FantasyPornAnimation.Patch_Undress_AdjustParms，跳过（自动让路）。");
                return;
            }

            MethodInfo targetPostfix = FindTargetPostfix(patchType);
            if (targetPostfix == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【117】未找到预期签名的 Patch_Undress_AdjustParms.Postfix（作者可能已重构），跳过（自动让路）。");
                return;
            }

            MethodInfo prefix = AccessTools.Method(typeof(FpaUndressPreserveHairVisibilityFix), "GuardPrefix");
            MethodInfo postfix = AccessTools.Method(typeof(FpaUndressPreserveHairVisibilityFix), "GuardPostfix");
            LocalFixesMod.HarmonyInstance.Patch(
                targetPostfix,
                new HarmonyMethod(prefix),
                new HarmonyMethod(postfix));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【117】已安装 FantasyPornAnimation 脱衣露发掩码保护（兼容 HAT/头饰模组，防止脱衣期头发变光头）。");
        }

        /// <summary>反射定位带 ref PawnDrawParms parms 签名的 Postfix 方法，签名不符时返回 null 以便安全让路。</summary>
        private static MethodInfo FindTargetPostfix(Type patchType)
        {
            MethodInfo m = AccessTools.Method(patchType, "Postfix");
            if (m == null)
            {
                return null;
            }
            ParameterInfo[] ps = m.GetParameters();
            if (ps == null || ps.Length < 2)
            {
                return null;
            }
            // 第 2 个参数必须是 ref Verse.PawnDrawParms（名为 parms），保证与目标方法签名严格一致。
            Type p1Type = ps[1].ParameterType;
            if (!p1Type.IsByRef || p1Type.GetElementType() != typeof(PawnDrawParms))
            {
                return null;
            }
            if (!string.Equals(ps[1].Name, "parms", StringComparison.Ordinal))
            {
                return null;
            }
            return m;
        }

        /// <summary>记录 FPA 重算前已由原版与头饰模组共同决定的 skipFlags 基线。</summary>
        private static void GuardPrefix(ref PawnDrawParms __1, out ulong __state)
        {
            __state = __1.skipFlags;
        }

        /// <summary>确保脱衣重算不会新增进入 FPA 前本不存在的跳过位（例如 Hair）。</summary>
        private static void GuardPostfix(ref PawnDrawParms __1, ulong __state)
        {
            if (!s_toggle.IsEnabled())
            {
                return;
            }
            __1.skipFlags &= __state;
        }
    }
}
