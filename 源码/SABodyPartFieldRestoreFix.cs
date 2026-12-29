using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Verse;
using RimWorld;

namespace GNHSABodyPartFix
{
    // ==========================================================================
    // 【无编号】修复「AI 翻译把 Sized Apparel 的部位字段翻译成中文」导致智人私处不绘制
    // ==========================================================================
    //
    // 【症状】
    //   智人（Human）男女的阴部 / 阴茎完全不绘制；睾丸绘制在躯干中心（胸口附近）；
    //   乳房、乳头、肚脐一切正常。**外星人种族完全不受影响**。
    //   日志里没有任何 SA 相关报错 —— 完全静默。
    //
    // 【根因】（2026-12-13 七轮二分实验 + 反编译 SA 源码确认）
    //   元凶是 `auto.aitranslation.core`（AI 智能漢化網絡，工坊 3721659501）。
    //   它在运行时做「XML 增量注入」，把译文写回 Def 字段 —— 完整集启动日志里
    //   留了 2,734 条注入记录，其中 **508 次命中 `bodyPartOf`**
    //   （类型是 `SizedApparel.SizedApparelBodyPartOf` 这个**枚举**）。
    //
    //   枚举解析失败就回落到 `None`，之后 SA 的链路是：
    //     MergeAndInitAddons()      把 def 的值原样传进 SizedApparelBodyPart
    //     LinkAddonsToBones()       `bone == null` 时直接 `continue`，骨头永远补不上
    //     UpdateOffsetsAndLayers()  `bone == null` → `offset = Vector3.zero`
    //   → Vagina / Penis 的偏移归零，画到躯干中心并被身体盖住（看不见）
    //   → Balls 同样归零（玩家看到的就是「睾丸跑到胸口」）
    //   → Breasts 的 InitialPosition 本来就是 (0,0,0)，乘任何数都是 0，所以看着完全正常
    //   → 外星人走各自的 BodyDef，AI 翻译没有对应译文条目，所以不受影响
    //
    //   它同时还改坏了 20 多种非字符串字段（SoundContext 248 次 / DesignationCategoryDef 54 次 /
    //   RoyalTitleDef 52 次 / FoodTypeFlags 32 次，连 System.Boolean 都改了 22 次）。
    //   `bodyPartOf` 只是被它改坏的其中一个。
    //
    // 【修法】
    //   在 SA 计算部位偏移**之前**，按 `BodyAddons` 的**固定索引**（0~9）把
    //   bodyPartName / defaultHediffName / customPath / bodyPartOf / isBreast
    //   恢复成 `_HumanBody.xml` 里的原值，并在 bone 为 null 时补回骨骼绑定。
    //
    //   **用索引而不是名字**：名字本身可能已经被翻译成中文，不能作为判据。
    //   五个体型（Female / Thin / Male / Hulk / Fat）的部位顺序完全一致，所以索引稳定。
    //
    //   为什么不用另一种改法：
    //     · 改成「关掉 AI 翻译的 Def 字段翻译」→ 用户明确否掉（开发者控制台就看不懂了）
    //     · 改成「HOOK SA 的字段解析」→ 1.7 的 Waylith 把 HarmonyLib 内嵌进
    //       Assembly-CSharp.dll 且标为 internal，第三方模组无法 `using HarmonyLib` 编译
    //     · 改成「删掉 AI 翻译的缓存条目」→ 无效，它是运行时从云端拉译文，不落盘
    //   所以只能走「定期校正 + 反射」这条路。渲染是每帧，校正每 60 tick 一次，足够让后续渲染用上正确值。
    //
    // ==========================================================================
    // 【2026-12-22 独立巡检订正留痕】
    // 上面「外星人完全不受影响」是 2026-12-13 当轮的事实，现已过时，保留原文作历史记录。
    // 2026-12-22 实机 DEV: SA report 证明：AutoTranslator 后续把 adk.sar.alien / Wolfein /
    // Passer / Koelime / Ayameduki / Miho 等外星种族及 SA 核心的 SizedApparel.* 逻辑字段
    // 也写入了中文译文（BodyDef.partName/boneName/defaultHediffName/bodyPartOf、
    // SkeletonDef.name、SizedApparelHediffDef.BodyPartOf 等）。Wolfein 报告曾全部位 none。
    // 本组件只在 GameComponentTick 每 60 tick 修复 Human 与 SnowRabbit，**不覆盖 Wolfein**；
    // 外星种族的根治是停用自动翻译对 SizedApparel.* 的注入（本轮已备份移除活动译文）。
    // 因此：本组件继续作为 Human/SnowRabbit 的运行时兜底保留，绝不能拿它替代全种族治理。
    // 本订正只改注释，不改任何编译后的 IL 与行为。
    // ==========================================================================
    // 【自动让路】（三条，任一成立就什么都不做）
    //   1. 找不到 SA 的 `ApparelRecorderComp` → 该 pawn 直接跳过
    //   2. 找不到 `SizedApparelBodyPart` 或字段改名 → 反射返回 null → 记一条日志后跳过
    //   3. 非智人（`defName != "Human"`）→ 一律不碰，外星人零影响
    //   另外：AI 翻译被关掉时字段本来就是对的，逐字段比较会发现「无需修改」→ 零写入。
    // ==========================================================================

