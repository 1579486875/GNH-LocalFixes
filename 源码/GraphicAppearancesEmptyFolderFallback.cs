// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【症状】所有墙（木墙 / 竹墙 / 石墙 / 任何模组材料做的墙）都显示成
    //        「红紫斜条纹」的方块，换什么材料都一样。
    // ==========================================================================
    //
    // 【根因】墙用的是 `Graphic_Appearances`，不是 `Graphic_Collection`
    //
    //   原版 `Wall` 的定义（`Data/Core/Defs/ThingDefs_Buildings/Buildings_Structure.xml`）：
    //
    //       <graphicData>
    //         <texPath>Things/Building/Linked/Wall</texPath>
    //         <graphicClass>Graphic_Appearances</graphicClass>
    //         <linkType>CornerFiller</linkType>
    //       </graphicData>
    //
    //   而 `Things/Building/Linked/Wall` 目录里放的是**图集**（Atlas）：
    //
    //       Wall_Atlas_Bricks / Wall_Atlas_Planks / Wall_Atlas_Smooth / Wall_Blueprint_Atlas
    //       WallBricks_MenuIcon / WallPlanks_MenuIcon / WallSmooth_MenuIcon / RockSmooth_MenuIcon
    //
    //   `Graphic_Appearances` 直接继承 `Verse.Graphic`（**不是 `Graphic_Collection`** ——
    //   已用 `find_derived_types` 核过，14 个 `Graphic_Collection` 子类里没有它）。
    //
    //   `Init` 的实现（反编译原文）：
    //
    //       List<StuffAppearanceDef> all = DefDatabase<StuffAppearanceDef>.AllDefsListForReading;
    //       subGraphics = new Graphic[all.Count];               // ← 长度 = appearance 数量
    //       for (int i = 0; i < subGraphics.Length; i++)
    //       {
    //           StuffAppearanceDef app = all[i];
    //           string text = req.path;
    //           if (!app.pathPrefix.NullOrEmpty())
    //               text = app.pathPrefix + "/" + text.Split('/').Last();
    //           Texture2D tex = (from x in ContentFinder<Texture2D>.GetAllInFolder(text)
    //                            where x.name.EndsWith(app.defName)      // ← 按 appearance 名匹配
    //                            select x).FirstOrDefault();
    //           if (tex != null)
    //               subGraphics[i] = GraphicDatabase.Get<Graphic_Single>(text + "/" + tex.name, ...);
    //       }
    //       for (int i = 0; i < subGraphics.Length; i++)
    //           if (subGraphics[i] == null)
    //               subGraphics[i] = subGraphics[StuffAppearanceDefOf.Smooth.index];
    //               //              ↑ Smooth 自己也是 null 时 → 兜底成 null → 全 null
    //
    //       public override Material MatSingle => subGraphics[StuffAppearanceDefOf.Smooth.index].MatSingle;
    //       //                                  ↑ 全 null 时这里 NRE
    //
    //   **四个环节**：
    //     ① `GetAllInFolder("Things/Building/Linked/Wall")` 返回空
    //        —— 与 `Graphic_Collection` 遇到的是同一个底层问题
    //        （`Resources.LoadAll` 对原版资源全线失效，第十轮探针 C 段实测）
    //     ② `tex == null` → `subGraphics[i]` 全为 null
    //     ③ 兜底循环把 null 填成 `subGraphics[Smooth.index]`，**而它自己也是 null** → 全 null
    //     ④ `MatSingle` NRE → 被【72】拦下 → 返回一个兜底材质（就是那「红紫斜条纹」）
    //
    //   **日志印证**（`Player.log` 2026-12-03 00:57:29）：
    //
    //       [GNH LocalFixes] 【72】拦下一次 Graphic_Appearances 空引用。
    //           根因：Graphic_Appearances 的 subGraphics 为 null
    //           at Verse.Graphic_Appearances.get_MatSingle()
    //
    //   为什么「换别的材质也一样」：`Init` 只跑一次，`subGraphics` 是「按
    //   `StuffAppearanceDef.index` 索引的数组」，所有材质共用同一个实例、只按下标选图。
    //   全 null 时不管什么材质都返回 null。
    //
    // 【修法】给 `Graphic_Appearances.Init` 加 Postfix，用「单张直取」重建
    //
    //   与 `GraphicCollectionEmptyFolderFallback` 同一套手法，但**三处必须不同**：
    //
    //     | 项 | `Graphic_Collection` 版 | 本项（`Graphic_Appearances` 版） |
    //     |---|---|---|
    //     | 失败判据 | `Length == 1 && [0] == BadGraphic` | **所有元素都是 null** |
    //     | 数组长度 | 重建几张就是几张 | **必须 = `StuffAppearanceDef` 数量**（索引不能错） |
    //     | 选图方式 | 目录里每张图一个 Graphic | **每个 appearance 按 `defName` 匹配一张** |
    //
    //   第 2 条是硬约束：`SubGraphicFor(app)` 直接用 `app.index` 索引，长度短了就会越界。
    //   所以重建后**长度保持不变**，没匹配到的位置填 `Smooth`（照原版行为），
    //   连 `Smooth` 也没有时**留 null** —— 让【72】继续拦，总比数组越界崩游戏好。
    //
    // ⚠ 为什么不用「直接给 `subGraphics` 全填 `BaseContent.BadGraphic`」
    //   —— 那等于把「红紫斜条纹」换成「洋红 X」，问题没解决，只是换了个难看法。
    //
    // 【自动让路】
    //
    //   · **作者（Ludeon）修好了 `GetAllInFolder`** —— `Init` 能正常取到图 →
    //     `subGraphics` 里至少有一个非 null → 本项**直接跳过**（`allNull == false`），
    //     一个字节都不改。
    //   · **模组自带 `Wall_Atlas_*` 并正确配置** —— 同上，原版成功就不介入。
    //   · **开关 `graphicAppearancesFallback` 关掉** → `TryInstall` 跳过
    //     （日志一条 `Skipped, turned off in mod settings: ...`）。
    //   · **`Graphic_Appearances` 类型或 `Init` 方法不存在**（上游改名）→
    //     `[HarmonyPrepare]` 的 `Prepare()` 返回 false → **Harmony 根本不挂 Postfix**。
    //   · **`Waylith.Utils.ResourceFiles.EnumerateFiles` 找不到**（引擎换实现）→
    //     反射解析失败 → 本项**静默让路**（日志一条 `找不到 ResourceFiles.EnumerateFiles`）。
    //
    //   ⚠ 本项**只动「全 null」这一种失败形态** —— 原版部分成功（比如只有 Bricks 缺图）
    //     时我们**不介入**，因为那属于「上游数据问题」，不属于「引擎取图失效」。
    //
    // 【性能】
    //
    //   · **只在 `Init` 里跑一次**（`Graphic_Appearances` 的实例数量极少 ——
    //     墙 / 门 / 一些用 appearance 的建筑，全库通常个位数）。
    //   · 正常情况（`subGraphics` 有非 null）**只做一次 for 循环判空就返回**，
    //     没有反射调用、没有字符串拼接、没有分配。
    //   · 只有真正失败时才走「枚举 + 逐个 Get」，那时一次性开销可以接受。
    // ==========================================================================
    [HarmonyPatch(typeof(Graphic_Appearances), nameof(Graphic_Appearances.Init))]
    public static class Patch_GraphicAppearances_EmptyFolderFallback
    {
        private const string LogTag = "[GNH LocalFixes] 【墙与门】";
        private const int MaxSamplesLogged = 5;
        private const int MaxProbeLogged = 8;      // 诊断：前 N 个实例无条件记录形态

        private static bool installed;
        private static bool typeResolved;
        private static Type resourceFilesType;
        private static MethodInfo enumerateFilesMethod;
        private static FieldInfo subGraphicsField;

        private static int attempted;
        private static int probed;
        private static int fixedCount;

        /// <summary>
        /// 显式安装入口 —— 由 <c>LocalFixesMod.TryInstall</c> 调用一次，
        /// 用来初始化静态字段（反射拿到的 `subGraphics` FieldInfo 与 `ResourceFiles` MethodInfo）。
        ///
        /// ⚠ 这一步绝对不能漏 —— 1.4.78 那次（2,927 条 NullReferenceException）就是漏了它：
        ///    带 `[HarmonyPatch]` 的类会被 Harmony 自动扫描装上，但**静态字段没有任何人初始化**，
        ///    于是每次触发都在 `ldsfld` 上抛空引用。
        /// </summary>
        public static void Install()
        {
            Prepare();
        }

        /// <summary>Harmony 准备阶段：解析必需的类型/字段/方法，任何一个拿不到就整体让路。</summary>
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (installed)
            {
                return true;
            }

            try
            {
                subGraphicsField = typeof(Graphic_Appearances).GetField(
                    "subGraphics", BindingFlags.Instance | BindingFlags.NonPublic);
                if (subGraphicsField == null)
                {
                    Log.Warning(LogTag + "找不到 Graphic_Appearances.subGraphics 字段 —— 本项让路。");
                    return false;
                }

                ResolveResourceFiles();

                installed = true;
                Log.Message(LogTag + "已安装「Graphic_Appearances 空图集兜底」"
                    + "（墙 / 门 / appearance 类建筑的贴图）。它拦的是「所有材质都变成条纹」这种情形；"
                    + "原版成功时它什么也不做。");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "安装时抛异常，本项让路：" + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 兜底主体：原版 `Init` 跑完之后，只要 `subGraphics` **存在 null 槽位**（哪怕只有一个），
        /// 就按每个 `StuffAppearanceDef.defName` 用「单张直取」重建一遍。
        ///
        /// <para>
        /// ⚠ 判据与【图集兜底】不同：`Graphic_Collection` 失败时 `subGraphics` 是 `[BadGraphic]`（长度 1），
        /// 而 `Graphic_Appearances` 失败时会出现 **null 槽位**（长度 = `StuffAppearanceDef` 数量），
        /// 既可能是**全 null**，也可能是「Smooth 有值、Planks/Bricks 是 null」这种**部分失败**。
        /// 所以这里不能用「长度 != 1」判，必须逐个看是不是 null；
        /// 而且**只要有一个是 null 就要介入**（见下方 ① 的 2026-12-03 修正说明）。
        /// </para>
        ///
        /// <para>
        /// ⚠ 重建后的长度**必须与 `DefDatabase&lt;StuffAppearanceDef&gt;.AllDefsListForReading.Count` 一致** ——
        /// `SubGraphicFor(app)` 直接用 `app.index` 索引，长度短了会数组越界。
        /// </para>
        /// </summary>
        private static void Postfix(Graphic_Appearances __instance, GraphicRequest req)
        {
            if (__instance == null || req.path.NullOrEmpty())
            {
                return;
            }

            try
            {
                // ① 判据：**所有元素都是 null** 才介入
                //    （Graphic_Collection 失败时是 [BadGraphic]，这里不一样）
                Graphic[] current = subGraphicsField.GetValue(__instance) as Graphic[];
                if (current == null || current.Length == 0)
                {
                    return;
                }

                // ① 判据：**只要有一个槽位是 null** 就补
                //
                // ⚠ 2026-12-03 修正：原来写的是「全 null 才介入」，**太严了**。
                //   实测（1.4.83 首次运行）墙根本没被兜底 —— 说明它不是全 null，
                //   而是「Smooth 有值、Planks/Bricks 是 null」这种**部分失败**。
                //
                //   为什么部分失败也必须补：`SubGraphicFor(thing)` 是按
                //   `thing.Stuff.stuffProps.appearance.index` 取槽位的 ——
                //   木板墙取 Planks、砖墙取 Bricks。那些槽位是 null 时直接 NRE
                //   （【72】拦的就是这个），于是玩家看到的是兜底材质（红紫斜条纹）。
                //   所以「Smooth 有值」不代表「墙能正常显示」。
                int nullCount = 0;
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] == null)
                    {
                        nullCount++;
                    }
                }

                if (nullCount == 0)
                {
                    // 【诊断 2026-12-03】无条件记录前若干个「完全没失败」的实例 ——
                    // 因为「墙」很可能就走这条路（subGraphics 全都有值，但显示仍不对）。
                    // 只有记下「它到底有值成什么样」，才能判断问题在「取错图」还是「UV 不匹配」。
                    if (probed++ < MaxProbeLogged)
                    {
                        Log.Message(LogTag + "探针（未失败）：" + req.path
                            + "  subGraphics=" + current.Length
                            + "  " + DescribeGraphicArray(current));
                    }
                    return; // 原版全成功了，不介入
                }

                // 【诊断】失败时也记录一次当前形态
                if (probed++ < MaxProbeLogged)
                {
                    Log.Message(LogTag + "探针（有 null）：" + req.path
                        + "  subGraphics=" + current.Length + "  null数=" + nullCount
                        + "  " + DescribeGraphicArray(current));
                }

                attempted++;

                // ② 拿 StuffAppearanceDef 列表（长度必须与它一致）
                List<StuffAppearanceDef> apps = DefDatabase<StuffAppearanceDef>.AllDefsListForReading;
                if (apps == null || apps.Count == 0)
                {
                    return;
                }

                // ③ 逐个 appearance 重建（**只补 null 的槽位，已有的原样保留**）
                Graphic[] rebuilt = new Graphic[apps.Count];
                int matched = 0;

                for (int i = 0; i < apps.Count; i++)
                {
                    StuffAppearanceDef app = apps[i];
                    if (app == null)
                    {
                        continue;
                    }

                    // 已经有值（原版成功取到了）→ 原样保留，不覆盖
                    if (i < current.Length && current[i] != null)
                    {
                        rebuilt[i] = current[i];
                        continue;
                    }

                    // 原版：pathPrefix 非空时，目录改成 <prefix>/<原 path 的最后一段>
                    string dir = req.path;
                    if (!app.pathPrefix.NullOrEmpty())
                    {
                        string lastName = req.path.Split('/').Last();
                        dir = app.pathPrefix + "/" + lastName;
                    }

                    Graphic g = TryBuildOne(dir, app, req);
                    if (g != null)
                    {
                        rebuilt[i] = g;
                        matched++;
                    }
                }

                if (matched == 0)
                {
                    if (fixedCount == 0 && attempted <= MaxSamplesLogged)
                    {
                        Log.Message(LogTag + "尝试兜底但一张都没取到：" + req.path
                            + "（appearance 数 " + apps.Count + "）");
                    }
                    return;
                }

                // ④ 兜底：没匹配到的位置填 Smooth（照原版行为）；Smooth 也没有就留 null
                int smoothIndex = StuffAppearanceDefOf.Smooth.index;
                bool smoothValid = smoothIndex >= 0 && smoothIndex < rebuilt.Length;
                Graphic smooth = smoothValid ? rebuilt[smoothIndex] : null;
                if (smooth != null)
                {
                    for (int i = 0; i < rebuilt.Length; i++)
                    {
                        if (rebuilt[i] == null)
                        {
                            rebuilt[i] = smooth;
                        }
                    }
                }

                // ⑤ 写回（长度与 apps.Count 一致，索引不受影响）
                subGraphicsField.SetValue(__instance, rebuilt);
                fixedCount++;

                if (fixedCount <= MaxSamplesLogged)
                {
                    Log.Message(LogTag + "已用「单张直取」兜回 " + req.path
                        + "（appearance " + apps.Count + " 个，匹配到 " + matched + " 个）。"
                        + "原版 GetAllInFolder 返回空 → subGraphics 出现 null 槽位 → MatSingle 空引用；"
                        + "本项按 appearance 的 defName 逐张取名重建。");

                    // 【诊断 2026-12-03 加】把「兜底之后」的形态也打出来。
                    //
                    // 为什么需要这一条：上面那条只说了「匹配到 N 个」，
                    // 但**看不出「最终写回去的数组长什么样」** ——
                    //   · 那 N 个槽位填的是哪些文件？
                    //   · 剩下 6-N 个被兜底循环填成了什么？
                    //   · 有没有「填了但填错」的情况？
                    //
                    // 有了这一条，就能直接看到：
                    //   Smooth=Graphic_Single(.../Wall_Atlas_Smooth) Planks=Graphic_Single(.../Wall_Atlas_Planks)
                    //   Bricks=Graphic_Single(.../Wall_Atlas_Bricks) Metal=Graphic_Single(.../Wall_Atlas_Smooth) ...
                    //
                    // 如果「兜底后仍是 null」→ 说明「matched 计数对但写回失败」；
                    // 如果「路径不对」→ 说明「匹配到了错的图」；
                    // 如果「全是同一个 Graph_Single」→ 说明「兜底循环把 null 全填成 Smooth 了」（那是原版行为，正常）。
                    Graphic[] after = subGraphicsField.GetValue(__instance) as Graphic[];
                    Log.Message(LogTag + "探针（兜底后）：" + req.path + "  " + DescribeGraphicArray(after));
                }
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "兜底时抛异常（已忽略）：" + req.path
                    + " → " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// 把 <c>Graphic[]</c> 的形态描述成一行文字（诊断用）：
        /// 每个槽位是 null / 什么类型 / 它的 path 是什么。
        ///
        /// 为什么要这个：用户报「墙显示成红紫斜条纹」，
        /// 但本项第一版判据下墙根本没被兜底 —— 说明它「不是全 null」。
        /// 那就必须知道「它到底有值成什么样」，才判得出问题在「取错图」还是「UV 不匹配」。
        /// </summary>
        private static string DescribeGraphicArray(Graphic[] arr)
        {
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                List<StuffAppearanceDef> all = DefDatabase<StuffAppearanceDef>.AllDefsListForReading;
                for (int i = 0; i < arr.Length; i++)
                {
                    string appName = (all != null && i < all.Count && all[i] != null)
                        ? all[i].defName : ("#" + i);
                    if (arr[i] == null)
                    {
                        sb.Append(appName).Append("=null ");
                    }
                    else
                    {
                        sb.Append(appName).Append("=")
                          .Append(arr[i].GetType().Name).Append("(")
                          .Append(arr[i].path ?? "?").Append(") ");
                    }
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "(描述失败: " + ex.GetType().Name + ")";
            }
        }

        /// <summary>
        /// 为单个 `StuffAppearanceDef` 取一张图。
        /// 匹配规则照原版：文件名（不含扩展名）**以 `app.defName` 结尾**。
        /// </summary>
        private static Graphic TryBuildOne(string dir, StuffAppearanceDef app, GraphicRequest req)
        {
            try
            {
                List<string> names = EnumerateVirtualFiles(dir);
                if (names == null || names.Count == 0)
                {
                    return null;
                }

                for (int i = 0; i < names.Count; i++)
                {
                    string fileName = Path.GetFileName(names[i]);
                    if (fileName.NullOrEmpty())
                    {
                        continue;
                    }

                    string stem = Path.GetFileNameWithoutExtension(fileName);
                    if (stem.NullOrEmpty())
                    {
                        continue;
                    }

                    // mask 后缀不参与（原版也排除了）
                    if (stem.EndsWith(Graphic_Single.MaskSuffix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // ⚠ 原版判据就是 EndsWith(app.defName)
                    //   （`Wall_Atlas_Planks`.EndsWith("Planks") == true）
                    if (!stem.EndsWith(app.defName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string key = dir + "/" + stem;
                    Texture2D tex = ContentFinder<Texture2D>.Get(key, reportFailure: false);
                    if (tex == null)
                    {
                        continue;
                    }

                    // 与 GraphicCollectionEmptyFolderFallback 一致：
                    //   data 非空 → 7 参数（保留 shadowData / flipUv）
                    //   data 为空 → 5 参数
                    Graphic g = req.graphicData != null
                        ? GraphicDatabase.Get<Graphic_Single>(
                            key, req.shader, req.drawSize, req.color, req.colorTwo,
                            req.graphicData, null)
                        : GraphicDatabase.Get<Graphic_Single>(
                            key, req.shader, req.drawSize, req.color, req.colorTwo);
                    if (g != null)
                    {
                        if (probed <= MaxProbeLogged)
                        {
                            Log.Message(LogTag + "  · " + app.defName + " → " + stem + "（取自 " + dir + "）");
                        }
                        return g;
                    }
                }
            }
            catch (Exception ex)
            {
                if (attempted <= MaxSamplesLogged)
                {
                    Log.Warning(LogTag + "取单张失败（appearance=" + app.defName + "）："
                        + ex.GetType().Name + ": " + ex.Message);
                }
            }

            return null;
        }

        // ----------------------------------------------------------------------
        // 虚拟层文件枚举（与 GraphicCollectionEmptyFolderFallback 同一套反射）
        // ----------------------------------------------------------------------

        /// <summary>
        /// 反射解析 <c>Waylith.Utils.ResourceFiles</c> 与它的 <c>EnumerateFiles</c>，只做一次。
        ///
        /// 之所以要反射：这是 Waylith 引擎（1.7 的 CoreCLR 分支）自己的类型，
        /// 编译期引用不到 —— 与 <c>GraphicCollectionEmptyFolderFallback</c> 同一套做法。
        /// 解析不到时本项**静默让路**（不抛异常、不打红字），只是兜底不再生效。
        /// </summary>
        private static void ResolveResourceFiles()
        {
            if (typeResolved)
            {
                return;
            }
            typeResolved = true;

            try
            {
                resourceFilesType = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a =>
                    {
                        try { return a.GetTypes(); }
                        catch { return Array.Empty<Type>(); }
                    })
                    .FirstOrDefault(t => t != null && t.FullName == "Waylith.Utils.ResourceFiles");

                if (resourceFilesType == null)
                {
                    return;
                }

                enumerateFilesMethod = resourceFilesType
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m =>
                    {
                        if (m.Name != "EnumerateFiles")
                        {
                            return false;
                        }
                        ParameterInfo[] ps = m.GetParameters();
                        return ps.Length >= 1 && ps[0].ParameterType == typeof(string);
                    });
            }
            catch
            {
                resourceFilesType = null;
                enumerateFilesMethod = null;
            }
        }

        /// <summary>
        /// 用反射调 `Waylith.Utils.ResourceFiles.EnumerateFiles(dir, recursive)`，
        /// 返回「虚拟层里真实存在的文件名」。
        /// </summary>
        private static List<string> EnumerateVirtualFiles(string texPath)
        {
            if (texPath.NullOrEmpty())
            {
                return null;
            }

            ResolveResourceFiles();
            if (enumerateFilesMethod == null)
            {
                return null;
            }

            List<string> names = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string rel = texPath.Replace('/', Path.DirectorySeparatorChar);

            // ① 原版虚拟层：DataPath\Resources\Textures\<path>
            try
            {
                string root = FindDataRoot(texPath);
                if (!root.NullOrEmpty())
                {
                    AppendFilesFrom(Path.Combine(root, "Textures", rel), names, seen);
                }
            }
            catch
            {
                // 单路失败不影响另一路
            }

            // ② 各启用模组自己的 Textures\<path>
            //
            // ⚠⚠ 2026-12-03 加（这是本项的一个真实缺陷修复）：
            //   原版 `ContentFinder<T>.GetAllInFolder` 有**两条**取图路径：
            //     ① 各模组 `ModContentHolder<T>.GetAllUnderPath(folderPath)`  ← 只对登记过的模组目录有效
            //     ② `Resources.LoadAll<T>(GenFilePaths.ContentPath<T>() + folderPath)`  ← 对原版资源全线失效
            //
            //   我最初只复制了第②条（`DataPath\Resources\Textures`），**那是「游戏本体的虚拟层」** ——
            //   **模组的贴图根本不在里面**。实测证据：
            //     · 三个模组都有 `Things\Building\Linked\Wall` 贴图目录：
            //       3498575851 Fortified Features Framework（11 个，含 `_Hull` `_HullHatch` `_LoadBearing`）
            //       2561619583（`Wall_Atlas_Concrete.png`）
            //       2297729625 Refleum（`Wall_Atlas_Refleum.png`）
            //     · 而日志里「appearance 6 个，匹配到 3 个」—— 只匹配到原版的 Smooth/Planks/Bricks
            //
            //   **但只补「<mod>\Textures」还不够**（2026-12-03 第二轮发现）：
            //   实测 `2297729625` 的贴图在 **`<mod>\Cont\Textures\...`** ——
            //   中间多了一层**内容子目录**，`<mod>\Textures` 拼不到。
            //
            //   所以这一层再包一个 `AppendModTextures`，它会找三种布局：
            //     a) `<mod>\Textures\<rel>`                     ← 标准
            //     b) `<mod>\<任意一层内容目录>\Textures\<rel>`  ← 如 `Cont\Textures`
            //     c) `<mod>\<当前版本>\Textures\<rel>`          ← 如 `1.7\Textures`
            //   **并跳过「非当前版本的版本号目录」（1.6 / 1.5 …）** —— 见模板附录 A #12。
            try
            {
                if (ModLister.AllInstalledMods != null)
                {
                    string curVer = VersionControl.CurrentVersionStringWithoutBuild;   // "1.7"
                    foreach (ModMetaData m in ModLister.AllInstalledMods)
                    {
                        if (m == null || !m.Active || m.RootDir == null)
                        {
                            continue;
                        }
                        AppendModTextures(m.RootDir.FullName, curVer, rel, names, seen);
                    }
                }
            }
            catch
            {
                // 同上
            }

            return names;
        }

        /// <summary>
        /// 在一个模组根目录下找三种贴图布局并枚举：
        /// <code>
        /// a) &lt;mod&gt;\Textures\&lt;rel&gt;                      标准
        /// b) &lt;mod&gt;\&lt;一层内容目录&gt;\Textures\&lt;rel&gt;      如 Cont\Textures（实测 2297729625 用这个）
        /// c) &lt;mod&gt;\&lt;当前版本&gt;\Textures\&lt;rel&gt;          如 1.7\Textures
        /// </code>
        /// **跳过非当前版本的版本号目录**（1.6 / 1.5 …）——
        /// 否则会把「游戏根本不加载的旧版本贴图」当成有效（模板附录 A #12）。
        /// </summary>
        private static void AppendModTextures(
            string modRoot, string currentVersion, string rel,
            List<string> names, HashSet<string> seen)
        {
            try
            {
                if (modRoot.NullOrEmpty())
                {
                    return;
                }

                // a) 标准位置
                AppendFilesFrom(Path.Combine(modRoot, "Textures", rel), names, seen);

                string[] subs = Directory.GetDirectories(modRoot);
                if (subs == null)
                {
                    return;
                }

                for (int i = 0; i < subs.Length; i++)
                {
                    string sub = subs[i];
                    if (sub.NullOrEmpty())
                    {
                        continue;
                    }
                    string name = Path.GetFileName(sub);
                    if (name.NullOrEmpty())
                    {
                        continue;
                    }

                    if (IsVersionLikeName(name))
                    {
                        // 版本号目录：只有「当前版本」才扫
                        if (!currentVersion.NullOrEmpty()
                            && name.Equals(currentVersion, StringComparison.OrdinalIgnoreCase))
                        {
                            AppendFilesFrom(Path.Combine(sub, "Textures", rel), names, seen);
                        }
                        continue;
                    }

                    // b) 内容子目录（Cont / Source / Common …）
                    AppendFilesFrom(Path.Combine(sub, "Textures", rel), names, seen);
                }
            }
            catch
            {
                // 单个模组失败不影响其它
            }
        }

        /// <summary>
        /// 目录名是不是「版本号形如 <c>数字.数字</c>」（<c>1.6</c> / <c>1.7</c> / <c>12.34</c>）。
        /// 用于区分「版本目录」与「内容子目录」（<c>Cont</c> / <c>Source</c> 等）。
        /// </summary>
        private static bool IsVersionLikeName(string name)
        {
            if (name.NullOrEmpty())
            {
                return false;
            }
            int dot = name.IndexOf('.');
            if (dot <= 0 || dot != name.LastIndexOf('.'))
            {
                return false;   // 没有点，或不止一个点
            }
            for (int i = 0; i < name.Length; i++)
            {
                if (i == dot)
                {
                    continue;
                }
                if (!char.IsDigit(name[i]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 从 <paramref name="dir"/> 枚举文件，按**文件名**去重后追加到 <paramref name="names"/>。
        ///
        /// 为什么按文件名去重而不是全路径：后续匹配只看文件名
        /// （`stem.EndsWith(app.defName)`）—— 同一个文件名出现在原版与多个模组里时，
        /// 列一次就够了，真正取图交给 `ContentFinder.Get` 按游戏的加载顺序去选。
        /// </summary>
        private static void AppendFilesFrom(string dir, List<string> names, HashSet<string> seen)
        {
            try
            {
                // ⚠⚠ 2026-12-03 修（第三个真实缺陷）：**不能检查 `Directory.Exists`**。
                //
                // 原版的贴图**不在真实文件系统里** —— 它们在 `Assets.zip` 里，
                // 由 `Waylith.Utils.ResourceFiles` 这套「虚拟层」读出来。
                // 所以 `Directory.Exists("<DataPath>\\Resources\\Textures\\Things\\Building\\Linked\\Wall")`
                // **永远返回 false** —— 一加这个检查，本项就「什么都取不到」。
                //
                // 实测证据（本局探针）：
                //   【墙与门】探针（有 null）：Things/Building/Linked/Wall  subGraphics=6  null数=5
                //        Smooth=null Planks=null Bricks=null Metal=null Mana=null Concrete=Graphic_Single(...)
                //   【墙与门】尝试兜底但一张都没取到：Things/Building/Linked/Wall（appearance 数 6）
                //
                // 对照：【图集兜底】的 `EnumerateVirtualFiles` **没有**这个检查，所以它工作正常
                //       （本局 `【图集兜底】滚动汇总` 第 170 次：成功 169）。
                //
                // **`EnumerateFiles` 自己会处理「目录不存在」** —— 传进去就行，它会给空列表。
                if (dir.NullOrEmpty())
                {
                    return;
                }

                ParameterInfo[] ps = enumerateFilesMethod.GetParameters();
                object[] args = ps.Length >= 2
                    ? new object[] { dir, true }
                    : new object[] { dir };

                object result = enumerateFilesMethod.Invoke(null, args);
                IEnumerable seq = result as IEnumerable;
                if (seq == null)
                {
                    return;
                }

                foreach (object o in seq)
                {
                    string s = o as string;
                    if (s.NullOrEmpty())
                    {
                        continue;
                    }
                    string fn = Path.GetFileName(s);
                    if (fn.NullOrEmpty())
                    {
                        continue;
                    }
                    if (seen.Add(fn))
                    {
                        names.Add(s);
                    }
                }
            }
            catch
            {
                // 单个目录失败不影响其它
            }
        }

        /// <summary>
        /// 返回「虚拟层的 Resources 目录」——`EnumerateVirtualFiles` 会再拼 `Textures/&lt;path&gt;`。
        ///
        /// 路径与 <c>GraphicCollectionEmptyFolderFallback</c> 完全一致（第十轮探针实测的唯一可行写法）：
        ///     WaylithRuntime.Current.App.DataPath  →  ...\RimWorld\.\RimWorld_Data
        ///     + Resources\Textures\&lt;relativePath&gt;
        /// 这个 `Resources` 是**虚拟层**（已合并游戏本体与所有模组的 Textures），
        /// 所以不需要再逐个模组目录去找。
        /// </summary>
        private static string FindDataRoot(string texPath)
        {
            try
            {
                string dataPath = ResolveDataPath();
                if (dataPath.NullOrEmpty())
                {
                    return null;
                }
                return Path.Combine(dataPath, "Resources");
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// `Waylith.Runtime.WaylithRuntime.Current.App.DataPath`。
        /// 与 <c>GraphicCollectionEmptyFolderFallback.ResolveDataPath</c> 同一套反射链。
        /// </summary>
        private static string ResolveDataPath()
        {
            try
            {
                Type rt = StartupTypeCache.FindType("Waylith.Runtime.WaylithRuntime");
                if (rt == null)
                {
                    return null;
                }
                PropertyInfo curProp = rt.GetProperty("Current",
                    BindingFlags.Public | BindingFlags.Static);
                object cur = curProp?.GetValue(null, null);
                if (cur == null)
                {
                    return null;
                }
                PropertyInfo appProp = cur.GetType().GetProperty("App",
                    BindingFlags.Public | BindingFlags.Instance);
                object app = appProp?.GetValue(cur, null);
                if (app == null)
                {
                    return null;
                }
                PropertyInfo dpProp = app.GetType().GetProperty("DataPath",
                    BindingFlags.Public | BindingFlags.Instance);
                return dpProp?.GetValue(app, null) as string;
            }
            catch
            {
                return null;
            }
        }
    }
}
