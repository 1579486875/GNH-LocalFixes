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
    // 【74】设置界面图标刷屏 —— Waylith 把「加载失败」的结果永久缓存了
    // ==========================================================================
    //
    // 【① 症状（2026-11-30 08:10 实机，游戏日志为证）】
    //
    // 停在「设置 → 视频」那一页时，日志每帧刷一条：
    //     Could not load Texture2D at 'UI/Icons/Options/OptionsVideo' ...   × 1,329 / 20 秒
    //     null texture passed to GUI.DrawTexture                             × 638
    // 其它 7 个同目录图标（Audio/Controls/Dev/Gameplay/General/Mod/UI）**一次都没报**。
    //
    // 【② 排查过程（把能排除的都排除掉）】
    //
    //   · **不是资源缺失**：`Assets.zip` 里有
    //     `Resources/Textures/UI/Icons/Options/OptionsVideo.png.dds.split`（5,959 B）；
    //     8 个图标的 DDS 头完全一致（64×64 / 7 mip / DX10），数据量也相当。
    //   · **不是清单遗漏**：`bake.manifest`（810,553 B）里 8 个全部登记，
    //     且 `OptionsVideo` 的哈希 `F8D976DF7B49…` 与我们实际读出的 sha256 前缀**完全匹配**。
    //   · **不是模组提供坏图**：全库按目录名扫 `Textures/UI/Icons/Options`，**0 个模组提供**。
    //   · **不是显存压力**：8 GB 显存只用了 3.4 GB，空闲 4.5 GB，温度 69.5°C。
    //   · **不是 RimCrow 辅助模组**：`2009463077` 的 `HarmonyMod.dll` 引用 `DataPath`
    //     只是为了定位日志目录（它含 `LogLocation` / `ExceptionTools`），不碰加载链路。
    //
    // 【③ 真正的根因（反编译 Waylith.dll 得到）】
    //
    //   `Waylith.Resources.TryLoadFileBackedResource`：
    //
    //       string key = requestedType.FullName + ":" + ResourceFiles.NormalizePath(path);
    //       return FileBackedResourceCache.GetOrAdd(key,
    //                  _ => new Lazy<object>(() => LoadFileBackedResource(path, requestedType))).Value;
    //
    //   **`GetOrAdd` 会把 `null` 也缓存进去。**
    //   而 `LoadFileBackedResource` 的第一句是 `FindFile(path, TextureExtensions)`，
    //   `TextureExtensions` 的初值（`.cctor` 的 IL 已核对）只有 7 个**单扩展名**：
    //       ".png" ".jpg" ".jpeg" ".tga" ".bmp" ".dds" ".psd"
    //   —— **不含 `.dds.split`**。所以对打包资源，这一路本来就靠"别的时机已就绪"才成功。
    //
    //   结论：**`OptionsVideo` 第一次被查询时资源系统还没就绪 → 失败 → null 被永久缓存
    //   → 之后每次重绘都命中那个 null，于是每帧报一条。**
    //   其它 7 个图标第一次查询的时机晚一点（或已经预热过），缓存里是有效纹理，所以正常。
    //
    //   **这也解释了为什么它和模组数量无关、和测试环境无关** —— 纯粹是"第一次查询太早"。
    //
    // 【④ 本项做什么 —— 清缓存 + 预热，把有效纹理填回缓存】
    //
    //   `LongEventHandler.ExecuteWhenFinished`（所有 Def 与资源都已就绪）里：
    //     1. 反射拿到 `Waylith.Resources.FileBackedResourceCache`（静态字典），**清空**；
    //     2. 立刻对那几个设置图标调一次 `ContentFinder<Texture2D>.Get(path, false)`；
    //        这一次资源系统已就绪，成功的结果会被写回缓存；
    //     3. 打一行日志说明「清了几条、预热成功几个」。
    //
    //   **保意图**：✅ 只影响「第一次查询失败的缓存条目」。
    //     · 已经成功的条目即使被清掉，下一次查询也会重新成功（函数是纯读）；
    //     · 不清任何磁盘文件、不改任何 Def、不改 UI 布局。
    //   ⚠ **前提**：必须"资源已就绪时确实能读到"。这一点由探针阶段 B 实测确认。
    //     如果阶段 B 也读不到，那本项预热同样会失败 —— 那种情况说明问题更深，
    //     本项会如实打日志说"预热失败 N 个"，不会假装成功。
    //
    // 【⑤ 自动让路】
    //
    //   · 反射拿不到 `FileBackedResourceCache`（Waylith 改版）→ 直接跳过并说明；
    //   · 预热后仍为 null → 日志里如实写「预热失败」，不掩盖；
    //   · 全程 try/catch，任何一步失败都不影响游戏启动。
    // ==========================================================================
    internal static class OptionsIconCacheWarmFix
    {
        private static bool installed;

        // 需要预热的图标。前 8 个是设置界面的分页图标；
        // 后 2 个是已知在别的场合也报过错的（小写路径变体），一并预热。
        private static readonly string[] Paths =
        {
            "UI/Icons/Options/OptionsAudio",
            "UI/Icons/Options/OptionsControls",
            "UI/Icons/Options/OptionsDev",
            "UI/Icons/Options/OptionsGameplay",
            "UI/Icons/Options/OptionsGeneral",
            "UI/Icons/Options/OptionsMod",
            "UI/Icons/Options/OptionsUI",
            "UI/Icons/Options/OptionsVideo",
            "UI/Icons/language",   // 注意：Assets.zip 里实际是小写 language.png
        };

        // 安装入口：由 LocalFixesMod 在 TryInstall 链里调用。
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            try
            {
                LongEventHandler.ExecuteWhenFinished(delegate
                {
                    try
                    {
                        int cleared = ClearResourceCache();
                        int ok = 0, bad = 0;
                        var failed = new List<string>();
                        foreach (string p in Paths)
                        {
                            Texture2D tex = null;
                            try
                            {
                                tex = ContentFinder<Texture2D>.Get(p, false);
                            }
                            catch (Exception ex)
                            {
                                Log.Warning("[GNH LocalFixes] 【74】预热 " + p + " 时抛异常：" + ex.GetType().Name);
                            }
                            if (tex != null) ok++; else { bad++; failed.Add(p); }
                        }

                        if (bad == 0)
                        {
                            Log.Message("[GNH LocalFixes] 已安装【74】设置图标缓存预热：清掉 " + cleared
                                + " 条失败缓存，预热 " + ok + "/" + Paths.Length + " 个图标全部成功。"
                                + "作用：设置界面不再每帧刷「Could not load Texture2D at UI/Icons/Options/...」。"
                                + "根因是 Waylith 的 FileBackedResourceCache 把首次加载失败的 null 永久缓存了。");
                        }
                        else
                        {
                            // 2026-11-30 12:19 实测：第一版没列出失败的是哪个，只能靠猜。
                            // 现在把失败路径逐个写出来 —— 诊断信息不写全等于没写。
                            var sb = new StringBuilder();
                            sb.Append("[GNH LocalFixes] 【74】清理了 ").Append(cleared)
                              .Append(" 条缓存，预热 ").Append(ok).Append("/").Append(Paths.Length)
                              .Append(" 个图标成功，失败的 ").Append(bad).Append(" 个是：");
                            foreach (string p2 in Paths)
                            {
                                if (failed.Contains(p2)) sb.Append("\n    ❌ ").Append(p2);
                            }
                            sb.Append("\n这些在当前环境下确实读不到（不是缓存问题），那几个图标仍会显示为空。"
                                + "其余 ").Append(ok).Append(" 个已成功预热，不会再刷红字。");
                            Log.Warning(sb.ToString());
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error("[GNH LocalFixes] 【74】预热流程失败（不影响游戏）：" + ex);
                    }
                });

                Log.Message("[GNH LocalFixes] 已安装【74】设置图标缓存预热（将在所有资源就绪后执行一次）。");
            }
            catch (Exception ex)
            {
                Log.Error("[GNH LocalFixes] 安装【74】失败：" + ex);
            }
        }

        /// <summary>
        /// 反射清空 Waylith.Resources.FileBackedResourceCache。
        /// 返回清掉的条目数（拿不到就返回 -1）。
        /// </summary>
        private static int ClearResourceCache()
        {
            try
            {
                Type resType = StartupTypeCache.FindType("Waylith.Resources")
                               ?? StartupTypeCache.FindType("Waylith.Resources");
                if (resType == null)
                {
                    Log.Warning("[GNH LocalFixes] 【74】找不到 Waylith.Resources，跳过清缓存。");
                    return -1;
                }

                FieldInfo f = AccessTools.Field(resType, "FileBackedResourceCache");
                if (f == null)
                {
                    Log.Warning("[GNH LocalFixes] 【74】找不到 FileBackedResourceCache 字段，跳过清缓存。");
                    return -1;
                }

                object cache = f.GetValue(null);
                if (cache == null)
                {
                    return 0;
                }

                // 【2026-12-01 修 —— 严重副作用】
                //
                // 原来这里是 `dict.Clear()`，**清空整个 FileBackedResourceCache**。
                // 后果（实机实测，08:19:35 那次启动）：
                //   09:18:38.511  【74】「清掉 404 条失败缓存」
                //   09:18:38.959  ← 485 毫秒后，第一条 `No textures found` 出现
                //   09:18:38 → 09:20:59  **177 条 No textures 集中爆发**
                //
                // 根因：FileBackedResourceCache 是**整个游戏的文件后备资源缓存**
                //（`ConcurrentDictionary<string, Lazy<object?>>`），清空它等于让所有贴图
                // 重新走一遍 loadFileBackedResource；而 1.7 的打包资源是 `xxx.png.dds.split`，
                // 不在 TextureExtensions（.png/.jpg/.jpeg/.tga/.bmp/.dds/.psd）里 ——
                // **重新加载必然失败**，于是全地图变洋红。
                //
                // 修法：key 的格式是
                //   `requestedType.FullName + ":" + ResourceFiles.NormalizePath(path)`
                //（1.7 的 Waylith.Resources.TryLoadFileBackedResource 反编译原文），
                // 所以按**路径子串**精确删掉本项关心的那 9 个图标条目即可，
                // 不动其它任何缓存。
                if (cache is IDictionary dict)
                {
                    int before = dict.Count;
                    var toRemove = new List<object>();
                    foreach (object k in dict.Keys)
                    {
                        string ks = k as string;
                        if (ks == null)
                        {
                            continue;
                        }
                        for (int i = 0; i < Paths.Length; i++)
                        {
                            if (ks.IndexOf(Paths[i], StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                toRemove.Add(k);
                                break;
                            }
                        }
                    }
                    for (int i = 0; i < toRemove.Count; i++)
                    {
                        dict.Remove(toRemove[i]);
                    }
                    if (toRemove.Count == 0 && before > 0)
                    {
                        // 一条都没匹配到 → 说明 key 里没有我们那 9 个路径（可能 NormalizePath
                        // 改动很大，或者这些图标压根没进过这个缓存）。
                        // **绝不能退回 Clear()** —— 那正是造成 177 条洋红的元凶。
                        Log.Warning("[GNH LocalFixes] 【74】没在 FileBackedResourceCache 里" 
                            + "匹配到那 9 个图标的 key（共 " + before + " 条缓存）。" 
                            + "本项**故意不清空全表**：清空会让所有 .dds.split 贴图重新加载失败、" 
                            + "全地图变洋红。预热仍会照常尝试。");
                    }
                    return toRemove.Count;
                }

                // 兜底：找 Clear() 方法
                MethodInfo clear = AccessTools.Method(cache.GetType(), "Clear", null, null);
                if (clear != null)
                {
                    clear.Invoke(cache, null);
                    return 0;
                }

                Log.Warning("[GNH LocalFixes] 【74】缓存对象类型 " + cache.GetType().Name
                    + " 既不是 IDictionary 也没有 Clear()，跳过。");
                return -1;
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] 【74】清缓存时出错（继续预热）：" + ex.GetType().Name);
                return -1;
            }
        }
    }
}
