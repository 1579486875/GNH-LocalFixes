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
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【73】鼠标悬停音效在 1.7 下解析不出音频 → 每划过一次按钮刷一条红字
    // ==========================================================================
    //
    // 【① 症状（2026-11-29 22:30 玩家实测）】
    //
    // 一进主菜单、鼠标划过任何按钮，「调试日志」就刷满：
    //     Cannot play Mouseover_Standard (subSound Mouseover_Standard_0_: No resolved grains.
    // 光是点开一次「设置」界面就刷出 **几十条** —— 因为每划过一个控件就调一次 TryPlay。
    //
    // 整局日志里这条共 **466 条**（其中 `Mouseover_Standard` 64 条）。
    //
    // 【② 根因链：不是任何模组的问题，是 1.7 引擎读不出打包音频】
    //
    //   ① `Mouseover_Standard` 是**原版** SoundDef
    //      （Data/Core/Defs/SoundDefs/UI_Oneshots_Misc.xml），
    //      它的子音效用 `<li Class="AudioGrain_Folder"><clipFolderPath>UI/Mouseovers/MouseoverButtonCategory</clipFolderPath></li>`。
    //
    //   ② `AudioGrain_Folder.GetResolvedGrains()` 只是遍历
    //      `ContentFinder<AudioClip>.GetAllInFolder(clipFolderPath)`。
    //
    //   ③ `ContentFinder<T>.GetAllInFolder` 对原版资源走的是
    //      `Resources.LoadAll<T>(GenFilePaths.ContentPath<T>() + folderPath)`，
    //      而 1.7（Waylith）用 `UnityStubs` 模拟 Unity 的 Resources API ——
    //      **这个「按文件夹批量加载」返回空**。
    //
    //   ④ 反证「不是资源缺失」：`Assets.zip` 里确实有 4 个文件
    //        Resources/Sounds/UI/Mouseovers/MouseoverButtonCategory/MouseoverButtonCategory_2a.ogg  （3,604 B）
    //        …/MouseoverButtonCategory_2b.ogg （3,613 B）
    //        …/MouseoverButtonCategory_2c.ogg （3,603 B）
    //        …/MouseoverButtonCategory_2d.ogg （3,609 B）
    //      路径与 `GenFilePaths.ContentPath<AudioClip>()`（= "Sounds/"）+ clipFolderPath 完全一致。
    //
    //   ⑤ 也**不是模组覆盖**：全库扫 `Textures/Sounds/UI/Mouseovers` 路径，**0 个模组提供**。
    //
    //   **结论：1.7 引擎级的音频加载缺陷，波及原版与模组的音效，不可能靠改第三方文件解决（铁律 2）。**
    //
    // 【③ 本项做什么 —— 只去噪音，不假装修好了声音】
    //
    // 反编译 `Verse.Sound.SubSoundDef.TryPlay` 全文如下（关键部分）：
    //
    //     public virtual void TryPlay(SoundInfo info)
    //     {
    //         if (resolvedGrains.Count == 0)
    //         {
    //             Log.Error("Cannot play " + parentDef?.ToString() + ... + "_: No resolved grains.");
    //         }
    //         else { ... 正常播放 ... }
    //     }
    //
    // **`resolvedGrains` 为空时，它唯一做的事就是打那条 Error，然后什么都不做。**
    // 所以本项在 Prefix 里拦下「为空」这一种情况即可：
    //   · 不改变任何**能播放**的音效的行为（Prefix 返回 true，原方法照跑）；
    //   · 只跳过「本来就播不出」的那条路径 —— 那条路径的净效果只有一行红字。
    //   · **声音依然没有**（这一点必须如实写在设置说明里，不许说成"修好了音效"）。
    //
    // 为什么不从 `Assets.zip` 直接把 OGG 读成 AudioClip 来真正恢复声音：
    //   Waylith 的 `UnityStubs` 里 `Resources.Load` 对打包资源的支持状况未知，
    //   `UnityEngine.AudioClip` 的构造在 stub 下也没有公开路径。
    //   在拿不到实机证据前硬做，风险远大于收益；留一条「找不到就交回原逻辑」的路更安全。
    //
    // 【④ 自动让路】
    //
    //   · Prefix **只在 `resolvedGrains` 真的为空时才返回 false** ——
    //     官方哪天修好 `Resources.LoadAll`，这里就永远不触发，一个字都不用改。
    //   · 吞掉时用 `Log.WarningOnce` 说明**一次**（key 固定），不会变成新的刷屏源。
    //   · `resolvedGrains` 用 `AccessTools.FieldRef` 缓存成委托，不做每帧反射。
    // ==========================================================================
    internal static class SubSoundGrainsQuietFix
    {
        private static bool installed;
        private static AccessTools.FieldRef<SubSoundDef, List<ResolvedGrain>> resolvedGrainsRef;
        private static FieldInfo resolvedGrainsField;

        // 固定 key：ASCII "GNHs" = 0x474E4873。必须是常量，否则 ErrorOnce 的去重键每次都变。
        private const int OnceKey = 0x474E4873;

        // 安装入口：给 SubSoundDef.TryPlay 挂 Prefix，只在 grains 为空时跳过（那时原方法只会打一条 Error）。
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            try
            {
                Type t = StartupTypeCache.FindType("Verse.Sound.SubSoundDef");
                if (t == null)
                {
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【73】让路：没找到 Verse.Sound.SubSoundDef，本项跳过。");
                    return;
                }

                resolvedGrainsField = AccessTools.Field(t, "resolvedGrains");
                if (resolvedGrainsField != null)
                {
                    try
                    {
                        resolvedGrainsRef = AccessTools.FieldRefAccess<SubSoundDef, List<ResolvedGrain>>(resolvedGrainsField);
                    }
                    catch (Exception)
                    {
                        resolvedGrainsRef = null;
                    }
                }

                var mi = AccessTools.Method(t, "TryPlay", new[] { StartupTypeCache.FindType("Verse.Sound.SoundInfo") }, null);
                if (mi == null)
                {
                    // 拿不到 TryPlay 就退一步：只按名字找（SoundInfo 类型名可能变）
                    mi = AccessTools.Method(t, "TryPlay", null, null);
                }
                if (mi == null)
                {
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【73】让路：SubSoundDef.TryPlay 找不到（游戏大改？），本项本次无事可做。");
                    return;
                }

                LocalFixesMod.HarmonyInstance.Patch(
                    mi, new HarmonyMethod(typeof(SubSoundGrainsQuietFix).GetMethod(nameof(Prefix),
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)),
                    null, null);

                installed = true;
                Log.Message("[GNH LocalFixes] 已安装【73】空音效静默。它拦的是 1.7 引擎级缺陷："
                    + "Resources.LoadAll 在 Waylith 下对打包音频返回空，导致 AudioGrain_Folder 解析不出颗粒，"
                    + "每次鼠标悬停都刷一条「Cannot play ... No resolved grains」。"
                    + "★ 本项【不恢复声音】—— 那些音效依然不会响，只是不再刷红字。"
                    + "官方修好后本项自动不再触发。");
            }
            catch (Exception ex)
            {
                Log.Error("[GNH LocalFixes] 安装【73】失败（下次会重试）：" + ex);
            }
        }

        // 只拦「resolvedGrains 为空」这一种情况；其余一律放行。
        private static bool Prefix(SubSoundDef __instance)
        {
            try
            {
                if (__instance == null)
                {
                    return true;
                }

                if (resolvedGrainsRef != null)
                {
                    List<ResolvedGrain> list = resolvedGrainsRef(__instance);
                    if (list != null && list.Count == 0)
                    {
                        ExplainOnce();
                        return false;
                    }
                    return true;
                }

                FieldInfo f = resolvedGrainsField;
                if (f == null)
                {
                    return true;   // 字段改名了 → 完全让路
                }

                if (f.GetValue(__instance) is IList fallbackList && fallbackList.Count == 0)
                {
                    ExplainOnce();
                    return false;  // 跳过原方法（它只会 Log.Error）
                }
            }
            catch
            {
                // 判空过程中出任何问题都按「不干预」处理
            }

            return true;
        }

        // 只说明一次：ErrorOnce 按 key 去重，不会自己变成新的刷屏源。
        private static void ExplainOnce()
        {
            Log.WarningOnce("[GNH LocalFixes] 【73】拦下一条「音效解析不出颗粒」。"
                + "根因：1.7（Waylith）的 Resources.LoadAll 对打包音频返回空，"
                + "音频其实就在 Assets.zip 里（已核对 MouseoverButtonCategory_2a~2d.ogg 四个文件）。"
                + "本项已把这条日志静默，但那些音效依然不会响 —— 等官方修复引擎后本项自动失效。"
                + "本条只说明一次。", OnceKey);
        }
    }
}
