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
    // 【60】「Just A Flesh Wound」把「装义体造成的 MissingBodyPart」当成致命伤，
    //       导致 UFC 派系的领袖每次世界生成都必死 —— 720 条红字的**真正最后一环**
    // ==========================================================================
    //
    // 【症状回顾】
    //
    //   世界生成时 `Faction.TryGenerateNewLeader` 为「联合水果优品公司」（UFC）生成 `UFC_BOSS`，
    //   连生 120 次全部失败，最后 `return null` —— 那个派系开局就没有领袖。
    //   连带刷出：`Generated dead pawn` ×3、`Could not generate a pawn after N tries` ×2，
    //   以及三处 `Pawn.Kill` 补丁各打一行「Could not find player faction.」（合计 720 条）。
    //
    // 【取证过程（1.7 实机，2026-11-13，日志 Player.log.probe-v2-numbers）】
    //
    //   本项目自带的只读取证探头（【53】）在世界生成期抓到 UFC_BOSS 死亡瞬间的完整状态：
    //
    //       hediffs (40):
    //         BionicArm ×2（左肩/右肩）、BionicLeg ×2（左腿/右腿）—— Hediff_AddedPart
    //         其余 36 条全是 Hediff_MissingPart（锁骨/臂/肱骨/桡骨/手/五指/股骨/胫骨/足/五趾…）
    //       verdicts:
    //         HasPreventsDeath = False
    //         CauseDeathNow    = (none of 40 hediffs)
    //         RequiredCapacity = (none)
    //         capacity: Consciousness/Breathing/BloodFiltration/BloodPumping/Metabolism 全 = 1
    //         CorePartEfficiency = 1
    //         LethalDamageThreshold = True     ← 唯一成立的判据
    //         HealthScale = 1   LethalDamageThresholdV = 150   InjurySum = 0 (count=0)
    //
    //   **矛盾点**：原版 `ShouldBeDeadFromLethalDamageThreshold` 只累加 `is Hediff_Injury`
    //   的 Severity（反编译 IL 62 条指令逐条核对过），而 `Hediff_MissingPart` 的基类是
    //   `HediffWithComps`（不是 `Hediff_Injury`），InjurySum 实测 = 0、阈值 = 150 ——
    //   按原版逻辑必须返回 false，实测却是 true。
    //
    // 【真凶：JustAFleshWound 的 Postfix】
    //
    //   工坊 2260055393「[Kit] Just A Flesh Wound」（`kittahkhan.justafleshwound`），
    //   1.7 用 `Current/Assemblies/JustAFleshWound.dll`。它在这个方法上挂了一个
    //   **pass-through Postfix**（签名 `bool Postfix(bool value, Pawn_HealthTracker __instance)`）：
    //
    //       FatalDamage fatalDamage = JustAFleshWound.settings.fatalDamage;
    //       if (!fatalDamage.newSystem) return value;          // 旧系统就放行
    //       float healthScale = pawn.HealthScale;
    //       float num2 = fatalDamage.resilience * healthScale * GetResilienceModifier(hediffSet);
    //       foreach (Hediff current in hediffSet.getInjuries())
    //       {
    //           BodyPartRecord part = current.Part;
    //           // ★ MissingPart 按「该部位的最大生命值」折算成伤害
    //           float num3 = (current is Hediff_MissingPart)
    //                        ? (float)part.def.hitPoints * healthScale
    //                        : current.Severity;
    //           float num4 = fatalDamage.nonPlayer;
    //           if (part.IsLimb())  num4 *= fatalDamage.limb;      // ★ 四肢还有倍率
    //           if (part.IsVital()) num4 *= fatalDamage.vital;
    //           ...
    //           num2 -= num3 * num4;                            // 从「韧性」里扣
    //       }
    //       return num2 <= 0f;                                  // 韧性扣光 → 判死
    //
    //   也就是说：**它把「因为装义体而被标成缺失」的 36 个部位，当成 36 处致命伤累计**。
    //   UFC_BOSS 一次装 4 件义体 → 双臂双腿连指/趾全部变 MissingPart → 韧性归零 → 判死。
    //
    //   这不是任何一方的 bug，而是**两个模组的语义冲突**：
    //     · JustAFleshWound 的意图是「真的失去四肢会致命」，这很合理；
    //     · UFC 的意图是「打手全身义体化」，装 BionicLeg 必然让原腿变成 MissingPart —— 这也很合理；
    //     · 冲突点在**世界生成期**：那里没有战斗、没有受伤，只有「装配」。
    //
    // 【修法：只在「pawn 正在生成」时跳过它那一次重算】
    //
    //   Prefix 打在这个 Postfix 上：pawn 正在被 `PawnGenerator` 生成时返回 false（跳过 Postfix），
    //   其余任何时候都放行。于是：
    //     · 世界生成期：义体照装，`__result` 保持原版算法的 false → 领袖能生出来；
    //     · 游戏内真实受伤/断肢：JustAFleshWound 的逻辑**原样生效**，一个字节都不改。
    //
    // 【为什么不能改我们自己的【53】守卫】
    //
    //   【53】的守卫打在 `Pawn_HealthTracker.RestorePart` 上，只覆盖「恢复部位」那条路径；
    //   而这次死亡发生在 `ApplyOnPawn` 里 `AddHediff` 之后的 `CheckForStateChange`，
    //   与 RestorePart 无关。两条守卫各管一段，互不替代 —— 都留着。
    //
    // 【自动让路】
    //
    //   · 模组没装 → 找不到那个 Postfix → 跳过（打 Message，不是 Error）；
    //   · 作者改了 Postfix 的名字/签名 → 装不上，打 Error 并留待下次重试；
    //   · 玩家把 JustAFleshWound 的「新致命伤害系统」关掉 → 它的 Postfix 自己会 `return value`，
    //     本项即便装上也不产生任何影响（跳过一个空操作）。
    // ==========================================================================

    /// <summary>
    /// 【60】世界生成期跳过 Just A Flesh Wound 的致命伤害重算。
    /// </summary>
    internal static class JafwLethalDamageGenerationGuardFix
    {
        private const string TargetTypeName =
            "JustAFleshWound.Patches.Pawn_HealthTracker_ShouldBeDeadFromLethalDamageThreshold";

        /// <summary>
        /// 1.6 版的类型全名。
        ///
        /// 【为什么需要两个】（2026-12-14 用 ilspycmd 反编译两个版本的 dll 证实）
        ///   Current\Assemblies\JustAFleshWound.dll：
        ///     JustAFleshWound.Patches.Pawn_HealthTracker_ShouldBeDeadFromLethalDamageThreshold
        ///   1.6\Assemblies\JustAFleshWound.dll：
        ///     JustAFleshWound.Patch.PatchPawn_HealthTracker_ShouldBeDeadFromLethalDamageThreshold
        ///   —— 命名空间是 Patch（单数）而不是 Patches，类名还多了 Patch 前缀。
        ///
        ///   两版的方法名都是 Postfix，且我们的 Prefix 只依赖注入参数
        ///   `Pawn_HealthTracker __instance`（不碰其它参数），所以同一个 Prefix 对两版都成立。
        /// </summary>
        private const string TargetTypeName16 =
            "JustAFleshWound.Patch.PatchPawn_HealthTracker_ShouldBeDeadFromLethalDamageThreshold";

        private const string TargetMethodName = "Postfix";

        /// <summary>`Log.ErrorOnce` 的去重键（ASCII "GNHj"）。</summary>
        private const int ErrorOnceKey = 0x474E486A;

        private static bool installed;

        /// <summary>是否已经打过一次「拦下」日志（避免刷屏）。</summary>
        private static bool intercepted;

        // ==================================================================
        // ⚠ 调用前提（2026-12-14 GLM-5.3 红队指出，本轮补注）
        // ==================================================================
        // 本方法「失败分支不置位 installed」的设计，隐含一个前提：
        //   **本方法在一个进程生命周期内最多被调用一次**。
        //
        // 这个前提当前由 LocalFixesMod 的构造闸（constructorRan 静态标志）+ TryInstall
        // 单次执行的拓扑保证，**不在本文件里**。所以：
        //   · 当前真实拓扑下是安全的 —— 失败重试实际由「进程重启、静态清零」实现；
        //   · 但若将来有人把这个 Install 挪到可重复触发的入口
        //     （GameComponent、设置回调、热重载），
        //     失败重试就会在同一方法上叠加 prefix（Harmony 的 PatchInfo 是纯追加，
        //     同一 owner 不去重）—— 那正是工作区 2026-10-02 事故的形态。
        //
        // 如果真要挪，请同时做两件事：
        //   ① 失败分支也置位 installed（重试只随进程重启）；
        //   ② 把失败日志改成 Log.ErrorOnce。
        // ==================================================================

        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            try
            {
                // 先试 Current 的写法，失败再试 1.6 的写法（见 TargetTypeName16 的注释）。
                Type tp = StartupTypeCache.FindType(TargetTypeName);
                string hitName = TargetTypeName;
                if (tp == null)
                {
                    tp = StartupTypeCache.FindType(TargetTypeName16);
                    hitName = TargetTypeName16;
                }
                if (tp == null)
                {
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【60】Just A Flesh Wound is not present;"
                        + " its lethal-damage generation guard was skipped (nothing to do).");
                    return;
                }

                // Postfix(bool value, Pawn_HealthTracker __instance) —— 按「第二个参数是
                // Pawn_HealthTracker」来找，比按参数个数更稳（作者可能加参数）。
                MethodInfo target = null;
                MethodInfo[] methods = tp.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != TargetMethodName)
                    {
                        continue;
                    }

                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length >= 2 && ps[1].ParameterType == typeof(Pawn_HealthTracker))
                    {
                        target = m;
                        break;
                    }
                }

                if (target == null)
                {
                    Log.Error("[GNH LocalFixes] 【60】" + hitName + "." + TargetMethodName
                        + "(…, Pawn_HealthTracker) was not found (its API probably changed);"
                        + " the guard is deferred and will retry on the next start.");
                    return;
                }

                MethodInfo prefix = AccessTools.Method(
                    typeof(JafwLethalDamageGenerationGuardFix), nameof(Prefix));
                if (prefix == null)
                {
                    Log.Error("[GNH LocalFixes] 【60】internal error: Prefix not found.");
                    return;
                }

                LocalFixesMod.HarmonyInstance.Patch(
                    target, new HarmonyMethod(prefix), null, null, null);

                installed = true;
                Log.Message("[GNH LocalFixes] 【60】patched " + hitName + "." + TargetMethodName
                    + " (prefix only). Just A Flesh Wound's lethal-damage recount is skipped"
                    + " while a pawn is being generated — prosthetics still install, and in-game"
                    + " injuries behave exactly as the author designed.");
            }
            catch (Exception ex)
            {
                Log.Error("[GNH LocalFixes] 【60】failed to install the Just A Flesh Wound guard: " + ex);
            }
        }

        /// <summary>
        /// 只在「pawn 正在被生成」时跳过这个 Postfix；其它情况一律放行。
        /// </summary>
        /// <summary>
        /// 生成期守卫。
        ///
        /// ⚠⚠ 参数必须是 `__1`（位置注入），**不能**写 `__instance`。
        ///
        /// 【为什么】（2026-12-14 GLM-5.3 红队指出，逐条反编译核实）
        ///   目标是 JAFW 的 `private static bool Postfix(bool value, Pawn_HealthTracker __instance)`
        ///   —— 它是 **static**。
        ///   Harmony 里 `__instance` 是**保留名**（InjectionType.Instance），语义固定为
        ///   「目标方法的 this」，且**优先于按名匹配**。对 static 目标，两版 Harmony 都在
        ///   emit 阶段直接注入 `null` 而不报错：
        ///     · Harmony 2.4.3（1.6）：case InjectionType.Instance: if (isStatic) { Ldnull; continue; }
        ///     · Harmony 3.0.0-rc.11（1.7）：同上
        ///   ⇒ 运行时 __instance 恒为 null → `if (__instance == null) return true;` 恒放行
        ///     → 本补丁从装上那天起一次都没拦下过，而日志只写「patched」，看不出来。
        ///
        ///   `__<数字>` 在两版 Harmony 里都是「目标方法第 N 个形参」（**0-based**）：
        ///     ps[0] = bool value
        ///     ps[1] = Pawn_HealthTracker   ← 用 __1 拿到真实实例
        ///
        ///   幸好 JAFW 那个形参恰好叫 `__instance` —— 这层巧合让人误以为按名匹配能生效，
        ///   实际上保留名解析在 fallthrough 之前，永远走不到按名那条路。
        /// </summary>
        private static bool Prefix(Pawn_HealthTracker __1)
        {
            try
            {
                if (__1 == null || __1.hediffSet == null)
                {
                    return true;
                }

                Pawn pawn = __1.hediffSet.pawn;
                if (pawn == null)
                {
                    return true;
                }

                if (!PawnGenerator.IsBeingGenerated(pawn))
                {
                    return true; // 游戏内正常受伤 —— 让作者的逻辑原样生效
                }

                // 首次拦下时留一条 —— 这是「守卫真的生效」的唯一实机证据。
                // 只看「patched」不够：装上不等于拦下（2026-12-14 那次就是装上了但恒放行）。
                if (!intercepted)
                {
                    intercepted = true;
                    Log.Message("[GNH LocalFixes] 【60】first interception: pawn "
                        + pawn.LabelShort + " was being generated; skipped JAFW's "
                        + "ShouldBeDeadFromLethalDamageThreshold postfix for this pass.");
                }
                return false; // 生成期：跳过这次重算，保留原版算法的 false
            }
            catch (Exception ex)
            {
                // 守卫自己出错时放行，绝不因为「修」而改变游戏行为
                Log.ErrorOnce("[GNH LocalFixes] 【60】guard threw, allowing the original postfix: "
                    + ex.Message, ErrorOnceKey);
                return true;
            }
        }
    }
}
