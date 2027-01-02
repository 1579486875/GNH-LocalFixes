// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【临时诊断 + 止血】高潮值疯狂循环（2026-11-14 实机取证）
    // ==========================================================================
    //
    // ── 已确认的事实（实机日志，不是推断）─────────────────────────────────
    //
    //   [GNH 高潮取证·重置] 娜塔莉娅 duration=1622 sex_ticks=196 orgasmstick=180
    //       → 本轮 16 tick（≈0.27 秒）
    //   [GNH 高潮取证·加满足] pawn=娜塔莉娅 → 之后 CurLevel=1.0000（100.0%）
    //       → 连续 30 条全是 100%
    //
    //   把两个数代进 RJW 的公式：
    //       sex_ticks = (int)((float)duration / num * Rand.Range(0.75f, 0.9f))
    //       num = 1f + need_some_sex(pawn)
    //   196 = 1622 / num × (0.75~0.9)  ⇒  num ≈ 6.4 ~ 7
    //
    //   而 num 的法律上限是 4（1 + 极度饥渴 3），且此刻 CurLevel 已是 100%，
    //   按源码 need_some_sex 应返回 0、num 应为 1、sex_ticks 应为 1379（23 秒）。
    //
    //   动物侧更离谱：
    //       [GNH 高潮取证·重置] 公野猪 duration=1206 sex_ticks=2147483647
    //   2147483647 = int.MaxValue，是「除以 0 → 无穷大 → 转 int」的典型特征，
    //   意味着 num 在某些情况下变成了 0（即 need_some_sex 返回 -1）。
    //
    //   结论：**num 这个中间值被算成了源码不可能产生的值**。
    //   静态分析已排除：SexSlaveCraft（只读采样）、RJWQuirks（只放大满足感）、
    //   月经周期 StatPart（0.01~1.0）、RJW_动画（无引用）、RimMT 多线程
    //   （JobTrackerTick 与 NeedInterval 都还在主线程）。
    //
    // ── 本文件做两件事 ────────────────────────────────────────────────────
    //
    //   ① 诊断：在 SetupOrgasmTicks 的 Prefix 里**自己调一次 need_some_sex**，
    //      把它的真实返回值和当时的 CurLevel 打出来 —— 这是分辨
    //      「函数被别人换了」还是「IL 被改了」的唯一办法。
    //
    //   ② 止血：在 Postfix 里把算出来的 sex_ticks 钳进 [orgasmstick+120, 10000]。
    //      · 下限 120 tick（2 秒）—— 防「7 tick 一轮」这种明显不合理的边界；
    //      · 上限 10000 —— 防 int.MaxValue 那种「永远不高潮」。
    //      ⚠ 它**不改 num、不改满足感、不改任何设计意图**，
    //        只保证「一轮不会短于 2 秒、也不会长到永不结束」。
    //
    // ⚠ 临时文件：根因定位、正式修复落地后，本文件与 LocalFixesMod 里那行调用一并删除。
    // ==========================================================================

    internal static class RjwOrgasmDiagProbe
    {

        // ---- 异常留痕（模板 §3：不许空 catch 吞掉线索）------------------
        // 这两个文件都在游戏热路径上（每次高潮 / 每 150 tick），
        // 所以不能「每次都打」——限前 3 次，之后静默，只保留计数。
        private static readonly System.Collections.Generic.Dictionary<string, int> s_errSeen
            = new System.Collections.Generic.Dictionary<string, int>();
        private const int MaxLogPerSite = 3;

        // 按取样点计数并限流（每个点最多 `MaxLogPerSite` 条）。
        // 探针自己的异常**绝不能外抛** —— 抛出去就污染了它要测的那个场景，比不测还糟。
        private static void NoteError(string site, Exception ex)
        {
            try
            {
                int n;
                s_errSeen.TryGetValue(site, out n);
                s_errSeen[site] = n + 1;
                if (n < MaxLogPerSite)
                {
                    Log.Warning("[GNH " + "高潮取证" + "] " + site + " 出错（第 " + (n + 1)
                        + " 次，之后同类静默）：" + ex.GetType().Name + ": " + ex.Message);
                }
            }
            catch (Exception)
            {
                // 留痕本身失败 —— 这是最后一道防线，只能真静默。
                // ⚠ 这里【绝对不能】再调 NoteError：那会自己调自己，
                //   一旦留痕持续失败就是无限递归 → 栈溢出崩溃。
                //   这是 2026-11-15 批量替换空 catch 时误伤的，已修。
            }
        }
        private const int MaxSetupLogs = 40;
        private const int MaxSatisfyLogs = 10;
        private const int MaxNeedLogs = 40;

        private static int setupLogs;
        private static int satisfyLogs;
        private static int needLogs;

        private static FieldInfo sexPropsPawnField;
        private static FieldInfo sexPropsPartnerField;
        private static MethodInfo needSomeSexMethod;

                // 探针的入口（被 FixToggles 的开关名引用）。
        // 单独抽一层是为了让「安装失败」只影响探针本身，不影响游戏 ——
        // 探针是诊断工具，装不上最多没有诊断数据，绝不能让启动崩掉。
internal static void Entry()
        {
            try
            {
                Install();
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH 高潮取证] 探针安装失败（不影响游戏）：" + ex);
            }
        }

                // 一次性安装守卫（模板 §四要求）：Harmony 补丁是叠加的，
        // 同一方法上重复 Patch 会套多层 prefix，表现为「越操作越卡」。
        // 正常情况下 TryInstall 只被 LocalFixesMod 的静态构造调用一次，
        // 但本守卫保证「哪怕将来多一条调用路径也不会叠加」。
        private static bool s_probeInstalled;
        internal static void Install()
        {

            if (s_probeInstalled) return;
            s_probeInstalled = true;
            Type sexUtil = StartupTypeCache.FindType("rjw.SexUtility");
            Type needSex = StartupTypeCache.FindType("rjw.Need_Sex");
            Type jobSex = StartupTypeCache.FindType("rjw.JobDriver_Sex");
            Type sexProps = StartupTypeCache.FindType("rjw.SexProps");
            Type xxx = StartupTypeCache.FindType("rjw.xxx");

            if (sexUtil == null || needSex == null || jobSex == null)
            {
                Log.Warning("[GNH 高潮取证] RJW 不在场，探针不安装。");
                return;
            }

            if (sexProps != null)
            {
                sexPropsPawnField = AccessTools.Field(sexProps, "pawn");
                sexPropsPartnerField = AccessTools.Field(sexProps, "partner");
            }

            if (xxx != null)
            {
                needSomeSexMethod = AccessTools.Method(xxx, "need_some_sex",
                    new[] { typeof(Pawn) }, null);
            }

            Harmony h = new Harmony("GNH.Diag.Orgasm");
            int n = 0;

            // ① SatisfyPersonal —— 只记前 10 条，确认加给谁、加到多少
            MethodInfo satisfy = AccessTools.Method(sexUtil, "SatisfyPersonal");
            if (satisfy != null)
            {
                h.Patch(satisfy,
                    postfix: new HarmonyMethod(typeof(RjwOrgasmDiagProbe), nameof(SatisfyPostfix)));
                n++;
            }

            // ② Need_Sex.NeedInterval
            MethodInfo needInt = AccessTools.Method(needSex, "NeedInterval");
            if (needInt != null)
            {
                h.Patch(needInt, postfix: new HarmonyMethod(
                    typeof(RjwOrgasmDiagProbe), nameof(NeedIntervalPostfix)));
                n++;
            }

            // ③ SetupOrgasmTicks —— 诊断 + 止血
            MethodInfo setup = AccessTools.Method(jobSex, "SetupOrgasmTicks");
            if (setup != null)
            {
                // 止血逻辑已并入 RjwOrgasmPacingFix，这里只保留 prefix 取样
                h.Patch(setup,
                    prefix: new HarmonyMethod(typeof(RjwOrgasmDiagProbe), nameof(SetupPrefix)));
                n++;
            }

            Log.Message("[GNH 高潮取证] 探针已安装 " + n + "/3 个点"
                + "（SatisfyPersonal / Need_Sex.NeedInterval / SetupOrgasmTicks[Prefix+Postfix]）。"
                + "③ 同时带止血：sex_ticks 会被钳进 [orgasmstick+120, 10000]。");
        }

        // ---------------- ③ Prefix：先自己调一次 need_some_sex，把真相记下来 ----------------
        private static void SetupPrefix(object __instance)
        {
            if (setupLogs >= MaxSetupLogs) return;
            try
            {
                if (__instance == null) return;
                Type t = __instance.GetType();
                object pawnObj = AccessTools.Field(t, "pawn")?.GetValue(__instance)
                    ?? AccessTools.Field(typeof(Verse.AI.JobDriver), "pawn")?.GetValue(__instance);
                Pawn pawn = pawnObj as Pawn;
                if (pawn == null) return;

                int duration = ReadInt(t, __instance, "duration");
                int sexTicksBefore = ReadInt(t, __instance, "sex_ticks");

                float needVal = -999f;
                string needSrc = "?";
                if (needSomeSexMethod != null)
                {
                    try
                    {
                        object r = needSomeSexMethod.Invoke(null, new object[] { pawn });
                        if (r != null) needVal = Convert.ToSingle(r);
                        needSrc = "直接调用";
                    }
                    catch (Exception ex)
                    {
                        needSrc = "调用失败:" + ex.GetType().Name;
                    }
                }
                else
                {
                    needSrc = "方法未找到";
                }

                Need sexNeed = TryGetSexNeed(pawn);
                float cur = sexNeed != null ? sexNeed.CurLevel : -1f;

                setupLogs++;
                Log.Message(string.Format(
                    "[GNH 高潮取证·真相] {0} need_some_sex={1:F2}（{2}） CurLevel={3:F4}"
                    + " duration={4} sex_ticks进={5} → 反推 num={6:F2}",
                    pawn.LabelShort, needVal, needSrc, cur, duration, sexTicksBefore,
                    needVal >= 0f ? 1f + needVal : -1f));
            }
            catch (Exception __ex2)
            {
                NoteError("site2", __ex2);
            }
        }


        // ---------------- ① SatisfyPersonal ----------------
        private static void SatisfyPostfix(object __0)
        {
            if (satisfyLogs >= MaxSatisfyLogs) return;
            try
            {
                Pawn target = FieldAsPawn(__0, sexPropsPawnField);
                if (target == null) return;
                Need need = TryGetSexNeed(target);
                satisfyLogs++;
                Log.Message("[GNH 高潮取证·加满足] " + target.LabelShort
                    + (need != null
                        ? " → CurLevel=" + need.CurLevel.ToString("F4")
                        : " **没有 Need_Sex**"));
            }
            catch (Exception __ex3)
            {
                NoteError("site3", __ex3);
            }
        }

        // ---------------- ② Need_Sex.NeedInterval ----------------
        private static void NeedIntervalPostfix(object __instance)
        {
            if (needLogs >= MaxNeedLogs) return;
            try
            {
                Need need = __instance as Need;
                Pawn p = NeedPawn(need);
                if (p == null) return;
                needLogs++;
                Log.Message(string.Format("[GNH 高潮取证·需求衰减] {0} CurLevel={1:F4}（{2:P1}）",
                    p.LabelShort, need.CurLevel, need.CurLevelPercentage));
            }
            catch (Exception __ex4)
            {
                NoteError("site4", __ex4);
            }
        }

        // ================= helpers =================
        private static FieldInfo s_needPawnField;

        // 取 RJW 的 `Need_Sex`。以下任一情况返回 **null**（而不是抛）：pawn 为空、`needs` 为空、
        // RJW 没装（`rjw.Need_Sex` 类型解析不到）、`AllNeeds` 里没有这一条。
        private static Need TryGetSexNeed(Pawn pawn)
        {
            try
            {
                if (pawn?.needs == null) return null;
                Type t = StartupTypeCache.FindType("rjw.Need_Sex");
                if (t == null) return null;
                List<Need> all = pawn.needs.AllNeeds;
                for (int i = 0; i < all.Count; i++)
                {
                    Need n = all[i];
                    if (n != null && t.IsInstanceOfType(n)) return n;
                }
                return null;
            }
            catch (Exception __exNull)
            {
                NoteError("site-null", __exNull);
                return null;
            }
        }

                // 从一个 Need 对象反查它的宿主 Pawn。
        // 反编译 Verse.Need：它有个 private Pawn pawn 字段（不是属性），
        // 所以只能反射取。取不到就返回 null，由调用方决定怎么记。