    /// <summary>
    /// 修复 AI 翻译模组（auto.aitranslation.core）把 Sized Apparel 的非字符串字段
    /// 注入成中文后导致的「智人私处不绘制 / 睾丸错位到躯干中心」。
    ///
    /// ## 现象与因果（已由 7 轮二分实验确认元凶）
    ///
    /// SA 的 `_HumanBody.xml` 里每个部位都有：
    ///   partName / boneName / bodyPartOf（枚举）/ defaultHediffName / customPath
    ///
    /// AI 翻译往 Def 里注入译文，日志实测 508 次命中 `bodyPartOf`
    /// （类型是 `SizedApparel.SizedApparelBodyPartOf` 枚举）。枚举解析失败回落 `None`：
    ///
    ///   MergeAndInitAddons()      把 def 的值直接传进 SizedApparelBodyPart
    ///   LinkAddonsToBones()       bone == null 时 continue，骨头永远补不上
    ///   UpdateOffsetsAndLayers()  bone == null → offset = Vector3.zero
    ///
    ///   → Vagina / Penis 画到躯干中心、被身体盖住（看不见）
    ///   → Balls 同样错位（用户看到的「睾丸跑到胸口」）
    ///   → Breasts 的 InitialPosition 本来就是 (0,0,0)，所以看着完全正常
    ///
    /// ## 为什么不用 Harmony
    ///
    /// RimWorld 1.7（Waylith）把 HarmonyLib **内嵌**进 Assembly-CSharp.dll 且为 internal，
    /// 第三方模组无法直接 `using HarmonyLib` 编译。所以改用：
    ///
    ///   GameComponent 定期扫描 → 按 BodyAddons 的固定索引恢复字段 → 补回 bone
    ///
    /// 渲染发生在每帧，而这里是每 60 tick 校正一次，足够让后续渲染用上正确值。
    ///
    /// ## 安全性
    ///
    /// · 只处理 `pawn.def.defName == "Human"`，外星人一律不碰
    /// · 全部反射 + try/catch，异常只记日志，绝不抛出
    /// · 只在字段确实被污染时才写（逐字段比较）
    /// </summary>
    public class SAFixGameComponent : GameComponent
    {
        private int tickCounter;
        private static bool loggedOnce;
        private static int tickErrorCount;
        private static int boneErrorCount;
        private static int pawnErrorCount;

        public SAFixGameComponent(Game game) : base() { }
        // ⚠ 必须接受 Game 参数：Verse.Game.FillComponents() 用
        //   Activator.CreateInstance(type, this) 创建组件。
        //   第 9 轮误改成无参 → 实机报 MissingMethodException，组件根本没被创建。
        //   注意 base() 是**无参**形式：1.7 的 Verse.GameComponent 基类没有 (Game) 构造。

        /// <summary>诊断用：确认 GameComponentTick 到底有没有被调用。</summary>
        private static bool tickEntered;

        /// <summary>定时校正入口：每 60 tick 执行一次；总开关关闭时立即退出，零日志零扫描。</summary>
        public override void GameComponentTick()
        {
            if (!GNH.LocalFixes.LocalFixesMod.IsFixEnabled("saBodyPartFieldRestore")) return;
                try
            {
                // ⚠ 无条件日志（只打一次）：区分「tick 没被调用」与「tick 跑了但没修正」
                //   2026-12-14 01:00：上一版因为一条日志都没有，无法判断卡在哪一环。
                if (!tickEntered)
                {
                    tickEntered = true;
                    Log.Message("[SAFix] GameComponentTick 已被调用（第 " + tickCounter + " 次进入）");
                }

                if (++tickCounter % 60 != 0) return;
                int fixedParts = FixAllMaps();

                if (!loggedOnce && fixedParts > 0)
                {
                    loggedOnce = true;
                    Log.Message("[SAFix] 首轮校正完成，共修正 " + fixedParts + " 个身体部位字段");
                }
            }
            catch (Exception e)
            {
                if (tickErrorCount < 3)
                {
                    tickErrorCount++;
                    Log.Warning("[SAFix] Tick 异常：" + e.Message);
                }
            }
        }

