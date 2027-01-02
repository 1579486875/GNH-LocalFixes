// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【72】Graphic_Appearances 的 subGraphics 变全 null → 每次渲染抛 NRE
    //       → TPS 归零、地图上出现洋红方块（实测诱因：模组贴图被转成裸 .dds，Waylith 读不出来）
    // ==========================================================================
    //
    // 【① 症状（2026-11-29 实机，18 MB 日志为证）】
    //
    //   2026-11-29 17:27:37 → 17:27:53 这 **16 秒**里刷出 **1,078 条**
    //     `Exception printing Wall#### at (x, 0, z): System.NullReferenceException`
    //   玩家截图同一时刻 **TPS 0.0（2389.67 ms/tick）**、FPS 1、地图上有洋红方块。
    //   （`Wall####` 不是 defName 带数字 —— `Thing.ToString()` 是 `defName + thingIDNumber`，
    //     1,078 条其实是同一个 `Wall` def 的 539 个实例，各抛 2 次。）
    //
    //   同一局里还有 **450 个音效**（原版 SoundDef 共 1,212 个，37%）报
    //     `no resolvedGrains` —— 两条是**同一个根因**，见下。
    //
    // 【② 根因链（每条都有反编译或实测证据）】
    //
    //   ① 原版 `Wall` 的 graphicClass 就是 `Graphic_Appearances`：
    //        Data/Core/Defs/ThingDefs_Buildings/Buildings_Structure.xml
    //        `<texPath>Things/Building/Linked/Wall</texPath>`
    //        `<graphicClass>Graphic_Appearances</graphicClass>`
    //      —— **不是任何模组改的**。
    //
    //   ② `Verse.Graphic_Appearances.Init()` 靠这个填 subGraphics：
    //        Texture2D t = ContentFinder<Texture2D>.GetAllInFolder(text)
    //                        .Where(x => x.name.EndsWith(stuffAppearance.defName))
    //                        .FirstOrDefault();
    //      然后 `if (subGraphics[n] == null) subGraphics[n] = subGraphics[Smooth.index];`
    //      —— 如果 Smooth 自己也是 null，这个兜底等于把 null 填成 null。
    //
    //   ③ `Verse.Graphic_Appearances.MatSingle` 是**一行**：
    //        public override Material MatSingle => subGraphics[StuffAppearanceDefOf.Smooth.index].MatSingle;
    //      subGraphics[Smooth] 为 null 时必抛 NRE。
    //
    //   ④ `Verse.ContentFinder<T>.GetAllInFolder` 对原版资源走的是
    //        Resources.LoadAll<T>(GenFilePaths.ContentPath<T>() + folderPath);
    //      而 1.7（Waylith）用 UnityStubs 模拟 Unity 的 Resources API ——
    //      **这个「按文件夹批量加载」在 Waylith 下返回空**。
    //
    //   ⑤ 反证「不是资源缺失」：`Assets.zip`（244 MB）里确实有
    //        Resources/Textures/Things/Building/Linked/Wall/Wall_Atlas_Smooth.psd.dds.split   （68,468 B）
    //        Resources/Textures/Things/Building/Linked/Wall/Wall_Atlas_Bricks.psd.dds.split
    //        Resources/Textures/Things/Building/Linked/Wall/Wall_Atlas_Planks.psd.dds.split
    //      路径 `Textures/Things/Building/Linked/Wall` 与 Init() 拼出来的完全一致；
    //      `Wall_Atlas_Smooth`.EndsWith("Smooth") 也成立 —— **逻辑全对，是 API 不干活**。
    //
    //   ⑥ 音效那条完全同源：`AudioGrain_Folder.GetResolvedGrains` 也是遍历
    //        `ContentFinder<AudioClip>.GetAllInFolder(clipFolderPath)`
    //      —— 同一个失效的 API。所以这也是「UI 悬停、建筑破坏、子弹命中等音效没声音」的原因。
    //
    //   **结论（2026-11-29 19:37 按玩家实机结果订正）**：
    //     我最早把根因判成「1.7 引擎的 Resources.LoadAll 失效」，**那个判断是错的** ——
    //     玩家把「贴图优化」生成的 .dds 全部清掉之后，问题立刻消失。
    //
    //     真实机制：模组目录里的同名贴图**同时存在 .dds 与原 .png**
    //     （实测 蚂蚁战争种族 roo.antyracemod 的
    //       Cont/Textures/Things/Building/Linked/Wall/Wall_Atlas_Refleum.dds 68,448 B
    //       与同名 .png 92,969 B 并存），Waylith 读那张裸 .dds 读不出来，
    //     原 .png 又排在它后面 → GetAllInFolder 拿到的纹理名为空/不匹配 →
    //     subGraphics 全 null → MatSingle 必抛 NRE。
    //
    //     所以这是「第三方贴图优化工具产出的 .dds 与 1.7 引擎不兼容」，
    //     既不是原版缺陷，也不是任何模组作者的错。
    //     Resources.LoadAll 那条分析保留在上面，作为「原版回退也可能不可用」的第二顺位解释 ——
    //     但按实测，它不是这次的主因。
    //
    // 【③ 那这一项做什么 —— 只兜崩溃，不假装修好了】
    //
    //   本项**不恢复贴图**（恢复不了：贴图在 zip 里，但读它的 API 坏了）。
    //   它只做一件事：**让 NRE 不再抛出去**，从而
    //     · TPS 从 0.0 恢复（每帧不再走一遍异常栈展开 + 日志写入）
    //     · 日志不再每帧涨几十 KB
    //   代价：那些建筑仍然显示为洋红方块（`BaseContent.BadMat`）。
    //   **这一点必须如实写在设置界面的说明里，不许说成"修好了贴图"。**
    //
    //   为什么不改 `Init()` 去用单文件 `ContentFinder<Texture2D>.Get(...)` 兜底：
    //     实测同一局里 `Could not load Texture2D at 'UI/Icons/Language'` 也报了 ——
    //     **单文件 Get 在这台机器上同样可能失败**，而且 `Init()` 阶段拿不到
    //     「哪个子图对应哪个 StuffAppearance」的完整信息，硬拼路径会造出一堆错图。
    //     留一条「找不到就交回原逻辑」的路，比猜一条路径安全。
    //
    // 【④ 自动让路】
    //
    //   · Finalizer **只在真的抛 NullReferenceException 时才动作** ——
    //     官方哪天把 `Resources.LoadAll` 修好了，这里就永远不触发，一个字都不用改。
    //   · 其余异常（不是 NRE）**原样往上抛**，不吞。
    //   · 吞掉时只记 **一次** 说明（`Log.ErrorOnce`），不会变成新的刷屏源。
    // ==========================================================================
    internal static class GraphicAppearancesNreFix
    {
        private static bool installed;

        // 记「已经说明过一次」用的稳定 key。取 ASCII "GNHg" = 0x474E4867 ——
        // 必须是常量，否则每次算出来的 ErrorOnce 去重键都会变，等于没去重。
        private const int ErrorOnceKey = 0x474E4867;

        // 安装入口：给 Graphic_Appearances 的 4 个成员挂 Finalizer，只吞 NRE。
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            try
            {
                Type t = StartupTypeCache.FindType("Verse.Graphic_Appearances");
                if (t == null)
                {
                    // 不报错：这个类在原版里一直存在，走到这里说明游戏大改，静默让路。
                    installed = true;
                    Log.Message("[GNH LocalFixes] 【72】让路：没找到 Verse.Graphic_Appearances，本项跳过。");
                    return;
                }

                int n = 0;
                n += TryPatch(t, "get_MatSingle", nameof(MatFinalizer), new Type[0]);
                n += TryPatch(t, "MatAt", nameof(MatFinalizer),
                              new[] { typeof(Rot4), typeof(Thing) });
                n += TryPatch(t, "MatSingleFor", nameof(MatFinalizer), new[] { typeof(Thing) });
                n += TryPatch(t, "DrawWorker", nameof(VoidFinalizer),
                              new[] { typeof(Vector3), typeof(Rot4), typeof(ThingDef),
                                      typeof(Thing), typeof(float) });

                installed = true;
                if (n == 0)
                {
                    Log.Message("[GNH LocalFixes] 【72】让路：Graphic_Appearances 的四个成员一个都没找到"
                        + "（游戏大改？），本项本次无事可做。");
                    return;
                }

                Log.Message("[GNH LocalFixes] 已安装【72】Graphic_Appearances 空引用兜底（" + n
                    + " 个成员）。它拦的是「贴图读不出来 → subGraphics 全 null → 每次渲染抛 NRE」这种情况（实测主因：模组贴图被转成裸 .dds 后 1.7 读不出）。"
                    + "★ 本项【不恢复贴图】（那些建筑仍显示为洋红方块），只把 NRE 兜住，"
                    + "让 TPS 从 0.0 恢复、日志不再每帧增长。贴图要等官方修好引擎。"
                    + "官方修好后本项自动不再触发。");
            }
            catch (Exception ex)
            {
                Log.Error("[GNH LocalFixes] 安装【72】失败（下次会重试）：" + ex);
            }
        }

        // 给一个成员挂 Finalizer；找不到目标方法就返回 0（这是它自己的让路方式）。
        private static int TryPatch(Type t, string name, string finalizerName, Type[] args)
        {
            var mi = AccessTools.Method(t, name, args, null);
            if (mi == null)
            {
                return 0;
            }

            var fin = AccessTools.Method(typeof(GraphicAppearancesNreFix), finalizerName, null, null);
            if (fin == null)
            {
                return 0;
            }

            LocalFixesMod.HarmonyInstance.Patch(mi, null, null, null,
                new HarmonyMethod(fin));
            return 1;
        }

        // ── 返回 Material 的三个成员共用 ──
        private static Exception MatFinalizer(Exception __exception, ref Material __result)
        {
            if (!(__exception is NullReferenceException))
            {
                return __exception;   // 不是 NRE → 原样往上抛
            }

            __result = BaseContent.BadMat;
            ExplainOnce();
            return null;              // 吞掉
        }

        // ── DrawWorker 返回 void ──
        private static Exception VoidFinalizer(Exception __exception)
        {
            if (!(__exception is NullReferenceException))
            {
                return __exception;
            }

            ExplainOnce();
            return null;
        }

        // 只说明一次：ErrorOnce 按 key 去重，不会自己变成新的刷屏源。
        private static void ExplainOnce()
        {
            // ErrorOnce 按 key 去重：同一局只说明一次，不会自己变成刷屏源。
            // 用 Warning 而不是 Error —— 它是「已被兜住」的状态，不是新错误。
            Log.WarningOnce("[GNH LocalFixes] 【72】拦下一次 Graphic_Appearances 空引用。"
                + "根因：Graphic_Appearances 的 subGraphics 为 null（最常见诱因是贴图被转成裸 .dds 后 1.7 读不出来）。"
                + "本项已把 NRE 兜住，TPS 不会再被它拖到 0；但那些建筑仍显示为洋红方块，"
                + "等官方修复引擎后本项自动失效。本条只说明一次。", ErrorOnceKey);
        }
    }
}
