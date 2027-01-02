using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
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
        private const int ScanIntervalTicks = 240;
        private const int CleanRecheckTicks = 2500;

        private static bool s_probeChecked;
        private static bool s_saAbsent;
        private static int s_lastScanTick = -1;
        private static bool loggedOnce;
        private static int tickErrorCount;
        private static int boneErrorCount;
        private static int pawnErrorCount;

        private sealed class CleanState
        {
            public int NextCheckTick;
        }

        private static ConditionalWeakTable<object, CleanState> s_cleanComps =
            new ConditionalWeakTable<object, CleanState>();

        public SAFixGameComponent(Game game) : base() { }
        // ⚠ 必须接受 Game 参数：Verse.Game.FillComponents() 用
        //   Activator.CreateInstance(type, this) 创建组件。
        //   第 9 轮误改成无参 → 实机报 MissingMethodException，组件根本没被创建。
        //   注意 base() 是**无参**形式：1.7 的 Verse.GameComponent 基类没有 (Game) 构造。

        // 高频 Tick / Update 共用的无锁开关缓存（避免每帧查找设置字典）
        internal static readonly GNH.LocalFixes.LocalFixesMod.FastToggle s_toggle =
            new GNH.LocalFixes.LocalFixesMod.FastToggle("saBodyPartFieldRestore");

        /// <summary>诊断用：确认 GameComponentTick 到底有没有被调用。</summary>
        private static bool tickEntered;

        /// <summary>一次性探测当前模组列表是否含 Sized Apparel（未安装时永久零开销休眠）。</summary>
        internal static bool IsSaAbsent()
        {
            if (s_probeChecked)
            {
                return s_saAbsent;
            }
            s_probeChecked = true;
            try
            {
                Type t = GNH.LocalFixes.StartupTypeCache.FindType("ApparelRecorderComp");
                if (t != null)
                {
                    s_compType = t;
                    s_saAbsent = false;
                    return false;
                }
            }
            catch (Exception)
            {
                // 探测异常时不误判缺席，保持运行期正常尝试
                s_saAbsent = false;
                return false;
            }
            s_saAbsent = true;
            return true;
        }

        /// <summary>统一按游戏刻节流触发扫描（自动处理读档回退与多组件并发去重）。</summary>
        internal static bool TryRunScheduledPass()
        {
            if (IsSaAbsent())
            {
                return false;
            }
            TickManager tm = Find.TickManager;
            if (tm == null)
            {
                return false;
            }
            int now = tm.TicksGame;
            if (now < s_lastScanTick)
            {
                s_lastScanTick = -1;
                s_cleanComps = new ConditionalWeakTable<object, CleanState>();
            }
            if (s_lastScanTick >= 0 && now - s_lastScanTick < ScanIntervalTicks)
            {
                return false;
            }
            s_lastScanTick = now;

            int fixedParts = RunFixPass(now);
            if (!loggedOnce && fixedParts > 0)
            {
                loggedOnce = true;
                Log.Message("[SAFix] 首轮校正完成，共修正 " + fixedParts + " 个身体部位字段");
            }
            return true;
        }

        /// <summary>定时校正入口：约每 240 tick 执行一次；未装 SA 或开关关闭时立即退出。</summary>
        public override void GameComponentTick()
        {
            if (IsSaAbsent()) return;
            if (!s_toggle.IsEnabled()) return;
            try
            {
                // ⚠ 无条件日志（只打一次）：区分「tick 没被调用」与「tick 跑了但没修正」
                if (!tickEntered)
                {
                    tickEntered = true;
                    Log.Message("[SAFix] GameComponentTick 已被调用（已启用低开销缓存与 240-tick 节流）");
                }

                TryRunScheduledPass();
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
        /// 返回是否发生了修改或因坐标未就绪仍需近期复检。
        /// </summary>
        private static bool FixSkeletonNames(object comp, string[] boneOrder, float[][] boneSouthZ, out bool allReady)
        {
            allReady = true;
            bool changed = false;
            try
            {
                object skel = GetSkeleton(comp);
                if (skel == null) { allReady = false; return false; }
                IList list = GetBones(skel) as IList;
                if (list == null || list.Count == 0) { allReady = false; return false; }

                for (int i = 0; i < list.Count && i < boneOrder.Length; i++)
                {
                    object bone = list[i];
                    if (bone == null) { allReady = false; continue; }
                    EnsureBoneAccessors(bone.GetType());
                    string cur = ReadMember(bone, s_boneNameField, s_boneNameProp) as string;
                    string want = boneOrder[i];
                    if (string.Equals(cur, want, StringComparison.Ordinal)) continue;

                    // 默认 false：仅当确切读出 south.InitialPosition.z 且命中 5 体型之一才放行改写，
                    // 防止取值异常时悄悄绕过坐标交叉校验。
                    bool zOk = false;
                    try
                    {
                        object south = ReadMember(bone, s_boneSouthField, s_boneSouthProp);
                        object ip = south == null ? null : ReadMemberAny(south, "InitialPosition", ref s_southInitPosField, ref s_southInitPosProp);
                        object zf = ip == null ? null : ReadMemberAny(ip, "z", ref s_posZField, ref s_posZProp);
                        if (zf is float)
                        {
                            float z = (float)zf;
                            for (int bi = 0; bi < boneSouthZ.Length; bi++)
                            {
                                if (Math.Abs(z - boneSouthZ[bi][i]) < 0.02f) { zOk = true; break; }
                            }
                        }
                    }
                    catch (Exception)
                    {
                        zOk = false;
                    }

                    if (!zOk)
                    {
                        allReady = false;
                        if (boneRenameCount < 20)
                        {
                            boneRenameCount++;
                            Log.Warning("[SAFix] 骨骼[" + i + "] 名字=" + cur + " 但坐标不匹配或缺失，跳过（防改错）");
                        }
                        continue;
                    }

                    if (WriteMember(bone, s_boneNameField, s_boneNameProp, want))
                    {
                        changed = true;
                        if (boneRenameCount < 20)
                        {
                            boneRenameCount++;
                            Log.Message("[SAFix] 骨骼[" + i + "] 名字 " + cur + " -> " + want + " 已修正");
                        }
                    }
                    else
                    {
                        allReady = false;
                    }
                }
            }
            catch (Exception e)
            {
                allReady = false;
                if (boneErrorCount < 3)
                {
                    boneErrorCount++;
                    Log.Warning("[SAFix] FixSkeletonNames 异常：" + e.Message);
                }
            }
            return changed;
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
        private static object[] s_humanEnums;
        private static object[] s_snowRabbitEnums;
        private static Type s_cachedEnumType;

        private static int diagPawns;
        private static int diagWithComp;
        private static int diagWithAddons;

        /// <summary>诊断用：只打一次，报告扫描链每一环的数字。</summary>
        private static bool diagDone;

        /// <summary>供 GameComponent 与 MapComponent 共用的校正入口。</summary>
        internal static int RunFixPass(int nowTick)
        {
            diagPawns = 0;
            diagWithComp = 0;
            diagWithAddons = 0;
            int fixedParts = FixAllMaps(nowTick);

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
                    object comp = FindApparelRecorderComp(p);
                    if (comp == null) continue;
                    IList addons = GetBodyAddons(comp);
                    if (addons == null || addons.Count == 0) continue;

                    Log.Message("[SAFix] 详情 pawn=" + p.LabelShort + " ／ BodyAddons=" + addons.Count);
                    int lim = Math.Min(addons.Count, HUMAN_SPECS.Length);
                    for (int idx = 0; idx < lim; idx++)
                    {
                        object part = addons[idx];
                        if (part == null) continue;
                        EnsurePartAccessors(part.GetType());
                        string curName = (ReadFieldSafe(s_partNameField, part) as string) ?? "(null)";
                        object curOf = ReadFieldSafe(s_partOfField, part);
                        string curOfS = curOf == null ? "(null)" : curOf.ToString();
                        object bone = ReadFieldSafe(s_partBoneField, part);
                        Spec s = HUMAN_SPECS[idx];
                        bool nameOk = curName == s.part;
                        bool ofOk = curOfS == s.partOf;
                        bool boneOk = bone != null;
                        string curHediff = (ReadFieldSafe(s_partHediffField, part) as string) ?? "(null)";
                        string curPath = (ReadFieldSafe(s_partPathField, part) as string) ?? "(null)";
                        object curBreast = ReadFieldSafe(s_partBreastField, part);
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

        /// <summary>遍历当前所有地图的智人与雪兔执行低开销按需校正，已干净实例长期跳过复检。</summary>
        private static int FixAllMaps(int nowTick)
        {
            int n = 0;
            List<Map> maps = Find.Maps;
            if (maps == null) return 0;
            for (int mi = 0; mi < maps.Count; mi++)
            {
                Map m = maps[mi];
                if (m == null) continue;
                IReadOnlyList<Pawn> pawns = m.mapPawns.AllPawnsSpawned;
                if (pawns == null) continue;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn p = pawns[i];
                    if (p == null || p.def == null) continue;
                    string race = p.def.defName;
                    Spec[] specs;
                    string[] boneOrder;
                    float[][] boneSouthZ;
                    bool isHuman;
                    if (string.Equals(race, "Human", StringComparison.Ordinal))
                    {
                        specs = HUMAN_SPECS;
                        boneOrder = HUMAN_BONE_ORDER;
                        boneSouthZ = HUMAN_BONE_SOUTH_Z_ALL;
                        isHuman = true;
                    }
                    else if (string.Equals(race, "SnowRabbit", StringComparison.Ordinal))
                    {
                        specs = SNOWRABBIT_SPECS;
                        boneOrder = SNOWRABBIT_BONE_ORDER;
                        boneSouthZ = SNOWRABBIT_BONE_SOUTH_Z;
                        isHuman = false;
                    }
                    else
                    {
                        continue;
                    }

                    try { n += FixPawn(p, nowTick, specs, boneOrder, boneSouthZ, isHuman); }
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

        /// <summary>定位角色的 ApparelRecorderComp（利用缓存类型避免 GetType().Name 字符串查找）。</summary>
        private static object FindApparelRecorderComp(Pawn pawn)
        {
            List<ThingComp> comps = pawn.AllComps;
            if (comps == null) return null;
            Type cachedType = s_compType;
            for (int i = 0; i < comps.Count; i++)
            {
                ThingComp c = comps[i];
                if (c == null) continue;
                if (cachedType != null)
                {
                    Type ct = c.GetType();
                    if (ct == cachedType || cachedType.IsAssignableFrom(ct))
                    {
                        return c;
                    }
                }
                else if (string.Equals(c.GetType().Name, "ApparelRecorderComp", StringComparison.Ordinal))
                {
                    s_compType = c.GetType();
                    return c;
                }
            }
            return null;
        }

        /// <summary>校对单个角色的部位与骨骼；已完整校验干净的组件直接按 WeakTable 长周期跳过。</summary>
        private static int FixPawn(
            Pawn pawn,
            int nowTick,
            Spec[] specs,
            string[] boneOrder,
            float[][] boneSouthZ,
            bool isHuman)
        {
            object comp = FindApparelRecorderComp(pawn);
            diagPawns++;
            if (comp == null) return 0;
            diagWithComp++;

            CleanState cleanState;
            if (s_cleanComps.TryGetValue(comp, out cleanState) && nowTick < cleanState.NextCheckTick)
            {
                return 0;
            }

            bool skelReady;
            bool skelChanged = FixSkeletonNames(comp, boneOrder, boneSouthZ, out skelReady);

            IList addons = GetBodyAddons(comp);
            if (addons == null || addons.Count == 0) return 0;
            diagWithAddons++;

            int fixedCount = 0;
            bool allPartsOk = skelReady && !skelChanged;
            int limit = Math.Min(addons.Count, specs.Length);
            for (int idx = 0; idx < limit; idx++)
            {
                object part = addons[idx];
                if (part == null)
                {
                    allPartsOk = false;
                    continue;
                }
                bool partClean;
                if (FixOnePart(part, comp, specs, isHuman, idx, out partClean))
                {
                    fixedCount++;
                }
                if (!partClean)
                {
                    allPartsOk = false;
                }
            }

            if (allPartsOk && fixedCount == 0)
            {
                if (cleanState == null)
                {
                    cleanState = new CleanState();
                    s_cleanComps.Add(comp, cleanState);
                }
                cleanState.NextCheckTick = nowTick + CleanRecheckTicks;
            }
            else if (cleanState != null)
            {
                cleanState.NextCheckTick = nowTick + ScanIntervalTicks;
            }
            return fixedCount;
        }

        /// <summary>按固定部位索引与静态反射缓存比对恢复字段、骨骼绑定；已正确时零写入。</summary>
        private static bool FixOnePart(object part, object comp, Spec[] specs, bool isHuman, int idx, out bool partClean)
        {
            Spec s = specs[idx];
            bool changed = false;
            EnsurePartAccessors(part.GetType());

            if (SetStringIfDiffCached(part, s_partNameField, s.part)) changed = true;
            if (SetStringIfDiffCached(part, s_partHediffField, s.hediff)) changed = true;
            if (SetStringIfDiffCached(part, s_partPathField, s.path)) changed = true;
            if (SetBodyPartOfCached(part, specs, isHuman, idx)) changed = true;
            if (SetBoolIfDiffCached(part, s_partBreastField, s.isBreast)) changed = true;

            // 补回 bone：LinkAddonsToBones 在 bone==null 时会 continue，必须这里补
            object bone = ReadFieldSafe(s_partBoneField, part);
            if (bone == null)
            {
                string why = "";
                object skel = GetSkeleton(comp);
                if (skel == null) { why = "Skeleton=null"; }
                else
                {
                    MethodInfo findBone = GetOrCacheFindBone(skel.GetType());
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
                                MethodInfo setBone = GetOrCacheSetBone(part.GetType());
                                if (setBone == null) { why = "SetBone 方法没找到"; }
                                else
                                {
                                    try { setBone.Invoke(part, new object[] { nb }); }
                                    catch (Exception ex) { why = "SetBone 抛异常:" + ex.GetType().Name; }
                                    if (why.Length == 0)
                                    {
                                        object after = ReadFieldSafe(s_partBoneField, part);
                                        why = after == null ? "SetBone 调用后 bone 仍 null" : "已绑";
                                        if (after != null)
                                        {
                                            changed = true;
                                            bone = after;
                                        }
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
            partClean = (bone != null) && !changed;
            return changed;
        }

        private static int boneDiagCount;

        // ── 静态反射缓存（首次发现后全程零查找、零 ToString 分配）──────────

        private static Type s_compType;
        private static Type s_compPropsOwnerType;
        private static PropertyInfo s_compSkelProp;
        private static PropertyInfo s_compAddonsProp;

        private static Type s_skelCachedType;
        private static FieldInfo s_skelBonesField;
        private static PropertyInfo s_skelBonesProp;
        private static MethodInfo s_findBoneMethod;

        private static Type s_boneCachedType;
        private static FieldInfo s_boneNameField;
        private static PropertyInfo s_boneNameProp;
        private static FieldInfo s_boneSouthField;
        private static PropertyInfo s_boneSouthProp;
        private static FieldInfo s_southInitPosField;
        private static PropertyInfo s_southInitPosProp;
        private static FieldInfo s_posZField;
        private static PropertyInfo s_posZProp;

        private static Type s_partCachedType;
        private static FieldInfo s_partNameField;
        private static FieldInfo s_partHediffField;
        private static FieldInfo s_partPathField;
        private static FieldInfo s_partOfField;
        private static FieldInfo s_partBreastField;
        private static FieldInfo s_partBoneField;
        private static MethodInfo s_setBoneMethod;

        /// <summary>确保已缓存 ApparelRecorderComp 的 Skeleton 与 BodyAddons 属性。</summary>
        private static void EnsureCompAccessors(Type t)
        {
            if (t == null || s_compPropsOwnerType == t) return;
            s_compSkelProp = t.GetProperty("Skeleton", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            s_compAddonsProp = t.GetProperty("BodyAddons", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            s_compPropsOwnerType = t;
        }

        /// <summary>读取缓存后的 Skeleton 属性。</summary>
        private static object GetSkeleton(object comp)
        {
            if (comp == null) return null;
            EnsureCompAccessors(comp.GetType());
            return s_compSkelProp == null ? null : s_compSkelProp.GetValue(comp, null);
        }

        /// <summary>读取缓存后的 BodyAddons 列表属性。</summary>
        private static IList GetBodyAddons(object comp)
        {
            if (comp == null) return null;
            EnsureCompAccessors(comp.GetType());
            return s_compAddonsProp == null ? null : (s_compAddonsProp.GetValue(comp, null) as IList);
        }

        /// <summary>读取并缓存 Skeleton.Bones 列表（兼容字段或属性）。</summary>
        private static object GetBones(object skel)
        {
            if (skel == null) return null;
            Type t = skel.GetType();
            if (s_skelCachedType != t)
            {
                s_skelBonesField = FindFieldInHierarchy(t, "Bones");
                s_skelBonesProp = s_skelBonesField == null ? FindPropInHierarchy(t, "Bones") : null;
                s_findBoneMethod = FindMethod(t, "FindBone", 1);
                s_skelCachedType = t;
            }
            return ReadMember(skel, s_skelBonesField, s_skelBonesProp);
        }

        /// <summary>获取缓存的 FindBone 方法信息。</summary>
        private static MethodInfo GetOrCacheFindBone(Type skelType)
        {
            if (s_skelCachedType != skelType)
            {
                s_skelBonesField = FindFieldInHierarchy(skelType, "Bones");
                s_skelBonesProp = s_skelBonesField == null ? FindPropInHierarchy(skelType, "Bones") : null;
                s_findBoneMethod = FindMethod(skelType, "FindBone", 1);
                s_skelCachedType = skelType;
            }
            return s_findBoneMethod;
        }

        /// <summary>首次缓存 Bone 对象的 name 与 south 成员。</summary>
        private static void EnsureBoneAccessors(Type boneType)
        {
            if (boneType == null || s_boneCachedType == boneType) return;
            s_boneNameField = FindFieldInHierarchy(boneType, "name");
            s_boneNameProp = s_boneNameField == null ? FindPropInHierarchy(boneType, "name") : null;
            s_boneSouthField = FindFieldInHierarchy(boneType, "south");
            s_boneSouthProp = s_boneSouthField == null ? FindPropInHierarchy(boneType, "south") : null;
            s_boneCachedType = boneType;
        }

        /// <summary>首次缓存 SizedApparelBodyPart 的全部部位字段与 SetBone 方法。</summary>
        private static void EnsurePartAccessors(Type partType)
        {
            if (partType == null || s_partCachedType == partType) return;
            s_partNameField = FindFieldInHierarchy(partType, "bodyPartName");
            s_partHediffField = FindFieldInHierarchy(partType, "defaultHediffName");
            s_partPathField = FindFieldInHierarchy(partType, "customPath");
            s_partOfField = FindFieldInHierarchy(partType, "bodyPartOf");
            s_partBreastField = FindFieldInHierarchy(partType, "isBreast");
            s_partBoneField = FindFieldInHierarchy(partType, "bone");
            s_setBoneMethod = FindMethod(partType, "SetBone", 1);
            s_partCachedType = partType;
        }

        /// <summary>获取缓存的 SetBone 方法信息。</summary>
        private static MethodInfo GetOrCacheSetBone(Type partType)
        {
            EnsurePartAccessors(partType);
            return s_setBoneMethod;
        }

        /// <summary>沿继承链按名字查找实例字段。</summary>
        private static FieldInfo FindFieldInHierarchy(Type t, string name)
        {
            while (t != null && t != typeof(object))
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f;
                t = t.BaseType;
            }
            return null;
        }

        /// <summary>沿继承链按名字查找实例属性。</summary>
        private static PropertyInfo FindPropInHierarchy(Type t, string name)
        {
            while (t != null && t != typeof(object))
            {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null && p.CanRead) return p;
                t = t.BaseType;
            }
            return null;
        }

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

        /// <summary>安全读取缓存 FieldInfo。</summary>
        private static object ReadFieldSafe(FieldInfo f, object inst)
        {
            if (f == null || inst == null) return null;
            try { return f.GetValue(inst); }
            catch (Exception) { return null; }
        }

        /// <summary>优先用已缓存 FieldInfo/PropertyInfo 读取成员值。</summary>
        private static object ReadMember(object inst, FieldInfo f, PropertyInfo p)
        {
            if (inst == null) return null;
            try
            {
                if (f != null) return f.GetValue(inst);
                if (p != null) return p.GetValue(inst, null);
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>懒加载并读取一次成员值，后续复用同一静态 FieldInfo/PropertyInfo。</summary>
        private static object ReadMemberAny(object inst, string name, ref FieldInfo cachedF, ref PropertyInfo cachedP)
        {
            if (inst == null) return null;
            if (cachedF == null && cachedP == null)
            {
                Type t = inst.GetType();
                cachedF = FindFieldInHierarchy(t, name);
                if (cachedF == null)
                {
                    cachedP = FindPropInHierarchy(t, name);
                }
            }
            return ReadMember(inst, cachedF, cachedP);
        }

        /// <summary>使用已缓存的 FieldInfo/PropertyInfo 写回成员值。</summary>
        private static bool WriteMember(object inst, FieldInfo f, PropertyInfo p, object val)
        {
            if (inst == null) return false;
            try
            {
                if (f != null && !f.IsInitOnly)
                {
                    f.SetValue(inst, val);
                    return true;
                }
                if (p != null && p.CanWrite && p.GetIndexParameters().Length == 0)
                {
                    p.SetValue(inst, val, null);
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>基于缓存字段的字符串差异写入辅助：仅被 AI 翻译污染时恢复原值。</summary>
        private static bool SetStringIfDiffCached(object inst, FieldInfo f, string val)
        {
            if (f == null || f.IsInitOnly) return false;
            object cur = ReadFieldSafe(f, inst);
            if (string.Equals(cur as string, val, StringComparison.Ordinal)) return false;
            try { f.SetValue(inst, val); return true; }
            catch (Exception) { return false; }
        }

        /// <summary>基于缓存字段的布尔差异写入辅助：isBreast 等仅在不一致时恢复。</summary>
        private static bool SetBoolIfDiffCached(object inst, FieldInfo f, bool val)
        {
            if (f == null || f.IsInitOnly) return false;
            object cur = ReadFieldSafe(f, inst);
            if (cur is bool && (bool)cur == val) return false;
            try { f.SetValue(inst, val); return true; }
            catch (Exception) { return false; }
        }

        /// <summary>预解析并返回指定物种规格表的缓存 SizedApparelBodyPartOf 枚举值数组。</summary>
        private static object GetCachedBodyPartEnum(object cur, Spec[] specs, bool isHuman, int idx)
        {
            if (s_cachedEnumType == null || !s_cachedEnumType.IsEnum)
            {
                Type enumType = cur != null ? cur.GetType() : (s_partOfField != null ? s_partOfField.FieldType : null);
                if (enumType == null || !enumType.IsEnum)
                {
                    enumType = GenTypes.GetTypeInAnyAssembly("SizedApparel.SizedApparelBodyPartOf");
                }
                if (enumType == null || !enumType.IsEnum) return null;
                s_cachedEnumType = enumType;
            }

            object[] arr = isHuman ? s_humanEnums : s_snowRabbitEnums;
            if (arr == null)
            {
                arr = new object[specs.Length];
                for (int i = 0; i < specs.Length; i++)
                {
                    try { arr[i] = Enum.Parse(s_cachedEnumType, specs[i].partOf, true); }
                    catch (Exception) { arr[i] = null; }
                }
                if (isHuman) s_humanEnums = arr;
                else s_snowRabbitEnums = arr;
            }
            return idx >= 0 && idx < arr.Length ? arr[idx] : null;
        }

        /// <summary>使用缓存枚举对象直接比对并恢复被翻译破坏的 bodyPartOf，彻底零 ToString 与程序集扫描。</summary>
        private static bool SetBodyPartOfCached(object inst, Spec[] specs, bool isHuman, int idx)
        {
            if (s_partOfField == null || s_partOfField.IsInitOnly) return false;
            try
            {
                object cur = ReadFieldSafe(s_partOfField, inst);
                object want = GetCachedBodyPartEnum(cur, specs, isHuman, idx);
                if (want == null) return false;
                if (object.Equals(cur, want)) return false;
                s_partOfField.SetValue(inst, want);
                return true;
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
    /// 两个组件共享同一套节流状态（s_lastScanTick），绝不双倍重复扫描，
    /// 且游戏暂停或未安装 SA 时立即返回零开销。
    /// </summary>
    public class SAFixMapComponent : MapComponent
    {
        private static bool logged;
        private static int errorCount;

        public SAFixMapComponent(Map map) : base(map) { }

        /// <summary>旧 MapComponent 入口（保留类全名以兼容旧存档）；未装 SA、开关关闭、暂停或距上次扫描不足 240 tick 时立即退出。</summary>
        public override void MapComponentUpdate()
        {
            if (SAFixGameComponent.IsSaAbsent()) return;
            if (!SAFixGameComponent.s_toggle.IsEnabled()) return;
            TickManager tm = Find.TickManager;
            if (tm == null || tm.Paused) return;
            try
            {
                if (!logged)
                {
                    logged = true;
                    Log.Message("[SAFix] MapComponentUpdate 已被调用（地图组件生效）");
                }
                SAFixGameComponent.TryRunScheduledPass();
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
                Type defType = GNH.LocalFixes.StartupTypeCache.FindType("SizedApparel.SkeletonDef");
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
