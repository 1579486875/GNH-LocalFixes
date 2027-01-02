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
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【探针-图集】+【兜底】多图集贴图取不到（洋红方块）—— 用「单张直取」兜回来
    // ==========================================================================
    //
    // 【症状 / 问题出在哪】
    //
    //   地图上污渍 / 雕塑 / 废墟 / 光效显示成洋红色方块，日志里每次进地图约 180 条：
    //
    //     ERROR Collection cannot init: No textures found at path Things/Filth/Spatter
    //     ERROR Collection cannot init: No textures found at path Things/Building/Art/SculptureSmall
    //
    //   而**同样的贴图按单张路径取完全正常**（`Things/Item` 下 0 失败）。
    //
    // 【根因 / 为什么（2026-12-02 探针实测，引擎 1.7.5026.1164）】
    //
    //   `Verse.Graphic_Collection.Init` 第一件事就是：
    //
    //       var list = ContentFinder<Texture2D>.GetAllInFolder(req.path).ToList();
    //       if (list.NullOrEmpty()) { Log.Error("Collection cannot init: ..."); subGraphics = { BadGraphic }; return; }
    //
    //   而 `ContentFinder<T>.GetAllInFolder` 有**两条**取图路径（反编译原文）：
    //
    //       ① 各模组 ModContentHolder<T>.GetAllUnderPath(folderPath)     ← 走索引
    //       ② Resources.LoadAll<T>(GenFilePaths.ContentPath<T>() + folderPath)   ← 走文件后备资源
    //
    //   探针实测（`源码/TexAtlasProbe.cs`，六段输出见 `文档/审查记录-20261201-第十轮.md` 轮 39）：
    //
    //       DirectoryExists(...) = True        EnumerateFiles(Ash) = 3
    //       FileExists(Ash\AshA.psd) = True    ← 虚拟层里名字存在
    //       Get("Things/Filth/Ash/AshA") = 128x128   ← 单张直取成功
    //       LoadAll(Ash) = 0   LoadAll(Gold) = 0     ← 对所有原版目录都 0
    //       GetAllInFolder(Ash) = 0    GetAllInFolder(Gold) = 6   ← Gold 走索引拿到了
    //
    //   **结论：第 ② 条路（Resources.LoadAll）对原版资源全线失效；第 ① 条路只在
    //   「有模组把该目录登记进 ContentHolder 索引」时有效。**
    //   `Things/Filth/Ash` 这类**纯原版目录没人登记** → 两条路都拿不到 → 空 → 洋红。
    //
    // 【修法 / 怎么修 —— 也就是「本项做什么」】
    //
    //   Patch `Graphic_Collection.Init` 的 **Postfix**，只在**它已经失败**时才介入：
    //
    //     1. 用反射调 `Waylith.Utils.ResourceFiles.EnumerateFiles(<root>/Textures/<path>, recursive: true)`
    //        拿到该目录下的**真实文件名**（例如 `AshA.psd`）
    //     2. 对每个文件名剥掉扩展名，拼成 `Things/Filth/Ash/AshA`
    //     3. 用 `ContentFinder<Texture2D>.Get(key, reportFailure: false)` **单张取**（这条路是好的）
    //     4. 把取到的 Texture2D 组装成 `Graphic_Single[]`，写回 private 的 `subGraphics`
    //
    //   **原版逻辑一行不改** —— 它成功时本项什么都不做。
    //
    // 【自动让路 / 什么情况下本项不做事】
    //
    //   · **原版成功了**（`subGraphics` 不是 `[BadGraphic]`）→ 直接 return，零开销
    //   · 反射找不到 `Waylith.Utils.ResourceFiles`（引擎改名）→ 跳过并说明一次
    //   · 枚举为空 / 单张也取不到 → 跳过（不覆盖原版的 `BadGraphic`，保持原样）
    //   · 开关关着 → `Install` 里直接 return
    //   · 全程 try/catch，任何异常只让本项失效，不影响别的东西
    //
    // 【为什么用反射而不是直接引用】
    //
    //   本工程引用里**没有 `Waylith.dll`**（只引了 Assembly-CSharp / UnityStubs 等）。
    //   直接 `typeof(Waylith.Utils.ResourceFiles)` 会编译失败。
    //
    // 【为什么只补 Graphic_Collection，不补单图】
    //
    //   单图（`Graphic_Single`）走 `ContentFinder<T>.Get(path)` → 内部 `FindFile` 直查虚拟层
    //   → **这条路是好的**（探针实测 `Get("Things/Filth/Ash/AshA") = 128x128`）。
    //   只有「批量枚举」那条链断了，所以只补它。
    // ==========================================================================

    /// <summary>
    /// 多图集兜底：`Graphic_Collection.Init` 因 `GetAllInFolder` 返回空而失败时，
    /// 用「枚举文件名 + 单张直取」重建 <c>subGraphics</c>。
    /// <para><b>只在原版失败时介入；原版成功时零开销。</b></para>
    /// </summary>
    [HarmonyPatch(typeof(Graphic_Collection), nameof(Graphic_Collection.Init))]
    internal static class Patch_GraphicCollection_EmptyFolderFallback
    {
        private const string LogTag = "[GNH LocalFixes] 【图集兜底】";

        /// <summary>补丁目标类型名（用字符串而不是 typeof：本工程没有 Waylith.dll 的引用）。</summary>
        private const string ResourceFilesTypeName = "Waylith.Utils.ResourceFiles";

        /// <summary>逐个处理的目录数上限 —— 防止某个 graphic 有上千张时刷屏。</summary>
        private const int MaxSamplesLogged = 3;

        private static bool installed;
        private static bool typeResolved;
        private static Type resourceFilesType;
        private static MethodInfo enumerateFilesMethod;
        private static FieldInfo subGraphicsField;

        /// <summary>本项**绝不抛异常**：任何失败都只让兜底失效，不影响原版行为。</summary>
        private static int attempted;
        private static int fixedCount;

        // 2026-12-02 加：三个「静默 return」各自的计数器。
        // 为什么需要：第二轮验证只兜回了 3 个（NoTx 180→178），
        // 但**看不出原因** —— 因为提前返回分支全都没有日志。
        //
        // ⚠ 注意这些计数器是**全量**的（每次进来都会 ++），
        // 但 `Log.Message` 只打前 3 次（`MaxSamplesLogged`）。
        // **所以日志条数 ≠ 发生次数** —— 真正的次数靠 `RollUpIfNeeded()` 按 10 次节流打的那几条汇总。
        private static int skippedNotFailed;
        private static int skippedEmptyEnum;
        private static int skippedNoTex;

        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            try
            {
                subGraphicsField = AccessTools.Field(typeof(Graphic_Collection), "subGraphics");
                if (subGraphicsField == null)
                {
                    Log.Warning(LogTag + "找不到 Graphic_Collection.subGraphics —— 本项跳过（原版行为不受影响）。");
                    installed = true;
                    return;
                }

                installed = true;
                // ⚠ 2026-12-02 16:11 订正：**这里原先把 Summarize 注册在 ExecuteWhenFinished，是错的**。
                //
                // 第四轮验证证伪了它：日志里「已用」有 3 条，但汇总打的是
                //   「累计汇总：尝试 0 / 成功 0 / 跳过（…）0 / …」
                // —— 全是 0。
                //
                // 原因是时序：`Install()` 在 `Mod` 构造函数里跑（很早），
                // 所以 `Summarize` 注册得早；而 `Graphic_Collection.Init` 在
                // `ThingDef.PostLoad` 里跑（堆栈实测：`Verse.ThingDef.<PostLoad>b__398_0`
                // → `LongEventHandler.ExecuteToExecuteWhenFinished`），
                // **同一批 ExecuteWhenFinished 里，Summarize 排在前面** ——
                // 它跑的时候一次兜底都还没发生。
                //
                // 改成**滚动汇总**：在 `Postfix` 里按次数节流打印（见 RollUpIfNeeded）。
                // 这样不管兜底发生在什么时候，都能看到真数。
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "安装失败（本项不生效，其它项不受影响）：" + ex);
                installed = true;
            }
        }

        /// <summary>
        /// **滚动汇总**：每累计 10 次「进入 Postfix 并判定为原版失败」就打一条。
        /// <para>
        /// 2026-12-02 加。为什么不用 `ExecuteWhenFinished`：
        /// `Install()` 在 `Mod` 构造函数里跑，注册得比 `Graphic_Collection.Init` 早，
        /// 所以那条汇总永远打在全零的时刻（第四轮实测：日志 3 条「已用」，汇总却是「尝试 0」）。
        /// </para>
        /// <para>节流到每 10 次，最多约 18 条（180 / 10），够看清全过程，仍不会刷屏。</para>
        /// </summary>
        private static void RollUpIfNeeded()
        {
            if (attempted == 0 || attempted % 10 != 0)
            {
                return;
            }
            try
            {
                Log.Message(LogTag + "滚动汇总（第 " + attempted + " 次）：成功 " + fixedCount
                    + " / 跳过（原版未失败）" + skippedNotFailed
                    + " / 跳过（枚举为空）" + skippedEmptyEnum
                    + " / 跳过（枚举到但单张取不到）" + skippedNoTex);
            }
            catch
            {
                // 汇总失败绝不影响游戏
            }
        }

        /// <summary>
        /// 原版 <c>Init</c> 跑完之后调用。
        /// <para>只在它失败（<c>subGraphics</c> 恰好是 <c>[BadGraphic]</c>）时才动手。</para>
        /// </summary>
        private static void Postfix(Graphic_Collection __instance, GraphicRequest req)
        {
            // req 是 struct（GraphicRequest），不会 null；但 graphicData 可能为 null
            //（原版 Graphic_Collection.Init 里 `data = req.graphicData` 之后直接往后用了，
            //  没判 —— 我们不赌这一点，因为本项是多加的一层）。
            // ⚠⚠ 2026-12-02 15:16 订正：**这里原来还有 `|| req.graphicData == null` 的判空，已删掉**。
            //
            // 为什么删：第三轮诊断实测，「跳过（graphicData 为空）」分支真的被走到了，
            // 而那一批 graphic 正是「需要被兜底」的 —— 因为原版在 graphicData 为 null 时
            // **照样会走到失败分支**：
            //
            //   data = req.graphicData;              // ← null 也不阻止它继续
            //   ...
            //   if (list.NullOrEmpty()) {
            //       Log.Error("Collection cannot init: No textures found at path " + req.path);
            //       subGraphics = new Graphic[1] { BaseContent.BadGraphic };   // ← 照样失败
            //       return;
            //   }
            //
            // 所以我那个「保险」实际效果是「把要修的东西挡在门外」。
            // 现在的做法：graphicData 为 null 时改用 5 参数 `Get<T>(path, shader, drawSize, color, colorTwo)`
            // —— 那个 overload 本来就不需要 data（`GraphicDatabase` 一共有 12 个 overload，见源码注释）。
            if (__instance == null || req.path.NullOrEmpty())
            {
                return;
            }

            try
            {
                // ① 只有「原版失败」才介入：subGraphics 恰好长度为 1 且元素是 BadGraphic
                Graphic[] current = subGraphicsField.GetValue(__instance) as Graphic[];
                if (current == null || current.Length != 1 || current[0] != BaseContent.BadGraphic)
                {
                    // 诊断（限前 3 次）：原版其实成功了，或者形态不是 [BadGraphic]
                    if (skippedNotFailed++ < MaxSamplesLogged)
                    {
                        Log.Message(LogTag + "跳过（原版未失败）：" + req.path
                            + "  subGraphics=" + (current == null ? "null"
                                : ("len=" + current.Length
                                   + (current.Length > 0 ? " first=" + (current[0] == null ? "null" :
                                       (current[0] == BaseContent.BadGraphic ? "BadGraphic" : current[0].GetType().Name)) : ""))));
                    }
                    return;
                }

                attempted++;

                // 滚动汇总：每累计 10 次尝试打一条真数（日志条数 ≠ 发生次数，见 RollUpIfNeeded 的说明）
                RollUpIfNeeded();

                // ② 拿虚拟层里的真实文件名
                string usedDir = null;
                List<string> names = EnumerateVirtualFiles(req.path, out usedDir);
                if (names == null || names.Count == 0)
                {
                    // 诊断（限前 3 次）：打出实际拼出的绝对路径 —— 这是本轮最需要的一条
                    if (skippedEmptyEnum++ < MaxSamplesLogged)
                    {
                        Log.Message(LogTag + "跳过（枚举为空）：" + req.path
                            + "\n    实际查找目录 = " + (usedDir ?? "（ResolveDataPath 返回 null）")
                            + "\n    DataPath 是否为空 = " + (ResolveDataPath().NullOrEmpty() ? "是" : "否"));
                    }
                    return;
                }

                // ③ 逐个单张直取（这条路是好的）
                List<Graphic> rebuilt = new List<Graphic>(names.Count);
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

                    // 原版会跳过 mask 后缀（`_m`），这里也跳过
                    if (stem.EndsWith(Graphic_Single.MaskSuffix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string key = req.path + "/" + stem;
                    Texture2D tex = ContentFinder<Texture2D>.Get(key, reportFailure: false);
                    if (tex == null)
                    {
                        continue;
                    }

                    // 用 7 参数版本（含 data 与 maskPath）—— 原版 Graphic_Collection.Init
                    // 传的是 9 参数的 Get(Type, path, shader, drawSize, color, colorTwo, data,
                    // shaderParameters, maskPath)。其中 data（GraphicData）会决定 shadowData /
                    // flipUv 等，缺了会出现「没阴影 / 翻转丢失」这类功能缺失。
                    //
                    // ⚠ 2026-12-02 15:20 加：**graphicData 为 null 时改走 5 参数 overload**。
                    // 原来我在这里也依赖 req.graphicData 非空（外层判空拦着），
                    // 第三轮诊断证明那批 graphic 正是要被兜底的 —— 所以外层判空删了，
                    // 这里就必须能处理 data 为 null：
                    //   · data 非空 → 7 参数版（保留 shadowData / flipUv）
                    //   · data 为空 → 5 参数版 Get<T>(path, shader, drawSize, color, colorTwo)
                    Graphic g = req.graphicData != null
                        ? GraphicDatabase.Get<Graphic_Single>(
                            key, req.shader, req.drawSize, req.color, req.colorTwo,
                            req.graphicData, null)
                        : GraphicDatabase.Get<Graphic_Single>(
                            key, req.shader, req.drawSize, req.color, req.colorTwo);
                    if (g == null)
                    {
                        continue;
                    }
                    rebuilt.Add(g);
                }

                if (rebuilt.Count == 0)
                {
                    // 诊断（限前 3 次）：枚举到了名字，但一张都取不到
                    if (skippedNoTex++ < MaxSamplesLogged)
                    {
                        Log.Message(LogTag + "跳过（枚举到 " + names.Count + " 个文件名，但单张全取不到）："
                            + req.path + "\n    头 3 个名字 = "
                            + string.Join(", ", names.GetRange(0, Mathf.Min(3, names.Count)).ToArray())
                            + "\n    目录 = " + (usedDir ?? "?"));
                    }
                    return;
                }

                // ④ 写回
                subGraphicsField.SetValue(__instance, rebuilt.ToArray());
                fixedCount++;

                if (fixedCount <= MaxSamplesLogged)
                {
                    Log.Message(LogTag + "已用「单张直取」兜回 " + req.path
                        + "（" + rebuilt.Count + " 张）。原版 GetAllInFolder 返回空，"
                        + "但 ContentFinder.Get 单张可取 —— 详见技术说明「洋红方块」一节。");
                }
            }
            catch (Exception ex)
            {
                // 只让本项失效，绝不向外抛
                if (attempted <= MaxSamplesLogged)
                {
                    Log.Warning(LogTag + "兜底时抛异常（本项对这一个 graphic 失效，不影响其它）：" + ex);
                }
            }
        }

        /// <summary>
        /// 用反射调用 <c>Waylith.Utils.ResourceFiles.EnumerateFiles(dir, recursive)</c>，
        /// 枚举 `<DataPath>/Resources/Textures/<path>` 下的真实文件。
        /// </summary>
        /// <param name="relativePath">相对路径（如 <c>Things/Filth/Spatter</c>）。</param>
        /// <param name="usedDir">
        /// **诊断用**：实际拼出的那个绝对目录。拿不到 <c>DataPath</c> 时返回 <c>null</c>。
        /// 2026-12-02 加：第二轮验证只兜回 3 个、178 个仍失败，而「枚举为空」是静默的，
        /// 看不出是「DataPath 读不到」还是「路径拼错」。这一条把两者分开。
        /// </param>
        /// <returns>文件名列表（如 <c>AshA.psd</c>）；拿不到返回 <c>null</c>。</returns>
        private static List<string> EnumerateVirtualFiles(string relativePath, out string usedDir)
        {
            usedDir = null;
            if (!EnsureTypeResolved())
            {
                return null;
            }

            try
            {
                // WaylithRuntime.Current.App.DataPath  →  ...\RimWorld\.\RimWorld_Data
                string dataPath = ResolveDataPath();
                if (dataPath.NullOrEmpty())
                {
                    return null;
                }

                string dir = Path.Combine(Path.Combine(dataPath, "Resources"), "Textures");
                dir = Path.Combine(dir, relativePath.Replace('/', Path.DirectorySeparatorChar));
                usedDir = dir;      // 诊断用：即使后面为空，也能看出「查的是哪个目录」

                object result = enumerateFilesMethod.Invoke(null, new object[] { dir, true });
                IEnumerable seq = result as IEnumerable;
                if (seq == null)
                {
                    return null;
                }

                List<string> list = new List<string>();
                foreach (object o in seq)
                {
                    string s = o as string;
                    if (!s.NullOrEmpty())
                    {
                        list.Add(s);
                    }
                }
                return list;
            }
            catch (Exception ex)
            {
                if (attempted <= MaxSamplesLogged)
                {
                    Log.Warning(LogTag + "枚举虚拟文件时抛异常：" + ex.Message);
                }
                return null;
            }
        }

        /// <summary>反射解析 <c>Waylith.Utils.ResourceFiles</c> 与它的 <c>EnumerateFiles</c>，只做一次。</summary>
        private static bool EnsureTypeResolved()
        {
            if (typeResolved)
            {
                return enumerateFilesMethod != null;
            }
            typeResolved = true;

            try
            {
                resourceFilesType = StartupTypeCache.FindType(ResourceFilesTypeName);
                if (resourceFilesType == null)
                {
                    Log.Message(LogTag + "找不到 " + ResourceFilesTypeName
                        + " —— 本项跳过（引擎改名？原版行为不受影响）。");
                    return false;
                }

                enumerateFilesMethod = resourceFilesType
                    .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "EnumerateFiles"
                                         && m.GetParameters().Length == 2
                                         && m.GetParameters()[0].ParameterType == typeof(string)
                                         && m.GetParameters()[1].ParameterType == typeof(bool));
                if (enumerateFilesMethod == null)
                {
                    Log.Message(LogTag + "找不到 ResourceFiles.EnumerateFiles(string, bool) —— 本项跳过。");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warning(LogTag + "反射解析失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 反射取 <c>WaylithRuntime.Current.App.DataPath</c>。
        /// 找不到就返回 <c>null</c>（调用方跳过）。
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
                if (curProp == null)
                {
                    return null;
                }
                object cur = curProp.GetValue(null, null);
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

        /// <summary>给设置界面用：本项至今兜回了几个 graphic。</summary>
        internal static string Describe()
        {
            return "尝试 " + attempted + " 次 / 兜回 " + fixedCount + " 个";
        }
    }
}
