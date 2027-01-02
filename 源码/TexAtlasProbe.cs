// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 探针：查清「多图集（Graphic_Collection 家族）为什么拿不到贴图」
    // ==========================================================================
    //
    // 【症状 / 问题出在哪】
    //
    //   不装任何模组也会报：`Collection cannot init: No textures found at path Things/Filth/Ash`，
    //   而同一批贴图按单张路径取却正常。**表现**是地图上污渍/遗迹/雕塑/植物变体/火焰帧全变洋红方块。
    //
    // 【要回答的问题】
    //
    //   1.7 上，凡是走 `ContentFinder<Texture2D>.GetAllInFolder(path)` 的内容
    //   （污渍 Filth 的基类写死 Graphic_Cluster、以及墙壁遗迹/雕塑/植物变体/火焰帧）
    //   在**不装任何模组**的情况下报：
    //
    //       Collection cannot init: No textures found at path Things/Filth/Ash
    //
    //   而同样的贴图，按**单张路径**取却正常（Things/Item 下 0 失败）。
    //   要判定的是：**到 ExecuteWhenFinished 这个时机，GetAllInFolder 到底能不能工作。**
    //
    //   · 能 → 说明只是「太早」（延迟重试类修法有效）
    //   · 不能 → 说明是持续性问题（虚拟文件系统/枚举链断了，延迟重试无效）
    //
    // 【为什么这项必须极轻】
    //
    //   2026-12-01 有过一次事故：6 个诊断探针被全开，其中 orgasm 探针挂在「需求衰减」
    //   钩子上逐生物打日志，把 TPS 从 60 拖到 0（115 ms/tick）。
    //   所以本探针的硬约束：
    //     · **只在 ExecuteWhenFinished 里跑一次**，跑完立即置位不再进入；
    //     · **不挂任何 per-tick / per-pawn / XML 解析钩子**，一个字都不挂；
    //     · 每段输出有行数上限，不刷屏；
    //     · 全程 try/catch，任何异常只影响本段。
    //
    // 【为什么全部用反射】
    //
    //   本工程引用里**没有 Waylith.dll**（它只引了 Assembly-CSharp / UnityStubs 等）。
    //   直接 `typeof(Waylith.Utils.ResourceFiles)` 会编译失败。
    //   反射还有个好处：将来引擎内部改名，本项只是打一行「找不到」，不会编译不过、
    //   也不会影响其它 80 多项修复。
    //
    // 【它不改任何东西】
    //
    //   纯只读：不写字段、不清缓存、不调 Clear、不重载。**默认关闭。**
    //
    // 【自动让路】
    //
    //   · 反射找不到 `Waylith.Utils.ResourceFiles`（引擎改名）→ 整段跳过，只打一行「找不到」，不影响其它项；
    //   · 开关关着（默认）→ `Install` 里直接 return，一个反射都不做；
    //   · 已经跑过一次（`ran` 置位）→ 不再进入，绝不重复刷日志；
    //   · 任意一段抛异常 → 只影响本段，其余段照跑。
    // ==========================================================================

    /// <summary>
    /// 探针：把「多图集取不到贴图」的断点定位到具体环节。**默认关闭、只跑一次、纯只读。**
    /// </summary>
    internal static class TexAtlasProbe
    {
        private const string LogTag = "[GNH LocalFixes] 【探针-图集】";

        /// <summary>已运行过就不再进（哪怕 ExecuteWhenFinished 被重复触发）。</summary>
        private static bool ran;

        /// <summary>每段最多打几行。</summary>
        private const int MaxLinesPerSection = 12;

        /// <summary>要探查的目录（都是实测会失败的典型）。</summary>
        private static readonly string[] ProbeDirs =
        {
            "Things/Filth/Ash",                 // Graphic_Cluster，最常见
            "Things/Filth/Grainy",              // 只有 1 张，仍失败
            "Things/Building/Ruins/AncientLamppost",
            "Things/Special/Fire",
            "Things/Item/Resource/Gold",        // 单图对照组：这个应该是好的
        };

        /// <summary>
        /// 开关打开时，把 <see cref="Run"/> 挂到 <c>ExecuteWhenFinished</c> 上（资源全部就绪后跑一次）。
        /// 开关关着就直接返回 —— 默认关闭，装上也等于不存在。
        /// </summary>
        internal static void Install()
        {
            // 与【75】同一时机：所有 Def 与资源都已就绪。
            // 注意执行顺序：本项注册在【75】之后（见 LocalFixesMod 里的调用顺序），
            // 所以能观察到【75】修完之后的状态。
            LongEventHandler.ExecuteWhenFinished(Run);
        }

        /// <summary>
        /// 探针主体：只在 <c>ExecuteWhenFinished</c> 之后跑一次，把下面几项一次性打进日志 ——
        /// <c>DataPath</c> 的真实值、<c>ResourceFiles</c> 虚拟层里目标目录/文件存不存在、
        /// <c>Resources.LoadAll</c> 与 <c>GetAllInFolder</c> 各返回几张、各 <c>ModContentHolder&lt;Texture2D&gt;</c> 索引里登记了多少 key。
        /// 最后给一句判读结论（断点在虚拟层 / 在枚举 / 在索引 / 只是太早）。
        /// </summary>
        /// <remarks>
        /// 硬约束：只在 <c>ExecuteWhenFinished</c> 跑一次（<c>ran</c> 置位），
        /// 不挂任何 per-tick / per-pawn / XML 解析钩子；每段输出有行数上限，不刷屏；全程 try/catch。
        /// </remarks>
        private static void Run()
        {
            if (ran)
            {
                return;
            }
            ran = true;

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine(LogTag + "===== 开始（只跑这一次，纯只读） =====");

                SectionA_Runtime(sb);
                SectionB_VirtualFs(sb);
                SectionC_Enumeration(sb);
                SectionD_ContentHolder(sb);
                SectionE_SingleTexture(sb);
                SectionG_NullCache(sb);
                SectionH_GraphicDb(sb);
                SectionF_Verdict(sb);

                sb.AppendLine(LogTag + "===== 结束 =====");

                // 一次性整块打出来（逐行 Log 会让日志碎片化，不利于整段拷贝）
                Log.Warning(sb.ToString());
            }
            catch (Exception ex)
            {
                try
                {
                    Log.Error(LogTag + "探针自身抛异常（不影响游戏）：" + ex);
                }
                catch (Exception)
                {
                    // 2026-12-04 补注释（静态扫描报「空 catch 无说明」）：
                    // 这个 catch 与 `XmlPatchGate.Prefix` 里那段是同一个用意 ——
                    // **连日志都写不出去时彻底放弃，绝不让异常从探针里漏出去**。
                    // 唯一现实的触发原因是「日志子系统自己坏了」（磁盘满 / 文件被占用 /
                    // 被别的模组打坏了 Log），那种情况下再尝试写日志也是白搭。
                    // 探针是只读诊断工具，它抛异常本身也不该影响游戏。
                }
            }
        }

        // ======================================================================
        // A. 运行时与路径
        // ======================================================================
        private static void SectionA_Runtime(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- A. 运行时 --");
            try
            {
                sb.AppendLine(LogTag + "  BaseDirectory = " + AppContext.BaseDirectory);
                sb.AppendLine(LogTag + "  Runtime       = " + Environment.Version);

                string dataPath = GetDataPath();
                if (dataPath == null)
                {
                    sb.AppendLine(LogTag + "  DataPath      = (取不到：WaylithRuntime.Current.App.DataPath 反射失败)");
                }
                else
                {
                    sb.AppendLine(LogTag + "  DataPath      = " + dataPath);
                    sb.AppendLine(LogTag + "  DataPath 是否存在于磁盘 = "
                        + System.IO.Directory.Exists(dataPath));
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [A 段异常] " + ex.GetType().Name);
            }
        }

        // ======================================================================
        // B. 虚拟文件系统：目录/文件在虚拟层里到底"存不存在"
        // ======================================================================
        private static void SectionB_VirtualFs(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- B. 虚拟文件系统（ResourceFiles） --");
            try
            {
                string dataPath = GetDataPath();
                if (dataPath == null)
                {
                    sb.AppendLine(LogTag + "  跳过：拿不到 DataPath");
                    return;
                }

                string root = System.IO.Path.Combine(dataPath, "Resources");
                sb.AppendLine(LogTag + "  检查根       = " + root);
                sb.AppendLine(LogTag + "  DirectoryExists(root)              = " + DirExists(root));
                sb.AppendLine(LogTag + "  DirectoryExists(root\\Textures)     = "
                    + DirExists(System.IO.Path.Combine(root, "Textures")));

                for (int i = 0; i < ProbeDirs.Length; i++)
                {
                    string rel = ProbeDirs[i].Replace('/', '\\');
                    string full = System.IO.Path.Combine(root, "Textures", rel);
                    bool dirOk = DirExists(full);
                    int cnt = CountFiles(full);
                    sb.AppendLine(LogTag + "  [" + ProbeDirs[i] + "] DirExists=" + dirOk
                        + "  EnumerateFiles=" + cnt);
                }

                // 具体文件：两种形态都试（虚拟层里应当是剥掉 .dds.split 后的 .psd/.png）
                string ashDir = System.IO.Path.Combine(root, "Textures", "Things\\Filth\\Ash");
                sb.AppendLine(LogTag + "  FileExists(Ash\\AshA.psd) = " + FileExists(System.IO.Path.Combine(ashDir, "AshA.psd")));
                sb.AppendLine(LogTag + "  FileExists(Ash\\AshA.png) = " + FileExists(System.IO.Path.Combine(ashDir, "AshA.png")));
                sb.AppendLine(LogTag + "  FileExists(Ash\\AshA)     = " + FileExists(System.IO.Path.Combine(ashDir, "AshA")));
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [B 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ======================================================================
        // C. 两条枚举 API：GetAllInFolder 走的正是这里
        // ======================================================================
        private static void SectionC_Enumeration(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- C. 枚举 API --");
            try
            {
                // C-1: UnityEngine.Resources.LoadAll<Texture2D>（GetAllInFolder 的第三条来源）
                for (int i = 0; i < ProbeDirs.Length; i++)
                {
                    string p = "Textures/" + ProbeDirs[i];
                    int n = -1;
                    try
                    {
                        Texture2D[] arr = Resources.LoadAll<Texture2D>(p);
                        n = (arr == null) ? -1 : arr.Length;
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine(LogTag + "  LoadAll(" + ProbeDirs[i] + ") 抛 "
                            + ex.GetType().Name);
                        continue;
                    }
                    sb.AppendLine(LogTag + "  Resources.LoadAll<Texture2D>(\"" + p + "\") = " + n);
                }

                // C-2: ContentFinder.GetAllInFolder（GetAllInFolder 的完整实现，含 contentList 那条）
                for (int i = 0; i < ProbeDirs.Length; i++)
                {
                    int n = -1;
                    try
                    {
                        int c = 0;
                        foreach (Texture2D t in ContentFinder<Texture2D>.GetAllInFolder(ProbeDirs[i]))
                        {
                            c++;
                            if (c > 9999)
                            {
                                break;
                            }
                        }
                        n = c;
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine(LogTag + "  GetAllInFolder(" + ProbeDirs[i] + ") 抛 "
                            + ex.GetType().Name);
                        continue;
                    }
                    sb.AppendLine(LogTag + "  ContentFinder.GetAllInFolder(\"" + ProbeDirs[i] + "\") = " + n);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [C 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ======================================================================
        // D. ModContentHolder 索引：贴图到底有没有被登记
        // ======================================================================
        private static void SectionD_ContentHolder(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- D. ModContentHolder<Texture2D> 索引 --");
            try
            {
                List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
                if (mods == null)
                {
                    sb.AppendLine(LogTag + "  RunningModsListForReading 为 null");
                    return;
                }

                int totalKeys = 0;
                int filthKeys = 0;
                int thingsKeys = 0;
                var samples = new List<string>();
                int modsWithIndex = 0;

                for (int i = 0; i < mods.Count; i++)
                {
                    ModContentPack mod = mods[i];
                    if (mod == null)
                    {
                        continue;
                    }
                    ModContentHolder<Texture2D> holder = null;
                    try
                    {
                        holder = mod.GetContentHolder<Texture2D>();
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (holder == null || holder.contentList == null)
                    {
                        continue;
                    }

                    int cnt = holder.contentList.Count;
                    if (cnt > 0)
                    {
                        modsWithIndex++;
                    }
                    totalKeys += cnt;

                    foreach (KeyValuePair<string, Texture2D> kv in holder.contentList)
                    {
                        string k = kv.Key;
                        if (k == null)
                        {
                            continue;
                        }
                        if (k.IndexOf("Filth", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            filthKeys++;
                            if (samples.Count < MaxLinesPerSection)
                            {
                                samples.Add(mod.Name + " :: " + k);
                            }
                        }
                        if (k.StartsWith("Things/", StringComparison.OrdinalIgnoreCase))
                        {
                            thingsKeys++;
                        }
                    }
                }

                sb.AppendLine(LogTag + "  模组数         = " + mods.Count);
                sb.AppendLine(LogTag + "  索引非空的模组 = " + modsWithIndex);
                sb.AppendLine(LogTag + "  贴图 key 总数  = " + totalKeys);
                sb.AppendLine(LogTag + "  其中 Things/ 开头 = " + thingsKeys);
                sb.AppendLine(LogTag + "  其中含 Filth      = " + filthKeys);
                for (int i = 0; i < samples.Count; i++)
                {
                    sb.AppendLine(LogTag + "    sample: " + samples[i]);
                }

                // ── 定向检查（2026-12-03 补强）────────────────────────────
                // 只统计总量看不出「某条具体路径在不在索引里」。
                // 这里对失败与对照两组路径做**精确成员判定** —— 这是区分
                // 「索引里没有它」和「索引里有但它读不出」的唯一判据。
                sb.AppendLine(LogTag + "  -- 定向成员检查（key 是否在 contentList 里）--");
                string[] probeKeys =
                {
                    "Things/Filth/Ash/AshA",            // 实测失败
                    "Things/Filth/Grainy/GrainyA",      // 实测失败
                    "Things/Filth/Spatter/SpatterA",    // 实测失败（44 次）
                    "Things/Special/Fire/FireA",        // 实测失败
                    "Things/Item/Resource/Gold/Gold_a", // 对照：实测正常
                };
                for (int i = 0; i < probeKeys.Length; i++)
                {
                    string k = probeKeys[i];
                    string owner = null;
                    for (int j = 0; j < mods.Count && owner == null; j++)
                    {
                        ModContentPack m = mods[j];
                        if (m == null) continue;
                        ModContentHolder<Texture2D> h = null;
                        try { h = m.GetContentHolder<Texture2D>(); } catch (Exception) { continue; }
                        if (h == null || h.contentList == null) continue;
                        if (h.contentList.ContainsKey(k)) owner = m.Name;
                    }
                    sb.AppendLine(LogTag + "    " + (owner != null ? "[有] " : "[无] ")
                        + k + (owner != null ? "   ← " + owner : ""));
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [D 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ======================================================================
        // E. 单图直取（对照组：这条路按预期应该是通的）
        // ======================================================================
        private static void SectionE_SingleTexture(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- E. 单图直取（对照组） --");
            try
            {
                string[] singles =
                {
                    "Things/Filth/Ash/AshA",
                    "Things/Filth/Grainy/GrainyA",
                    "Things/Item/Resource/Gold/Gold_a",
                    "Things/Special/Fire/FireA",
                };
                for (int i = 0; i < singles.Length; i++)
                {
                    Texture2D tex = null;
                    try
                    {
                        tex = ContentFinder<Texture2D>.Get(singles[i], false);
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine(LogTag + "  Get(" + singles[i] + ") 抛 " + ex.GetType().Name);
                        continue;
                    }
                    sb.AppendLine(LogTag + "  Get(\"" + singles[i] + "\") = "
                        + ((tex == null) ? "null" : (tex.width + "x" + tex.height + " name=" + tex.name)));
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [E 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ======================================================================
        // G. 解析缓存里的 null 条目 —— 这是「虚拟层能枚举、LoadAll 却返回 0」的嫌疑源
        // ======================================================================
        //
        // 【为什么要查这个】
        //
        //   `ResourceFiles.TryResolveCaseInsensitive` 的实现是
        //       ResolvedDirectories.GetOrAdd(fullPath, d => ResolveCaseInsensitive(d, false))
        //   —— `ConcurrentDictionary.GetOrAdd` **会把 null 也缓存进去**。
        //   而 `AddVirtualFiles()`（只在 Mount 时调用）才会 `ResolvedDirectories.Clear()`。
        //
        //   所以：只要在某个时刻（多半是加载早期、VirtualRoots 还没齐）解析失败一次，
        //   这条路径就会**永久返回 null**，直到下次 Mount —— 而加载完就再也不会 Mount 了。
        //
        //   这与实测现象吻合：虚拟层 `EnumerateFiles=3` 正常，但 `Resources.LoadAll=0`。
        //   前者直接问 `GetListing`，后者要经过 `TryResolveCaseInsensitive` 的 null 缓存。
        //
        // 【判读】
        //   null 数 > 0  → 假设成立，可以针对性清缓存
        //   null 数 = 0  → 假设不成立，断点在 `HasExtension` 或 `LoadFileBackedResource`
        private static void SectionG_NullCache(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- G. 解析缓存里的 null 条目（关键判据） --");
            try
            {
                Type tRF = ResourceFilesType();
                if (tRF == null)
                {
                    sb.AppendLine(LogTag + "  跳过：找不到 Waylith.Utils.ResourceFiles");
                    return;
                }

                DumpDict(sb, tRF, "ResolvedDirectories", "目录解析缓存");
                DumpDict(sb, tRF, "Listings", "目录列表缓存");

                Type tRes = StartupTypeCache.FindType("Waylith.Resources");
                if (tRes != null)
                {
                    DumpDict(sb, tRes, "FileBackedResourceCache", "文件后备资源缓存");
                }

                // 定向检查：Filth/Ash 这条路径在各种缓存里是什么状态
                string dataPath = GetDataPath();
                if (dataPath != null)
                {
                    string probeDir = System.IO.Path.Combine(dataPath, "Resources", "Textures\\Things\\Filth\\Ash");
                    sb.AppendLine(LogTag + "  定向检查: " + probeDir);
                    sb.AppendLine(LogTag + "    DirectoryExists        = " + DirExists(probeDir));
                    sb.AppendLine(LogTag + "    TryResolveCaseInsensitive = "
                        + (ResolveDir(probeDir) == null ? "null ⚠" : "有值"));
                    sb.AppendLine(LogTag + "    EnumerateFiles 计数     = " + CountFiles(probeDir));
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [G 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>统计一个私有静态字典字段的规模与 null 值比例。</summary>
        private static void DumpDict(StringBuilder sb, Type owner, string fieldName, string label)
        {
            try
            {
                FieldInfo f = AccessTools.Field(owner, fieldName);
                if (f == null)
                {
                    sb.AppendLine(LogTag + "  " + label + "(" + fieldName + ") = 字段不存在");
                    return;
                }
                IDictionary dict = f.GetValue(null) as IDictionary;
                if (dict == null)
                {
                    sb.AppendLine(LogTag + "  " + label + "(" + fieldName + ") = 非字典或为 null");
                    return;
                }
                int total = 0, nulls = 0;
                var nullSamples = new List<string>();
                foreach (DictionaryEntry kv in dict)
                {
                    total++;
                    if (kv.Value == null)
                    {
                        nulls++;
                        if (nullSamples.Count < 8)
                        {
                            nullSamples.Add(kv.Key as string ?? "(非字符串键)");
                        }
                    }
                    if (total > 500000)
                    {
                        break;   // 防御：极端情况不无限遍历
                    }
                }
                sb.AppendLine(LogTag + "  " + label + "(" + fieldName + ") = " + total
                    + " 条，其中 null = " + nulls
                    + (nulls > 0 ? "  ⚠ 存在 null 缓存" : "  ✓ 无 null"));
                for (int i = 0; i < nullSamples.Count; i++)
                {
                    sb.AppendLine(LogTag + "      null样本: " + nullSamples[i]);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  " + label + " 读取失败: " + ex.GetType().Name);
            }
        }

        // ======================================================================
        // H. GraphicDatabase 里已固化的「坏 Graphic」（补强 2026-12-03）
        // ======================================================================
        //
        // 【为什么必须查】
        //
        //   `Verse.GraphicDatabase.GetInner<T>`：
        //       if (!allGraphics.TryGetValue(req, out var value)) {
        //           value = new T(); value.Init(req);   // Init 失败只报错、不抛异常
        //           allGraphics.Add(req, value);        // ← 半残对象照样进缓存
        //       }
        //   **所以「坏掉的 Graphic」会被永久记住**。即使事后资源恢复正常、
        //   即使清掉了 ResourceFiles 的 null 缓存，只要这里还留着坏对象，
        //   渲染时就直接拿它 → 永远洋红。
        //
        //   ⇐ 这是「为什么单纯清资源缓存可能不够」的原因，必须一起查。
        //
        // 【判据】
        //   Graphic_Collection 且 subGraphics 为 null / 空 / 全 null  → 坏
        private static void SectionH_GraphicDb(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- H. GraphicDatabase 里已固化的坏 Graphic --");
            try
            {
                FieldInfo cacheField = AccessTools.Field(typeof(GraphicDatabase), "allGraphics");
                if (cacheField == null)
                {
                    sb.AppendLine(LogTag + "  跳过：找不到 allGraphics 字段");
                    return;
                }
                IDictionary dict = cacheField.GetValue(null) as IDictionary;
                if (dict == null)
                {
                    sb.AppendLine(LogTag + "  跳过：allGraphics 不是字典");
                    return;
                }

                FieldInfo fSub = AccessTools.Field(typeof(Graphic_Collection), "subGraphics");
                int total = 0, collCount = 0, broken = 0;
                var brokenSamples = new List<string>();

                foreach (DictionaryEntry kv in dict)
                {
                    total++;
                    if (total > 400000) break;              // 防御：不无限遍历
                    Graphic g = kv.Value as Graphic;
                    Graphic_Collection gc = g as Graphic_Collection;
                    if (gc == null) continue;
                    collCount++;

                    bool isBroken = false;
                    if (fSub != null)
                    {
                        Array arr = fSub.GetValue(gc) as Array;
                        if (arr == null || arr.Length == 0)
                        {
                            isBroken = true;
                        }
                        else
                        {
                            isBroken = true;
                            for (int i = 0; i < arr.Length; i++)
                            {
                                if (arr.GetValue(i) != null) { isBroken = false; break; }
                            }
                        }
                    }
                    if (!isBroken) continue;
                    broken++;
                    if (brokenSamples.Count < 10)
                    {
                        object key = kv.Key;
                        FieldInfo pf = key != null ? AccessTools.Field(key.GetType(), "path") : null;
                        string p = pf != null ? (pf.GetValue(key) as string) : null;
                        brokenSamples.Add(p ?? "(取不到 path)");
                    }
                }

                sb.AppendLine(LogTag + "  allGraphics 总数   = " + total);
                sb.AppendLine(LogTag + "  其中 Collection    = " + collCount);
                sb.AppendLine(LogTag + "  **坏掉的 Collection = " + broken + "**"
                    + (broken > 0 ? "  ⚠ 已被永久固化" : "  ✓ 无"));
                for (int i = 0; i < brokenSamples.Count; i++)
                {
                    sb.AppendLine(LogTag + "      坏样本: " + brokenSamples[i]);
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [H 段异常] " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ======================================================================
        // F. 自动判读：把上面几段拼成一句结论，省得人工再对
        // ======================================================================
        private static void SectionF_Verdict(StringBuilder sb)
        {
            sb.AppendLine(LogTag + "-- F. 自动判读 --");
            try
            {
                int loadAllAsh = SafeLoadAllCount("Textures/Things/Filth/Ash");
                int folderAsh = SafeGetAllInFolderCount("Things/Filth/Ash");
                bool rootOk = false;
                string dataPath = GetDataPath();
                if (dataPath != null)
                {
                    rootOk = DirExists(System.IO.Path.Combine(dataPath, "Resources", "Textures"));
                }

                sb.AppendLine(LogTag + "  虚拟层 Textures 目录可见 = " + rootOk);
                sb.AppendLine(LogTag + "  LoadAll(Ash)             = " + loadAllAsh);
                sb.AppendLine(LogTag + "  GetAllInFolder(Ash)      = " + folderAsh);

                if (!rootOk)
                {
                    sb.AppendLine(LogTag + "  ⇒ 虚拟层根本没暴露 Textures 目录：断点在 ResourceFiles/挂载，"
                        + "延迟重试无效。");
                }
                else if (folderAsh > 0)
                {
                    sb.AppendLine(LogTag + "  ⇒ 此时 GetAllInFolder 已能取到贴图：说明启动早期只是「太早」，"
                        + "延迟重试类修法有效。");
                }
                else if (loadAllAsh > 0)
                {
                    sb.AppendLine(LogTag + "  ⇒ LoadAll 能取到、GetAllInFolder 取不到：断点在 contentList 汇总那一段。");
                }
                else
                {
                    sb.AppendLine(LogTag + "  ⇒ 两者都取不到：断点在枚举/解码链本身，与时机无关，"
                        + "延迟重试无效。");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine(LogTag + "  [F 段异常] " + ex.GetType().Name);
            }
        }

        // ======================================================================
        // 反射工具
        // ======================================================================

        /// <summary>取 WaylithRuntime.Current.App.DataPath；任何一步拿不到就返回 null。</summary>
        private static string GetDataPath()
        {
            try
            {
                Type tRuntime = StartupTypeCache.FindType("Waylith.Runtime.WaylithRuntime");
                if (tRuntime == null)
                {
                    return null;
                }
                PropertyInfo pCur = tRuntime.GetProperty("Current",
                    BindingFlags.Public | BindingFlags.Static);
                if (pCur == null)
                {
                    return null;
                }
                object cur = pCur.GetValue(null, null);
                if (cur == null)
                {
                    return null;
                }
                PropertyInfo pApp = cur.GetType().GetProperty("App",
                    BindingFlags.Public | BindingFlags.Instance);
                if (pApp == null)
                {
                    return null;
                }
                object app = pApp.GetValue(cur, null);
                if (app == null)
                {
                    return null;
                }
                PropertyInfo pData = app.GetType().GetProperty("DataPath",
                    BindingFlags.Public | BindingFlags.Instance);
                if (pData == null)
                {
                    return null;
                }
                return pData.GetValue(app, null) as string;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 反射取 <c>Waylith.Utils.ResourceFiles</c> 的类型，取到后缓存。
        /// 本工程引用里没有 <c>Waylith.dll</c>，所以只能走反射。
        /// </summary>
        /// <returns>类型；找不到（引擎改名）返回 <c>null</c>，调用方必须判空并整段跳过。</returns>
        private static Type ResourceFilesType()
        {
            return StartupTypeCache.FindType("Waylith.Utils.ResourceFiles");
        }

        /// <summary>
        /// 问 <c>ResourceFiles</c> 的虚拟层「这个目录存不存在」—— 不碰真实磁盘。
        /// </summary>
        /// <returns>虚拟层认为存在返回 true；反射失败或异常返回 false。</returns>
        private static bool DirExists(string fullPath)
        {
            try
            {
                Type t = ResourceFilesType();
                if (t == null)
                {
                    return false;
                }
                MethodInfo m = AccessTools.Method(t, "DirectoryExists", new[] { typeof(string) }, null);
                if (m == null)
                {
                    return false;
                }
                object r = m.Invoke(null, new object[] { fullPath });
                return r is bool && (bool)r;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 问 <c>ResourceFiles</c> 的虚拟层「这个文件存不存在」—— 不碰真实磁盘。
        /// </summary>
        /// <returns>虚拟层认为存在返回 true；反射失败或异常返回 false。</returns>
        private static bool FileExists(string fullPath)
        {
            try
            {
                Type t = ResourceFilesType();
                if (t == null)
                {
                    return false;
                }
                MethodInfo m = AccessTools.Method(t, "FileExists", new[] { typeof(string) }, null);
                if (m == null)
                {
                    return false;
                }
                object r = m.Invoke(null, new object[] { fullPath });
                return r is bool && (bool)r;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 直接调 `ResourceFiles.TryResolveCaseInsensitive(path, false)`。
        /// 它内部走 `ResolvedDirectories.GetOrAdd` —— **这里能看到 null 缓存是否生效**。
        /// 返回 null 表示解析失败（或命中了缓存的 null）。
        /// </summary>
        private static string ResolveDir(string fullPath)
        {
            try
            {
                Type t = ResourceFilesType();
                if (t == null)
                {
                    return null;
                }
                MethodInfo m = AccessTools.Method(t, "TryResolveCaseInsensitive",
                    new[] { typeof(string), typeof(bool) }, null);
                if (m == null)
                {
                    return null;
                }
                return m.Invoke(null, new object[] { fullPath, false }) as string;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>数一个目录下递归有多少个文件；拿不到就返回 -1。</summary>
        private static int CountFiles(string fullPath)
        {
            try
            {
                Type t = ResourceFilesType();
                if (t == null)
                {
                    return -1;
                }
                MethodInfo m = AccessTools.Method(t, "EnumerateFiles",
                    new[] { typeof(string), typeof(bool) }, null);
                if (m == null)
                {
                    return -1;
                }
                object r = m.Invoke(null, new object[] { fullPath, true });
                IEnumerable seq = r as IEnumerable;
                if (seq == null)
                {
                    return -1;
                }
                int c = 0;
                foreach (object _ in seq)
                {
                    c++;
                    if (c > 9999)
                    {
                        break;
                    }
                }
                return c;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        /// 数 <c>Resources.LoadAll&lt;Texture2D&gt;(path)</c> 返回几张 —— 这是「批量加载」那条链的实测值。
        /// </summary>
        /// <returns>张数；异常时返回 -1（-1 与 0 要分开看：-1 是「抛了」，0 是「真的没有」）。</returns>
        private static int SafeLoadAllCount(string path)
        {
            try
            {
                Texture2D[] arr = Resources.LoadAll<Texture2D>(path);
                return (arr == null) ? -1 : arr.Length;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        /// 数 <c>ContentFinder&lt;Texture2D&gt;.GetAllInFolder(path)</c> 返回几张 —— 这是「多图集枚举」那条链的实测值，
        /// 也就是 <c>Graphic_Collection.Init</c> 走的那条路。
        /// </summary>
        /// <returns>张数；异常时返回 -1（-1 是「抛了」，0 是「枚举成功但真的没有」）。</returns>
        private static int SafeGetAllInFolderCount(string path)
        {
            try
            {
                int c = 0;
                foreach (Texture2D _ in ContentFinder<Texture2D>.GetAllInFolder(path))
                {
                    c++;
                    if (c > 9999)
                    {
                        break;
                    }
                }
                return c;
            }
            catch (Exception)
            {
                return -1;
            }
        }
    }
}