        // ── 原值表：来自 _HumanBody.xml 的 bodies[0..4]（五个体型完全一致）──
        // 顺序：Breasts, Nipples, Breasts2, Nipples2, Vagina, Anus, Belly, Penis, Balls, PubicHair
        private struct Spec
        {
            public string part;
            public string bone;
            public string hediff;
            public string partOf;
            public string path;      // null = 原本无 customPath
            public bool isBreast;
        }

        // ── Skeleton 骨骼名标准表（来自 _HumanSkeletonDef.xml 的 <Bones> 顺序，5 个体型一致）──
        //    2026-12-14：AI 翻译会把 Bone.name 也翻掉，导致 Skeleton.FindBone 全部失效。
        private static readonly string[] HUMAN_BONE_ORDER = {
            "Vagina", "Breasts", "Breasts2", "Anus", "Penis", "Balls", "Belly", "PubicHair"
        };
        // south.InitialPosition 的 z 分量，**5 个体型各一组**（顺序：Vagina,Breasts,Breasts2,Anus,Penis,Balls,Belly,PubicHair）
        // 2026-12-14 修正：原先只有 Female 一组，导致 Hulk 等体型被判「坐标不匹配」而跳过（实测跳过 7 次）。
        private static readonly float[][] HUMAN_BONE_SOUTH_Z_ALL = new float[][] {
            new float[] { -0.340f, 0f, -0.075f, -0.290f, -0.320f, -0.320f, 0f, -0.301f }, // Female
            new float[] { -0.312f, 0f, -0.075f, -0.260f, -0.300f, -0.300f, 0f, -0.281f }, // Thin
            new float[] { -0.320f, 0f, -0.075f, -0.268f, -0.301f, -0.301f, 0f, -0.275f }, // Male
            new float[] { -0.438f, 0f, -0.116f, -0.383f, -0.428f, -0.428f, 0f, -0.395f }, // Hulk
            new float[] { -0.354f, 0f, -0.075f, -0.297f, -0.344f, -0.344f, 0f, -0.307f }, // Fat
        };
        private static int boneRenameCount;

