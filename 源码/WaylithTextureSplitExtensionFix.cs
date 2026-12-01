// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niuang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【76】给 Waylith 的纹理扩展名列表补上 `.split`，修掉「多帧贴图全变洋红」
    // ==========================================================================
    //
    // 【现象】
    //
    //   地图上的**污渍 / 雕塑 / 废墟 / 光效**显示成洋红方块，
    //   日志里每次启动约 180 条：
    //
    //     ERROR Collection cannot init: No textures found at path Things/Filth/Spatter
    //     ERROR Collection cannot init: No textures found at path Things/Building/Art/SculptureGrand
    //     ERROR Collection cannot init: No textures found at path Things/Special/Darklight
    //     …
    //
    //   受影响的**只有**「多帧贴图」（`Graphic_Collection`）与「随机贴图」（`Graphic_Random`），
    //   草地、树、花、建筑、角色这些**单张贴图全部正常**。
    //
    // 【根因（1.7 反编译逐字核对）】
    //
    //   ① `Waylith.Resources..cctor` 里：
    //
    //        TextureExtensions = new string[] {
    //            ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".dds", ".psd"     // ← 7 个，**不含 .split**
    //        };
    //
    //      而原版 `Assets.zip` 里的贴图文件名是 `SpatterA.psd.dds.split` ——
    //      `Path.GetExtension()` 取到的是 **".split"**，不在那 7 个里。
    //
    //   ② `Waylith.Resources.LoadAllExtensionsFor(Type)`：
    //
    //        if (requestedType == typeof(Texture2D)) return TextureExtensions;   // ← 就是这个列表
    //
    //   ③ `Verse.Resources.LoadAll<Texture2D>(folderPath)` 用这个列表过滤 →
    //      **所有 `.dds.split` 都被跳过** → 返回空数组。
    //
    //   ④ `ContentFinder<T>.GetAllInFolder(folderPath)` 的原版 Resources 分支就是第 ③ 步，
    //      返回空之后 `Graphic_Collection.Init` 填不出 `subGraphics`，
    //      于是 `Log.Error("Collection cannot init: No textures found at path …")`。
    //
    //   ⑤ 渲染时 `subGraphics[i].MatSingle` 抛 `NullReferenceException`，
    //      被【72】的 Finalizer 兜住、返回 `BaseContent.BadMat` ——
    //      **那就是屏幕上的洋红方块**。
    //
    //   （顺带印证：`Waylith.Resources.LoadFileBackedResource` 的 catch 分支里
    //     `Texture2D.CreatePlaceholder(name, new Color32(255, 0, 255, 255))`
    //     —— 同一个洋红色号。）
    //
    // 【为什么单张贴图没事】
    //
    //   `ContentFinder<T>.Get(path)` 走的是 `Waylith.Resources.FindFile(path, TextureExtensions)`
    //   —— 同样的 7 个扩展名。但**单张贴图的路径本身不带扩展名**（如 `Things/Plant/TreeOak`），
    //   `FindFile` 会依次尝试 `TreeOak.png` / `TreeOak.psd` / …，
    //   而 `Assets.zip` 里那张叫 `TreeOak.png.dds.split` ——
    //   **`FindFile` 里还有一条「裸名 + 已知扩展名」的兜底**（`includeBareIfHasExtension`），
    //   所以它能命中。**而 `LoadAll` 是纯扩展名过滤，没有这条兜底。**
    //
    // 【本项做什么】
    //
    //   在 `LongEventHandler.ExecuteWhenFinished`（所有资源就绪）里，
    //   用反射把 `Waylith.Resources.TextureExtensions` 这个 `string[]` **换成一个新数组**，
    //   在原有 7 个之后**追加 `".split"`**。
    //
    //   为什么是「换数组」而不是「改元素」：
    //   `string[]` 长度固定，追加必须新建。而 `TextureExtensions` 是 `private static` 字段，
    //   反射写入即可 —— **它是静态字段、没有 readonly，可以整体替换**。
    //
    //   为什么这样就能读：`LoadFileBackedResource` 找到文件后调
    //   `Texture2D.LoadFromFile(text)`，而 `.dds.split` 的**前 4 字节是 `DDS `**
    //   （实测 `44 44 53 20`，紧接着 `0x7C` = 124 字节的标准 DDS header），
    //   **它本身就是一份合法的裸 DDS 文件**，只是文件名多了 `.split` 后缀。
    //
    // 【保意图 / 失败就安静让路】
    //
    //   · 只**追加**一个扩展名，不动原有 7 个 → 原有行为完全不变
    //   · 找不到 `Waylith.Resources` 或 `TextureExtensions` → 打一行日志、什么都不做
    //   · 1.6（Unity Mono）没有 `Waylith.Resources` → 自动跳过，**对 1.6 零影响**
    //   · 全流程 try/catch，任何异常都不影响其它补丁
    // ==========================================================================
    internal static class WaylithTextureSplitExtensionFix
    {
        private const string LogTag = "[GNH LocalFixes] 【76】";
        private const string MethodName = "AddSplitExtension";

        internal static void Install()
        {
            // 必须在资源就绪之后 —— 太早的话 Textures 还没建索引。
            LongEventHandler.ExecuteWhenFinished(Apply);
        }

        /// <summary>
        /// 把 ".split" 追加进 `Waylith.Resources.TextureExtensions`。
        /// 幂等：已经是 9 个（含 .split）就直接返回。
        /// </summary>
        private static void Apply()
        {
            try
            {
                Type resType = AccessTools.TypeByName("Waylith.Resources");
                if (resType == null)
                {
                    // 1.6 侧正常走这条：没有 Waylith，本项什么都不做。
                    return;
                }

                FieldInfo f = AccessTools.Field(resType, "TextureExtensions");
                if (f == null)
                {
                    LocalFixesMod.SafeLogMessage(LogTag + "让路：Waylith.Resources 里没有 TextureExtensions 字段。");
                    return;
                }

                string[] current = f.GetValue(null) as string[];
                if (current == null)
                {
                    LocalFixesMod.SafeLogMessage(LogTag + "让路：TextureExtensions 为 null。");
                    return;
                }

                // 幂等 + 已经包含就跳过
                for (int i = 0; i < current.Length; i++)
                {
                    if (string.Equals(current[i], ".split", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }

                string[] extended = new string[current.Length + 1];
                Array.Copy(current, extended, current.Length);
                extended[current.Length] = ".split";
                f.SetValue(null, extended);

                LocalFixesMod.SafeLogMessage(LogTag + "已给 Waylith 的纹理扩展名补上 \".split\"（"
                    + current.Length + " → " + extended.Length + " 项）。"
                    + "作用：`Resources.LoadAll` 不再跳过原版 Assets.zip 里的 `.dds.split`，"
                    + "污渍/雕塑/废墟/光效这些多帧贴图不再显示成洋红方块。"
                    + "原数组内容和顺序完全不变，只是追加了一项。");
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogMessage(LogTag + "让路：改扩展名列表时抛异常（"
                    + ex.GetType().Name + "），本项不生效，其它修复不受影响。");
            }
        }
    }
}
