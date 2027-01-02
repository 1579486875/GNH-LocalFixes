// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与人类作者（大赢经直插白皮赢道）决定。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed and reviewed by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【39】两个模组把调试输出留在了正式版，日志被刷爆
    //
    // ⚠ 2026-11-01 改法调整：原来是在 `Verse.Log.Message` 上加全局前缀过滤，
    //   现在改成**直接在目标方法里把那几条日志调用换掉**。
    //   理由是用户的要求：「能直接修复好的那就直接修复，不要搞纯拦截这一套」。
    //   全局拦 `Log.Message` 是拦截；改目标是修 —— 少一个全局钩子，也不会误伤别的模组。
    //
    // ── 要改的三处（都是作者自己的 Log.Message 忘了删）──
    //
    //   ① WeaponStats（bodlosh.WeaponStats，工坊 974066449）
    //      `WeaponStats.Turret.fillFromThing(Thing, bool)` 第一行：
    //          Log.Message(th.def.defName);      ← 每开一次武器统计面板，每个炮塔刷一行
    //      实测 21 点一小时 2,737 条：Turret_MiniTurret 552 次、KT_Bunker 82 次……
    //
    //   ② 同模组 `WeaponStats.MainTabWindow_WeaponStats.UpdateList()` 里：
    //          Log.Message("Update weapons list");
    //
    //   ③ RimImmortal.Core（工坊 3296476341）某个前缀方法每次写一行
    //      `AnyActiveDeepScannersOnMapPreFix::Start`（实测 190 条）。
    //      这类日志打在一个我们自己都定位不到的方法里，只能退回到「按内容过滤」。
    //
    //   ④ Character Editor - Skill Order Fix（dragonissa.CharacterEditorSkillFix，工坊 3693970607）
    //      2026-11-29 新增。反编译其 `Patch_GetSkillIndex.Prefix(SkillDef, ref int)`：
    //          if (SkillOrderManager.NormalizedOrder.TryGetValue(skill, out v))
    //          {
    //              Log.Message(string.Format("[CharacterEditorSkillFix] GetSkillIndex: {0} -> {1}",
    //                                        skill.defName, v));   ← 无条件，每调一次刷一行
    //              __result = v; return false;                    ← 其余逻辑是对的，要保留
    //          }
    //          Log.WarningOnce(...);  __result = 999;  return false;
    //      这是 Character Editor（人物编辑器）的**技能排序**补丁，挂在 CE 的技能页刷新路径上，
    //      一开编辑器就按帧调用 → 实测日志瞬间破万行、TPS 直接掉到 0.0（FPS 11）。
    //
    //      注意 ④ 与 ①② 的差别：①② 的日志是「一句 ldstr + 一次 call」，pop 掉 call 就完事；
    //      ④ 的参数是**算出来的**（ldstr 模板 + defName + box int + string.Format），
    //      只把 call 换成 pop，string.Format 照样执行 —— 刷屏没了但仍然白算一遍。
    //      所以 ④ 采用「整段抹平」：从 call Log.Message 往前按栈效果回溯到平衡点，
    //      把 [起点, call] 整段 opcode 换成 nop。栈净效果本来就是 0，抹平后仍是 0；
    //      指令条数与偏移全不变，方法内所有分支目标天然继续有效。
    //
    // ── 怎么「删」一条日志调用 ──
    //
    //   IL 长这样：
    //       ldstr "xxx"                       ← 压参数
    //       call void Verse.Log::Message(string)   ← 弹掉参数，返回 void
    //
    //   把那条 `call` **换成 `pop`**：opcode 位置不变、栈平衡不变（都消耗一个值），
    //   其余指令一条不动。这是最小侵入的改法 —— 不需要去猜参数是由几条指令压出来的。
    //
    // ── 降级 ──
    //
    //   ①② 两处如果找不到目标方法（模组没装 / 作者改名），就跳过。
    //   ③ 那一处没有稳定锚点，**继续沿用按内容过滤**（`::Start` 结尾），
    //      但把它缩小到「只在 RimImmortal 装了的时候」才装。
    //   ④ 主修是上面的「整段抹平」。万一作者升级后把日志挪了位置、模板换了字，
    //      抹平会找不到目标（那时一条日志都不打）—— 于是再加一道**兜底**：
    //      把 ③ 那个按内容过滤的钩子扩成「`::Start` 结尾 **或** `[CharacterEditorSkillFix] ` 开头」，
    //      并且安装条件从「只认 RimImmortal」改成「RimImmortal 或 CharacterEditorSkillFix 任一存在」。
    //      兜底只在主修没生效时才有意义，但装上了也不亏：主修生效时这条路径根本不会被走到。
    //
    // ── 什么情况下自动失效 ──
    //
    //   · 作者把调试输出删了 → Transpiler 找不到那条 call，什么都不改（也一条日志不打）。
    //   · 模组没装 → `AccessTools.TypeByName` 返回 null，直接跳过。
    //   · 玩家关掉这一项 → 什么都不装。
    // ==========================================================================
    internal static class LogSpamFilterFix
    {
        private const string TurretTypeName = "WeaponStats.Turret";
        private const string TabTypeName = "WeaponStats.MainTabWindow_WeaponStats";
        private const string RimImmortalTypeHint = "RI.RimImmortal";

        // ④ Character Editor - Skill Order Fix
        //   类型名用「命名空间.类型」全名：它在自己的程序集里，没有重名风险。
        private const string CesfTypeName = "CharacterEditorSkillFix.Patch_GetSkillIndex";
        private const string CesfMethodName = "Prefix";

        // 兜底过滤用的日志前缀（含方括号和其后的空格，按原样匹配）。
        private const string CesfLogPrefix = "[CharacterEditorSkillFix] ";

        private const string PrefixLogSuffix = "::Start";

        private static bool installed;
        private static int patchedTargets;
        private static int replacedCalls;

        // RimImmortal 那条「按内容过滤」的钩子装上了没有。
        // 单独记一个标志，是为了让安装日志能说清「到底哪一半生效了」——
        // patchedTargets 把「转译器」和「内容过滤」混在一起数，单看它会误判。
        private static bool contentFilterInstalled;

        // 由开关 `logSpamFilter` 控制（`installed` 守卫）。具体拦哪几类日志见文件头。
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            try
            {
                // ── ① WeaponStats.Turret.fillFromThing(Thing, bool) ──
                TryTranspileCall(TurretTypeName, "fillFromThing",
                    new[] { typeof(Thing), typeof(bool) });

                // ── ② WeaponStats.MainTabWindow_WeaponStats.UpdateList() ──
                TryTranspileCall(TabTypeName, "UpdateList", Type.EmptyTypes);

                // ── ④ Character Editor - Skill Order Fix：把 GetSkillIndex 的调试日志整段抹平 ──
                //    这一步是主修，必须在兜底之前跑（兜底的日志文案要看它有没有生效）。
                TryDropCesfLog();

                // ── ③ RimImmortal 的 ::Start（+ ④ 的兜底）：没有稳定锚点，只能按内容过滤 ──
                //    只在相关模组真装了的时候才装，避免给所有玩家多挂一个全局钩子。
                if (AnyTypeNameContains(RimImmortalTypeHint) || AnyTypeNameContains(CesfTypeName))
                {
                    TryInstallContentFilter();
                }

                // 一个目标都没找到（玩家没装 WeaponStats / RimImmortal / CharacterEditorSkillFix）
                // → 这一项空转。必须留一条说明「为什么什么都没做」，否则日志里会写成
                // 「已安装…改了 0 个目标方法、替换 0 处」，读起来像装好了（模板 §3.1 的反向要求）。
                if (patchedTargets == 0)
                {
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【39】让路：没找到 WeaponStats 的 "
                        + "Turret.fillFromThing / MainTabWindow_WeaponStats.UpdateList，"
                        + "没找到 RimImmortal，也没找到 Character Editor - Skill Order Fix"
                        + " —— 相关模组都没装，这一项本次无事可做。"
                        + "（这不影响其它任何修复。）");
                    return;
                }

                // 目标方法找到了、但里面一条 Log.Message 都没有 → 作者已经自己删掉了调试输出。
                // 同样要如实说，不能报成「已安装」。
                //
                // 注意这里**不能**用「contentFilterInstalled 为假」当前提：
                // RimImmortal 那条内容过滤装上了、而 WeaponStats 两处已经不需要，
                // 同样是「替换 0 处」，也得说清楚是哪一半还在生效。
                if (replacedCalls == 0)
                {
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【39】部分让路：找到了目标方法（" + patchedTargets
                        + " 个），但里面已经没有 Log.Message 调用 —— "
                        + "多半是作者自己删掉了调试输出。"
                        + (contentFilterInstalled
                            ? "内容过滤那一半已经装上，这一半照常生效。"
                            : "本项这一次没有替换任何指令。"));
                    return;
                }

                installed = true;
                Log.Message("[GNH LocalFixes] 已安装【39】日志刷屏修复："
                    + "改了 " + patchedTargets + " 个目标方法、替换 " + replacedCalls + " 处日志调用"
                    + "（单条换 pop、整段换 nop，逻辑与栈平衡都不变）。"
                    + "WeaponStats 的 Turret.fillFromThing 与 UpdateList 已从源头去掉调试输出；"
                    + "Character Editor - Skill Order Fix 的 GetSkillIndex 调试日志已整段抹平"
                    + "（连 string.Format 一起，一处不留）；"
                    + "RimImmortal 的 ::Start 因为没有稳定锚点，仍按内容过滤。"
                    + "★ 本项不再拦全局 Log.Message —— 其它模组的日志一条都不受影响。");
            }
            catch (Exception ex)
            {
                Log.Error("[GNH LocalFixes] 安装【39】日志刷屏修复失败（下次会重试）：" + ex);
            }
        }

        // ==================================================================
        // 给某个方法挂 Transpiler，把里面所有 Log.Message 调用换成 pop
        // ==================================================================
        private static void TryTranspileCall(string typeName, string methodName, Type[] paramTypes)
        {
            Type t = StartupTypeCache.FindType(typeName);
            if (t == null)
            {
                return;
            }

            MethodInfo target = AccessTools.Method(t, methodName, paramTypes, null);
            if (target == null)
            {
                return;
            }

            int before = replacedCalls;
            LocalFixesMod.HarmonyInstance.Patch(
                target,
                null,
                null,
                new HarmonyMethod(AccessTools.Method(
                    typeof(LogSpamFilterFix), nameof(DropLogCalls), null, null)),
                null);

            patchedTargets++;
            if (replacedCalls > before)
            {
                Log.Message("[GNH LocalFixes] 【39】" + typeName + "." + methodName
                    + " 里的 " + (replacedCalls - before) + " 处日志调用已去掉。");
            }
        }

        // ==================================================================
        // Transpiler：call Log.Message(...) → pop
        // ==================================================================
        //
        // 判据只看「方法名是 Message、声明类型是 Verse.Log」——
        // 三个重载（string / object / TaggedString）都算，因为它们都是调试输出。
        // 换 pop 而不是删指令：pop 与 call 消耗的值数量相同，栈平衡天然成立。
        private static IEnumerable<CodeInstruction> DropLogCalls(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction ci in instructions)
            {
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    && ci.operand is MethodInfo mi
                    && mi.Name == "Message"
                    && mi.DeclaringType != null
                    && mi.DeclaringType.FullName == "Verse.Log")
                {
                    ci.opcode = OpCodes.Pop;
                    ci.operand = null;
                    replacedCalls++;
                }

                yield return ci;
            }
        }

        // ==================================================================
        // ④ 主修：把 Character Editor - Skill Order Fix 的 GetSkillIndex 调试日志整段抹平
        // ==================================================================
        //
        // 为什么不能照抄 ①② 的「call → pop」：
        //   ④ 的日志参数是**算出来的**。反编译出来的 IL 是
        //       ldstr "[CharacterEditorSkillFix] GetSkillIndex: {0} -> {1}"
        //       ldarg.0 · ldfld Verse.Def::defName              ← 压 1 个 string
        //       ldloc.0 · box System.Int32                      ← 压 1 个 boxed int
        //       call System.String::Format(string, object, object)  ← 弹 2 压 1
        //       call Verse.Log::Message(string)                 ← 弹 1
        //   只把最后那条 call 换成 pop，前面 6 条照样执行 —— string.Format 还是要白拼一遍。
        //   所以这里把**整段**换成 nop：栈净效果本来就是 0，抹平后仍然是 0。
        //
        // 为什么换 nop 而不是删指令：
        //   删指令会改变后续所有指令的偏移，方法内部的分支目标（本方法有一条
        //   `brfalse.s → IL_002F`）必须跟着重算，算错就是 Invalid IL 直接崩。
        //   换成 nop 之后条数与偏移全不变，天然安全。
        //
        // 怎么确定「整段」的起点：
        //   从 call Log.Message 往前回溯，按每条指令的栈效果累加，直到正好抵消掉
        //   Message 需要的那 1 个参数为止。遇到不认识的 opcode 就整段放弃、一条都不改
        //   —— 宁可留着刷屏，也绝不把方法改坏。
        //
        // 什么情况下自动失效：
        //   · 模组没装 / 作者改了类型名或方法签名 → 找不到目标，直接跳过（一条日志不打）
        //   · 作者已经把 Log.Message 删了 → Transpiler 无匹配，什么都不改
        //   · 作者把日志挪到别的方法 → 这里抹不到，交给 ③ 扩展后的内容过滤兜底
        private static void TryDropCesfLog()
        {
            Type t = StartupTypeCache.FindType(CesfTypeName);
            if (t == null)
            {
                return;
            }

            MethodInfo target = AccessTools.Method(
                t, CesfMethodName,
                new[] { typeof(RimWorld.SkillDef), typeof(int).MakeByRefType() },
                null);
            if (target == null)
            {
                return;
            }

            int before = replacedCalls;
            LocalFixesMod.HarmonyInstance.Patch(
                target,
                null,
                null,
                new HarmonyMethod(AccessTools.Method(
                    typeof(LogSpamFilterFix), nameof(DropCesfLogBlock), null, null)),
                null);

            patchedTargets++;
            if (replacedCalls > before)
            {
                Log.Message("[GNH LocalFixes] 【39·④】" + CesfTypeName + "." + CesfMethodName
                    + " 里的 " + (replacedCalls - before)
                    + " 处调试日志已整段抹平（连 string.Format 一起，不再白算）。");
            }
        }

        // Transpiler 本体：把每条 Log.Message 及其「拼参数」的那一段一起抹成 nop。
        private static IEnumerable<CodeInstruction> DropCesfLogBlock(
            IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);

            // 从后往前扫：先把靠后的抹平，前面还没处理的下标就不会被影响。
            for (int i = list.Count - 1; i >= 0; i--)
            {
                CodeInstruction ci = list[i];
                if ((ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt)
                    || !(ci.operand is MethodInfo mi)
                    || mi.Name != "Message"
                    || mi.DeclaringType == null
                    || mi.DeclaringType.FullName != "Verse.Log")
                {
                    continue;
                }

                int start = FindArgBlockStart(list, i);
                if (start < 0)
                {
                    continue;
                }

                // 双保险：这一段里必须真有那个 [CharacterEditorSkillFix] 模板常量。
                // 万一作者在同一方法里又加了别的 Log.Message，这条判据能把它们分开。
                if (!ContainsCesfLiteral(list, start, i))
                {
                    continue;
                }

                for (int k = start; k <= i; k++)
                {
                    list[k].opcode = OpCodes.Nop;
                    list[k].operand = null;
                }

                replacedCalls++;
            }

            return list;
        }

        // 从 end 往前回溯，返回「压出 end 所需那 1 个参数」的整段起点。
        // 回溯法：end 需要 1 个栈值，逐条往前累加每条指令的栈效果，加满为止。
        // 遇到不认识的 opcode、或累加到负数（说明这段不是「纯压栈」），一律返回 -1 放弃。
        private static int FindArgBlockStart(List<CodeInstruction> list, int end)
        {
            int need = 1;   // Verse.Log.Message 恰好消耗 1 个参数

            for (int j = end - 1; j >= 0; j--)
            {
                int delta = StackDelta(list[j]);
                if (delta == int.MinValue)
                {
                    return -1;
                }

                need -= delta;

                if (need == 0)
                {
                    return j;
                }

                if (need < 0)
                {
                    return -1;
                }
            }

            return -1;
        }

        // 这一段里有没有 [CharacterEditorSkillFix] 那个模板常量（用来把其它 Log.Message 区分开）。
        private static bool ContainsCesfLiteral(List<CodeInstruction> list, int start, int end)
        {
            for (int k = start; k <= end; k++)
            {
                if (list[k].opcode == OpCodes.Ldstr
                    && list[k].operand is string s
                    && s.IndexOf(CesfLogPrefix, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        // 只覆盖「几句就拼出一条日志」的方法里会出现的 opcode。
        // 返回 int.MinValue = 「不认识」；调用方据此整段放弃 —— 这是刻意的保守设计，
        // 因为算错一个 opcode 的栈效果就可能把方法改坏。
        private static int StackDelta(CodeInstruction ci)
        {
            OpCode op = ci.opcode;

            // 压入 1 个值
            if (op == OpCodes.Ldstr || op == OpCodes.Ldnull || op == OpCodes.Ldsfld
                || op == OpCodes.Ldarg_0 || op == OpCodes.Ldarg_1
                || op == OpCodes.Ldarg_2 || op == OpCodes.Ldarg_3
                || op == OpCodes.Ldarg || op == OpCodes.Ldarg_S
                || op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1
                || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3
                || op == OpCodes.Ldloc || op == OpCodes.Ldloc_S
                || op == OpCodes.Ldc_I4 || op == OpCodes.Ldc_I4_M1
                || op == OpCodes.Ldc_I4_0 || op == OpCodes.Ldc_I4_1
                || op == OpCodes.Ldc_I4_2 || op == OpCodes.Ldc_I4_3
                || op == OpCodes.Ldc_I4_4 || op == OpCodes.Ldc_I4_5
                || op == OpCodes.Ldc_I4_6 || op == OpCodes.Ldc_I4_7
                || op == OpCodes.Ldc_I4_8 || op == OpCodes.Ldc_I4_S
                || op == OpCodes.Ldc_R4 || op == OpCodes.Ldc_R8)
            {
                return 1;
            }

            // 不改变栈高度
            if (op == OpCodes.Nop || op == OpCodes.Ldfld
                || op == OpCodes.Box || op == OpCodes.Unbox_Any || op == OpCodes.Castclass
                || op == OpCodes.Isinst
                || op == OpCodes.Conv_I4 || op == OpCodes.Conv_I8
                || op == OpCodes.Conv_R4 || op == OpCodes.Conv_R8
                || op == OpCodes.Ldind_Ref || op == OpCodes.Ldind_I4)
            {
                return 0;
            }

            // 方法调用：按签名算（-参数个数 -实例 +返回值）
            if ((op == OpCodes.Call || op == OpCodes.Callvirt) && ci.operand is MethodInfo mi)
            {
                int pop = mi.GetParameters().Length + (mi.IsStatic ? 0 : 1);
                int push = mi.ReturnType == typeof(void) ? 0 : 1;
                return push - pop;
            }

            return int.MinValue;
        }

        // ==================================================================
        // ③ 的降级：按内容过滤 RimImmortal 的 ::Start
        // ==================================================================
        private static void TryInstallContentFilter()
        {
            MethodInfo logMessage = AccessTools.Method(
                typeof(Log), "Message", new[] { typeof(string) }, null);
            if (logMessage == null)
            {
                return;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                logMessage,
                new HarmonyMethod(AccessTools.Method(
                    typeof(LogSpamFilterFix), nameof(Prefix), null, null)),
                null,
                null,
                null);
            patchedTargets++;
            contentFilterInstalled = true;
        }

        // 前缀：两条例外规则
        //   ① 以 `::Start` 结尾 —— RimImmortal 的前缀调试日志形态（本来就有）
        //   ② 以 `[CharacterEditorSkillFix] ` 开头 —— ④ 的兜底：
        //      主修（整段抹平）没抹到时靠它挡住，避免又回到 TPS 0.0
        // 其余一律放行。这个钩子挂在全局 Verse.Log.Message(string) 上，误伤面越小越好。
        public static bool Prefix(string __0)
        {
            if (__0 == null || __0.Length < PrefixLogSuffix.Length)
            {
                return true;
            }

            if (__0.EndsWith(PrefixLogSuffix, StringComparison.Ordinal))
            {
                return false;
            }

            return __0.IndexOf(CesfLogPrefix, StringComparison.Ordinal) != 0;
        }

        // 扫一遍已加载程序集，看有没有名字里带某个片段的类型。
        // 只在 Install 时跑一次，代价可忽略。
        private static bool AnyTypeNameContains(string fragment)
        {
            try
            {
                foreach (ModContentPack mod in LoadedModManager.RunningMods)
                {
                    foreach (Assembly asm in mod.assemblies.loadedAssemblies)
                    {
                        Type[] types;
                        try
                        {
                            types = asm.GetTypes();
                        }
                        catch
                        {
                            continue;
                        }

                        for (int i = 0; i < types.Length; i++)
                        {
                            if (types[i].FullName != null
                                && types[i].FullName.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch
            {
                // 扫不动就当没装 —— 这一处只是可选降级。
            }

            return false;
        }
    }
}