        /// <summary>
        /// 把 Skeleton 里被翻译改写的骨骼名恢复成英文。
        /// 按 XML 固定顺序索引对应；用 south 坐标的 z 分量交叉校验。
        /// </summary>
        private static void FixSkeletonNames(object comp, Pawn pawn)
        {
            try
            {
                object skel = GetProperty(comp, "Skeleton");
                if (skel == null) return;
                IList list = GetField(skel, "Bones") as IList;
                if (list == null || list.Count == 0) return;

                for (int i = 0; i < list.Count && i < activeBoneOrder.Length; i++)
                {
                    object bone = list[i];
                    if (bone == null) continue;
                    string cur = GetField(bone, "name") as string;
                    string want = activeBoneOrder[i];
                    if (cur == want) continue;

                    // 默认 false：仅当确切读出 south.InitialPosition.z 且命中 5 体型之一才放行改写，
                    // 防止 GetField 吞异常返回 null 时悄悄绕过坐标交叉校验。
                    bool zOk = false;
                    try
                    {
                        object south = GetField(bone, "south");
                        object ip = south == null ? null : GetField(south, "InitialPosition");
                        object zf = ip == null ? null : GetField(ip, "z");
                        if (zf is float)
                        {
                            float z = (float)zf;
                            for (int bi = 0; bi < activeBoneSouthZ.Length; bi++)
                            {
                                if (Math.Abs(z - activeBoneSouthZ[bi][i]) < 0.02f) { zOk = true; break; }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        zOk = false;
                    }

                    if (!zOk)
                    {
                        if (boneRenameCount < 20)
                        {
                            boneRenameCount++;
                            Log.Warning("[SAFix] 骨骼[" + i + "] 名字=" + cur + " 但坐标不匹配或缺失，跳过（防改错）");
                        }
                        continue;
                    }

                    if (SetField(bone, "name", want) && boneRenameCount < 20)
                    {
                        boneRenameCount++;
                        Log.Message("[SAFix] 骨骼[" + i + "] 名字 " + cur + " -> " + want + " 已修正");
                    }
                }
            }
            catch (Exception e)
            {
                if (boneErrorCount < 3)
                {
                    boneErrorCount++;
                    Log.Warning("[SAFix] FixSkeletonNames 异常：" + e.Message);
                }
            }
        }

        private static readonly Spec[] HUMAN_SPECS = new Spec[]
        {
            new Spec { part="Breasts",   bone="Breasts",   hediff="Breasts",    partOf="Breasts",   path=null,          isBreast=true  },
            new Spec { part="Nipples",   bone="Breasts",   hediff="Breasts",    partOf="Breasts",   path=null,          isBreast=true  },
            new Spec { part="Breasts2",  bone="Breasts2",  hediff="Breasts",    partOf="Breasts",   path="Breasts",     isBreast=true  },
            new Spec { part="Nipples2",  bone="Breasts2",  hediff="Breasts",    partOf="Breasts",   path="Nipples",     isBreast=true  },
            new Spec { part="Vagina",    bone="Vagina",    hediff="Vagina",     partOf="Vagina",    path=null,          isBreast=false },
            new Spec { part="Anus",      bone="Anus",      hediff="Anus",       partOf="Anus",      path=null,          isBreast=false },
            new Spec { part="Belly",     bone="Belly",     hediff="BellyBulge", partOf="Belly",     path=null,          isBreast=false },
            new Spec { part="Penis",     bone="Penis",     hediff="Penis",      partOf="Penis",     path=null,          isBreast=false },
            new Spec { part="Balls",     bone="Balls",     hediff="Penis",      partOf="Balls",     path="Penis/Balls", isBreast=false },
            new Spec { part="PubicHair", bone="PubicHair", hediff="Default",    partOf="PubicHair", path=null,          isBreast=false },
        };


        // ── SnowRabbit 独立原始表（来自新包 1.7/Defs/SnowRabbitSkeletonDef.xml 与 SnowRabbitBody.xml）──
        // 雪兔只有 Female 一种带骨骼体型；7 根骨骼顺序与 Human 不同，绝不可套用上面的10项表。
        private static readonly string[] SNOWRABBIT_BONE_ORDER = {
            "Vagina", "Breasts", "Anus", "Penis", "Balls", "Belly", "PubicHair"
        };
        private static readonly float[][] SNOWRABBIT_BONE_SOUTH_Z = new float[][] {
            new float[] { 0f, 0f, 0f, -0.183f, -0.183f, 0f, 0f }
        };
        private static readonly Spec[] SNOWRABBIT_SPECS = new Spec[] {
            new Spec { part="Breasts",   bone="Breasts",   hediff="Breasts",     partOf="Breasts",   path=null,          isBreast=true  },
            new Spec { part="Vagina",    bone="Vagina",    hediff="Vagina",      partOf="Vagina",    path=null,          isBreast=false },
            new Spec { part="Anus",      bone="Anus",      hediff="Anus",        partOf="Anus",      path=null,          isBreast=false },
            new Spec { part="Belly",     bone="Belly",     hediff="BellyBulge",  partOf="Belly",     path=null,          isBreast=false },
            new Spec { part="Penis",     bone="Penis",     hediff="Penis",       partOf="Penis",     path=null,          isBreast=false },
            new Spec { part="Balls",     bone="Balls",     hediff="Penis",       partOf="Balls",     path="Penis/Balls", isBreast=false },
            new Spec { part="PubicHair", bone="PubicHair", hediff="Default",     partOf="PubicHair", path=null,          isBreast=false },
        };
        private static Spec[] activeSpecs = HUMAN_SPECS;
        private static string[] activeBoneOrder = HUMAN_BONE_ORDER;
        private static float[][] activeBoneSouthZ = HUMAN_BONE_SOUTH_Z_ALL;

        private static int diagPawns;
        private static int diagWithComp;
        private static int diagWithAddons;

        /// <summary>诊断用：只打一次，报告扫描链每一环的数字。</summary>
        private static bool diagDone;

        /// <summary>供 GameComponent 与 MapComponent 共用的校正入口。</summary>
        internal static int RunFixPass()
        {
            diagPawns = 0;
            diagWithComp = 0;
            diagWithAddons = 0;
            int fixedParts = FixAllMaps();

            if (!diagDone)
            {
                diagDone = true;
                Log.Message("[SAFix] 扫描链诊断 —— Human/SnowRabbit pawn " + diagPawns
                            + " ／ 有 ApparelRecorderComp " + diagWithComp
                            + " ／ BodyAddons 非空 " + diagWithAddons
                            + " ／ 本次修正 " + fixedParts + " 处");

                // 逐部位详情：只挑第一个有 addons 的 pawn 打一次
                try { DumpFirstPawnDetail(); }
                catch (Exception e) { Log.Warning("[SAFix] 详情转储失败：" + e.Message); }
            }
            return fixedParts;
        }

        /// <summary>打印第一个 Human pawn 的逐部位：当前值 vs 期望值。</summary>
        private static void DumpFirstPawnDetail()
        {
            foreach (Map m in Find.Maps)
            {
                if (m == null) continue;
                IReadOnlyList<Pawn> ps = m.mapPawns.AllPawnsSpawned;
                if (ps == null) continue;
                for (int i = 0; i < ps.Count; i++)
                {
                    Pawn p = ps[i];
                    if (p == null || p.def == null || p.def.defName != "Human") continue;
                    object comp = null;
                    if (p.AllComps != null)
                    {
                        for (int k = 0; k < p.AllComps.Count; k++)
                        {
                            ThingComp c = p.AllComps[k];
                            if (c != null && c.GetType().Name == "ApparelRecorderComp") { comp = c; break; }
                        }
                    }
                    if (comp == null) continue;
                    IList addons = GetProperty(comp, "BodyAddons") as IList;
                    if (addons == null || addons.Count == 0) continue;

                    Log.Message("[SAFix] 详情 pawn=" + p.LabelShort + " ／ BodyAddons=" + addons.Count);
                    int lim = Math.Min(addons.Count, HUMAN_SPECS.Length);
                    for (int idx = 0; idx < lim; idx++)
                    {
                        object part = addons[idx];
                        if (part == null) continue;
                        string curName = (GetField(part, "bodyPartName") as string) ?? "(null)";
                        object curOf = GetField(part, "bodyPartOf");
                        string curOfS = curOf == null ? "(null)" : curOf.ToString();
                        object bone = GetField(part, "bone");
                        Spec s = HUMAN_SPECS[idx];
                        bool nameOk = curName == s.part;
                        bool ofOk = curOfS == s.partOf;
                        bool boneOk = bone != null;
                        string curHediff = (GetField(part, "defaultHediffName") as string) ?? "(null)";
                        string curPath = (GetField(part, "customPath") as string) ?? "(null)";
                        object curBreast = GetField(part, "isBreast");
                        string curBreastS = curBreast == null ? "(null)" : curBreast.ToString();
                        Log.Message("[SAFix]   [" + idx + "] name=" + curName
                                    + (nameOk ? " OK" : " 期望=" + s.part)
                                    + " ／ partOf=" + curOfS + (ofOk ? " OK" : " 期望=" + s.partOf)
                                    + " ／ bone=" + (boneOk ? "已绑" : "NULL")
                                    + " ／ hediff=" + curHediff
                                    + " ／ path=" + curPath
                                    + " ／ isBreast=" + curBreastS);
                    }
                    return;   // 只打第一个
                }
            }
            Log.Message("[SAFix] 详情：没有找到任何一个「有 BodyAddons 的 Human pawn」");
        }

        /// <summary>遍历当前所有地图的殖民者执行一轮修复，返回修改数量；异常由上层收口。</summary>
        private static int FixAllMaps()
        {
            int n = 0;
            List<Map> maps = Find.Maps;
            if (maps == null) return 0;
            foreach (Map m in maps)
            {
                if (m == null) continue;
                IReadOnlyList<Pawn> pawns = m.mapPawns.AllPawnsSpawned;
                if (pawns == null) continue;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (p == null || p.def == null) continue;
                    string race = p.def.defName;
                    if (race == "Human") { activeSpecs = HUMAN_SPECS; activeBoneOrder = HUMAN_BONE_ORDER; activeBoneSouthZ = HUMAN_BONE_SOUTH_Z_ALL; }
                    else if (race == "SnowRabbit") { activeSpecs = SNOWRABBIT_SPECS; activeBoneOrder = SNOWRABBIT_BONE_ORDER; activeBoneSouthZ = SNOWRABBIT_BONE_SOUTH_Z; }
                    else continue;
                    try { n += FixPawn(p); }
                    catch (Exception ex)
                    {
                        if (pawnErrorCount < 3)
                        {
                            pawnErrorCount++;
                            Log.Warning("[SAFix] FixPawn 异常（已跳过单个角色）：" + ex.Message);
                        }
                    }
                }
            }
            return n;
        }

        /// <summary>只处理智人：定位 SA 组件并逐部位校正，返回本角色实际恢复的字段数。</summary>
        private static int FixPawn(Pawn pawn)
        {
            // 找到 SA 的 ApparelRecorderComp（不在 ThingComp 列表里就跳过）
            object comp = null;
            if (pawn.AllComps != null)
            {
                for (int i = 0; i < pawn.AllComps.Count; i++)
                {
                    ThingComp c = pawn.AllComps[i];
                    // ⚠ 2026-12-13 修正：原来用 FullName == "SizedApparel.ApparelRecorderComp" 精确匹配，
                    //   但 SA 的 dll 里查不到这个完整串 → 命名空间不是我猜的那个 →
                    //   每个 pawn 都被跳过，补丁静默无效。改用 Name 宽松匹配。
                    if (c != null && c.GetType().Name == "ApparelRecorderComp")
                    {
                        comp = c;
                        break;
                    }
                }
            }
            diagPawns++;
            if (comp == null) return 0;
            diagWithComp++;

            // 关键：先把 Skeleton 里被翻译的骨骼名恢复成英文，
            //   否则后面 SetBone(FindBone(...)) 永远拿到 null
            FixSkeletonNames(comp, pawn);

            IList addons = GetProperty(comp, "BodyAddons") as IList;
            if (addons == null || addons.Count == 0) return 0;
            diagWithAddons++;

            int fixedCount = 0;
            int limit = Math.Min(addons.Count, activeSpecs.Length);
            for (int idx = 0; idx < limit; idx++)
            {
                object part = addons[idx];
                if (part == null) continue;
                if (FixOnePart(part, comp, idx)) fixedCount++;
            }
            return fixedCount;
        }

        /// <summary>按固定部位索引比对并恢复字段、骨骼绑定；已正确时零写入。</summary>
        private static bool FixOnePart(object part, object comp, int idx)
        {
            Spec s = activeSpecs[idx];
            bool changed = false;

            if (SetStringIfDiff(part, "bodyPartName", s.part)) changed = true;
            if (SetStringIfDiff(part, "defaultHediffName", s.hediff)) changed = true;
            if (SetStringIfDiff(part, "customPath", s.path)) changed = true;
            if (SetBodyPartOf(part, s.partOf)) changed = true;
            if (SetBoolIfDiff(part, "isBreast", s.isBreast)) changed = true;

            // 补回 bone：LinkAddonsToBones 在 bone==null 时会 continue，必须这里补
            object bone = GetField(part, "bone");
            if (bone == null)
            {
                string why = "";
                object skel = GetProperty(comp, "Skeleton");
                if (skel == null) { why = "Skeleton=null"; }
                else
                {
                    MethodInfo findBone = FindMethod(skel.GetType(), "FindBone", 1);
                    if (findBone == null) { why = "FindBone 方法没找到"; }
                    else
                    {
                        object nb = null;
                        try { nb = findBone.Invoke(skel, new object[] { s.bone }); }
                        catch (Exception ex) { why = "FindBone 抛异常:" + ex.GetType().Name; }
                        if (why.Length == 0)
                        {
                            if (nb == null) { why = "FindBone(\"" + s.bone + "\") 返回 null"; }
                            else
                            {
                                MethodInfo setBone = FindMethod(part.GetType(), "SetBone", 1);
                                if (setBone == null) { why = "SetBone 方法没找到"; }
                                else
                                {
                                    try { setBone.Invoke(part, new object[] { nb }); }
                                    catch (Exception ex) { why = "SetBone 抛异常:" + ex.GetType().Name; }
                                    if (why.Length == 0)
                                    {
                                        object after = GetField(part, "bone");
                                        why = after == null ? "SetBone 调用后 bone 仍 null" : "已绑";
                                        if (after != null) changed = true;
                                    }
                                }
                            }
                        }
                    }
                }
                if (boneDiagCount < 3)
                {
                    boneDiagCount++;
                    Log.Message("[SAFix] BoneFix [" + idx + "]" + s.part + " → " + why);
                }
            }
            return changed;

        }

        private static int boneDiagCount;

        // ── 反射小工具 ────────────────────────────────────────────

        /// <summary>在 SA 组件类型上按名称与参数个数查找实例方法，供反射调用骨骼/部位更新。</summary>
        private static MethodInfo FindMethod(Type t, string name, int argCount)
        {
            try
            {
                while (t != null && t != typeof(object))
                {
                    MethodInfo[] ms = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < ms.Length; i++)
                    {
                        if (ms[i].Name == name && ms[i].GetParameters().Length == argCount)
                            return ms[i];
                    }
                    t = t.BaseType;
                }
            }
            catch (Exception) { /* 反射查方法失败返回 null，由调用方按目标缺失跳过 */ }
            return null;
        }

