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
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【101】跳过被同名常规贴图遮蔽的重复 .psd 贴图，消除重复加载与 GPU 显存泄漏
    // ==========================================================================
    //
    // 【症状】（2026-12-30 实机日志，每次启动稳定 8 条 WARN + 显存浪费）
    //   · Tried to load duplicate UnityEngine.Texture2D with path: ...cheerful_south.psd ...
    //   · 涉及工坊 3291804741（4 对）与本地 sized-apparel-MoeLotl-apparel-master（4 对）等。
    //
    // 【根因（1.6 & 1.7 Assembly-CSharp 反编译实证）】
    //   ModContentLoader<T>.AcceptableExtensionsTexture 把 .png/.jpg/.jpeg/.psd/.dds 并列视为可加载纹理，
    //   但 ModContentLoader<T>.LoadAllForMod 与 PrefetchPaths 只做了 .dds 遮蔽过滤（ShadowedByDds），
    //   没有过滤“同路径已存在 .png/.jpg/.jpeg/.dds”时多余的源文件 .psd。
    //   结果 ModContentHolder<Texture2D>.ReloadAll 按扩展名顺序先加载 .png 登记进 contentList，
    //   随后又把 .psd 上传成 Texture2D（未调用 Destroy 释放）再因 internal path 重名丢弃并报 WARN。
    //
    // 【修法（保意图、零破坏）】
    //   不改动任何第三方模组纹理文件。利用 Mod 构造时机位于 LoadModContent（填充 prefetchScans）
    //   之后、ExecuteWhenFinished（实际 ReloadContent 加载纹理）之前的特性，双通道精准过滤：
    //   1) 通道 A：在 1.7 下反射读取 ModContentLoader<Texture2D>.prefetchScans，跳过已存在同名
    //      .png/.jpg/.jpeg/.dds 的 .psd 键；
    //   2) 通道 B：给非泛型 ModContentPack.GetAllFilesForMod 挂 Postfix（1.6/1.7 签名相同），
    //      覆盖 1.6 启动、1.7 热重载与绕过 prefetch 的纹理扫描路径。
    //   若某个路径仅存在独立 .psd 而无同名常规贴图，绝不跳过，完整保留加载能力。
    //
    // 【自动让路】
    //   · 独立开关 skipShadowedPsdTextures 关闭 → 不安装，Postfix 内亦复核；
    //   · 找不到 prefetchScans（如 1.6）自动跳过通道 A，仅保留通道 B；
    //   · 模组中不存在与常规贴图重名的 .psd → 首遍扫描即 0 分配快速返回、零修改让路。
    // ==========================================================================
    internal static class DuplicatePsdTextureSkipFix
    {
        private static readonly string[] ConventionalExtensions = { ".png", ".jpg", ".jpeg", ".dds" };
        private static bool installed;

        /// <summary>安装【101】双通道过滤器：清洗 1.7 prefetchScans 并挂载 GetAllFilesForMod Postfix。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            CleanPrefetchScans();
            PatchGetAllFilesForMod();
        }

        /// <summary>1.7 通道 A：在主线程纹理上传前，清理 ModContentLoader&lt;Texture2D&gt;.prefetchScans 中被常规贴图遮蔽的 .psd 键。</summary>
        private static void CleanPrefetchScans()
        {
            FieldInfo field = typeof(ModContentLoader<Texture2D>).GetField(
                "prefetchScans",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null)
            {
                // 1.6 不存在 prefetchScans 缓存结构，由通道 B（GetAllFilesForMod Postfix）全权覆盖。
                return;
            }

            IDictionary scans = field.GetValue(null) as IDictionary;
            if (scans == null || scans.Count == 0)
            {
                return;
            }

            int totalSkipped = 0;
            List<string> affectedMods = null;
            foreach (DictionaryEntry entry in scans)
            {
                Dictionary<string, FileInfo> dict = entry.Value as Dictionary<string, FileInfo>;
                if (dict == null || dict.Count == 0)
                {
                    continue;
                }

                int skipped;
                lock (dict)
                {
                    skipped = PruneShadowedPsd(dict);
                }
                if (skipped > 0)
                {
                    totalSkipped += skipped;
                    ModContentPack pack = entry.Key as ModContentPack;
                    if (affectedMods == null)
                    {
                        affectedMods = new List<string>();
                    }
                    affectedMods.Add(pack != null && !pack.PackageIdPlayerFacing.NullOrEmpty()
                        ? pack.PackageIdPlayerFacing
                        : "(unknown)");
                }
            }

            if (totalSkipped > 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【101】已在纹理 prefetch 阶段跳过 " + totalSkipped
                    + " 个被同名常规贴图遮蔽的重复 .psd 纹理（涉及模组：" + string.Join(", ", affectedMods.ToArray())
                    + "），消除重复加载告警与 GPU 显存浪费；无同名重复时自动让路。");
            }
        }

        /// <summary>通道 B：给非泛型 ModContentPack.GetAllFilesForMod 挂 Postfix，覆盖 1.6 启动与 1.7 热重载路径。</summary>
        private static void PatchGetAllFilesForMod()
        {
            MethodInfo target = AccessTools.Method(
                typeof(ModContentPack),
                "GetAllFilesForMod",
                new[] { typeof(ModContentPack), typeof(string), typeof(Func<string, bool>), typeof(List<string>) },
                null);
            if (target == null)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【101】未找到 ModContentPack.GetAllFilesForMod，跳过 GetAllFilesForMod 拦截。");
                return;
            }

            LocalFixesMod.HarmonyInstance.Patch(
                target,
                postfix: new HarmonyMethod(typeof(DuplicatePsdTextureSkipFix), nameof(GetAllFilesForModPostfix)));
        }

        /// <summary>GetAllFilesForMod 后置：在纹理目录扫描结果中移除已有同名常规贴图的冗余 .psd。</summary>
        private static void GetAllFilesForModPostfix(ModContentPack mod, string contentPath, ref Dictionary<string, FileInfo> __result)
        {
            if (__result == null || __result.Count == 0 || !IsTexturesPath(contentPath))
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled("skipShadowedPsdTextures"))
            {
                return;
            }

            try
            {
                int skipped = PruneShadowedPsd(__result);
                if (skipped > 0)
                {
                    string modId = (mod != null && !mod.PackageIdPlayerFacing.NullOrEmpty()) ? mod.PackageIdPlayerFacing : "(unknown)";
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【101】已在文件枚举阶段为模组 " + modId
                        + " 跳过 " + skipped + " 个被同名常规贴图遮蔽的重复 .psd。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【101】过滤重复 .psd 时出错，本次放行：" + ex.Message);
            }
        }

        /// <summary>判断是否为 Textures 资产目录，非纹理路径立即跳过。</summary>
        private static bool IsTexturesPath(string contentPath)
        {
            if (string.IsNullOrEmpty(contentPath))
            {
                return false;
            }
            string trimmed = contentPath.TrimEnd('/', '\\');
            return string.Equals(trimmed, "Textures", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>仅当目录中同时存在 .psd 与同名常规贴图时，从扫描字典剔除被遮蔽的 .psd；无 .psd 时零分配返回。</summary>
        private static int PruneShadowedPsd(Dictionary<string, FileInfo> files)
        {
            bool hasPsd = false;
            foreach (string key in files.Keys)
            {
                if (!string.IsNullOrEmpty(key) && key.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
                {
                    hasPsd = true;
                    break;
                }
            }
            if (!hasPsd)
            {
                return 0;
            }

            HashSet<string> conventionalStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in files.Keys)
            {
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }
                string norm = key.Replace('\\', '/');
                for (int i = 0; i < ConventionalExtensions.Length; i++)
                {
                    string ext = ConventionalExtensions[i];
                    if (norm.Length > ext.Length && norm.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        conventionalStems.Add(norm.Substring(0, norm.Length - ext.Length));
                        break;
                    }
                }
            }
            if (conventionalStems.Count == 0)
            {
                return 0;
            }

            List<string> shadowedKeys = null;
            foreach (string key in files.Keys)
            {
                if (string.IsNullOrEmpty(key) || !key.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string norm = key.Replace('\\', '/');
                string stem = norm.Substring(0, norm.Length - 4);
                if (conventionalStems.Contains(stem))
                {
                    if (shadowedKeys == null)
                    {
                        shadowedKeys = new List<string>();
                    }
                    shadowedKeys.Add(key);
                }
            }

            if (shadowedKeys == null)
            {
                return 0;
            }
            for (int i = 0; i < shadowedKeys.Count; i++)
            {
                files.Remove(shadowedKeys[i]);
            }
            return shadowedKeys.Count;
        }
    }
}