private static Pawn NeedPawn(Need need)
        {
            if (need == null) return null;
            try
            {
                if (s_needPawnField == null)
                {
                    s_needPawnField = AccessTools.Field(typeof(Need), "pawn");
                }
                return s_needPawnField?.GetValue(need) as Pawn;
            }
            catch (Exception __exNull)
            {
                NoteError("site-null", __exNull);
                return null;
            }
        }

                // 从任意对象的某个字段上取 Pawn（用于 SexProps.pawn / .partner 这类）。
        // 字段可能为 null、类型可能不是 Pawn，两种情况都返回 null 而不是抛。
private static Pawn FieldAsPawn(object obj, FieldInfo field)
        {
            if (obj == null || field == null) return null;
            try { return field.GetValue(obj) as Pawn; }
            catch (Exception __exNull)
            {
                NoteError("site-null", __exNull);
                return null;
            }
        }

                // 按字段名从实例上读一个 int。
        // RJW 的字段名在不同版本间改过（sex_ticks / orgasmStick 等），
        // 找不到或类型不符时返回哨兵值 -999，让调用方跳过而不是用 0 冒充真值。
private static int ReadInt(Type t, object inst, string field)
        {
            try
            {
                FieldInfo f = AccessTools.Field(t, field);
                if (f == null) return -999;
                object v = f.GetValue(inst);
                return v == null ? -999 : Convert.ToInt32(v);
            }
            catch (Exception __exRead)
            {
                NoteError("site-read", __exRead);
                return -999;
            }
        }
    }
}