        /// <summary>安全读取实例字段；反射缓存命中后只做取值，不改变目标对象。</summary>
        private static object GetField(object inst, string name)
        {
            if (inst == null) return null;
            try
            {
                Type t = inst.GetType();
                while (t != null && t != typeof(object))
                {
                    FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (f != null) return f.GetValue(inst);
                    t = t.BaseType;
                }
            }
            catch (Exception) { /* 反射取值失败返回 null，仅作读取兜底 */ }
            return null;
        }

        /// <summary>仅在值不同时写回实例字段，返回是否实际发生修改。</summary>
        private static bool SetField(object inst, string name, object val)
        {
            if (inst == null) return false;
            try
            {
                Type t = inst.GetType();
                while (t != null && t != typeof(object))
                {
                    FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (f != null) { if (f.IsInitOnly) return false; f.SetValue(inst, val); return true; }
                    t = t.BaseType;
                }
            }
            catch (Exception) { /* 反射写字段失败返回 false，不阻断其它字段恢复 */ }
            return false;
        }

        /// <summary>安全读取实例属性，供 Skeleton/BodyAddons 等 SA 公开状态访问。</summary>
        private static object GetProperty(object inst, string name)
        {
            if (inst == null) return null;
            try
            {
                PropertyInfo p = inst.GetType().GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null) return p.GetValue(inst, null);
            }
            catch (Exception) { /* 反射读属性失败返回 null，不阻断调用链 */ }
            return null;
        }

