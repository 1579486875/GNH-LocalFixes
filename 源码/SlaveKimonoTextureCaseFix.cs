// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【109】SA 奴隶服装 Slavekimono 贴图文件名大小写不符致缺图红字与遮罩失效
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机日志 L52988）
    //   · 日志报错：Failed to find any textures at Things/Pawn/Humanlike/Apparel/Slavekimono/Slavekimono_Hulk
    //     while constructing Graphic_Multi(...)，穿戴胖体型/壮体型/男体型奴隶和服时出现洋红缺图方块，
    //     瘦体型染色遮罩亦失效。
    //
    // 【根因（1.6 & 1.7 Assembly-CSharp 反编译与磁盘实证）】
    //   1) 模组 hehehew.SizedApparelforSlaves 的 1.5/1.6/1.7 Apparel_Slave.xml 中
    //      <texPath> 与 <wornGraphicPath> 均声明小写前缀 Things/Pawn/Humanlike/Apparel/Slavekimono/Slavekimono。
    //   2) 磁盘 Textures\Things\Pawn\Humanlike\Apparel\Slavekimono\ 下 Female 与 Thin 主图为小写
    //      Slavekimono_*，但 Fat/Hulk/Male 9 张主图与 Thin 6 张遮罩（当前共 15 张 PNG）写成了大写 SlaveKimono_*。
    //   3) ModContentHolder<Texture2D>.contentList 使用大小写敏感的默认 Ordinal 字典，
    //      Graphic_Multi.Init 按小写路径查找时全部落空，且全模组无任何 XML 引用大写 SlaveKimono。
    //
    // 【修法（保意图、零破坏、零磁盘修改）】
    //   绝不修改第三方模组原始文件。在 LocalFixes 构造期定位并缓存目标模组引用，构建三道全覆盖路径：
    //   1) 挂载 ModContentHolder<Texture2D>.ReloadAll(bool) Postfix（通过 cachedTargetMod 与 holderModField
    //      指针直接过滤，覆盖常规加载与任意直接调 ReloadAll 的重加载路径）；
    //   2) 挂载 ModContentPack.ReloadContentInt(bool) Postfix（hotReload==true 时早退，作为第二道加载兜底）；
    //   3) 处理构造期已加载纹理并排队 ExecuteWhenFinished 终扫兜底（早于 Graphic_Multi.Init 与 CallAll）。
    //   对前缀匹配 SlaveKimono_ 且对应小写键未占用的条目，先验非空前缀树 contentListTrie 再原子原地重键
    //   （校验 Remove 返回值、前置校验 trie 键状态并在 trie 同步失败时回滚字典，绝不造成 ClearDestroy
    //   重复销毁或字典/前缀树分裂），不覆盖已存在小写键，查询热路径零额外开销。
    //
    // 【自动让路】
    //   · 独立开关 slaveKimonoTextureCaseFix 关闭 → 不安装；
    //   · hehehew.SizedApparelforSlaves 未启用 → 安静跳过且不挂任何 Harmony 补丁；
    //   · 上游日后统一文件名大小写或目标小写键已存在 → 精准识别并静默让路。
    // ==========================================================================
    internal static class SlaveKimonoTextureCaseFix
    {
        private const string TargetPackageId = "hehehew.SizedApparelforSlaves";
        private const string WrongPrefix = "Things/Pawn/Humanlike/Apparel/Slavekimono/SlaveKimono_";
        private const string ExpectedPrefix = "Things/Pawn/Humanlike/Apparel/Slavekimono/Slavekimono_";
        private const string ExpectedBaseTex = "Things/Pawn/Humanlike/Apparel/Slavekimono/Slavekimono";

        private static bool installed;
        private static bool everRepaired;
        private static bool yieldLogged;
        private static ModContentPack cachedTargetMod;
        private static FieldInfo contentListTrieField;
        private static FieldInfo holderModField;

        /// <summary>安装【109】奴隶和服贴图大小写兼容修复：缓存目标模组并挂载加载后处理与终扫兜底。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            ModContentPack targetMod = FindTargetMod();
            if (targetMod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【109】未检测到 " + TargetPackageId
                    + "，跳过 Slavekimono 贴图大小写兼容修复。");
                return;
            }
            cachedTargetMod = targetMod;

            contentListTrieField = typeof(ModContentHolder<Texture2D>).GetField(
                "contentListTrie",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            holderModField = typeof(ModContentHolder<Texture2D>).GetField(
                "mod",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            bool hooked = false;
            MethodInfo holderReloadMethod = AccessTools.DeclaredMethod(
                typeof(ModContentHolder<Texture2D>),
                "ReloadAll",
                new[] { typeof(bool) },
                null);
            if (holderReloadMethod != null && holderModField != null)
            {
                try
                {
                    LocalFixesMod.HarmonyInstance.Patch(
                        holderReloadMethod,
                        postfix: new HarmonyMethod(typeof(SlaveKimonoTextureCaseFix), nameof(HolderReloadAllPostfix)));
                    hooked = true;
                }
                catch (Exception ex)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】挂载 ModContentHolder<Texture2D>.ReloadAll 失败（将继续尝试退路与终扫兜底）：" + ex.Message);
                }
            }

            MethodInfo reloadMethod = AccessTools.DeclaredMethod(
                typeof(ModContentPack),
                "ReloadContentInt",
                new[] { typeof(bool) },
                null);
            if (reloadMethod != null)
            {
                try
                {
                    LocalFixesMod.HarmonyInstance.Patch(
                        reloadMethod,
                        postfix: new HarmonyMethod(typeof(SlaveKimonoTextureCaseFix), nameof(ReloadContentIntPostfix)));
                    hooked = true;
                }
                catch (Exception ex)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】挂载 ModContentPack.ReloadContentInt 失败（将由其余防线兜底）：" + ex.Message);
                }
            }

            if (!hooked)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】未找到 ReloadAll/ReloadContentInt 目标签名，"
                    + "仅保留主线程 ExecuteWhenFinished 兜底重映射。");
            }

            // 若极少数路径已在构造期完成纹理加载，立即或排队处理；同时排队终扫兜底确保 Graphic_Multi.Init 前全部生效。
            ModContentHolder<Texture2D> holder = targetMod.GetContentHolder<Texture2D>();
            if (holder != null && holder.contentList != null && holder.contentList.Count > 0)
            {
                if (UnityData.IsInMainThread)
                {
                    NormalizeTargetModTextures(targetMod, "InstallImmediate");
                }
                else
                {
                    ModContentPack captured = targetMod;
                    LongEventHandler.ExecuteWhenFinished(() => NormalizeTargetModTextures(captured, "InstallImmediateDeferred"));
                }
            }

            ModContentPack sweepMod = targetMod;
            LongEventHandler.ExecuteWhenFinished(() => NormalizeTargetModTextures(sweepMod, "PostLoadSweep"));
        }

        /// <summary>拦截直接或间接对 ModContentHolder&lt;Texture2D&gt;.ReloadAll 的调用，单指令过滤非目标模组。</summary>
        private static void HolderReloadAllPostfix(ModContentHolder<Texture2D> __instance)
        {
            if (__instance == null || holderModField == null || cachedTargetMod == null)
            {
                return;
            }
            ModContentPack owner = holderModField.GetValue(__instance) as ModContentPack;
            if (!ReferenceEquals(owner, cachedTargetMod))
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled("slaveKimonoTextureCaseFix"))
            {
                return;
            }
            NormalizeTargetModTextures(owner, "HolderReloadAll");
        }

        /// <summary>拦截 ModContentPack.ReloadContentInt 退路；hotReload==true 时原版不加载内容直接跳过。</summary>
        private static void ReloadContentIntPostfix(ModContentPack __instance, [HarmonyArgument(0)] bool hotReload)
        {
            if (hotReload || __instance == null || !IsCachedOrTargetMod(__instance))
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled("slaveKimonoTextureCaseFix"))
            {
                return;
            }
            NormalizeTargetModTextures(__instance, "ReloadContentInt");
        }

        /// <summary>优先指针短路判定目标模组，兜底走 packageId 文本比对。</summary>
        private static bool IsCachedOrTargetMod(ModContentPack mod)
        {
            if (ReferenceEquals(mod, cachedTargetMod))
            {
                return true;
            }
            return IsTargetMod(mod);
        }

        /// <summary>从当前运行模组列表中精确查找 hehehew.SizedApparelforSlaves（兼容带 _steam 后缀）。</summary>
        private static ModContentPack FindTargetMod()
        {
            List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
            if (mods == null)
            {
                return null;
            }
            for (int i = 0; i < mods.Count; i++)
            {
                ModContentPack mod = mods[i];
                if (IsTargetMod(mod))
                {
                    return mod;
                }
            }
            return null;
        }

        /// <summary>判定 ModContentPack 是否为目标模组 hehehew.SizedApparelforSlaves。</summary>
        private static bool IsTargetMod(ModContentPack mod)
        {
            if (mod == null)
            {
                return false;
            }
            return MatchesTargetId(mod.PackageId) || MatchesTargetId(mod.PackageIdPlayerFacing);
        }

        /// <summary>去除末尾 _steam 后缀后不区分大小写匹配 packageId。</summary>
        private static bool MatchesTargetId(string rawId)
        {
            if (string.IsNullOrEmpty(rawId))
            {
                return false;
            }
            string normalized = rawId.Trim();
            const string steamSuffix = "_steam";
            if (normalized.EndsWith(steamSuffix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(0, normalized.Length - steamSuffix.Length);
            }
            return string.Equals(normalized, TargetPackageId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>原子重键：仅在前缀树有效时，将大写 SlaveKimono_ 错位键重映射为小写 Slavekimono_ 并在异常时回滚字典。</summary>
        private static void NormalizeTargetModTextures(ModContentPack mod, string stage)
        {
            if (mod == null || !LocalFixesMod.IsFixEnabled("slaveKimonoTextureCaseFix"))
            {
                return;
            }
            try
            {
                ModContentHolder<Texture2D> holder = mod.GetContentHolder<Texture2D>();
                if (holder == null || holder.contentList == null || holder.contentList.Count == 0)
                {
                    if (stage == "PostLoadSweep" && !everRepaired && !yieldLogged)
                    {
                        yieldLogged = true;
                        LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】" + TargetPackageId
                            + " 在终扫阶段纹理表为空，保守跳过重映射（不改磁盘文件）。");
                    }
                    return;
                }

                List<KeyValuePair<string, Texture2D>> pending = null;
                int wrongCaseSeen = 0;
                int expectedLowerSeen = 0;
                int skippedExisting = 0;

                foreach (KeyValuePair<string, Texture2D> kv in holder.contentList)
                {
                    string key = kv.Key;
                    if (key == null)
                    {
                        continue;
                    }
                    if (key.StartsWith(ExpectedPrefix, StringComparison.Ordinal)
                        || string.Equals(key, ExpectedBaseTex, StringComparison.Ordinal))
                    {
                        expectedLowerSeen++;
                        continue;
                    }
                    if (!key.StartsWith(WrongPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    wrongCaseSeen++;
                    string normalizedKey = ExpectedPrefix + key.Substring(WrongPrefix.Length);
                    if (holder.contentList.ContainsKey(normalizedKey))
                    {
                        skippedExisting++;
                        continue;
                    }
                    if (kv.Value == null)
                    {
                        continue;
                    }
                    if (pending == null)
                    {
                        pending = new List<KeyValuePair<string, Texture2D>>();
                    }
                    pending.Add(kv);
                }

                if (pending == null || pending.Count == 0)
                {
                    if (stage == "PostLoadSweep" && !everRepaired && !yieldLogged)
                    {
                        yieldLogged = true;
                        if (wrongCaseSeen > 0 && skippedExisting > 0)
                        {
                            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【109】" + TargetPackageId
                                + " 检测到 " + wrongCaseSeen + " 个大写 SlaveKimono_* 但小写键已并存（保留已有="
                                + skippedExisting + "），保护性让路不覆盖。");
                        }
                        else if (wrongCaseSeen == 0 && expectedLowerSeen > 0)
                        {
                            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【109】" + TargetPackageId
                                + " 已加载 " + expectedLowerSeen + " 张小写 Slavekimono 贴图且未发现大小写错位"
                                + "（上游已统一文件名），自动让路零改动。");
                        }
                        else
                        {
                            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【109】" + TargetPackageId
                                + " 纹理索引中未找到 Slavekimono 目录纹理（错位=" + wrongCaseSeen
                                + "，小写=" + expectedLowerSeen + "），保守跳过。");
                        }
                    }
                    return;
                }

                ICollection<string> trie = contentListTrieField != null
                    ? contentListTrieField.GetValue(holder) as ICollection<string>
                    : null;
                if (trie == null)
                {
                    if (!yieldLogged)
                    {
                        yieldLogged = true;
                        LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】未获取到 ModContentHolder<Texture2D>.contentListTrie，"
                            + "为防止字典与前缀树不一致，保守跳过重映射。");
                    }
                    return;
                }

                int repaired = 0;
                for (int i = 0; i < pending.Count; i++)
                {
                    string oldKey = pending[i].Key;
                    Texture2D tex = pending[i].Value;
                    string newKey = ExpectedPrefix + oldKey.Substring(WrongPrefix.Length);
                    if (holder.contentList.ContainsKey(newKey))
                    {
                        skippedExisting++;
                        continue;
                    }
                    if (trie.Contains(newKey))
                    {
                        skippedExisting++;
                        continue;
                    }
                    if (!holder.contentList.Remove(oldKey))
                    {
                        continue;
                    }
                    try
                    {
                        holder.contentList.Add(newKey, tex);
                        trie.Remove(oldKey);
                        trie.Add(newKey);
                        repaired++;
                    }
                    catch (Exception exEntry)
                    {
                        // 回滚单条字典与前缀树，保证纹理引用与索引绝不分裂或重复。
                        holder.contentList.Remove(newKey);
                        if (!holder.contentList.ContainsKey(oldKey))
                        {
                            holder.contentList.Add(oldKey, tex);
                        }
                        if (!trie.Contains(oldKey))
                        {
                            try { trie.Add(oldKey); } catch (Exception) { /* 尽力恢复旧前缀键 */ }
                        }
                        LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】重映射单条纹理键 " + oldKey + " 失败并已回滚：" + exEntry.Message);
                    }
                }

                if (repaired > 0)
                {
                    everRepaired = true;
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【109】已在内存纹理索引中为 " + TargetPackageId
                        + " 重映射 " + repaired + " 张大小写错位的 SlaveKimono_* 贴图/遮罩键为 Slavekimono_*（阶段=" + stage
                        + "，保留已存在=" + skippedExisting + "，前缀树同步=True）；不改第三方源文件。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【109】重映射 " + TargetPackageId
                    + " 纹理键时异常（保守跳过）：" + ex.Message);
            }
        }
    }
}
