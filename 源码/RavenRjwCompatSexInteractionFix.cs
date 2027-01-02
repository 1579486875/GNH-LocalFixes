// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与人类作者（大赢经直插白皮赢道）决定。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【83】RavenRace NSFW 的 RJWCompat 坏 Prefix：按旧 RJW 编译，引用不存在的
    //       SexInteraction.get_Sextype(): RjwSexTypeDef → JIT 阶段 MissingMethodException
    // ==========================================================================
    //
    // 【症状】（2026-12-27 05:53/06:02 全局扫描报告 §2）
    //   任何走到 rjw.Modules.Interactions.SexInteractionHelper.ChooseInteraction(SexProps)
    //   的 RJW 性行为都当场失败：
    //     · 动物交配 job=RJW_Mate（JobDriver_Mating，toilIndex=2）：Boomalope 2 条 ERROR；
    //     · 虫族性侵 job=JobDriver_RapeEnemyByInsect（toilIndex=4）：6 个 job ×（initAction
    //       的 MissingMethodException + 清理阶段 JobDriver_SexBaseInitiator.End() 的次生 NRE）
    //       = 12 条 ERROR；合计 14 条同根。消息「杜松正在被强奸」是 toil 0/2/3 提前发出的，
    //      toil 4 的 Start() 在 SelectSextype → ChooseInteraction 处炸掉，走不到 toil 6 的
    //      ProcessSex，所以没有实际性行为，也没有性经历记录。
    //
    // 【根因（反编译 + IL 核对）】
    //   出事的补丁在第三方 `ZuoYao_RavenRaceNSFW\1.7\RJWCompat\Assemblies\RJWCompat.dll`
    //   （v1.1.8，SHA256 A2D3157E…，作者 12-24 构建；官网最新包同一份）：
    //   `RavenRace.RJWCompat.Patch_SexInteractionHelper.Prefix(SexProps props, ref bool __result)`，
    //   由 RJWCompat_Startup.ApplyPatches() 用 Harmony("ZuoYao.RavenRace.RJWCompat").PatchAll 挂到
    //   ChooseInteraction 上。它的 IL 在成功日志那一行有：
    //     IL_00ce: callvirt rjw.RjwSexTypeDef rjw.Modules.Interactions.SexInteraction::get_Sextype()
    //   当前 RJW 1.7（Mods\RJW_核心_本体\1.7\Assemblies\RJW.dll，837,120 B）里
    //   `SexInteraction.Sextype` 返回类型已改为 `rjw.xxx.rjwSextype`，旧类型 `rjw.RjwSexTypeDef`
    //   已不存在 → CLR 解析该调用 token 抛 MissingMethodException（JIT 期，方法体内的 try/catch
    //   接不住；堆栈顶是 MonoMod JIT 钩子，下一帧就是 RavenRace Prefix）。
    //   ⚠ 因此**不能**去 patch 这个坏 Prefix 本身（读它的 IL/Harmony 解析同样报错），只能从
    //   目标方法 ChooseInteraction 上把它 Unpatch。
    //
    // 【修法（首选 · 保意图）】
    //   原 Prefix 的全部业务逻辑（读取 props.pawn.CurJob.interaction → 确认它是带
    //   SexInteractionExtension 的互动 → new SexInteraction(def) → 重新解析 → 写回
    //   props.resolved / 清 job.interaction / 返回 true）与旧 RJW 不兼容的只有**成功日志里打印
    //   Sextype 的旧返回类型**。因此本项用静态缓存的反射把这段逻辑等价重写为 `ReplacementPrefix`
    //   （完全不编译期引用 RJW 类型；Sextype 通过当前 RJW 的属性反射读取，日志仍打印 sexType），
    //   然后在启动后把 RavenRace 那条坏 Prefix 解绑、挂上我们的等价 Prefix：
    //     · 保留「玩家在互动选单里手动选定的互动强制应用」功能（不牺牲功能）；
    //     · 只动 `Patch_SexInteractionHelper.Prefix` 这一条（按 Prefix 的 PatchMethod 精确解绑），
    //       不碰 RavenRace NSFW/RJW 的其它补丁；
    //     · 没选互动/没有 SexInteractionExtension：前几行直接 return true（无反射调用、零分配）；
    //     · 所有 Type / FieldInfo / PropertyInfo / ConstructorInfo / MethodInfo 在安装时一次解析并
    //       静态缓存，热路径不查反射表、不 LINQ、不 ToList；只取 ResolveInteraction 的第一个结果
    //       （与原作者 ToList()[0] 等价，避免为后面不用的排列组合分配列表）。
    //
    // 【自动让路（硬要求）】
    //   安装前先读坏 Prefix 的真实 IL 并解析其中的 call/callvirt token：
    //     · 若仍能解析到旧签名 rjw.RjwSexTypeDef SexInteraction.get_Sextype()，或 token 已能被解析
    //       （说明旧类型/方法已恢复）→ 认为故障已不存在/作者已重编修复，**不解绑不替换**，写一条
    //       说明日志后跳过；
    //     · 只有确认 token 解析抛 MissingMethodException（消息精确指向 get_Sextype/RjwSexTypeDef）
    //       才动手。未来 RavenRace 作者重编 1.1.9、或删除该 Prefix → 自动让路；
    //     · RJW 未启用 / 找不到 ChooseInteraction / 目标方法上根本没有 RavenRace 这条 Prefix →
    //       写日志安静跳过；RJW 在场但关键成员缺失（接口大改）→ 抛异常由本类记 Failed，不半安装。
    //
    // 【挂载时机】
    //   实际工作放在 `[StaticConstructorOnStartup] RavenRjwCompatSexInteractionLateInstaller` 的静态
    //   构造里，并用 `LongEventHandler.ExecuteWhenFinished(RavenRjwCompatSexInteractionFix.Install)`
    //   排进「StaticConstructorOnStartupUtility.CallAll() 这一批动作执行完之后」再执行
    //   （实测 RavenRace 的 [StaticConstructorOnStartup] 在 CallAll 里才做 PatchAll，且比
    //   LocalFixes 的 Mod 构造函数晚半个多小时；不能在 Mod 构造函数里做，否则解绑时它还没挂上）。
    //   CallAll 是 PlayDataLoader 最后一个 ExecuteWhenFinished 动作，ExecuteToExecuteWhenFinished
    //   的 for 循环按动态 Count 继续执行我们追加的 action → 晚于 RavenRace、早于首次交互；
    //   LocalFixes 构造函数里只用 `TryInstall(..., EmptyInstall)` 占位，让开关接线门禁看得到，
    //   真正的 FixReport.MarkLoaded/Failed 由本类在安装结果出来后自己记。
    //
    // 【回滚/切换】
    //   · 先在目标方法上挂我们的 ReplacementPrefix，再 Unpatch 坏 Prefix，并复查补丁表
    //     （坏的不见了、我们的在）；任一失败则 Unpatch 我们的、保留原状并记 Failed；
    //   · 玩家在设置里关掉「【83】…」→ 本类完全不安装，重开游戏即恢复原样（坏 Prefix 重新报错）；
    //   · 不改任何第三方 DLL/原文件，不改 packageId/defName。
    // ==========================================================================

    /// <summary>
    /// 【83】RavenRace NSFW 的 RJWCompat 坏前缀兼容替换：只解绑并等价值替换
    /// Patch_SexInteractionHelper.Prefix，保留玩家手动选定互动强制应用的功能。
    /// </summary>
    internal static class RavenRjwCompatSexInteractionFix
    {
        internal const string ToggleId = "ravenRjwCompatSexHelperFix";
        private const string BadPatchTypeName = "RavenRace.RJWCompat.Patch_SexInteractionHelper";
        private const string BadPatchMethodName = "Prefix";

        private static bool installed;

        // 以下反射对象均由 ResolveReplacementCaches() 在安装时一次解析并缓存。
        private static Type sexInteractionExtensionType;
        private static FieldInfo propsPawnField;
        private static PropertyInfo propsInteractionProperty;
        private static PropertyInfo propsResolvedProperty;
        private static ConstructorInfo sexInteractionCtor;
        private static ConstructorInfo finderCacheCtor;
        private static MethodInfo resolveInteractionMethod;
        private static PropertyInfo sexInteractionSextypeProperty;
        private static MethodInfo replacementPrefixMethod;

        /// <summary>
        /// 延迟安装入口（由 LateInstaller 经 LongEventHandler.ExecuteWhenFinished 调用）。
        /// 本方法自己兜住所有异常并记 FixReport，不向 LongEventHandler 抛。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;
            try
            {
                InstallCore();
                FixReport.MarkLoaded(ToggleId);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogError("[GNH LocalFixes] 【83】RavenRace RJWCompat 兼容替换安装失败，已回滚，本项未生效：" + ex);
                // 占位 TryInstall 已先把本项记成 Loaded；真正安装失败并回滚后用覆盖式记账如实标 Failed。
                FixReport.MarkFailedAfterLoaded(ToggleId);
            }
        }

        private static void InstallCore()
        {
            Type helperType = StartupTypeCache.FindType("rjw.Modules.Interactions.SexInteractionHelper");
            if (helperType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】未找到 RJW 的 SexInteractionHelper（RJW 未启用或接口已变），跳过。");
                return;
            }
            MethodInfo target = AccessTools.Method(helperType, "ChooseInteraction", null, null);
            if (target == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】未找到 SexInteractionHelper.ChooseInteraction（RJW 接口可能已变），跳过。");
                return;
            }

            Patches before = Harmony.GetPatchInfo(target);
            List<Patch> badPrefixes = new List<Patch>();
            if (before != null && before.Prefixes != null)
            {
                for (int i = 0; i < before.Prefixes.Count; i++)
                {
                    Patch p = before.Prefixes[i];
                    MethodInfo pm = p == null ? null : p.PatchMethod;
                    if (pm != null && pm.Name == BadPatchMethodName && pm.DeclaringType != null && pm.DeclaringType.FullName == BadPatchTypeName)
                    {
                        badPrefixes.Add(p);
                    }
                }
            }
            if (badPrefixes.Count == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】未在 SexInteractionHelper.ChooseInteraction 上发现 RavenRace.RJWCompat.Patch_SexInteractionHelper.Prefix（RavenRace NSFW 未启用、作者已移除或 RJW 已更新），无需处理，跳过。");
                return;
            }

            // 自动让路：只解绑「IL 仍引用已缺失的旧 Sextype 签名」的坏 Prefix。
            List<Patch> broken = new List<Patch>();
            string evidence = null;
            for (int i = 0; i < badPrefixes.Count; i++)
            {
                string ev;
                if (BadPrefixStillTargetsMissingSextype(badPrefixes[i].PatchMethod, out ev))
                {
                    broken.Add(badPrefixes[i]);
                    if (evidence == null)
                    {
                        evidence = ev;
                    }
                }
            }
            if (broken.Count == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】RavenRace RJWCompat 的 Prefix 已不再引用旧版 SexInteraction.get_Sextype(): RjwSexTypeDef（作者可能已重编修复），自动让路跳过：不解绑、不替换。");
                return;
            }

            // 解析兼容替换所需的全部当前 RJW 成员；缺任一即抛异常交 Install 记 Failed（此时尚未动任何补丁）。
            ResolveReplacementCaches();

            LocalFixesMod.HarmonyInstance.Patch(target, new HarmonyMethod(replacementPrefixMethod), null, null, null);
            try
            {
                string owner = null;
                for (int i = 0; i < broken.Count; i++)
                {
                    if (owner == null)
                    {
                        owner = broken[i].owner;
                    }
                    LocalFixesMod.HarmonyInstance.Unpatch(target, broken[i].PatchMethod);
                }

                // 复核：坏 Prefix 必须消失、我们的 ReplacementPrefix 必须存在，否则回滚自己的补丁并报错。
                Patches after = Harmony.GetPatchInfo(target);
                bool oursPresent = false;
                bool badStillPresent = false;
                if (after != null && after.Prefixes != null)
                {
                    for (int i = 0; i < after.Prefixes.Count; i++)
                    {
                        Patch p = after.Prefixes[i];
                        MethodInfo pm = p == null ? null : p.PatchMethod;
                        if (pm == null)
                        {
                            continue;
                        }
                        if (pm == replacementPrefixMethod)
                        {
                            oursPresent = true;
                        }
                        if (pm.Name == BadPatchMethodName && pm.DeclaringType != null && pm.DeclaringType.FullName == BadPatchTypeName)
                        {
                            badStillPresent = true;
                        }
                    }
                }
                if (badStillPresent || !oursPresent)
                {
                    throw new InvalidOperationException("解绑/替换后复核失败：badStillPresent=" + badStillPresent + ", oursPresent=" + oursPresent);
                }

                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】已解绑 RavenRace RJWCompat 的失效 Prefix（SexInteractionHelper.ChooseInteraction，owner=" + owner + "），并换上本包的兼容 Prefix：旧 Prefix 引用了当前 RJW 已不存在的 SexInteraction.get_Sextype(): RjwSexTypeDef；新版同样保留「玩家手动选定互动强制应用」，当前 Sextype 返回类型=" + (sexInteractionSextypeProperty.PropertyType.FullName) + "；IL 证据=" + evidence);
            }
            catch
            {
                // 回滚我们自己的替换，保留原状（坏 Prefix 仍在原处），由外层记 Failed。
                try { LocalFixesMod.HarmonyInstance.Unpatch(target, replacementPrefixMethod); } catch (Exception) { }
                throw;
            }
        }

        /// <summary>安装时一次解析并静态缓存新版 RJW 的构造器/字段/属性/方法；缺任一成员则抛异常交上层记 Failed。</summary>
        private static void ResolveReplacementCaches()
        {
            if (replacementPrefixMethod != null)
            {
                return;
            }
            Type sexInteractionType = StartupTypeCache.FindType("rjw.Modules.Interactions.SexInteraction");
            Type sexPropsType = StartupTypeCache.FindType("rjw.SexProps");
            Type extType = StartupTypeCache.FindType("rjw.SexInteractionExtension");
            if (sexInteractionType == null || sexPropsType == null || extType == null)
            {
                throw new MissingMemberException("找不到 RJW 的 SexInteraction / SexProps / SexInteractionExtension 类型");
            }
            Type finderInternalType = sexInteractionType.Assembly.GetType("rjw.Modules.Interactions.SexInteractionFinder+Internal", false);
            Type finderCacheType = finderInternalType == null ? null : finderInternalType.GetNestedType("FinderCache", BindingFlags.Public);
            if (finderInternalType == null || finderCacheType == null)
            {
                throw new MissingMemberException("找不到 RJW 的 SexInteractionFinder+Internal / FinderCache");
            }

            FieldInfo pawnField = sexPropsType.GetField("pawn", BindingFlags.Public | BindingFlags.Instance);
            PropertyInfo interactionProp = sexPropsType.GetProperty("interaction", BindingFlags.Public | BindingFlags.Instance);
            PropertyInfo resolvedProp = sexPropsType.GetProperty("resolved", BindingFlags.Public | BindingFlags.Instance);
            ConstructorInfo sexCtor = sexInteractionType.GetConstructor(new[] { typeof(InteractionDef) });
            ConstructorInfo cacheCtor = finderCacheType.GetConstructor(new[] { sexPropsType });
            MethodInfo resolve = finderInternalType.GetMethod("ResolveInteraction", BindingFlags.Public | BindingFlags.Static, null, new[] { sexInteractionType, sexPropsType, finderCacheType }, null);
            PropertyInfo sextypeProp = sexInteractionType.GetProperty("Sextype", BindingFlags.Public | BindingFlags.Instance);
            MethodInfo prefix = AccessTools.Method(typeof(RavenRjwCompatSexInteractionFix), nameof(ReplacementPrefix));
            if (pawnField == null || interactionProp == null || !interactionProp.CanWrite || resolvedProp == null || !resolvedProp.CanWrite
                || sexCtor == null || cacheCtor == null || resolve == null || resolve.ReturnType == null || sextypeProp == null || prefix == null)
            {
                throw new MissingMemberException("RJW 当前接口缺成员：pawn/interaction/resolved/SexInteraction(InteractionDef)/FinderCache(SexProps)/ResolveInteraction/Sextype 或本类 ReplacementPrefix");
            }
            sexInteractionExtensionType = extType;
            propsPawnField = pawnField;
            propsInteractionProperty = interactionProp;
            propsResolvedProperty = resolvedProp;
            sexInteractionCtor = sexCtor;
            finderCacheCtor = cacheCtor;
            resolveInteractionMethod = resolve;
            sexInteractionSextypeProperty = sextypeProp;
            replacementPrefixMethod = prefix;
        }

        /// <summary>
        /// 兼容版 ChooseInteraction Prefix（替换 RavenRace 的坏 Prefix）。
        /// Harmony 按目标参数名 `props` 绑定；声明为 object 是为避免编译期绑定 RJW 类型。
        /// 无玩家选定互动时在前几行直接 return true，无反射调用、无分配。
        /// </summary>
        private static bool ReplacementPrefix(object props, ref bool __result)
        {
            try
            {
                if (props == null)
                {
                    return true;
                }
                Pawn pawn = propsPawnField.GetValue(props) as Pawn;
                Job job = pawn == null ? null : pawn.CurJob;
                if (job == null)
                {
                    return true;
                }
                InteractionDef interaction = job.interaction;
                if (interaction == null)
                {
                    return true;
                }
                if (!HasSexInteractionExtension(interaction))
                {
                    return true;
                }

                Log.Message("[RavenRace RJWCompat] 检测到玩家选择的互动: " + interaction.defName + "，开始强制应用...");
                object sexInteraction = sexInteractionCtor.Invoke(new object[] { interaction });
                propsInteractionProperty.SetValue(props, sexInteraction, null);
                object cache = finderCacheCtor.Invoke(new object[] { props });
                object enumerable = resolveInteractionMethod.Invoke(null, new object[] { sexInteraction, props, cache });

                // 与原实现 list = ...ToList(); list.Count > 0 取 list[0] 等价：只取枚举器第一个元素，不分配列表。
                object firstResolved = null;
                IEnumerable sequence = enumerable as IEnumerable;
                if (sequence != null)
                {
                    IEnumerator enumerator = sequence.GetEnumerator();
                    try
                    {
                        if (enumerator.MoveNext())
                        {
                            firstResolved = enumerator.Current;
                        }
                    }
                    finally
                    {
                        IDisposable disposable = enumerator as IDisposable;
                        if (disposable != null)
                        {
                            disposable.Dispose();
                        }
                    }
                }

                if (firstResolved != null)
                {
                    propsResolvedProperty.SetValue(props, firstResolved, null);
                    object sexType = sexInteractionSextypeProperty.GetValue(sexInteraction, null);
                    Log.Message("[RavenRace RJWCompat] 成功强制应用互动: " + interaction.defName + " (sexType=" + sexType + ")");
                    job.interaction = null;
                    __result = true;
                    return false;
                }

                Log.Warning("[RavenRace RJWCompat] 玩家选择的互动 " + interaction.defName + " 无法解析出有效的部位配对，回退到 RJW 自动选择。");
                job.interaction = null;
                return true;
            }
            catch (Exception ex)
            {
                // 与原 Prefix 相同：异常只记一条 Error 并放行 RJW 原方法（自动选择）。
                Log.Error("[RavenRace RJWCompat] 在强制应用互动时出错: " + ex);
                return true;
            }
        }

        /// <summary>快速判断互动定义是否挂了 rjw.SexInteractionExtension（无 LINQ、无分配；无扩展时直接放行）。</summary>
        private static bool HasSexInteractionExtension(InteractionDef interaction)
        {
            List<DefModExtension> extensions = interaction.modExtensions;
            if (extensions == null)
            {
                return false;
            }
            Type extType = sexInteractionExtensionType;
            for (int i = 0; i < extensions.Count; i++)
            {
                DefModExtension ext = extensions[i];
                if (ext != null && extType.IsInstanceOfType(ext))
                {
                    return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // 自动让路：读取原 Prefix 的 IL，确认它仍引用已缺失的旧 Sextype 签名。
        // 说明：用真正的 OpCode 表走指令（不靠原始字节搜索），switch 等变长操作数正确跳过。
        // 每个 call/callvirt token 用 Module.ResolveMethod 验证：当前 RJW 下该 token 抛
        // MissingMethodException "Method not found: 'rjw.RjwSexTypeDef ...get_Sextype()'"；
        // 作者重编后 token 不再存在或可正常解析 → 返回 false（自动让路）。
        // ---------------------------------------------------------------------
        private static bool BadPrefixStillTargetsMissingSextype(MethodInfo prefix, out string evidence)
        {
            evidence = null;
            if (prefix == null)
            {
                return false;
            }
            byte[] il;
            try
            {
                MethodBody body = prefix.GetMethodBody();
                il = body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【83】读取原 Prefix 的 IL 失败（无法确认故障是否仍存在，为安全起见不修改）：" + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
            if (il == null || il.Length == 0)
            {
                return false;
            }

            OpCode[] oneByte = new OpCode[256];
            OpCode[] twoByte = new OpCode[256];
            FieldInfo[] opFields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < opFields.Length; i++)
            {
                if (opFields[i].FieldType != typeof(OpCode))
                {
                    continue;
                }
                OpCode op = (OpCode)opFields[i].GetValue(null);
                int value = (ushort)op.Value;
                if (op.Size == 1)
                {
                    oneByte[value] = op;
                }
                else
                {
                    twoByte[value & 0xFF] = op;
                }
            }

            Type[] typeArgs = prefix.DeclaringType == null ? Type.EmptyTypes : prefix.DeclaringType.GetGenericArguments();
            Type[] methodArgs = prefix.IsGenericMethod ? prefix.GetGenericArguments() : Type.EmptyTypes;
            int pos = 0;
            while (pos < il.Length)
            {
                byte first = il[pos++];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos >= il.Length)
                    {
                        break;
                    }
                    op = twoByte[il[pos++]];
                }
                else
                {
                    op = oneByte[first];
                }
                if (op.Size == 0)
                {
                    break; // 非法操作码，停止分析（按未确认处理，不贸然改动）
                }

                if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    if (pos + 4 > il.Length)
                    {
                        break;
                    }
                    int token = BitConverter.ToInt32(il, pos);
                    try
                    {
                        MethodBase resolved = prefix.Module.ResolveMethod(token, typeArgs, methodArgs);
                        // 能解析：若未来 RJW/作者恢复了旧接口，旧 Prefix 便不再有 JIT 故障 → 视为无需处理。
                        MethodInfo mi = resolved as MethodInfo;
                        if (mi != null && mi.Name == "get_Sextype" && mi.DeclaringType != null && mi.DeclaringType.FullName == "rjw.Modules.Interactions.SexInteraction" && mi.ReturnType != null && mi.ReturnType.FullName == "rjw.RjwSexTypeDef")
                        {
                            evidence = "旧 get_Sextype(): RjwSexTypeDef 仍可解析";
                            return false;
                        }
                    }
                    catch (MissingMethodException ex)
                    {
                        if (ex.Message != null && ex.Message.IndexOf("get_Sextype", StringComparison.Ordinal) >= 0 && ex.Message.IndexOf("RjwSexTypeDef", StringComparison.Ordinal) >= 0)
                        {
                            evidence = ex.Message;
                            return true;
                        }
                    }
                    catch (Exception)
                    {
                        // 其它 token 解析异常不代表本项故障，继续扫描。
                    }
                }
                pos += OperandSize(op, il, pos);
            }
            return false;
        }

        /// <summary>返回指定 IL 操作码在 pos 处的操作数长度（供 IL 走查跳过非调用指令；变长 switch 单独计算）。</summary>
        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR:
                    return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length)
                    {
                        return 0;
                    }
                    int count = BitConverter.ToInt32(il, pos);
                    if (count < 0 || count > (il.Length - pos - 4) / 4)
                    {
                        return 0;
                    }
                    return 4 + count * 4;
                default:
                    return 0;
            }
        }
    }

    /// <summary>
    /// 【83】的晚挂载入口：在 StaticConstructorOnStartupUtility.CallAll() 这一批静态构造执行期间，
    /// 用 LongEventHandler.ExecuteWhenFinished 把安装排到本批动作之后（晚于 RavenRace 的 PatchAll）。
    /// 不引用 RJW 类型；关闭本开关时完全不排队。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class RavenRjwCompatSexInteractionLateInstaller
    {
        static RavenRjwCompatSexInteractionLateInstaller()
        {
            if (!LocalFixesMod.IsFixEnabled(RavenRjwCompatSexInteractionFix.ToggleId))
            {
                return;
            }
            try
            {
                LongEventHandler.ExecuteWhenFinished(RavenRjwCompatSexInteractionFix.Install);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogError("[GNH LocalFixes] 【83】排入安装队列失败：" + ex);
                FixReport.MarkFailedAfterLoaded(RavenRjwCompatSexInteractionFix.ToggleId);
            }
        }
    }
}
