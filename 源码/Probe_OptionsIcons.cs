// ---------------------------------------------------------------------------
// 临时诊断探针 —— 测完即删，不随版本发布。
//
// 目的：定位「UI/Icons/Options/OptionsVideo 在设置界面每帧报 Could not load」
//       到底是资源问题、引擎问题，还是某个模组干扰。
//
// 做法：在「所有 Def 加载完」之后（LongEventHandler.ExecuteWhenFinished），
//       直接对这 8 个设置图标逐个调 ContentFinder<Texture2D>.Get(path, reportFailure:false)，
//       把「返回 null 还是非 null」打进日志。
//
// 判据：
//   · 全部非 null  → 资源与加载链路都正常，设置界面的报错另有原因
//   · 只有 OptionsVideo 是 null → 锁定这一张图
//   · 全部 null    → Assets.zip 的贴图整体读不出（引擎级）
// ---------------------------------------------------------------------------

using System;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    internal static class Probe_OptionsIcons
    {
        private static bool installed;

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
            // 对照组：一个肯定能读的 UI 图，和一个之前也报过错的小写路径
            "UI/Icons/Options/optionsvideo",
            "ui/icons/options/optionsvideo",
        };

        // 由 LocalFixesMod 在 TryInstall 链里调用（[StaticConstructorOnStartup] 在本环境未触发，
        // 原因与 GNH 自己的【1】Assembly.GetTypes 兜底 + 【44】PatchClassProcessor 隔离有关）。
        internal static void Install()
        {
            if (installed) return;
            installed = true;

            // 阶段 A：立刻探一次。此刻贴图系统可能还没完全就绪，
            // 但**如果这一阶段就能读到**，那基本可以排除「资源读不出」；
            // 读到 null 则不能下结论（可能是时序问题），靠阶段 B 复核。
            try
            {
                Probe("阶段A·立即");
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH 探针] 阶段A 自身抛异常（正常，时序问题）：" + ex.GetType().Name);
            }

            LongEventHandler.ExecuteWhenFinished(delegate
            {
                try
                {
                    Probe("阶段B·加载完成后");
                }
                catch (Exception ex)
                {
                    Log.Error("[GNH 探针] 阶段B 探测过程本身抛异常：" + ex);
                }
            });
        }

        private static void Probe(string phase)
        {
            var sb = new StringBuilder();
            sb.Append("[GNH 探针] ").Append(phase).Append(" —— ContentFinder<Texture2D>.Get 逐个探测：");
            int ok = 0, bad = 0;
            foreach (string p in Paths)
            {
                Texture2D tex = null;
                string err = null;
                try
                {
                    tex = ContentFinder<Texture2D>.Get(p, false);
                }
                catch (Exception ex)
                {
                    err = ex.GetType().Name + ": " + ex.Message;
                }
                if (tex != null)
                {
                    ok++;
                    sb.Append("\n  ✅ ").Append(p)
                      .Append(" → ").Append(tex.width).Append("×").Append(tex.height)
                      .Append("  name=").Append(tex.name);
                }
                else
                {
                    bad++;
                    sb.Append("\n  ❌ ").Append(p).Append(" → null")
                      .Append(err == null ? "" : ("  [" + err + "]"));
                }
            }
            sb.Append("\n[GNH 探针] ").Append(phase).Append(" 合计：成功 ").Append(ok).Append(" / 失败 ").Append(bad);
            Log.Message(sb.ToString());
        }
    }
}
