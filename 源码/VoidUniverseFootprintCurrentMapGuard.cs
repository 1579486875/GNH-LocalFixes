// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与人类作者（大赢经直插白皮赢道）决定。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【87】VoidUniverseVGE 的引擎足印 Postfix 在世界/地图生成阶段读取 Find.CurrentMap 为空 → GenStep 空引用
    // ==========================================================================
    //
    // 【症状】（2026-12-28 00:30:35 崩溃诊断的 00:28:24.600 日志，非致命 ERROR）
    //   Error in GenStep: System.NullReferenceException: Object reference not set to an instance of an object.
    //     at VoidUniverseVGE.Patch_InsideFootprint.postfix(Boolean& __result, IntVec3 loc, Map map)
    //        in VoidUniverse\.Source17\VoidUniverseVGE\Patch_DrawSubstructureFootprint.cs:line 77
    //     at RimWorld.GravshipUtility.InsideFootprint(IntVec3 loc, Map map, List<Thing> footprintMakers, Thing thingToExclude)
    //     at RimWorld.PlaceWorker_InSubstructureFootprint.AllowsPlacing(...)
    //     at RimWorld.GenConstruct.CanPlaceBlueprintAt(...)
    //     at RimWorld.SketchTerrain.IsSpawningBlocked(...)
    //   第一次 Quickstarter 地图（涅瓦莲逆重飞船探索队）生成时记录；游戏捕获该 GenStep 异常后仍能进入地图
    //   （它不是 00:30:35 的进程级 ExecutionEngineException 崩溃）。
    //
    // 【根因（反编译 + IL 实证）】
    //   第三方工坊 3587277884《Dlc collaboration - Void universe》（packageId HaiLuan.VoidUniverse）
    //   的 1.7\VGE\Assemblies\VoidUniverseVGE.dll（8,704 B，2026-10-13 19:01:05）类型 VoidUniverseVGE.Patch_InsideFootprint：
    //     [HarmonyPostfix] public static void postfix(ref bool __result, IntVec3 loc, Map map) {
    //         List<Thing> list = new List<Thing>();
    //         list.AddRange(Find.CurrentMap.listerThings.ThingsOfDef(VGEDefOf.VGE_GravhulkEngine));
    //         list.AddRange(Find.CurrentMap.listerThings.ThingsOfDef(VGEDefOf.VGE_GravjumperEngine));
    //         if (!__result && list.Exists(b => loc.InHorDistOf(b.Position, GetRadius(b)))) __result = true;
    //     }
    //   IL_0014 与 IL_002e 直接 `call Find::get_CurrentMap()`，完全忽略传入的 `map` 参数。
    //   生成新地图的 GenStep 阶段 Find.CurrentMap 仍为 null（此时被生成的地图只在 map 参数里），于是第一行链式访问
    //   Find.CurrentMap.listerThings 即 NullReferenceException。作者本意显然是对「当前被检测/生成的地图」做引擎足印判断；
    //   RimWorld 把 map 作为显式参数传入就是为此，正常游玩里 Find.CurrentMap 与 map 多为同一张图，所以平时不显露。
    //
    // 【修法（保意图 · 只在异常路径纠正地图来源）】
    //   不改第三方 DLL/XML/源文件，也不重写正常路径。注意不能给第三方 postfix 自身再挂带 `ref bool __result` 的 Finalizer：
    //   postfix 返回 void，Harmony 会把同名参数 __result 当成「返回值」而报 A void operation has no result（首版实机已踩到并滚回）。
    //   因此改为给这套补丁的外层原版方法 `RimWorld.GravshipUtility.InsideFootprint(IntVec3 loc, Map map, ...)` 挂一个 Finalizer
    //   （原版方法返回 bool，`ref bool __result` 是合法的真实返回值，`loc`/`map` 为原参数）：
    //     · 原方法及所有 Postfix 正常完成（__exception == null）→ 原样返回 null；作者逻辑零改动。
    //     · 仅当 __exception 是 NullReferenceException、Find.CurrentMap == null、传入 map 有效、且异常 StackTrace 明确来自
    //       VoidUniverseVGE.Patch_InsideFootprint 时：按作者原逻辑补算一遍——从 map.listerThings 取 VGEDefOf 的
    //       VGE_GravhulkEngine / VGE_GravjumperEngine 两种引擎（反射读取作者公开静态字段，不新造 Def），逐个调用作者公开静态
    //       GetRadius(Thing) 算半径，沿用 `!__result && loc.InHorDistOf(engine.Position, radius)` 才把 __result 置 true；
    //       随后只吞这一条已确认的生成期 NRE（返回 null）并写一次 INFO。其它异常/条件不满足一律原样返回 __exception，不吞。
    //     · 回退计算自身若再抛异常，写一条 INFO 后返回原始 __exception（不掩盖新问题）；若两个引擎 Def 解析不到，也返回原异常，不做不等价回退。
    //   Harmony 的 Finalizer 包住整条 replacement（原版方法 + Prefix/Postfix），因此 VoidUniverseVGE 的 Postfix 抛出 NRE 时必会到达本 Finalizer。
    //   正常地图仍走作者原 Postfix；只有原本必抛 NRE 的 GenStep 路径，用作者传入的 map 与同一 GetRadius/相同判定补完它原本要算的结果。
    //
    // 【自动让路／边界】
    //   · 安装前扫描第三方 postfix 的 IL：遇到 call/callvirt（0x28/0x6F）时用该模块 ResolveMethod 解析真实目标（外部 Assembly-CSharp
    //     方法在 IL 里是 MemberRef token，不能拿本进程的 MethodDef token 直接比较）；仅当仍解析到 Verse.Find.get_CurrentMap 才挂。
    //     作者日后修成使用 `map` 参数后该调用消失 → 写 INFO「已不再使用 Find.CurrentMap，自动让路」→ 完全不挂 Finalizer。
    //   · 第三方类型/postfix 签名/GetRadius(Thing) 缺失，或原版 GravshipUtility.InsideFootprint 缺失/签名或参数名变化 → INFO 跳过，不抛错。
    //   · 挂载到外层原版方法后以 Harmony.GetPatchInfo(insideFootprint).Finalizers 复核自己的 Finalizer；失败 Unpatch 回滚并抛异常交 TryInstall 记 Failed。
    //   · 仅给原版 InsideFootprint 增加 Finalizer；不改原版逻辑、不改第三方 DLL、不影响其它补丁；独立开关 voidUniverseFootprintCurrentMapGuard。
    //   · 性能：正常路径 Finalizer 只多一次 __exception 判空返回；异常回退仅在原本必崩的生成路径发生，首次写一条 INFO，之后静默。
    //   · 边界：只修「Find.CurrentMap 为空导致 NRE」这一条生成期路径；正常游玩中若 Find.CurrentMap 非空但指向另一张图，作者仍读旧图，
    //     本项不擅改其行为（由上游改用 map 参数根治）；不解决 EEException 或 AutoTranslator UI AV 等其它崩溃。
    // ==========================================================================

    /// <summary>
    /// 【87】给原版 GravshipUtility.InsideFootprint 挂 Finalizer：仅在 VoidUniverseVGE 的 Postfix 因 Find.CurrentMap 为空抛 NRE 时，
    /// 用传入的 map 与作者 GetRadius 逻辑补完引擎足印判定；其余情况原样返回异常/结果。
    /// </summary>
    internal static class VoidUniverseFootprintCurrentMapGuard
    {
        internal const string ToggleId = "voidUniverseFootprintCurrentMapGuard";
        private const string TargetTypeName = "VoidUniverseVGE.Patch_InsideFootprint";
        private const string TargetMethodName = "postfix";
        private static bool installed;
        private static int loggedFallbackHit;
        private static MethodInfo getRadiusMethod;
        private static Type vgeDefsType;
        private static ThingDef cachedHulkEngineDef;
        private static ThingDef cachedJumperEngineDef;
        private static bool defsResolved;

        /// <summary>
        /// 校验第三方 Postfix（IL 仍调用 Find.CurrentMap）与原版 GravshipUtility.InsideFootprint 签名后，给后者挂 Finalizer。
        /// 目标缺失/作者已修/签名变化 → INFO 自动让路；挂载或复核失败回滚并抛异常交 TryInstall 记 Failed；只执行一次。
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
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】未找到 VoidUniverseVGE.Patch_InsideFootprint（VoidUniverse 未启用或作者已改结构），跳过引擎足印空引用守卫。");
                return;
            }
            MethodInfo thirdPartyPostfix = AccessTools.Method(patchType, TargetMethodName, new Type[] { typeof(bool).MakeByRefType(), typeof(IntVec3), typeof(Map) });
            if (thirdPartyPostfix == null || !thirdPartyPostfix.IsStatic || thirdPartyPostfix.ReturnType != typeof(void))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】VoidUniverseVGE.Patch_InsideFootprint.postfix 已缺失或签名不再是 (ref bool __result, IntVec3 loc, Map map)，跳过引擎足印空引用守卫。");
                return;
            }
            MethodInfo getRadius = AccessTools.Method(patchType, "GetRadius", new Type[] { typeof(Thing) });
            if (getRadius == null || !getRadius.IsStatic || getRadius.ReturnType != typeof(float))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】VoidUniverseVGE.Patch_InsideFootprint.GetRadius(Thing) 已缺失或签名已变，跳过守卫。");
                return;
            }
            if (!CallsFindCurrentMap(thirdPartyPostfix))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】VoidUniverseVGE 引擎足印 Postfix 的 IL 已不再调用 Find.CurrentMap（作者可能已改用 map 参数修复），本守卫自动让路、不挂载。");
                return;
            }
            MethodInfo insideFootprint = AccessTools.Method(typeof(GravshipUtility), "InsideFootprint", new Type[] { typeof(IntVec3), typeof(Map), typeof(List<Thing>), typeof(Thing) });
            if (insideFootprint == null || !insideFootprint.IsStatic || insideFootprint.ReturnType != typeof(bool))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】原版 GravshipUtility.InsideFootprint(IntVec3, Map, List<Thing>, Thing) 已缺失或签名改变，跳过引擎足印空引用守卫。");
                return;
            }
            ParameterInfo[] ps = insideFootprint.GetParameters();
            if (ps.Length != 4 || ps[0].Name != "loc" || ps[1].Name != "map")
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】原版 GravshipUtility.InsideFootprint 参数名已变（不再精确是 loc/map），跳过守卫。");
                return;
            }
            MethodInfo finalizer = typeof(VoidUniverseFootprintCurrentMapGuard).GetMethod(nameof(InsideFootprintFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
            if (finalizer == null)
            {
                throw new MissingMethodException("【87】找不到 VoidUniverseFootprintCurrentMapGuard.InsideFootprintFinalizer");
            }
            bool patched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(insideFootprint, null, null, null, new HarmonyMethod(finalizer));
                patched = true;
                Patches info = Harmony.GetPatchInfo(insideFootprint);
                bool present = false;
                if (info != null && info.Finalizers != null)
                {
                    for (int i = 0; i < info.Finalizers.Count; i++)
                    {
                        Patch p = info.Finalizers[i];
                        if (p != null && p.PatchMethod == finalizer)
                        {
                            present = true;
                            break;
                        }
                    }
                }
                if (!present)
                {
                    throw new InvalidOperationException("【87】Finalizer 安装后复核未在原版 GravshipUtility.InsideFootprint 补丁表里找到自己");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(insideFootprint, finalizer); } catch (Exception) { }
                }
                throw new InvalidOperationException("【87】挂载 VoidUniverseVGE 引擎足印空引用守卫失败，已回滚，交由 FixReport 记 Failed", ex);
            }
            getRadiusMethod = getRadius;
            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】已为原版 RimWorld.GravshipUtility.InsideFootprint 挂上 Finalizer（守护 VoidUniverseVGE 引擎足印 Postfix）：正常地图作者原逻辑不变；仅当 Find.CurrentMap 为空（世界/新地图生成阶段）导致该 Postfix 抛 NullReferenceException 时，改用传入的 map 参数与作者 GetRadius 完成同一引擎足印判定并只吞这一条已确认异常。");
        }

        /// <summary>
        /// 扫描第三方 postfix 的 IL：遇到 call/callvirt（0x28/0x6F）操作数时用该模块 ResolveMethod 解析真实目标
        /// （外部 Assembly-CSharp 的调用在 IL 里是 MemberRef token，不能直接与本进程 MethodDef token 比较）。
        /// 仅当仍能解析到 Verse.Find.get_CurrentMap 时返回 true；作者改用 map 参数后不再命中 → 自动让路。
        /// 偶然出现在操作数里的 0x28/0x6F 字节解析失败会被忽略，不影响真实命中。
        /// </summary>
        private static bool CallsFindCurrentMap(MethodInfo postfix)
        {
            MethodBody body = postfix.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null)
            {
                return false;
            }
            Module module = postfix.Module;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F)
                {
                    continue;
                }
                int token = BitConverter.ToInt32(il, i + 1);
                try
                {
                    MethodBase called = module.ResolveMethod(token);
                    if (called != null && called.DeclaringType == typeof(Find) && called.Name == "get_CurrentMap")
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                    // 非调用操作数的杂散字节：忽略继续扫描。
                }
            }
            return false;
        }

        /// <summary>
        /// 挂在原版 GravshipUtility.InsideFootprint 上的 Harmony Finalizer（原方法返回 bool，ref __result 为合法返回值注入）：
        /// 未抛异常时直接返回 null；仅对「Find.CurrentMap 为空 + 来自 VoidUniverseVGE 足印 Postfix 的 NRE + map 有效」做等价回退并返回 null。
        /// </summary>
        private static Exception InsideFootprintFinalizer(Exception __exception, ref bool __result, IntVec3 loc, Map map)
        {
            if (__exception == null)
            {
                return null;
            }
            if (!(__exception is NullReferenceException) || Find.CurrentMap != null || map == null || map.listerThings == null)
            {
                return __exception;
            }
            string stackTrace = __exception.StackTrace ?? string.Empty;
            if (stackTrace.IndexOf("VoidUniverseVGE.Patch_InsideFootprint", StringComparison.Ordinal) < 0)
            {
                return __exception;
            }
            try
            {
                ResolveDefsOnce();
                if (cachedHulkEngineDef == null || cachedJumperEngineDef == null)
                {
                    // 无法取得作者原逻辑依赖的两个引擎 Def：不做不等价回退，保留原始异常交由游戏处理。
                    return __exception;
                }
                List<Thing> engines = new List<Thing>();
                engines.AddRange(map.listerThings.ThingsOfDef(cachedHulkEngineDef));
                engines.AddRange(map.listerThings.ThingsOfDef(cachedJumperEngineDef));
                bool originalResult = __result;
                bool found = false;
                for (int i = 0; i < engines.Count; i++)
                {
                    Thing engine = engines[i];
                    if (engine == null)
                    {
                        continue;
                    }
                    float radius = (float)getRadiusMethod.Invoke(null, new object[] { engine });
                    if (loc.InHorDistOf(engine.Position, radius))
                    {
                        found = true;
                        break;
                    }
                }
                if (!originalResult && found)
                {
                    __result = true;
                }
                if (Interlocked.Exchange(ref loggedFallbackHit, 1) == 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】首次拦截：VoidUniverseVGE 的引擎足印 Postfix 在 Find.CurrentMap 为空（世界/新地图生成阶段）时触发空引用；已改用传入的 map 参数与作者 GetRadius 完成同一引擎足印判定（结果 " + __result + "），不再中断 GenStep；普通地图仍使用作者原逻辑。");
                }
                return null;
            }
            catch (Exception fallbackException)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【87】回退计算本身失败，保留原始 NullReferenceException 交由游戏处理：" + fallbackException.GetType().Name + ": " + fallbackException.Message);
                return __exception;
            }
        }

        /// <summary>首次需要回退时反射读取作者的 VGEDefOf 两个静态引擎 Def（只缓存成功的非 null 结果，不新造 Def）。</summary>
        private static void ResolveDefsOnce()
        {
            if (defsResolved)
            {
                return;
            }
            vgeDefsType = vgeDefsType ?? StartupTypeCache.FindType("VanillaGravshipExpanded.VGEDefOf");
            if (vgeDefsType == null)
            {
                return;
            }
            FieldInfo hulk = vgeDefsType.GetField("VGE_GravhulkEngine", BindingFlags.Static | BindingFlags.Public);
            FieldInfo jumper = vgeDefsType.GetField("VGE_GravjumperEngine", BindingFlags.Static | BindingFlags.Public);
            cachedHulkEngineDef = hulk == null ? null : hulk.GetValue(null) as ThingDef;
            cachedJumperEngineDef = jumper == null ? null : jumper.GetValue(null) as ThingDef;
            if (cachedHulkEngineDef != null && cachedJumperEngineDef != null)
            {
                defsResolved = true;
            }
        }
    }
}
