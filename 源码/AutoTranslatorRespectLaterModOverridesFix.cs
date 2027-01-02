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
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RimWorld.IO;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【120】禁止 AutoTranslationCore MemoryDrop 回盖排在之后的汉化模组与补译包
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机截图反馈）
    //   1) ModsConfig 中 GNH-本地模组补译（[1212]）与其它手动汉化模组明确排在
    //      Auto.AITranslation.Core（[1206]）之后；
    //   2) 然而游戏启动异步 MemoryDrop 完成后，KCD 穿孔「瞎掉」、S16「私密录像带」、
    //      Charmweavers「爱术师」等 !Translation_AI_Pack 里的旧机翻词条会在运行期把排在后面的
    //      精校汉化重新覆盖掉。
    //
    // 【根因（反编译 AutoTranslationCore 4.6 与 RimWorld LoadedLanguage 实证）】
    //   1) 原版 LoadedLanguage.LoadData() 按 LoadedModManager.RunningMods 顺序逐包读取
    //      Keyed 与 DefInjected，使后加载的模组胜出；
    //   2) 但 AutoTranslationCore 启动时通过 ApplyReadyEarlyStartupTranslations（同步预热）与
    //      BeginMemoryDropApply -> ApplyKeyedBatch / ApplyDefBatch -> FinishMemoryDropApply（异步注入）
    //      直接从 Mods/!Translation_AI_Pack 注入 activeLang.keyedReplacements 与 DefInjectionPackage
    //      并调 InjectIntoDefs，无视排在 Auto.AITranslation.Core（或 !Translation_AI_Pack）之后的
    //      手动汉化与补译模组，导致高优先级人工译文被运行期覆盖。
    //
    //   1) 原版 FinishMemoryDropApply 在 Waylith (.NET 10) 运行时因体内访问
    //      MemoryDropApplyState.Timer (net48 Stopwatch) 与嵌套私有状态类字段，会导致
    //      0Harmony DynamicMethodBodyWriter.FieldToken(null) 抛出空引用异常；
    //      ApplyReadyEarlyStartupTranslations 亦含大闭包。
    //   2) 为此改挂 AutoTranslationCore 1.6 与 1.7 双版本签名一致且仅含基元/原版类型的
    //      3 个极简注入完成终点（均独立 try/catch 隔离挂载）：
    //      - AutoTranslatorPerf.RecordMemoryDrop：位于 FinishMemoryDropApply finally 块，
    //        覆盖启动期全量 <full> 与单包 PackageScoped MemoryDrop（Keyed + DefInjected）；
    //      - AutoTranslatorScanner.MarkKeyedMemoryDropStamp：位于 KeyedOnly 预热成功之后，
    //        仅快速重放 Keyed；
    //      - AutoTranslator_StartupHook.AfterFinalLanguageInjection：包裹启动早期预热注入。
    //
    // 【修法（保意图 + 严格遵循原版加载序）】
    //   在上述 3 个注入完成终点的无参 Postfix 执行精准重放：
    //     1) 在 RunningModsListForReading 中确定基准位置 anchorIdx（Auto.AITranslation.Core 与
    //        !Translation_AI_Pack 若在运行列表内的靠后索引）；
    //     2) 按顺序收集 i > anchorIdx 的所有运行模组，按各自 foldersToLoadDescendingOrder
    //        （结合单包相对路径去重）依次读取 activeLang.folderName（及 legacyFolderName）下的
    //        Keyed/*.xml 与 DefInjected/<DefType>/*.xml；
    //     3) 将收集到的后置覆盖写回 activeLang.keyedReplacements，并以临时 DefInjectionPackage
    //        调用原版 DefInjectionPackage.AddDataFromFile + InjectIntoDefs(false) 重新把后置译文写入
    //        内存 DefDatabase<> 并清缓存（同时同步更新 activeLang.defInjections 对应记录）；
    //     4) 若本次实际修正了任意 Keyed 键且 AutoTranslatorScanner.RequestStaticCachedTranslationRefresh
    //        存在，通知其刷新静态缓存译文字段。
    //
    // 【自动让路】
    //   · 独立开关 autoTranslatorRespectLaterModOverrides 关闭 → 不安装，Postfix 内亦二次核对开关；
    //   · 未启用 Auto.AITranslation.Core 或方法缺失 → 安静跳过并留日志；
    //   · 若排在其后无任何模组提供覆盖或所有值均已一致 → 零修改安静退出（若上游日后原生尊重排序即自动让路）。
    // ==========================================================================
    internal static class AutoTranslatorRespectLaterModOverridesFix
    {
        private const string AtcPackageId = "auto.aitranslation.core";

        private static bool installed;
        private static int s_pendingMainThreadReplay;
        private static MethodInfo s_reqStaticRefreshMethod;
        private static MethodInfo s_getLocalPackPathMethod;

        /// <summary>安装 AutoTranslationCore 注入完成后的后置汉化覆盖重放护栏（幂等）。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type scannerType = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslatorScanner");
            if (scannerType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【120】未检测到 AutoTranslator_Core.AutoTranslatorScanner，跳过（自动让路）。");
                return;
            }

            s_reqStaticRefreshMethod = AccessTools.Method(scannerType, "RequestStaticCachedTranslationRefresh");
            s_getLocalPackPathMethod = AccessTools.Method(scannerType, "GetLocalPackPath");

            int hooked = 0;

            Type perfType = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslatorPerf");
            MethodInfo mRecord = perfType != null ? AccessTools.Method(perfType, "RecordMemoryDrop") : null;
            if (TryPatchPostfix(mRecord, "RecordMemoryDrop_Postfix", "AutoTranslatorPerf.RecordMemoryDrop"))
            {
                hooked++;
            }

            MethodInfo mKeyedStamp = AccessTools.Method(scannerType, "MarkKeyedMemoryDropStamp");
            if (TryPatchPostfix(mKeyedStamp, "MarkKeyedMemoryDropStamp_Postfix", "AutoTranslatorScanner.MarkKeyedMemoryDropStamp"))
            {
                hooked++;
            }

            Type startupHookType = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslator_StartupHook");
            MethodInfo mEarlyHook = startupHookType != null ? AccessTools.Method(startupHookType, "AfterFinalLanguageInjection") : null;
            if (TryPatchPostfix(mEarlyHook, "AfterFinalLanguageInjection_Postfix", "AutoTranslator_StartupHook.AfterFinalLanguageInjection"))
            {
                hooked++;
            }

            if (hooked == 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【120】未找到 AutoTranslationCore 预期注入终点，跳过（自动让路）。");
                return;
            }

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【120】已安装 AutoTranslationCore 后置汉化重放保护（挂载 "
                + hooked + " 处）：确保排在其后的汉化模组与补译包不被 MemoryDrop 回盖。");
        }

        /// <summary>独立尝试为目标方法挂载 Postfix；目标缺失返回 false，单个挂载失败仅记警告不中断其余终点。</summary>
        private static bool TryPatchPostfix(MethodInfo target, string postfixMethodName, string targetLabel)
        {
            if (target == null)
            {
                return false;
            }
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    target,
                    postfix: new HarmonyMethod(typeof(AutoTranslatorRespectLaterModOverridesFix), postfixMethodName));
                return true;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【120】挂载 " + targetLabel + " 失败（已隔离跳过）：" + ex.Message);
                return false;
            }
        }

        /// <summary>检查 120 号开关是否启用；未启用时直接放行不拦截。</summary>
        private static bool IsEnabled()
        {
            return LocalFixesMod.IsFixEnabled("autoTranslatorRespectLaterModOverrides");
        }

        /// <summary>MemoryDrop 完整或单包注入结束后重放后置模组 Keyed 与 DefInjected 汉化。</summary>
        private static void RecordMemoryDrop_Postfix()
        {
            if (!IsEnabled())
            {
                return;
            }
            ReplayLaterTranslationMods("MemoryDrop", false);
        }

        /// <summary>KeyedOnly 内存预热盖戳完成后仅重放后置模组 Keyed 汉化。</summary>
        private static void MarkKeyedMemoryDropStamp_Postfix()
        {
            if (!IsEnabled())
            {
                return;
            }
            ReplayLaterTranslationMods("KeyedPrewarm", true);
        }

        /// <summary>LoadedLanguage 早期预热后重放后置模组汉化，防止启动期被旧词库覆盖（无参避免静态 __instance 误绑）。</summary>
        private static void AfterFinalLanguageInjection_Postfix()
        {
            if (!IsEnabled() || LanguageDatabase.activeLanguage == null)
            {
                return;
            }
            ReplayLaterTranslationMods("EarlyStartup", false);
        }

        /// <summary>按原版模组加载序重放位于 AutoTranslationCore 之后的 Keyed 与（可选）DefInjected 覆盖并刷新缓存。</summary>
        private static void ReplayLaterTranslationMods(string phaseTag, bool keyedOnly)
        {
            try
            {
                if (!UnityData.IsInMainThread)
                {
                    if (Interlocked.CompareExchange(ref s_pendingMainThreadReplay, 1, 0) == 0)
                    {
                        LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【120】(" + phaseTag + ") 检测到处于非主线程，已投递主线程队列执行重放保护。");
                        LongEventHandler.ExecuteWhenFinished(delegate
                        {
                            Interlocked.Exchange(ref s_pendingMainThreadReplay, 0);
                            ReplayLaterTranslationMods(phaseTag + "-MainThread", false);
                        });
                    }
                    return;
                }
                LoadedLanguage activeLang = LanguageDatabase.activeLanguage;
                if (activeLang == null)
                {
                    return;
                }

                List<ModContentPack> running = LoadedModManager.RunningModsListForReading;
                if (running == null || running.Count == 0)
                {
                    return;
                }

                int anchorIdx = FindAnchorModIndex(running);
                if (anchorIdx < 0 || anchorIdx >= running.Count - 1)
                {
                    return;
                }

                int keyedRestored = 0;
                int defFilesReplayed = 0;
                int defEntriesRestored = 0;

                // 临时按 DefType 归并所有后置模组的 DefInjection，确保跨模组顺序后者胜出。
                Dictionary<Type, DefInjectionPackage> mergedByDefType = new Dictionary<Type, DefInjectionPackage>();

                for (int i = anchorIdx + 1; i < running.Count; i++)
                {
                    ModContentPack mod = running[i];
                    if (mod == null || mod.foldersToLoadDescendingOrder == null)
                    {
                        continue;
                    }

                    // 严格模拟 LoadedLanguage.LoadData + TryRegisterFileIfNew 单包相对路径去重语义
                    HashSet<string> seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    List<string> folders = mod.foldersToLoadDescendingOrder;
                    for (int f = 0; f < folders.Count; f++)
                    {
                        string rootFolder = folders[f];
                        if (string.IsNullOrEmpty(rootFolder))
                        {
                            continue;
                        }
                        string langsDir = Path.Combine(rootFolder, "Languages");
                        VirtualDirectory langDir = ResolveLanguageDir(langsDir, activeLang);
                        if (langDir == null)
                        {
                            continue;
                        }

                        keyedRestored += ReplayKeyedFromDir(langDir, rootFolder, seenRelPaths, activeLang);
                        if (!keyedOnly)
                        {
                            defFilesReplayed += CollectDefInjectedFromDir(langDir, rootFolder, seenRelPaths, mergedByDefType);
                        }
                    }
                }

                if (!keyedOnly && mergedByDefType.Count > 0)
                {
                    defEntriesRestored = ApplyMergedDefInjections(activeLang, mergedByDefType);
                }

                if (keyedRestored > 0 && s_reqStaticRefreshMethod != null)
                {
                    try
                    {
                        s_reqStaticRefreshMethod.Invoke(null, null);
                    }
                    catch (Exception)
                    {
                        // 静态字段刷新可选，不影响 Keyed 与 Def 生效。
                    }
                }

                if (keyedRestored > 0 || defEntriesRestored > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【120】(" + phaseTag + ") 已重放并保护排在 AI 翻译核心之后的汉化覆盖："
                        + "还原 Keyed " + keyedRestored + " 条，DefInjected " + defEntriesRestored
                        + " 项（涉及 " + defFilesReplayed + " 份定义翻译文件）。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【120】重放后置汉化覆盖时出错（不影响游戏继续运行）：" + ex.Message);
            }
        }

        /// <summary>定位 Auto.AITranslation.Core 或本地 AI 翻译包在运行清单中的锚点索引；未找到返回 -1。</summary>
        private static int FindAnchorModIndex(List<ModContentPack> running)
        {
            string localAiPackPath = null;
            if (s_getLocalPackPathMethod != null)
            {
                try
                {
                    localAiPackPath = s_getLocalPackPathMethod.Invoke(null, null) as string;
                    if (!string.IsNullOrEmpty(localAiPackPath))
                    {
                        localAiPackPath = Path.GetFullPath(localAiPackPath).TrimEnd('\\', '/');
                    }
                }
                catch (Exception)
                {
                    localAiPackPath = null;
                }
            }

            int anchorIdx = -1;
            for (int i = 0; i < running.Count; i++)
            {
                ModContentPack mod = running[i];
                if (mod == null)
                {
                    continue;
                }
                string pf = mod.PackageIdPlayerFacing;
                string pid = mod.PackageId;
                if ((!string.IsNullOrEmpty(pf) && string.Equals(pf, AtcPackageId, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(pid) && (string.Equals(pid, AtcPackageId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(pid, AtcPackageId + "_steam", StringComparison.OrdinalIgnoreCase))))
                {
                    if (i > anchorIdx)
                    {
                        anchorIdx = i;
                    }
                    continue;
                }

                if (!string.IsNullOrEmpty(localAiPackPath) && !string.IsNullOrEmpty(mod.RootDir))
                {
                    try
                    {
                        string fullRoot = Path.GetFullPath(mod.RootDir).TrimEnd('\\', '/');
                        if (string.Equals(fullRoot, localAiPackPath, StringComparison.OrdinalIgnoreCase) && i > anchorIdx)
                        {
                            anchorIdx = i;
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            return anchorIdx;
        }

        /// <summary>按当前语言目录名及传统目录名解析模组内的语言子目录；均不存在时返回 null。</summary>
        private static VirtualDirectory ResolveLanguageDir(string langsDir, LoadedLanguage activeLang)
        {
            if (!string.IsNullOrEmpty(activeLang.folderName))
            {
                VirtualDirectory dir = AbstractFilesystem.GetDirectory(Path.Combine(langsDir, activeLang.folderName));
                if (dir != null && dir.Exists)
                {
                    return dir;
                }
            }
            string legacy = activeLang.LegacyFolderName;
            if (!string.IsNullOrEmpty(legacy))
            {
                VirtualDirectory dir = AbstractFilesystem.GetDirectory(Path.Combine(langsDir, legacy));
                if (dir != null && dir.Exists)
                {
                    return dir;
                }
            }
            return null;
        }

        /// <summary>从指定语言目录读取 Keyed 文件并按相对路径去重写入活动语言字典，返回恢复条目数。</summary>
        private static int ReplayKeyedFromDir(
            VirtualDirectory langDir,
            string rootFolder,
            HashSet<string> seenRelPaths,
            LoadedLanguage activeLang)
        {
            VirtualDirectory keyedDir = langDir.GetDirectory("Keyed");
            if (keyedDir == null || !keyedDir.Exists)
            {
                return 0;
            }
            if (activeLang.keyedReplacements == null)
            {
                activeLang.keyedReplacements = new Dictionary<string, LoadedLanguage.KeyedReplacement>();
            }

            int updated = 0;
            foreach (VirtualFile file in keyedDir.GetFiles("*.xml", SearchOption.AllDirectories))
            {
                if (file == null || !TryMarkSeen(file.FullPath, rootFolder, seenRelPaths))
                {
                    continue;
                }
                string content;
                try
                {
                    content = file.ReadAllText();
                }
                catch (Exception)
                {
                    continue;
                }
                if (string.IsNullOrEmpty(content))
                {
                    continue;
                }

                try
                {
                    foreach (DirectXmlLoaderSimple.XmlKeyValuePair item in DirectXmlLoaderSimple.ValuesFromXmlFile(content))
                    {
                        if (string.IsNullOrEmpty(item.key))
                        {
                            continue;
                        }
                        bool isPlaceholder = item.value == "TODO";
                        string text = isPlaceholder ? string.Empty : (item.value ?? string.Empty);

                        LoadedLanguage.KeyedReplacement existing;
                        if (activeLang.keyedReplacements.TryGetValue(item.key, out existing)
                            && existing != null
                            && existing.isPlaceholder == isPlaceholder
                            && string.Equals(existing.value, text, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        LoadedLanguage.KeyedReplacement rep = new LoadedLanguage.KeyedReplacement
                        {
                            key = item.key,
                            value = text,
                            isPlaceholder = isPlaceholder,
                            fileSource = file.Name,
                            fileSourceLine = item.lineNumber,
                            fileSourceFullPath = file.FullPath
                        };
                        activeLang.keyedReplacements[item.key] = rep;
                        updated++;
                    }
                }
                catch (Exception)
                {
                    // 单个坏 XML 文件跳过，不中断其余汉化重放。
                }
            }
            return updated;
        }

        /// <summary>按相对路径去重收集指定语言目录下的 DefInjected 映射并按 DefType 归并。</summary>
        private static int CollectDefInjectedFromDir(
            VirtualDirectory langDir,
            string rootFolder,
            HashSet<string> seenRelPaths,
            Dictionary<Type, DefInjectionPackage> mergedByDefType)
        {
            VirtualDirectory defDir = langDir.GetDirectory("DefInjected");
            if (defDir == null || !defDir.Exists)
            {
                return 0;
            }

            int filesProcessed = 0;
            foreach (VirtualDirectory subDir in defDir.GetDirectories("*", SearchOption.TopDirectoryOnly))
            {
                if (subDir == null)
                {
                    continue;
                }
                string name = subDir.Name;
                Type defType = GenTypes.GetTypeInAnyAssembly(name);
                if (defType == null && name.Length > 3)
                {
                    defType = GenTypes.GetTypeInAnyAssembly(name.Substring(0, name.Length - 1));
                }
                if (defType == null)
                {
                    continue;
                }

                DefInjectionPackage mergedPkg;
                if (!mergedByDefType.TryGetValue(defType, out mergedPkg))
                {
                    mergedPkg = new DefInjectionPackage(defType);
                    mergedByDefType[defType] = mergedPkg;
                }

                foreach (VirtualFile file in subDir.GetFiles("*.xml", SearchOption.AllDirectories))
                {
                    if (file == null || !TryMarkSeen(file.FullPath, rootFolder, seenRelPaths))
                    {
                        continue;
                    }
                    string content;
                    try
                    {
                        content = file.ReadAllText();
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (string.IsNullOrEmpty(content))
                    {
                        continue;
                    }

                    // 使用临时小包解析，再通过 SetOrAdd 合并进总包，避免 FullList 条目重名时原版 Add 抛异常。
                    DefInjectionPackage filePkg = new DefInjectionPackage(defType);
                    bool xmlParseError;
                    filePkg.AddDataFromFile(file, out xmlParseError, content);
                    if (xmlParseError || filePkg.injections == null || filePkg.injections.Count == 0)
                    {
                        continue;
                    }

                    foreach (KeyValuePair<string, DefInjectionPackage.DefInjection> kv in filePkg.injections)
                    {
                        if (kv.Value == null)
                        {
                            continue;
                        }
                        DefInjectionPackage.DefInjection prev;
                        if (kv.Value.isPlaceholder
                            && mergedPkg.injections.TryGetValue(kv.Key, out prev)
                            && prev != null && !prev.isPlaceholder)
                        {
                            // 绝不让靠后模组的 TODO 占位符覆盖已收集的非占位符实译
                            continue;
                        }
                        mergedPkg.injections[kv.Key] = kv.Value;
                    }
                    filesProcessed++;
                }
            }
            return filesProcessed;
        }

        /// <summary>将归并后的后置 DefInjected 包安全注入已加载的 Def 并同步写回活动语言记录。</summary>
        private static int ApplyMergedDefInjections(
            LoadedLanguage activeLang,
            Dictionary<Type, DefInjectionPackage> mergedByDefType)
        {
            if (mergedByDefType.Count == 0)
            {
                return 0;
            }

            // 建立 activeLang.defInjections 索引以便同步写回记录
            Dictionary<Type, DefInjectionPackage> activeByType = new Dictionary<Type, DefInjectionPackage>();
            if (activeLang.defInjections != null)
            {
                for (int i = 0; i < activeLang.defInjections.Count; i++)
                {
                    DefInjectionPackage p = activeLang.defInjections[i];
                    if (p != null && p.defType != null && !activeByType.ContainsKey(p.defType))
                    {
                        activeByType[p.defType] = p;
                    }
                }
            }

            int totalApplied = 0;
            foreach (KeyValuePair<Type, DefInjectionPackage> pair in mergedByDefType)
            {
                Type defType = pair.Key;
                DefInjectionPackage pkg = pair.Value;
                if (pkg == null || pkg.injections == null || pkg.injections.Count == 0)
                {
                    continue;
                }

                // 检查对应 DefDatabase<> 是否为空（如仅 KeyedMemoryDrop 或尚在 Defs 加载前），空则不触发注入
                if (!HasLoadedDefs(defType))
                {
                    continue;
                }

                // 执行原版字段注入 + 自动触发 DefDatabase<defType>.ClearCachedData()
                pkg.InjectIntoDefs(false);

                DefInjectionPackage activePkg;
                if (!activeByType.TryGetValue(defType, out activePkg))
                {
                    activePkg = new DefInjectionPackage(defType);
                    if (activeLang.defInjections == null)
                    {
                        activeLang.defInjections = new List<DefInjectionPackage>();
                    }
                    activeLang.defInjections.Add(activePkg);
                    activeByType[defType] = activePkg;
                }

                foreach (KeyValuePair<string, DefInjectionPackage.DefInjection> kv in pkg.injections)
                {
                    if (kv.Value != null && kv.Value.injected)
                    {
                        // 清理 activePkg 中同归一化路径但异名（如 AI 包残留的数字下标与源模组命名 handle 并存）的旧条目
                        if (!string.IsNullOrEmpty(kv.Value.normalizedPath))
                        {
                            List<string> staleKeys = null;
                            foreach (KeyValuePair<string, DefInjectionPackage.DefInjection> existing in activePkg.injections)
                            {
                                if (existing.Key != kv.Key
                                    && existing.Value != null
                                    && string.Equals(existing.Value.normalizedPath, kv.Value.normalizedPath, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (staleKeys == null)
                                    {
                                        staleKeys = new List<string>();
                                    }
                                    staleKeys.Add(existing.Key);
                                }
                            }
                            if (staleKeys != null)
                            {
                                for (int s = 0; s < staleKeys.Count; s++)
                                {
                                    activePkg.injections.Remove(staleKeys[s]);
                                }
                            }
                        }

                        activePkg.injections[kv.Key] = kv.Value;
                        totalApplied++;
                    }
                }
            }
            return totalApplied;
        }

        /// <summary>探测指定 DefType 是否已向 DefDatabase 注册定义；未加载或反射失败返回 false。</summary>
        private static bool HasLoadedDefs(Type defType)
        {
            try
            {
                Type dbType = typeof(DefDatabase<>).MakeGenericType(defType);
                PropertyInfo countProp = AccessTools.Property(dbType, "DefCount");
                if (countProp != null)
                {
                    return (int)countProp.GetValue(null, null) > 0;
                }
                PropertyInfo listProp = AccessTools.Property(dbType, "AllDefsListForReading");
                if (listProp != null)
                {
                    ICollection col = listProp.GetValue(null, null) as ICollection;
                    return col != null && col.Count > 0;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>计算文件相对根目录路径并去重登记，模拟 LoadedLanguage 单包降序首见生效语义。</summary>
        private static bool TryMarkSeen(string fullPath, string rootFolder, HashSet<string> seenRelPaths)
        {
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(rootFolder) || !fullPath.StartsWith(rootFolder))
            {
                return false;
            }
            string rel = fullPath.Substring(rootFolder.Length);
            return seenRelPaths.Add(rel);
        }
    }
}