        /// <summary>字符串字段差异写入辅助：仅被 AI 翻译污染时恢复原值。</summary>
        private static bool SetStringIfDiff(object inst, string name, string val)
        {
            object cur = GetField(inst, name);
            if ((cur as string) == val) return false;
            return SetField(inst, name, val);
        }

        /// <summary>布尔字段差异写入辅助：isBreast 等仅在不一致时恢复。</summary>
        private static bool SetBoolIfDiff(object inst, string name, bool val)
        {
            object cur = GetField(inst, name);
            if (cur is bool && (bool)cur == val) return false;
            return SetField(inst, name, val);
        }

        /// <summary>把被翻译破坏的 bodyPartOf 枚举按部位索引恢复为 _HumanBody.xml 原值。</summary>
        private static bool SetBodyPartOf(object inst, string name)
        {
            try
            {
                object cur = GetField(inst, "bodyPartOf");
                if (cur != null && cur.ToString() == name) return false;

                Type enumType = cur == null ? null : cur.GetType();
                if (enumType == null || !enumType.IsEnum)
                {
                    foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try
                        {
                            Type t = asm.GetType("SizedApparel.SizedApparelBodyPartOf", false);
                            if (t != null) { enumType = t; break; }
                        }
                        catch (Exception) { /* 跳过不可反射的第三方程序集 */ }
                    }
                }
                if (enumType == null || !enumType.IsEnum) return false;

                object v;
                try { v = Enum.Parse(enumType, name, true); }
                catch (Exception)
                {
                    // 枚举名解析失败时绝不回退写入 0（None），避免主动制造部位丢失。
                    return false;
                }
                return SetField(inst, "bodyPartOf", v);
            }
            catch (Exception) { return false; }
        }
    }


    /// <summary>
    /// 双保险：地图级组件。
    ///
    /// 为什么加它：GameComponent 那条路实机证明「创建成功但 tick 没产出日志」，
    /// 而 `MapComponentUpdate` 在地图内每帧都被 `Map.MapUpdate()` 调用，
    /// 由 `Map.FillComponents()` 用 `Activator.CreateInstance(type, this)` 自动创建
    /// （同样需要 (Map) 构造）。
    ///
    /// 两个组件共享同一套校正逻辑（Static 方法），任一个跑起来就生效。
    /// 校正本身是「逐字段比对，只有不同才写」，所以重复调用没有副作用。
    /// </summary>
    public class SAFixMapComponent : MapComponent
    {
        private int tickCounter;
        private static bool logged;
        private static int errorCount;

        public SAFixMapComponent(Map map) : base(map) { }

        /// <summary>旧 MapComponent 入口（保留类全名以兼容旧存档）；开关关闭立即退出，每 60 帧跑一次校正。</summary>
        public override void MapComponentUpdate()
        {
            if (!GNH.LocalFixes.LocalFixesMod.IsFixEnabled("saBodyPartFieldRestore")) return;
            try
            {
                if (!logged)
                {
                    logged = true;
                    Log.Message("[SAFix] MapComponentUpdate 已被调用（地图组件生效）");
                }
                // 每 60 帧校正一次（60fps 下约 1 秒一次），开销可忽略
                if (++tickCounter % 60 != 0) return;
                SAFixGameComponent.RunFixPass();
            }
            catch (Exception e)
            {
                if (errorCount < 3)
                {
                    errorCount++;
                    Log.Warning("[SAFix] MapComponentUpdate 异常：" + e.Message);
                }
            }
        }
    }

    // ==========================================================================
    // 【2026-12-23 长期防护】原生 SkeletonDef 中文注入的启动期还原（全种族）
    // ==========================================================================
    //
    // 原版若干 SA 种族扩展（aya人工种族SA、NL体型兼容、希尔薇SA、战舰少女SA）
    // 自带 ChineseSimplified\DefInjected\SizedApparel.SkeletonDef\*.xml，把骨骼的
    // name 字段直接翻成「阴道」「乳房」「乳房2」「肛门」「阴茎」「睾丸」「腹部」「阴毛」。
    // 这些是原生 DefInjected 注入，不是 AutoTranslator 运行时的 MemoryDrop，故
    // AutoTranslatorSAFieldGuard 拦不到；SA 的 Skeleton.FindBone("Vagina") 会返回 null。
    // 本类在 StaticConstructorOnStartup（全部 Def 和语言已加载、地图尚未创建）时，只对
    // SizedApparel.SkeletonDef 里的中文骨骼名做确定性逆向还原。只改名字，不动坐标/部位/贴图。
    // 纯反射、无第三方编译引用；SA 缺席或开关关闭时安静跳过；未知中文名保持原样不猜。
    // ==========================================================================
    [StaticConstructorOnStartup]
    public static class SAFixNativeSkeletonGuard
    {
        private static readonly Dictionary<string, string> RestoreMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "阴道", "Vagina" }, { "乳房", "Breasts" }, { "乳房2", "Breasts2" }, { "肛门", "Anus" },
            { "阴茎", "Penis" }, { "睾丸", "Balls" }, { "腹部", "Belly" }, { "阴毛", "PubicHair" },
        };

        static SAFixNativeSkeletonGuard()
        {
            try
            {
                if (!GNH.LocalFixes.LocalFixesMod.IsFixEnabled("saBodyPartFieldRestore")) return;
                Type defType = GenTypes.GetTypeInAnyAssembly("SizedApparel.SkeletonDef");
                if (defType == null) return;
                Type dbType = typeof(DefDatabase<>).MakeGenericType(new Type[] { defType });
                PropertyInfo allProp = dbType.GetProperty("AllDefsListForReading", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (allProp == null)
                {
                    Log.Warning("[SAFixNative] 找不到 SkeletonDef 数据库，跳过原生骨骼名还原。");
                    return;
                }
                IList defs = allProp.GetValue(null, null) as IList;
                if (defs == null) return;
                int fixedCount = 0;
                for (int i = 0; i < defs.Count; i++)
                {
                    object def = defs[i];
                    if (def == null) continue;
                    IList skeletons = GetMember(def, "skeletons") as IList;
                    if (skeletons == null) continue;
                    for (int s = 0; s < skeletons.Count; s++)
                    {
                        object skel = skeletons[s];
                        if (skel == null) continue;
                        IList bones = GetMember(skel, "Bones") as IList;
                        if (bones == null) continue;
                        for (int b = 0; b < bones.Count; b++)
                        {
                            object bone = bones[b];
                            if (bone == null) continue;
                            string name = GetMember(bone, "name") as string;
                            string en;
                            if (string.IsNullOrEmpty(name) || !RestoreMap.TryGetValue(name, out en)) continue;
                            if (SetMember(bone, "name", en))
                            {
                                fixedCount++;
                            }
                        }
                    }
                }
                if (fixedCount > 0)
                    Log.Message("[GNH LocalFixes] SA 原生骨骼名还原：已修复 " + fixedCount.ToString() + " 个被 DefInjected 翻成中文的 SkeletonDef.name（全种族，仅名称）。");
                else
                    Log.Message("[GNH LocalFixes] SA 原生骨骼名还原：未发现需要还原的中文骨骼名。");
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] SA 原生骨骼名还原失败（已跳过，不影响其它补丁）：" + ex.Message);
            }
        }

        /// <summary>同时取字段或属性，兼容作者把 name/Bones/skeletons 从字段改成属性。</summary>
        private static object GetMember(object inst, string name)
        {
            if (inst == null) return null;
            Type t = inst.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f.GetValue(inst);
                PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanRead) return p.GetValue(inst, null);
                t = t.BaseType;
            }
            return null;
        }

        /// <summary>按名称写回字段或可写属性，兼容作者把 Bone.name 从字段改成属性。</summary>
        private static bool SetMember(object inst, string name, object value)
        {
            if (inst == null) return false;
            Type t = inst.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null)
                {
                    if (f.IsInitOnly) return false;
                    f.SetValue(inst, value);
                    return true;
                }
                PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanWrite && p.GetIndexParameters().Length == 0)
                {
                    p.SetValue(inst, value, null);
                    return true;
                }
                t = t.BaseType;
            }
            return false;
        }
    }
}
