// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【75】原版三个「光效覆盖层」的贴图在 1.7 上永久变洋红
    // ==========================================================================
    //
    // 【症状 / 现象】——（也记作「现场」：实机日志长什么样）
    //
    //   2026-12-01 实机日志（每次启动都有，固定 3 条）：
    //
    //     ERROR Collection cannot init: No textures found at path Things/Special/Darklight
    //       at Verse.Graphic_Collection.Init(GraphicRequest req)
    //       at RimWorld.CompDarklightOverlay..cctor()
    //       at Verse.StaticConstructorOnStartupUtility.CallAll()
    //
    //     ERROR ... Things/Special/Fire      ← RimWorld.CompFireOverlay..cctor()
    //     ERROR ... Things/Special/Redlight  ← RimWorld.CompSanguophageMeetingFire..cctor()
    //
    //   表现是地图上的「暗光 / 火焰 / 血族集会红焰」三种覆盖层显示成洋红方块。
    //
    // 【为什么会失败 —— 两层原因叠在一起】
    //
    //   ① **时机太早**：这三个组件把贴图初始化写成了**静态字段初始化器**，
    //      反编译 `.cctor` 得到的就是四条指令：
    //        ldstr "Things/Special/Darklight"
    //        ldsfld Verse.ShaderDatabase.TransparentPostLight
    //        call UnityEngine.Vector2.get_one
    //        call UnityEngine.Color.get_white
    //        call Verse.GraphicDatabase.Get<Graphic_Collection>(…)
    //        stsfld RimWorld.CompDarklightOverlay.DarklightGraphic
    //      而 `[StaticConstructorOnStartup]` 的收尾阶段**早于**资源系统完全就绪。
    //
    //   ② **扩展名对不上**：1.7 的打包资源是 `xxx.png.dds.split`（zstd 分片），
    //      而 `Graphic_Collection.Init` 走的是 `ContentFinder<Texture2D>.GetAllInFolder`，
    //      它依赖的 `TextureExtensions` 初值只有 7 个**单扩展名**
    //      （`.png .jpg .jpeg .tga .bmp .dds .psd`）—— **不含 `.dds.split`**。
    //      所以第一次查询时既没就绪、又匹配不到，`GetAllInFolder` 返回空。
    //
    // 【为什么「失败」会被永久记住】
    //
    //   `Verse.GraphicDatabase.GetInner<T>`（1.7 反编译，逐字）：
    //
    //     if (!allGraphics.TryGetValue(req, out var value))
    //     {
    //         if (!UnityData.IsInMainThread) { Log.ErrorOnce(…); return null; }   // ← 这条不缓存
    //         value = new T();
    //         value.Init(req);              // ← Init 内部报 No textures found，但**不抛异常**
    //         allGraphics.Add(req, value);  // ← 半残对象照样进缓存
    //     }
    //
    //   **注意 `Init` 失败只是打 Error、不抛异常**，所以那个 `subGraphics` 为空的
    //   `Graphic_Collection` 被当成正常结果缓存下来了。之后每次渲染都拿它 → 永久洋红。
    //
    // 【修法 / 怎么修 —— 也就是「本项做什么」】
    //
    //   `LongEventHandler.ExecuteWhenFinished`（所有 Def 与资源都已就绪）里：
    //     1. 读那三个静态字段；
    //     2. 用反射看它的 `subGraphics`（`Graphic_Collection` 里是 protected 字段）
    //        是不是 null / 空 / 全 null；
    //     3. 只对**确实坏掉**的那几个：
    //        a. 把 `GraphicDatabase` 内部缓存里对应的条目清掉（反射 `allGraphics` 字典，
    //           按 `GraphicRequest.path` 匹配删除 —— **不调 `Clear()`**，
    //           那会把全游戏贴图都清掉重载，太慢且会闪）；
    //        b. 重新 `GraphicDatabase.Get<Graphic_Collection>(path, shader, Vector2.one, Color.white)`；
    //        c. 写回静态字段。
    //
    // 【保意图】
    //
    //   ✅ 保意图 —— 三个静态字段的**语义完全不变**（还是「那个路径的 Graphic_Collection」），
    //   只是把它从「Init 失败的半残对象」换成「Init 成功的等价对象」。
    //   不碰任何 Def、不改任何组件的绘制逻辑、不改缓存命中规则。
    //
    // 【失败就安静让路】
    //
    //   · 组件类型找不到（1.6、或将来被删）→ 跳过
    //   · 字段名变了 → 跳过
    //   · 重新 Get 拿到的还是坏的 → 不写回（保持原样，至少不比现在差）
    //   · 全程 try/catch，任何异常都不影响其它两项与游戏启动
    // ==========================================================================
    internal static class VanillaOverlayGraphicRetryFix
    {
        private const string LogTag = "[GNH LocalFixes] 【75】";

        // (组件类型全名, 静态字段名, 贴图路径)
        // 三条参数从 1.7 的 IL 逐条核对过，**完全相同**：
        //   ShaderDatabase.TransparentPostLight + Vector2.one + Color.white
        private static readonly string[][] Targets =
        {
            new[] { "RimWorld.CompDarklightOverlay",          "DarklightGraphic", "Things/Special/Darklight" },
            new[] { "RimWorld.CompFireOverlay",               "FireGraphic",      "Things/Special/Fire"      },
            new[] { "RimWorld.CompSanguophageMeetingFire",    "RedlightGraphic",  "Things/Special/Redlight"  },
        };

        internal static void Install()
        {
            // 资源就绪之后再动手 —— 这是本项的关键，早一步都会拿到同一个坏结果。
            LongEventHandler.ExecuteWhenFinished(Retry);
        }

        /// <summary>
        /// 在 <c>ExecuteWhenFinished</c>（所有资源就绪）之后跑一遍：
        /// 逐个检查三个光效覆盖层的静态字段 <c>Graphic</c>，
        /// 若它的 <c>subGraphics</c> 是空（<c>..cctor</c> 阶段资源没好时 <c>Init</c> 只报错不抛，
        /// 半残对象被 <c>GraphicDatabase</c> 缓存下来了），就清掉那一条缓存再重取、
        /// 拿到好的就写回静态字段。
        /// </summary>
        /// <remarks>
        /// 只清**这一条**缓存（按 <c>GraphicRequest.path</c> 匹配删），不调 <c>GraphicDatabase.Clear()</c> ——
        /// 全清会逼所有贴图重走一遍加载，代价太大且会连带影响别的模组。
        /// 单个目标失败不影响另外两个；三个都找不到（1.6 侧属正常）也会留一行日志。
        /// </remarks>
        private static void Retry()
        {
            LocalFixesMod.SafeLogMessage(LogTag + "开始检查 " + Targets.Length
                + " 个原版光效覆盖层的静态字段（这一步在 ExecuteWhenFinished 里跑）。");
            int found = 0;
            int broken = 0;
            int fixedCount = 0;

            for (int i = 0; i < Targets.Length; i++)
            {
                string[] t = Targets[i];
                try
                {
                    Type type = StartupTypeCache.FindType(t[0]);
                    if (type == null)
                    {
                        continue;   // 1.6、或将来被删 → 安静跳过
                    }
                    FieldInfo field = AccessTools.Field(type, t[1]);
                    if (field == null)
                    {
                        continue;   // 字段改名 → 安静跳过
                    }
                    found++;

                    Graphic current = field.GetValue(null) as Graphic;
                    if (!IsBroken(current))
                    {
                        continue;
                    }
                    broken++;

                    // ① 清掉缓存里那条坏记录（只清这一条，不 Clear 全库）
                    EvictCacheEntry(t[2]);

                    // ② 重新取
                    Graphic good = null;
                    try
                    {
                        // 用**非泛型**重载：`Graphic_Collection` 的构造函数是 protected，
                        // 泛型版 `Get<T>` 要求 `T : Graphic, new()`，编译期就过不去
                        //（CS0310: 必须是具有公共无参数构造函数的非抽象类型）。
                        // 非泛型版直接接收 `Type graphicClass`，绕开这个约束。
                        good = GraphicDatabase.Get(
                            typeof(Graphic_Collection),
                            t[2],
                            ShaderDatabase.TransparentPostLight,
                            Vector2.one,
                            Color.white,
                            Color.white,
                            null);
                    }
                    catch (Exception ex)
                    {
                        LocalFixesMod.SafeLogMessage(LogTag + "重新加载 " + t[2] + " 时抛异常，保持原样："
                            + ex.GetType().Name);
                        continue;
                    }

                    if (IsBroken(good))
                    {
                        // 还是坏的 → 不写回，保持原样（至少不比现在差）
                        continue;
                    }

                    // ③ 写回静态字段
                    field.SetValue(null, good);
                    fixedCount++;
                    LocalFixesMod.SafeLogMessage(LogTag + "已修复 " + t[1] + "（" + t[2] + "）");
                }
                catch (Exception ex)
                {
                    // 单项失败不影响其它两项
                    LocalFixesMod.SafeLogMessage(LogTag + "处理 " + t[0] + " 时抛异常，跳过："
                        + ex.GetType().Name);
                }
            }

            if (found == 0)
            {
                // 【2026-12-01 修 —— 诊断可见性】
                // 原来这里是静默 return，后果是「本项到底跑没跑」完全无法从日志判断 ——
                // 2026-12-01 那次排查里【75】就是零痕迹，白白多花了好几轮。
                // 现在无论成功失败都打一行，哪怕只是「我跑了，但一个目标都没找到」。
                LocalFixesMod.SafeLogMessage(LogTag + "已执行，但三个目标组件一个都没找到" 
                    + "（1.6 侧属正常；1.7 侧若出现这行，说明 AccessTools.TypeByName 失效）。");
                return;
            }

            if (broken == 0)
            {
                // 贴图本来就正常（例如将来官方修好了引擎）→ 什么都不做，但要留一行痕迹。
                LocalFixesMod.SafeLogMessage(LogTag + "检查了 " + found
                    + " 项，subGraphics 都正常，不需要处理。");
                return;
            }

            if (fixedCount > 0)
            {
                LocalFixesMod.SafeLogMessage(LogTag + "原版光效覆盖层贴图重载：检查 " + found
                    + " 项，发现 " + broken + " 项失效，成功修复 " + fixedCount + " 项。"
                    + "这三项是「暗光 / 火焰 / 血族集会红焰」的覆盖层贴图。");
            }
            else
            {
                LocalFixesMod.SafeLogMessage(LogTag + "检查 " + found + " 项，发现 " + broken
                    + " 项失效，但重载后仍然拿不到有效贴图 —— 保持原样（不影响其它功能）。");
            }
        }

        /// <summary>
        /// 「坏掉」的判据：null，或者 `subGraphics` 为 null / 空数组 / 全 null。
        ///
        /// `Graphic_Collection.subGraphics` 在 1.7 里是 **protected** 字段，
        /// 所以只能反射读。读不到就当作「没坏」（宁可漏修，不要误修）。
        /// </summary>
        private static bool IsBroken(Graphic g)
        {
            if (g == null)
            {
                return true;
            }

            Graphic_Collection collection = g as Graphic_Collection;
            if (collection == null)
            {
                return false;   // 不是集合类型 → 本项不负责
            }

            try
            {
                FieldInfo f = AccessTools.Field(typeof(Graphic_Collection), "subGraphics");
                if (f == null)
                {
                    return false;   // 字段改名 → 当作没坏，安静让路
                }
                Array arr = f.GetValue(collection) as Array;
                if (arr == null || arr.Length == 0)
                {
                    return true;
                }
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr.GetValue(i) != null)
                    {
                        return false;   // 只要有一帧是好的，就当它没坏
                    }
                }
                return true;   // 全 null
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 从 `GraphicDatabase` 的私有缓存里删掉 path 匹配的那一条。
        ///
        /// **不调 `GraphicDatabase.Clear()`** —— 那个是 public，但会把全游戏贴图
        /// 都清掉重载，代价太大（首帧卡死 + 显存抖动）。这里只精准删一条。
        ///
        /// `allGraphics` 是 `Dictionary<GraphicRequest, Graphic>`，
        /// `GraphicRequest` 是 struct、没有公开的 path 访问器 →
        /// 用反射逐条读它的 `path` 字段来匹配。
        /// </summary>
        private static void EvictCacheEntry(string path)
        {
            try
            {
                FieldInfo cacheField = AccessTools.Field(typeof(GraphicDatabase), "allGraphics");
                if (cacheField == null)
                {
                    return;
                }
                System.Collections.IDictionary dict =
                    cacheField.GetValue(null) as System.Collections.IDictionary;
                if (dict == null)
                {
                    return;
                }

                // 先收集要删的键（不能边遍历边删）
                var toRemove = new System.Collections.Generic.List<object>();
                foreach (object key in dict.Keys)
                {
                    if (key == null)
                    {
                        continue;
                    }
                    FieldInfo pathField = AccessTools.Field(key.GetType(), "path");
                    if (pathField == null)
                    {
                        break;   // 结构变了 → 整体放弃，交给上层「拿不到就保持原样」
                    }
                    string keyPath = pathField.GetValue(key) as string;
                    if (string.Equals(keyPath, path, StringComparison.OrdinalIgnoreCase))
                    {
                        toRemove.Add(key);
                    }
                }
                for (int i = 0; i < toRemove.Count; i++)
                {
                    dict.Remove(toRemove[i]);
                }

                if (toRemove.Count > 0)
                {
                    LocalFixesMod.SafeLogMessage(LogTag + "已从 GraphicDatabase 缓存清掉 "
                        + toRemove.Count + " 条「" + path + "」的旧记录。");
                }
            }
            catch (Exception)
            {
                // 缓存结构变了 → 安静放弃。上层会因为「重 Get 还是坏的」而不写回，
                // 结果与不做本项一样，不会更差。
            }
        }
    }
}
