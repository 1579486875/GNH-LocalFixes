// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 本补丁包「全部可开关修复项」的元数据表。
    // ==========================================================================
    //
    // 【这张表是干什么的】
    //
    //   把「有哪些修复项、显示成什么名字、属于哪一类、对应哪个补丁类」集中在一处。
    //   设置界面（LocalFixesMod.DoSettingsWindowContents）直接遍历它生成控件，
    //   LocalFixesMod.IsFixEnabled() 也用它做校验。
    //
    // 【为什么不让每个补丁自己带开关信息】
    //
    //   因为界面在一个地方画、安装点在另一个地方查，
    //   两处必须看到**同一份**清单 —— 否则「界面上有、实际没接线」这种
    //   「开关是假的」的问题永远不会被发现。集中一处，加项时漏了立刻就看得出来。
    //
    // 【加一个新开关要动哪几处】（照这个顺序做，一处都不能少）
    //   1. 本文件的 All 数组加一条（Id / Group / Label / Desc，Harmony 补丁类还要填 PatchClassName）；
    //   2. 安装点：TryInstall 调用改成带 Id 的重载；若是 [StaticConstructorOnStartup] 装的，
    //      在那个类的静态构造里加一句 IsFixEnabled 判断；
    //   3. Languages\ChineseSimplified\Keyed\GNH_LocalFixes.xml 加 Label / Desc 两个键；
    //   4. Languages\English\Keyed\GNH_LocalFixes.xml 加同样两个键（英文）。
    //
    // 【Id 是配置文件里的键名，定下来就别改】
    //
    //   它会被写进 <配置目录>\Config\ModSettings\GNH.LocalFixes.xml。
    //   改 Id = 老玩家的那一条开关状态被丢弃（不会崩，会退回「默认开启」）。
    //
    // 【缺省值一律是「开启」】
    //
    //   查不到记录时按开启处理（见 GNHLocalFixesSettings.IsOn）。
    //   这样老配置升级上来、以及将来新增的项，默认都是修着的 ——
    //   本补丁包的定位就是「装上就别管」，默认关闭会让玩家莫名其妙地继续崩。
    internal static class FixToggles
    {
        // 界面上的分节标题。**值是语言键**，不是显示文本 ——
        //   界面上走 Translated(键, GroupFallback(键)) 取词。
        //
        // 为什么用键而不是直接写中文（2026-10-12 复审改正）：
        //   原先这四个常量直接写中文，而 About.xml / README 都声称「设置界面中英双语」。
        //   实际效果是：英文客户端里 35 个开关的标题与说明都是英文，
        //   四个分组小标题却仍是中文 —— 宣称与实现不符。
        //   现在四个标题各有一个语言键，取不到时才回退到 GroupFallback() 里的中文。
        //
        // 顺序有意义：越靠前越是「不修就会崩」的项，界面按这个顺序分节。
        // 诊断工具单独成组，并且排在**最前面**（2026-11-05 用户要求）。
        //
        // 为什么单独一组：它不是修复项，默认关闭，玩家没有排查需求时本不该被它打扰；
        // 但真要排查时，位置必须一眼能找到 —— 埋在一长串「我修了什么」的末尾，
        // 等于让人翻三次才找到那个「帮我看看哪里坏了」的开关。
        internal const string GroupDiagnostics = "GNH_LocalFixes_Group_Diagnostics";
        internal const string GroupCrash = "GNH_LocalFixes_Group_Crash";
        internal const string GroupSpam = "GNH_LocalFixes_Group_Spam";
        internal const string GroupCompat = "GNH_LocalFixes_Group_Compat";
        internal const string GroupBehaviour = "GNH_LocalFixes_Group_Behaviour";
        internal const string GroupAdvanced = "GNH_LocalFixes_Group_Advanced";
        internal const string GroupXmlPatches = "GNH_LocalFixes_Group_XmlPatches";

        /// <summary>
        /// 分组键 → 取不到翻译时显示的中文。
        /// 语言文件丢了、或将来新增分组忘了加键时，界面上至少是一句能看懂的中文，
        /// 而不是把 "GNH_LocalFixes_Group_Xxx" 这种机器串画出来。
        /// </summary>
        internal static string GroupFallback(string groupKey)
        {
            if (groupKey == GroupDiagnostics) return "诊断工具（默认关闭）";
            if (groupKey == GroupCrash) return "崩溃与卡死";
            if (groupKey == GroupSpam) return "日志刷屏";
            if (groupKey == GroupCompat) return "兼容与判定";
            if (groupKey == GroupBehaviour) return "行为与设置";
            if (groupKey == GroupAdvanced) return "性能剖析（默认关闭）";
            if (groupKey == GroupXmlPatches) return "XML 补丁（可单独关闭）";
            return groupKey;
        }

        /// <summary>
        /// 这一项的**出厂默认值是不是「关」**。
        ///
        /// <para>
        /// 默认关的只有两类：一类关掉的是**游戏自带的功能**
        /// （deepProfilerQuiet 的性能剖析），值不值得关该由玩家自己决定；
        /// 另一类是**诊断工具**（ew2TranspilerProbe），它不修任何东西、只多打几段日志，
        /// 没有排查需求的人没必要替这事儿付日志噪声。
        /// 其余各项修的都是「模组写错导致的毛病」，默认开着才是对的。
        /// </para>
        ///
        /// <para>
        /// ⚠ 这个判断**只有这一处**：`GNHLocalFixesSettings.IsOn()`（玩家没存过这一项时）
        /// 与 `LocalFixesMod.IsFixEnabled()`（设置还没读出来时）都调它。
        /// 千万别在别的文件里再写一份 id 字符串 —— 一旦两边写岔，
        /// 现象是「界面上显示关着，实际却装上了」，而日志里看不出任何异常。
        /// </para>
        /// </summary>
        /// <summary>
        /// 这一项是不是「诊断/取证」类 —— 供 `allDiagnostics` 总控用。
        ///
        /// <para>
        /// **`allDiagnostics` 自己不在这个集合里**，否则它会把自己也算进去，变成自引用。
        /// </para>
        /// </summary>
        internal static bool IsDiagnostic(string id)
        {
            // 【2026-11-15 订正】原来只列了三个，**漏了 `rjwOrgasmProbe`**。
            // 后果就是用户看到的现象：界面上勾了「全部诊断一起开」，
            // 「RJW 高潮取证」那一条仍然是叉 —— 因为总控只翻那三个。
            // 这也是「诊断组一共 4 个、总控只管 3 个」的根因。
            // 以后往诊断组加项目，**必须同时改这里**，否则又会出现"总控管不到它"。
            return string.Equals(id, "ew2TranspilerProbe", StringComparison.Ordinal)
                || string.Equals(id, "pawnGenDeathProbe", StringComparison.Ordinal)
                || string.Equals(id, "parsedIntLocator", StringComparison.Ordinal)
                || string.Equals(id, "rjwOrgasmProbe", StringComparison.Ordinal)
                // 【探针-图集】同样是只读取证：只打一次日志、不改任何东西。
                || string.Equals(id, "texAtlasProbe", StringComparison.Ordinal)
                // 【衣物层探针】2026-12-18 订正：原来只登记了 IsDefaultOff，漏进本集合，
                // 导致总控只翻前五个、它始终不跟随；成员必须与 GroupDiagnostics 除总控外的子项一致。
                || string.Equals(id, "apparelLayerProbe", StringComparison.Ordinal);
            // 【2026-11-13 订正】这里**绝不能**把 `allDiagnostics` 算进来。
            // 上一版写了 `|| string.Equals(id, "allDiagnostics", …)`，与上面那段
            // 「allDiagnostics 自己不在这个集合里」的注释直接矛盾。
            // 后果不是自引用死循环，而是一条更隐蔽的路径：
            //   IsDefaultOff 里没有 allDiagnostics → settings.IsOn("allDiagnostics") 默认 true
            //   → 当时那条「总控开就抬成 true」对三个诊断全部命中
            //   → **三个诊断在出厂状态下全部生效**，与 About/界面写的「默认关闭」相反。
            // 本轮实机日志里在跑就是它：设置文件里根本没有 parsedIntLocator 这一项。
            //
            // 【2026-11-16 更新】那条「抬升」已经在 LocalFixesMod.IsFixEnabled 里**删掉了**
            // （它导致界面「总控空着、下面四条全勾」，表现为「点了没反应，再点一次才全关」）。
            // 现在 `allDiagnostics` 仍要留在 IsDefaultOff 里 —— 否则它的出厂默认会变成 true，
            // 而界面/About 都写着「默认关闭」。这条约束与抬升是否存无关，独立成立。
        }

        // 出厂默认值 = **不在**这个函数里（返回 true 就是「默认关闭」）。两条硬约束：
        // ① `GroupDiagnostics` 整组 + `deepProfilerQuiet` 必须**全部**登记 —— 界面与 About
        //    都把「诊断工具」「性能剖析」写成「默认关闭」，漏一个那一项出厂就是开着的
        //    （`rjwOrgasmProbe` 就漏过一次，2026-11-16 补上；`pawnGenDeathProbe` 更早也漏过一次）；
        // ② `allDiagnostics` 也必须登记 —— 总控的出厂默认值就是它的 `!IsDefaultOff`，
        //    删了它总控会默认亮起来，而说明书写着「默认关闭」。
        // 自查脚本：`tools/check-default-off.py`（按组 + 标签里的「默认关闭」双向核对）。
        internal static bool IsDefaultOff(string id)
        {
            return string.Equals(id, "deepProfilerQuiet", StringComparison.Ordinal)
                || string.Equals(id, "ew2TranspilerProbe", StringComparison.Ordinal)
                // 【53】的取证探头：2026-11-12 加它时漏登记，于是默认是**开着**的，
                // 每局往日志里最多写 24 条 ERROR，而 About 与界面都写着「默认关闭」——
                // 文档与实现不一致。它与 ew2TranspilerProbe 同属「只读取证」，
                // 没有排查需求时不该打扰任何人。
                || string.Equals(id, "pawnGenDeathProbe", StringComparison.Ordinal)
                // 与上面几个同属「只读取证」：它给日志加行、
                // 不改变任何加载结果，没有排查需求时不该打扰任何人。
                || string.Equals(id, "parsedIntLocator", StringComparison.Ordinal)
                // 【2026-11-16 补】RJW 高潮取证同属「只读取证」，界面上明写「默认关闭」，
                //   但这里原先**漏登记** → 出厂默认是开着的，每局都会往日志里写取样行。
                //   与 pawnGenDeathProbe 当初同一个错法（那次也是漏登记），一并补齐。
                //   【自查口径】`GroupDiagnostics` 里的**每一项**都必须出现在这个函数里 ——
                //   界面与 About 都把整组宣传成「默认关闭」，漏一个就是文档骗人。
                || string.Equals(id, "rjwOrgasmProbe", StringComparison.Ordinal)
                // 【探针-图集】与上面几个同属「只读取证」：界面上明写「默认关闭」，
                // 这里必须登记，否则出厂默认就是开着的（`pawnGenDeathProbe` 与
                // `rjwOrgasmProbe` 都各漏登记过一次，症状是"文档写着默认关、实际开着"）。
                || string.Equals(id, "texAtlasProbe", StringComparison.Ordinal)
                // 【衣物层探针】2026-12-05 新增。与其他诊断同样处理：界面写「默认关闭」，
                // 这里必须登记，否则出厂就是开着的（上面三个都各漏过一次）。
                // 它只在 CanWearTogether 判 false 时才输出，但那本身就是一局几十次的量，
                // 不排查时没必要付这份日志。
                || string.Equals(id, "apparelLayerProbe", StringComparison.Ordinal)
                // 【2026-11-13 订正】总控自己也要默认关。
                // 少了这一条，当时那条「总控开 → 三个诊断视为开」的抬升
                // 会在**出厂默认**下全部命中 —— 三个诊断全开，而界面写着「默认关闭」。
                // 【2026-11-16】抬升已删，但这条**仍然必须保留**：
                // 总控的出厂默认值就是它的 `!IsDefaultOff`，删了它总控会默认亮起来。
                || string.Equals(id, "allDiagnostics", StringComparison.Ordinal);
        }

        internal sealed class Entry
        {
            /// <summary>稳定的 Id，同时是配置文件里的键名与语言键的后缀。</summary>
            internal readonly string Id;

            /// <summary>界面分节标题。</summary>
            internal readonly string Group;

            /// <summary>界面上的标题（取不到翻译时的中文回退）。</summary>
            internal readonly string Label;

            /// <summary>界面上的说明文字（取不到翻译时的中文回退）。</summary>
            internal readonly string Desc;

            /// <summary>
            /// 若本项是带 [HarmonyPatch] 的补丁类，这里填它的完整类型名；
            /// 否则为 null。LocalFixesMod.InstallPatchClass 靠它反查开关。
            /// </summary>
            internal readonly string PatchClassName;

            /// <summary>
            /// 若本项对应 Patches\ 下的某个 XML 补丁文件，这里填**文件名**（含 .xml）。
            /// 由 XmlPatchGate 在运行时按 PatchOperation.sourceFile 的文件名匹配，
            /// 匹配到且本项被关掉时，跳过那一条补丁。为 null 表示不是 XML 补丁项。
            /// </summary>
            internal readonly string XmlPatchFile;

            internal Entry(string id, string group, string label, string desc,
                string patchClassName = null, string xmlPatchFile = null)
            {
                Id = id;
                Group = group;
                Label = label;
                Desc = desc;
                PatchClassName = patchClassName;
                XmlPatchFile = xmlPatchFile;
            }
        }

        // ======================================================================
        // 全部开关（顺序即界面顺序）
        // ======================================================================
        internal static readonly Entry[] All = new Entry[]
        {
            // ---------------- 诊断工具（默认关闭；只读取证，不修任何问题，因此不占修复编号） ----------------
new Entry("allDiagnostics", GroupDiagnostics,
                "全部诊断一起开（总控，默认关闭）",
                "问题：逐个开关诊断探针太麻烦。\n本项：一键全开或全关所有诊断探针（含衣物层探针）；子项全部开启时总控自动勾选。", null),

            new Entry("rjwOrgasmProbe", GroupDiagnostics,
                "RJW 高潮取证（默认关闭）",
                "问题：高潮节奏异常时缺少当时的数值，难以判断哪一环算错。\n本项：只读取证，在高潮链路三处记录输入与结果，每种至多 15～40 条。", "RjwOrgasmDiagProbe.Install"),

            new Entry("parsedIntLocator", GroupDiagnostics,
                "定位「Parsed X as int」的来源（默认关闭）",
                "问题：部分「Parsed X as int」警告只有字段名，缺少来源文件。\n本项：只读诊断，在小数误写到整数字段时同时记录当前 XML 文件名。", "GNH.LocalFixes.ParsedIntLocatorDiagnostic"),

            // 本项是**纯只读勘探**，不修任何东西 —— 所以它不占修复编号。
            new Entry("ew2TranspilerProbe", GroupDiagnostics,
                "详细错误勘探（默认关闭）",
                "问题：开火等路径闪退且日志无报错时，难以判断哪个 transpiler 改错了位置。\n本项：只读取证，列出目标方法的全部 transpiler 及顺序；须重启游戏生效。"),

            // 它与本组其它三项的分工：那三项记录「算出了什么」，它记录「为什么被判死」。
            // 结论直接喂给【53】（世界生成期装义体被误判死亡）与【60】（Just A Flesh Wound 重算），
            // 那两条就是按它抓到的日志定下来的修法 —— 先取证、再加刀。
            new Entry("pawnGenDeathProbe", GroupDiagnostics,
                "世界生成期死亡取证（默认关闭）",
                "问题：派系领袖反复生成失败时缺少现场数据。\n本项：只读取证，把被判定死亡的新生殖民者的种族、派系、Hediff 与死亡判据写入日志，每进程最多 24 条。"),

            // 它与上面几项的分工：那几项查「某个具体症状为什么出现」，
            // 这一项查「1.7 的资源系统在什么时候才真正可用」—— 是所有洋红贴图问题的公共前提。
            new Entry("texAtlasProbe", GroupDiagnostics,
                "贴图图集断点探针（默认关闭）",
                "问题：1.7 多图集贴图读取失败时，难以区分是加载过早还是枚举链断裂。\n本项：资源就绪后只读取证一次，记录目录、贴图数量与索引并给出判读；搜索日志「【探针-图集】」。"),

            // 【衣物层探针】2026-12-05：日志里 41 条「generated with apparel that cannot be worn together」
            // 全是「围裙 + 短裙」，但磁盘上 VAE_Apparel_Apron 的 layers 是 ['Middle']、
            // VAE_Apparel_Skirt 是 ['OnSkin'] —— 按 CanWearTogether 的逻辑，第一关「找共同层」
            // 找不到就直接 return true，根本不该报。整条继承链也没有 layers 节点，
            // 不存在「父模板把 OnSkin 污染给子类」这回事。
            // 所以**运行时的值一定和磁盘上的不一样**，而日志只打 label，看不到 defName 与 layers。
            // 本项只在判定失败时打一条，把两件的运行时 layers / bodyPartGroups / interfering 全打出来。
            //
            // ★ 默认**关闭**（遵守「诊断组一律默认关」的约定，check-default-off.py 会核这一条）。
            //   要查那 41 条时需要手动打开：选项 → 模组设置 → 多模组红字修复补丁 → 诊断工具。
            new Entry("apparelLayerProbe", GroupDiagnostics,
                "衣物层探针（默认关闭）",
                "问题：明明没有共同层的衣物（如围裙＋短裙）却被报不能一起穿，日志又缺少运行时数据。\n本项：只读取证，在判定不能同穿时记录两件衣物的 defName、层、覆盖部位与干扰组；默认关闭。", "GNH.LocalFixes.Patch_ApparelUtility_CanWearTogether_Probe"),

            // ---------------- 性能剖析（默认关闭；关掉的是游戏自带功能，故自成一段） ----------------
            //
            // 这一项**单独成段，而且默认是关的**（用户 2026-11-01 明确要求）。
            //
            // 为什么它跟「日志刷屏」那组不一样：那一组修的都是「模组写错了、日志被刷爆」，
            // 开着只有好处；而这一项关掉的是**游戏自带的功能** —— 关掉之后，
            // 开发者模式里的性能剖析就用不了了。它值不值得开，取决于玩家自己要不要那个功能，
            // 所以默认站在「不动原版功能」那一边，想省日志/内存的人自己去打开。
            //
            // 默认值由 FixToggles.IsDefaultOff() 统一给出（设置类与 IsFixEnabled 都读它），
            // 不要在各处各写一份，否则「界面上显示关、实际却装了」这类错会很难查。
new Entry("deepProfilerQuiet", GroupAdvanced,
                "DeepProfiler 拖慢日志与内存（默认关闭）",
                "问题：开启详细日志后，游戏自带 DeepProfiler 会持续打印调用树并累积内存。\n本项：默认关闭；开启后静默自带性能剖析器，保留其余日志，代价是游戏内剖析功能失效。"),

            // 本组排在最前的是【1】：它不修某一条具体症状，而是「整批补丁能不能装上」的地基 ——
            // 一个模组的 dll 引用了不存在的程序集，游戏枚举类会整体失败，排在它后面的模组全部扫不到。
            new Entry("graphicCollectionFallback", GroupCrash,
                "【图集兜底】多图集贴图取不到（洋红方块）",
                "问题：1.7 上凡走 ContentFinder<Texture2D>.GetAllInFolder 的内容都会报"
                + "「Collection cannot init: No textures found」—— 污渍（Filth 基类写死 Graphic_Cluster）、"
                + "墙壁遗迹、雕塑、植物枯萎变体、火焰/暗光特效帧，全在这一类里。"
                + "探针实测（2026-12-02）确认：虚拟层正常、单张直取正常，"
                + "**断在 GetAllInFolder 的第②条路 Resources.LoadAll —— 它对原版资源全线失效**，"
                + "而第①条路（各模组 ModContentHolder 索引）只对「有人登记过的目录」有效。\n"
                + "本项：Patch Graphic_Collection.Init 的 Postfix，**只在原版已经失败时才介入** ——"
                + "反射枚举虚拟层里的真实文件名，逐个用 ContentFinder.Get 单张直取，"
                + "再组装成 Graphic_Single[] 写回 subGraphics。原版逻辑一行不改，它成功时本项零开销。"
                + "★ 只补「批量枚举」这条链（单图本来就没问题）；"
                + "★ 反射找不到引擎类型就跳过；枚举为空或单张也取不到就不覆盖原版结果；"
                + "★ 全程 try/catch，任何异常只让本项失效。",
                "GNH.LocalFixes.Patch_GraphicCollection_EmptyFolderFallback"),

            // 【2026-12-03 加 —— 用户实测反馈「墙还是那样」之后查出来的】
            //
            // 墙用的是 Graphic_Appearances，不是 Graphic_Collection —— 所以上面那一项对它完全无效。
            // 两者的失败形态不同：Graphic_Collection 是 [BadGraphic]（长度 1），
            // Graphic_Appearances 是「全 null」（长度 = StuffAppearanceDef 数量）。
            new Entry("graphicAppearancesFallback", GroupCrash,
                "【墙与门】所有墙显示成红紫斜条纹（任何材质都一样）",
                "问题：地图上所有墙（木墙 / 竹墙 / 石墙 / 任何模组材料做的）都显示成"
                + "「红紫斜条纹」的方块，换什么材料都一样。"
                + "\n\n"
                + "根因（2026-12-03 反编译实证）：墙用的是 `Verse.Graphic_Appearances`，"
                + "它直接继承 `Graphic`，**不是 `Graphic_Collection`** —— 所以【图集兜底】那一项对它完全无效。"
                + "它的 `Init` 里 `subGraphics` 长度 = `StuffAppearanceDef` 数量，"
                + "每个元素靠 `GetAllInFolder` 取图；取不到就 null，"
                + "最后兜底填 `subGraphics[Smooth.index]` —— 而 `Smooth` 自己也是 null 时全 null，"
                + "`MatSingle` 直接空引用（【72】拦的就是这个）。"
                + "\n\n"
                + "本项按每个 appearance 的 `defName` 用「单张直取」逐张取名重建，"
                + "长度保持不变（`SubGraphicFor` 用 `app.index` 索引）。"
                + "\n\n"
                + "★ 原版成功时它什么都不做；上游修好后自动让路。",
                "GNH.LocalFixes.Patch_GraphicAppearances_EmptyFolderFallback"),

            new Entry("assemblyGetTypesFallback", GroupCrash,
                "【1】坏程序集不再拖垮整批",
                "某个模组的 dll 引用了根本不存在的程序集时，游戏枚举「所有类」会整体失败，"
                + "排在后面的模组就全部扫不到。本项把「整份清单作废」降级成「少几个类，但清单还能用」。"),

            new Entry("fixVfeeInstrumentSpace", GroupCrash,
                "【5】VFE Empire「乐器空间」空引用",
                "给 VFE Empire 那句会崩的判断补上空值保护：不补的话，九个用到「乐器空间」的爵位"
                + "（Archcount / Marquess / Archduke 等）的房间需求无法正常工作。"
                + "\n\n★ 多数情况下不必手动关：本项自带探测，一旦发现原版那句判断已经安全（多半是作者自己修好了），"
                + "会自动让路、什么都不做。"),

            new Entry("crossPromotionUnpatch", GroupCrash,
                "【6】打开「模组」页面崩溃",
                "CrossPromotion 在模组页面里去取 Steam 信息，会调用 Steam 官方早已废弃的接口，"
                + "导致一打开「模组」页面就崩。本项把它那段前置处理摘掉。"),

            new Entry("ccoeReflection", GroupCrash,
                "【9】CCOE 反射异常红字",
                "CCOE 有三个前缀方法在「角色没有对应组件」时会抛 System.Reflection.TargetException，"
                + "让月经结算流程失败并刷红字。本项把三处都改成安全写法。"),

            new Entry("techHediffsZeroBudget", GroupCrash,
                "【10】植入体预算为 0 时崩溃",
                "原版在「植入体预算恰好为 0」时会以 0 权重抽到 null 然后解引用崩溃。本项补上空值保护。"),

            new Entry("musicManagerFadeout", GroupCrash,
                "【12】音乐淡出每帧报错",
                "「乐器」分组里混进真实类型不是乐器的对象时，音乐淡出会每帧抛 InvalidCastException。"
                + "本项在源头拦截并附带一层兜底。"),

            new Entry("nmmIdeoTrackerNull", GroupCrash,
                "【16】连开新局卡死在生成阶段",
                "NudityMattersMore 的 CoverBody.UpdateIdeo 会在「静态表里残留同号记录」时解引用空引用，"
                + "把整条角色生成流程掀翻——表现就是同一个进程里连续开新局会卡死。本项在它之前清掉残留。"),

            new Entry("alliesAreHelpfulCurJobNull", GroupCrash,
                "【20】Allies are Helpful 角色空引用",
                "该模组在「角色当前没有工作」这个常见情形下没有拦住，会读空对象并中断 TickRare。"
                + "本项把那几处读 Job 字段的地方改成 null 安全写法。"),

            // 【22】是「Steam 工坊信息崩溃」的**第二道保险**：与【6】（打开「模组」页面崩溃）
            //   是同一场崩溃的两条不同路径 —— 【6】摘掉跨模组推广的整段前置处理，
            //   本项把「取工坊信息」这条链路上的空值与异常再兜一层。两项都开着最稳。
            new Entry("steamWorkshopHook", GroupCrash,
                "【22】Steam 工坊信息崩溃（第二道保险）",
                "与上一项是同一场崩溃的另一条路：把「取工坊信息」这条链路上的空值与异常接住。"
                + "两项都开着最稳。"),

            new Entry("srceLibConcurrency", GroupCrash,
                "【25】雪兔公共库并发崩溃",
                "SRCELib 的两个静态缓存全程没有锁，并行渲染下会同时扩容、写坏集合，"
                + "导致部分角色每次绘制都抛异常、干脆不显示。本项给它套一把锁。"),

            new Entry("gfmIdleCombatDeepCopy", GroupCrash,
                "【26】Guards For Me 行为树残缺",
                "该模组的 DeepCopy 是从原版复制来的，忘了把强转的目标类型一起改，必然抛 InvalidCastException，"
                + "导致三棵行为树没被复制、用到它们的种族 AI 行为缺失。本项只改那两条 IL 指令。"),

            // 【44】排在组内中段，不是因为它次要，而是本组按编号升序排（模板 §3.4 硬要求）。
            //   它修的不是某一个模组，而是「一个补丁类坏掉、整批补丁陪葬」这个结构性问题，
            //   影响面比同组任何一条都大 —— 读这一组时请把它当第 0 条看。
            new Entry("harmonyPatchClassIsolate", GroupCrash,
                "【44】单个补丁失败不再连累整批",
                "Harmony 批量安装补丁时没有逐个兜底：只要有一个补丁类找不到目标方法，"
                + "整批安装立刻中断，排在后面的全部不生效。而模组通常把安装写在静态构造里，"
                + "于是「一个方法改了签名」会变成「整个模组几十个功能集体消失」，"
                + "日志里却只有一条红字。"
                + "\n\n本项在 Harmony 的错误边界上加一层拦截："
                + "坏掉的补丁类仍然不会生效（它本来就不可能生效），但会被单独点名报出来，"
                + "同批其余补丁照常安装。本机实测的受害者是 RimTalk Context Upgrade"
                + "（RimTalk 1.3 改了 DecorateText 签名，导致它 30 多个补丁全灭）"
                + "与 CQF-RT（目标类型不存在，同样整批失效）。",
                "GNH.LocalFixes.Patch_PatchClassProcessor_Isolate"),

            new Entry("rjwPawnGenPostfixNull", GroupCrash,
                "【49】RJW 生成失败被放大成世界生成崩溃",
                "RJW 给「生成小人」挂的那段后处理没有判空：一旦上游重试了上百次之后"
                + "只能返回空（例：某个派系的 BOSS 基因组合必死），它还是会对空对象做后处理，"
                + "当场抛空引用。这一抛不要紧，它位于世界生成的派系步骤里，"
                + "于是「某个领袖生不出来」被放大成「WorldGenStep_Factions 失败」。"
                + "本项在那个后处理的最前面加一句「结果为空就直接返回」，"
                + "再用一层只认「结果为空 + 空引用」的兜底把漏网的情形吞掉并记一条日志。"
                + "\n\n★ 结果非空时完全走原逻辑，一个字节都不改；"
                + "\n\n★ 它只管「不要让一个生成失败拖垮整步」，**不负责**修那个本身生不出小人的派系。",
                "GNH.LocalFixes.RjwPawnGenPostfixNullFix"),

            new Entry("xiuxianCopyBookGuard", GroupCrash,
                "【52】边缘仙路配方补丁在 DefOf 就绪前必崩",
                "边缘仙路（RimImmortal-Core）在「配方生成结果」那一步挂了一个 postfix，"
                + "里面用 try/catch 包住自己的逻辑，但**收尾的 finally 里又去解引用同一个 DefOf 字段** ——"
                + "而 DefOf 要等所有 Def 加载完才注入，那时它还是 null。"
                + "结果就是：catch 把第一处空引用吞了、只打一行日志，"
                + "紧接着 finally 又炸一次，这次没人接，"
                + "异常直接逃出整个流程，把 play data 加载打断 ——"
                + "游戏随后会重置模组配置并放弃加载。"
                + "本项在它前面加一道守卫：那个 DefOf 字段还是 null 时，整个 postfix 跳过。"
                + "\n\n★ 字段就绪之后自动放行，不是永久停用；"
                + "\n\n★ 1.7 侧通常根本不会触发（那边时序不同，DefOf 已就绪），这正是预期。",
                "GNH.LocalFixes.XiuXianCopyBookPostfixGuardFix"),

            // 【53】与【60】是同一条链的两段：本项关掉「装义体时多做的那一次死亡判定」，
            //   【60】关掉 Just A Flesh Wound 对致命伤害的重算 —— 两者各管一段，缺一都不算修完。
            //   取证依据来自诊断组的「世界生成期死亡取证」（默认关闭）。
            new Entry("pawnGenRestorePartGuard", GroupCrash,
                "【53】世界生成期装义体被误判死亡",
                "世界生成时会先给派系成员装配义体。原版装义体的代码里有一句"
                + "「把这个部位恢复成原样」，而这句话默认会顺手做一次死亡判定 ——"
                + "可装配本身还没做完，判定自然是错的，于是小人当场被判定死亡，"
                + "派系领袖连生 120 次全败、每次刷三行红字，累计 720 条。"
                + "本项只在「这只小人正在被生成」这个窗口里，把那次多余的死亡判定关掉。"
                + "\n\n★ 依据是引擎作者自己：他在「装假体」那条路径上写的是"
                + " RestorePart(…, checkStateChange: false)，说明他本人也认为这条路径不该判死；"
                + "本项只是把另一条路径补成同样的语义。"
                + "\n\n★ 玩家在手术台上装义体、战斗中受伤、日常治疗 —— 全部不受影响；"
                + "\n\n★ 生成结束后引擎自己的校验（允许死亡 / 允许倒地）照常生效，"
                + "该拦的照样拦，没有一处功能被拿掉。"),

            new Entry("twilightGameComponentRebuild", GroupCrash,
                "【54】贞操科技的核心组件从来没被创建",
                "「缇瓦莱特贞操科技」把「高潮许可挑战」的全部状态放在一个游戏组件里，"
                + "但那个组件的构造函数写成了无参形式，而引擎统一按"
                + "「给你一个 Game 对象」的方式去创建它 —— 参数对不上，创建失败，"
                + "引擎 catch 掉、打一行红字就过去了。"
                + "后果是这套系统的每一个功能都不工作：挑战计时不跑、进度永远为空、"
                + "旧存档迁移逻辑不执行，而日志里从头到尾只有那三行红字。"
                + "本项在引擎建完所有组件之后，用作者写的那种无参构造把它补进去，"
                + "并做幂等检查（引擎在读档时也会重走一遍这条路径）。"
                + "\n\n★ 作者写的 GameComponentTick / GetHandler 等逻辑一行不改、全部照跑，"
                + "唯一的变化是「它终于会跑了」；"
                + "\n\n★ 模组没装就直接跳过；作者哪天把构造函数改对了，本项会自动让位、什么都不做；"
                + "\n\n★ 旧存档里没有这个节点，首次加载按空列表起步（正是它本该有的起点），不崩不丢数据。"),

            new Entry("jafwLethalDamageGenGuard", GroupCrash,
                "【60】世界生成期被「Just A Flesh Wound」判死",
                "「[Kit] Just A Flesh Wound」重做了致命伤害：它把每一条 MissingBodyPart "
                + "按「该部位的最大生命值」折算成伤害、四肢还有倍率，从一份「韧性」里扣，扣光就判死。"
                + "问题在于——**装义体本身就会产生一批 MissingBodyPart**"
                + "（BionicLeg 替代原腿，引擎会把原腿及其子部位标成缺失）。"
                + "于是 UFC 那种「全身义体化打手」在世界生成时一次装 4 件义体，"
                + "双臂双腿连指带趾 36 个部位全变缺失，韧性当场扣光、pawn 被判死，"
                + "领袖连生 120 次全败、那个派系开局没有领袖，顺带刷出 720 条红字。"
                + "本项只在「这只小人正在被生成」时跳过它那一次重算，"
                + "**游戏内真实受伤与断肢时 Just A Flesh Wound 的逻辑一个字节都不改**。"
                + "\n\n★ 实测依据：取证探头抓到 InjurySum=0、阈值 150，原版算法本该返回 false，"
                + "而它返回 true —— 顺着这条矛盾反编译到 JustAFleshWound 的 Postfix，"
                + "里面写着 `current is Hediff_MissingPart ? part.def.hitPoints * healthScale : Severity`。"
                + "\n\n★ 把它的「新致命伤害系统」关掉后本项即便装上也不产生任何影响（跳过一个空操作）。",
                "GNH.LocalFixes.JafwLethalDamageGenerationGuardFix"),

            // 【62】第三轮日志诊断 P2-2：雪兔的分层建筑渲染在非主线程加载贴图。
            new Entry("snowRabbitGraphicThread", GroupCrash,
                "【62】雪兔的分层建筑上层显示成紫块",
                "「SnowRabbit」（工坊 3643594275）的 `Comp_LayeredBuildingRenderer` 把贴图加载"
                + "放在了 `Initialize()` 里，而 `Initialize` 会被 `ThingWithComps.ExposeData` 触发 ——"
                + "**`ExposeData` 读档时跑在 ScribeLoader 的异步线程上，不是主线程**。"
                + "Unity 的 `Texture2D` 加载必须在主线程，所以这条必然失败："
                + "日志里就是「Attempted to load a graphic off the main thread」，"
                + "而那栋建筑的上层从此显示成紫块。"
                + "\n\n★ 更麻烦的是它的 `PostSpawnSetup` 里那句补加载写成 `if (!respawningAfterLoad)`，"
                + "读档时这个值是 true，所以**永远不会补**。"
                + "\n\n★ 本项把「加载贴图」挪到第一次 `PostDraw`（一定在主线程）："
                + "非主线程时跳过原调用、主线程里发现 `upperGraphic` 还是 null 就补一次。"
                + "**作者的代码一行没改**，只是把加载时机挪到了它本来就该在的线程上。",
                "GNH.LocalFixes.SnowRabbitGraphicThreadFix"),

            // 【63】第三轮日志诊断 P1-2：RitualObligation 的 ID 恒为 0，注册时撞车。
            new Entry("ritualObligationId", GroupCrash,
                "【63】读档时「仪式义务」的 ID 撞车",
                "读档刷三条 `Cannot register RimWorld.RitualObligation, (id=RitualObligation_0 …)`，"
                + "其中 `_0` 说明那个对象的 load id 是 **0**。"
                + "反编译 `RimWorld.RitualObligation` 确认：`public int ID;` 默认就是 0，"
                + "而**只有带参数的构造函数**才调 `Find.UniqueIDsManager.GetNextRitualObligationID()`；"
                + "无参构造函数是空的 —— 任何代码只要走它，ID 就恒为 0。"
                + "于是两个这样的对象同时存在时，`GetUniqueLoadID()` 都返回 `RitualObligation_0`，"
                + "`CrossRefHandler` 注册第二个时撞 ID、报错、拿不到引用。"
                + "\n\n★ 后果：仪式义务列表里可能有一条被顶掉（玩家看不到某个待办仪式）。"
                + "\n\n★ 本项在 `CrossRefHandler.ResolveAllCrossReferences` 的 Prefix 里扫一遍"
                + "所有 Ideo 的所有 `Precept_Ritual.activeObligations` / `completedObligations`，"
                + "把 `ID <= 0` 的补成唯一 ID。"
                + "\n\n★ 这是**注册前**的最后一站：更早拿不到完整的 IdeoManager，更晚报错已经发生。"
                + "\n\n★ `ID` 是唯一标识、本来就不该是 0，补它不改变任何游戏逻辑。"
                + "\n\n★ 另外两条 `Cannot register`（`IdeoBuildingPresenceDemand_197` 与 CE 的 `Verb_…`）"
                + "成因不同、未定位，本项不动它们（按 §0.2：没定位到根因就不动）。",
                "GNH.LocalFixes.RitualObligationIdFix"),

            // 【70】2026-11-26 加：背景故事创建器（工坊 2907131508）一打开就崩。
            // 作者那块三处叠加：构造函数空 → 两个 List 字段初值 null；
            // ExposeData 的 Scribe_Collections.Look 第 4 参是 ctorArgs 而非默认值，
            // 读不到键就保持 null；绘制时 first.Contains(...) 又不判空。
            // 实测本机配置 1,074 个模板全都没这两个键 ⇒ 编辑器一开必然崩。
            // 修法：读盘后补空列表（治本）+ 绘制前兜一层（第二道防线）。
            new Entry("backstoryTraitsNullGuard", GroupCrash,
                "【70】背景故事创建器一打开就报空引用",
                "「背景故事创建器」（BackstoryConstructor，工坊 2907131508）的编辑器窗口一打开就抛 `NullReferenceException`，表现是「禁用特性」与「绑定特性」两栏整个画不出来、加号点不动。"
                + "\n\n"
                + "根因是作者那边三个缺陷叠在一起：① `BackstoryTemplate` 构造函数是空的，`forcedTraits` / `disallowedTraits` 两个列表初值是 null；② `ExposeData` 里 `Scribe_Collections.Look` 的第 4 个参数是 `ctorArgs`、**不是默认值**，配置文件里没有这个键时字段保持 null；③ 绘制函数里 `first.Contains(...)` 不判空。"
                + "\n\n"
                + "实测本机配置里 1,074 个模板**一个都没有**这两个键。「新建」出来的模板反而没事 —— 那条路径会显式 new 出两个列表。"
                + "\n\n"
                + "本项做三件事：① 读完盘后把仍是 null 的字段补成空列表（治本，之后游戏自己写盘就会把键写进去）；② 绘制前再把 null 参数换成空列表（第二道防线）；③ 生成背景故事前，只剔除模板 forcedTraits/disallowedTraits 中当前 TraitDef 表已不存在的名称（如旧 NMM_Exhibitionist 引用），不再触发 TraitDef.Named 报错/空引用；有效特质、模板与其他数据原样保留。"
                + "\n\n"
                + "找不到这个模组就安静跳过，不影响其它功能。"),

            // 【71】2026-11-27 加：汉化包把 RJW 的 RacePartDef.hediffName 当文本翻了。
            // 那个字段是 **HediffDef 的 defName 引用**，按本地化规范绝不能译。
            // 实测本机 65 条被误译（肛门/乳房/阴道/阴茎/机械阴道…），每条被多个种族引用，
            // 合计刷 700 条「Could not find a HediffDef named 中文…」，占全部 ERROR 的 83%。
            // 修法：运行时把 hediffName 还原成 defName（RJW 本体 61 个里 60 个两者相同、0 个不同）。
            //
            // ⚠ 这里**故意不填 patchClassName** —— 本项不是 Harmony 补丁类，
            //   它的工作是 `[StaticConstructorOnStartup]` 静态构造里做的纯数据修正。
            //   填了会让闸门按 PatchClass 方式去查、查不到就报错。
            new Entry("rjwRacePartHediffNameFix", GroupCrash,
                "【71】RJW 的 RacePartDef 译名被汉化包翻错",
                "日志里成片刷「[RJW] Could not find a HediffDef named 肛门 referenced by "
                + "RacePartDef named Anus.」这类错误。\r\n\r\n"
                + "根因**不是 RJW 的 bug**：`rjw.RacePartDef.hediffName` 存的是 HediffDef 的 "
                + "**defName 引用**，而某个 AI 汉化包把它当成普通文本翻译了"
                + "（`<Anus.hediffName>肛门</Anus.hediffName>`）。反编译确认 RJW 用 "
                + "`DefDatabase<HediffDef>.GetNamedSilentFail(hediffName)` 查它，传中文必然返回 null，"
                + "于是每个引用它的种族各报一次。\r\n\r\n"
                + "本项在游戏启动时把那些查不到的 `hediffName` **还原成 `defName`** —— "
                + "RJW 本体 61 个 RacePartDef 里 60 个两者完全相同、0 个不同，"
                + "所以还原等价于恢复作者原值。\r\n\r\n"
                + "⚠ 只改内存里的 Def 数据，**不动汉化包的文件**（那是别人的模组）；"
                + "换任何汉化包都管用。改之前会先验证 `defName` 能查到真实 HediffDef，"
                + "验证不过就保持原样（宁可留一条红字，也不静默改可能合法的数据）。"),

            new Entry("graphicAppearancesNre", GroupCrash,
                "【72】1.7 墙/岩贴图空引用把 TPS 拖到 0",
                "2026-11-29 实机：16 秒内刷出 1,078 条「Exception printing Wall#### at (x, 0, z): "
                + "NullReferenceException」，同一时刻 TPS 0.0（2,389 ms/tick）、地图上出现洋红方块。"
                + "Wall 原版就用 Graphic_Appearances，它靠 ContentFinder<Texture2D>.GetAllInFolder "
                + "填 subGraphics；subGraphics 全 null 时 MatSingle 必抛 NRE。"
                + "\n\n★ 实测诱因（2026-11-29 19:37 按玩家结果订正）：用「贴图优化」把模组贴图转成裸 .dds "
                + "之后，Waylith 读不出那张 .dds，而原 .png 排在它后面 —— 把 .dds 全部清掉，问题立刻消失。"
                + "同一局的 450 个音效「no resolvedGrains」也是它：AudioGrain_Folder 用的是同一个 API。"
                + "\n\n★ 本项【不恢复贴图】—— 那些建筑仍显示为洋红方块，这一点如实写在说明里；"
                + "它只把 NRE 兜住，让 TPS 从 0.0 恢复、日志不再每帧涨。"
                + "\n\n★ 只吞 NullReferenceException，其余异常原样往上抛；"
                + "官方修好引擎后本项自动不再触发（它只在真抛 NRE 时才动作）。"),

            new Entry("vanillaOverlayGraphicRetry", GroupCrash,
                "【75】原版光效覆盖层贴图变洋红",
                "问题：Waylith 把原版「暗光/火焰/血族集会红焰」三种覆盖层的贴图在资源就绪前就去读，"
                + "读不到又照样缓存，于是永久显示成洋红方块。"
                + "\n"
                + "本项：等资源就绪后重新加载这三张。",
                "GNH.LocalFixes.VanillaOverlayGraphicRetryFix"),

            // 【76】2026-12-03：贴图断链的**根治**（治本，不是兜底）
            //
            // 上面两项（`graphicCollectionFallback` / `graphicAppearancesFallback`）是「治标」：
            // 原版失败之后，用「单张直取」绕过 `GetAllInFolder` 把图补回来。
            // 本项是「治本」：**把那条坏掉的链修好，让原版自己成功**。
            //
            // 根因（反编译 Waylith.dll 逐行走出来的）：
            //   `ContentFinder.GetAllInFolder` → `Resources.LoadAll` → `EnumerateResourcePathsUnder`
            //   → `TryResolveCaseInsensitive` → `ResolvedDirectories.GetOrAdd(...)` ——
            //   **`ConcurrentDictionary.GetOrAdd` 会把 `null` 也缓存**，而清它的唯一位置
            //   `AddVirtualFiles()` 只在 `ContentPack.Mount` 时调用，**加载结束后再也不清**。
            //   所以只要某条路径在加载早期解析失败过一次，`GetAllInFolder` 就永远返回 0。
            //
            // 修法：Waylith 提供了 `ResourceFiles.ForgetListings()`（public，引擎自己零调用，
            // 是留给模组用的），它同时 `Listings.Clear()` + `ResolvedDirectories.Clear()`。
            // 进地图后调一次，解析会重新走一遍（此时 VirtualRoots 已齐，会成功）。
            // 再把「已固化的坏图形」的 `cachedGraphic` 置 null，下次访问自动 `Init()` 重建。
            //
            // 为什么【76】的 169/181 兜住了却还有 12 个漏：那 12 个走的是
            // `Graphic_Random.GetColoredVersion` → `GraphicDatabase.Get<Graphic_Random>`
            // → 新建实例 → `Init` 又失败，**每建一个新图形都要再兜一次** —— 链条坏着就总有绕不过去的角落。
            //
            // 与那两个兜底项**不冲突，是叠加**：本项先把链修好，它们继续留着防漏网。
            // 关掉本项就回到「只靠兜底」的旧状态。
            new Entry("textureChainHeal", GroupCrash,
                "【76】贴图断链：清 Waylith 的目录解析缓存（治本）",
                "问题：1.7 上有一批「一目录多贴图」的图形会变成洋红方块 —— "
                + "污渍（Spatter / PoolSoft / CrawlSmear / FireFoam / LiquidFuel / Grainy / BlastMark）、"
                + "雕塑（Sculpture 小/大/宏伟）、废墟（AncientSpacerCrate 等）、光效（Things/Special/Fire、Darklight）。"
                + "实测一局 181 条「Collection cannot init: No textures found at path ...」，48 个不同路径。"
                + "\n\n根因（反编译 Waylith.dll 逐行走出来的，不是猜）："
                + "`GetAllInFolder` → `Resources.LoadAll` → `EnumerateResourcePathsUnder` → `TryResolveCaseInsensitive` "
                + "→ `ResolvedDirectories.GetOrAdd(...)` —— **`GetOrAdd` 会把 `null` 也缓存进字典**。"
                + "而清它的唯一位置 `AddVirtualFiles()` 只在 `ContentPack.Mount` 时调用，**加载结束后再也不清**。"
                + "所以只要某条路径在加载早期（VirtualRoots 还没齐时）解析失败过一次，"
                + "`GetAllInFolder` 对它就永远返回 0 —— 这就是洋红方块的真正来源。"
                + "\n\n★ 本项怎么修：Waylith 提供了 `ResourceFiles.ForgetListings()`（public，"
                + "引擎自己零调用，是留给模组用的），它同时清 `Listings` 与 `ResolvedDirectories`。"
                + "进地图后调一次（再延迟 60 tick 补一次），解析会重新走一遍 —— 此时虚拟根已齐，会成功。"
                + "然后把「已固化的坏图形」的 `cachedGraphic` 置 null，下次访问自动重建。"
                + "\n\n★ 与上面两个「图集兜底」项的关系：那两项是**治标**（原版失败后绕过坏链把图补回来），"
                + "本项是**治本**（把链修好让原版自己成功）。三个可以同时开，是叠加不是冲突。"
                + "关掉本项就回到「只靠兜底」的旧状态 —— 兜底能救回约 93%，剩下 7% 会继续是洋红。"
                + "\n\n★ 不动 `FileBackedResourceCache` —— 那是「文件内容」缓存，与「目录解析」无关，"
                + "而且已被反转实验证明「全表清空会导致大面积贴图回退」。本项一个字节都不碰它。",
                "GNH.LocalFixes.Patch_Map_FinalizeInit_HealTextureChain"),

            new Entry("rjwAnimGroupOffsetNullGuard", GroupCrash,
                "【111】Rimworld-Animations 缺 offsetDefs 动画触发空引用导致任务中断",
                "问题：Rimworld-Animations 的 GroupAnimationDef.GetOffset 未检查 offsetDefs 是否为空或索引越界，播放 FPA、精液射手等省略 offsetDefs 的动画时必抛空引用，直接中断性行为任务或使 DoggyWalk 每帧报错。\n"
                + "本项：通过精准 IL 守卫在 offsetDefs 缺失、越界或内部 offsets 为空时跳过该处查询，保留后半段手动保存偏移与 DynamicAnimationOffsets 锚点校正；上游补齐判空后自动让路。",
                "GNH.LocalFixes.GroupAnimationOffsetNullGuardFix"),

            new Entry("baseGenMimicSpawnerQuiet", GroupSpam,
                "【17】古代神殿生成时警告刷屏",
                "生成古代神殿时，每个小格子都会刷一条「找不到 mimicSpawner 规则」的警告（实测一次开局 34 条）。"
                + "原版那条路径本来就是「拒绝 + 什么都不做」，所以本项只是不再刷警告，行为完全等价。"),

            new Entry("rjwGenesSpamQuiet", GroupSpam,
                "【21】RJW-Genes 调试刷屏",
                "开发者模式下每帧都写一行 [RJW-Genes] multipreg checks（实测一局 3 万条、占整份日志 65%），"
                + "把真正要看的问题全埋掉。本项只拦这一句，该模组的报错与警告照常输出。"),

            new Entry("vehicleFrameworkDebug", GroupSpam,
                "【23】Vehicle Framework 调试菜单报错",
                "打开开发者生成菜单后，该模组找不到对应的 PawnKind 会报错。"
                + "本项把「找不到就报错」改成「查不到就静默跳过」。"),

            // ⚠ 2026-11-05 复审：本项**目前已是空转**（目标文件已不存在），保留是因为它自带
            //   让路判据、留着绝对无害；真要清理请先经作者点头（模板：判为冗余 ≠ 立刻删）。
            //   实测：三根模组目录（游戏 Mods / 1.6 副本 Mods / 工坊 294100）里
            //   SoundDef_Replacement.xml **0 个**，全库 grep `SoundReplacementDef` **0 命中** ——
            //   作者后来的版本已经把那个文件删了，症状不可能再现。
            new Entry("filterRjwpeStaleDefs", GroupSpam,
                "【28】PE 模组的残留 def 报错",
                "RJW PE 的 SoundDef_Replacement.xml 用的是已被作者改名的旧类型 rjwpe.SoundReplacementDef"
                + "（2025-09-04 起改叫 rjwpe.VoiceReplacementDef，新文件 ReplacementDef_Voice.xml 已完整实现该功能），"
                + "旧版启动时必报「Type ... is not a Def type」。那批定义从来没生效过，"
                + "本项把它摘掉 —— 行为与实际完全等价，只是不再刷红字。"
                + "\n\n★ 作者若把类型加回来，本项自动失效、什么都不做。"
                + "（2026-11-05 复审：作者后续版本已把那个 XML 删掉，所以本项现在通常什么都不做。）",
                "GNH.LocalFixes.Patch_LoadModXML_FilterRjwpeStaleDefs"),

            new Entry("riFurnitureRoyalCompatQuiet", GroupSpam,
                "【29】RI-Furniture 皇权自检刷屏",
                "每次启动刷 54 条「皇权房间要求补丁未生效」。成因是 disroom.mashiro 把爵位的"
                + " throneRoomRequirements / bedroomRequirements 整片清空，而那是玩家故意启用的效果 ——"
                + " RI 的家具因此必然加不进去，属于预期中的设计冲突。"
                + "本项只静音这一类自检结论，该模组的其它日志一律照常输出。"),

            // 2026-10-30 定位：原版只让「需要实时绘制」的建筑进 DynamicDrawPhase 循环，
            //   RavenRace 的史莱姆覆盖层在那里读一个没有判空的静态设置，取不到就每帧抛 NRE。
            new Entry("realtimeDrawNreSwallow", GroupSpam,
                "【38】逐帧绘制建筑的空引用刷屏", "问题：RavenRace 的史莱姆覆盖层逐帧读取未判空的设置，空引用可刷数十万条并胀大日志。\n本项：只吞这一个已确认的空引用，每 500 次合并提示；不吞原版或其它模组异常。",
                "GNH.LocalFixes.Patch_Thing_DynamicDrawPhase_SwallowRealtimeNre"),

            new Entry("logSpamFilter", GroupSpam,
                "【39】三处调试输出刷屏",
                "WeaponStats（工坊 974066449）在 Source\\WeaponsTab\\Turret.cs:74 里写着 "
                + "Log.Message(th.def.defName) —— 每开一次武器统计面板，每个炮塔就刷一行"
                + "（实测 21 点一小时 2,737 条，Turret_MiniTurret 552 次）；同文件还有固定串「Update weapons list」。"
                + "RimImmortal.Core（工坊 3296476341）有个前缀方法每次进来都写一行「…::Start」（实测 190 条）。"
                + "Character Editor - Skill Order Fix（工坊 3693970607）在 GetSkillIndex 里**无条件**写一行"
                + "「GetSkillIndex: 技能名 -> 序号」—— 技能页一开就按帧刷，实测日志瞬间破万、TPS 直接掉到 0.0（FPS 11）。"
                + "\n\n三处都是作者留在正式版里的调试输出，不是报错。"
                + "处理方式分两种：前两处把 call Log.Message 换成 pop；"
                + "第三处的参数是 string.Format 现拼出来的，只 pop 掉调用仍会白算一遍，"
                + "所以连「拼参数」那几条一起抹成 nop（指令条数与偏移都不变，方法内分支目标天然安全）。"
                + "只动这三句，其它日志一律照常输出。"),

            new Entry("fixPawnScribeNull", GroupSpam,
                "【40】读档刷上百条 /fixPawn 报错",
                "「裸体评价」的 Fixation 组件在 PostExposeData 里**无条件**执行 "
                + "Scribe_References.Look(ref fixPawn, \"fixPawn\")，而这些存档里的 fixPawn "
                + "在 1.6→1.7 迁移后解析不出来（null）—— 于是登记了一个 null loadID，"
                + "每次读档固定刷「Tried to register the same load ID twice」与"
                + "「never added during LoadingVars」各 66 条（实测涉及 100 个 Pawn）。"
                + "\n\n本项只在「label 是 fixPawn 且引用本身是 null」时跳过登记；"
                + "有效引用一个字节都不动，存档序列化格式完全不变。"),

            new Entry("assignableCompDupeGuard", GroupSpam,
                "【41】同一台建筑挂了两个「可分配」组件",
                "有些存档里的床 / 座椅身上被塞进了两个 CompAssignableToPawn 系组件，"
                + "两者用同一个父对象登记 /assignedPawns，键完全相同 —— 读档时固定刷"
                + "「Tried to register the same list of load IDs twice」与"
                + "「Could not get load IDs list … never added during LoadingVars」"
                + "（实测 8 + 8 + 8 + 8 = 32 条/局，涉及 2 台）。"
                + "\n\n查存档可见该 Thing 块里 assignedPawns 与 uninstalledAssignedPawns 各写了两遍，中间夹着 quality。"
                + "游戏自己遇到这种情况也是「用第一份、丢第二份」，本项只是把这件既定的事提前做完、不再报红字；"
                + "不动任何对象，不改存档格式，单组件的正常建筑完全不受影响。"),

            new Entry("mechanitorBandwidthGizmo", GroupSpam,
                "【50】机械师带宽面板每帧刷屏",
                "选中单个机械师小人时，右上角那个「带宽」小面板会摆一排小方块表示已用带宽。"
                + "它的排版循环有个除零隐患：行数一旦加过头，格子边长被算成 0，"
                + "随后「每行几个」变成无穷大，循环条件永远成立 —— 跑满 1000 次后报一条错、"
                + "整个面板不画，而且**每帧都重来一次**。"
                + "真正要紧的是后半句：Verse.Log 累计 10,000 条之后会把自己整个关掉，"
                + "于是从那以后别的模组报什么错你都看不到。实测一次会话被它刷了 57,137 条。"
                + "本项给「要摆几个格子」加一个上限，让循环一定能收敛；"
                + "再把那条每帧重复的报错降级成「整局只报一次」兜底。"
                + "\n\n★ 带宽真超过上限时，面板只画前一部分方块 —— 那么小的区域本来就分辨不出来；"
                + "\n\n★ 官方哪天自己修好了，本项会自动让路、什么都不做。",
                "GNH.LocalFixes.MechanitorBandwidthGizmoFix"),

            new Entry("factionOfPlayerNoise", GroupSpam,
                "【56】世界生成期刷 720 条「找不到玩家派系」",
                "每次世界生成都会刷满 240 条「Could not find player faction.」，"
                + "三次生成就是 720 条，占整份日志 ERROR 的八成以上。"
                + "日志把责任指向三个模组的「击杀提示」补丁，但真正打出这句话的是引擎自己："
                + "`Faction.OfPlayer` 这个属性的 getter 在找不到玩家派系时会打一条 Error。"
                + "而世界生成时玩家派系本来就还没建立（得先有地图、有殖民者），"
                + "这是正常的中间状态，不是谁的 bug。"
                + "本项在「还没进地图、且确实没有玩家派系」时改走引擎自带的静默版本。"
                + "\n\n★ 返回值与原先**一模一样**（都是 null），三个模组一行代码都不改；"
                + "\n\n★ 进游戏之后如果真找不到玩家派系，原版照常报红字 —— 那才是真异常；"
                + "\n\n★ 只提示一次，日志里能查到本项在工作。"),

            new Entry("notifyNewLinkNoise", GroupSpam,
                "【64】读档时「同一条设施链接被重复登记」的告警",
                "读档刷 12 条 `Notify_NewLink was called but the link is already here.`，"
                + "全在 `Map.FinalizeLoading` 期间、全是 `Building_WorkTable`。"
                + "\n\n★ **报告里说的「设施加成失效」不成立** —— 反编译原文显示："
                + "发现重复时它 `Log.Error(...)` 然后 `return`，"
                + "**不会再把同一个 facility 加进 linkedFacilities**。"
                + "所以那份列表一直是完整的，那 12 个工作台的加成没有失效，"
                + "这只是**多了一次多余调用**产生的噪音。"
                + "\n\n★ 本项在重复时由我们自己返回（等价于原方法的「返回、不添加」），"
                + "少掉那条 Error，同时打一条**信息量更大的 Warning**"
                + "（带 parent 与 facility 的 Label），方便定位是哪个模组在重复调用。"
                + "\n\n★ 最多打 6 条明细，之后只静音不刷屏。",
                "GNH.LocalFixes.NotifyNewLinkNoiseFix"),

            // 【65】第三轮日志诊断 P3-5：鼠族基因扩展留了三条调试输出。
            new Entry("debugSpamPrefix", GroupSpam,
                "【65】读档刷「Debug:____isCustomSite」等调试输出",
                "每次读档刷三条 `Debug:________isCustomSite / parentQuest / customQuests count`。"
                + "`Debug:` 后面那串下划线本身就说明「这是开发者准备事后删的」。"
                + "\n\n★ 本轮定位：全库扫 5,505 个 dll + 132,043 个 xml（按 UTF-16LE 搜字符串），"
                + "三个 needle **只在一个文件**里命中 —— "
                + "`RatkinGeneExpanded.dll`（鼠族基因扩展，工坊 3043354134）。"
                + "反编译 `RatkinGeneExpanded.CustomSiteComp.PostExposeData()` 看到："
                + "三条 `Log.Warning(\"Debug:________…\")` 夹在 `Scribe_*` 与 "
                + "`TryInitializeCustomSite` 之间，不做任何判断、不改变任何状态。"
                + "\n\n★ 修法：给 `Log.Warning(string)` 挂 Prefix，**按那 13 个字符的前缀过滤**。"
                + "判据极窄（`StartsWith(\"Debug:________\")`），正常日志里不可能出现；"
                + "而且不依赖「哪个方法调用」，作者怎么改都还能拦住。"
                + "\n\n★ 顺带把其它模组同风格的调试输出也挡住。",
                "GNH.LocalFixes.DebugSpamPrefixFix"),
            // 【66】2026-11-16 第四轮全局日志诊断新增。
            //   RavenRace 用 Transpiler 把原版的 RandomElementByWeight 换成了自己的
            //   ChooseImplant(...)，而 ChooseImplant 的最后一行仍然是原版那个调用 ——
            //   于是「总权重 0 时打 ERROR 并返回 null」的行为被完整保留进了它自己那层，
            //   绕过了 TechHediffsZeroBudgetFix 挂在 GenerateTechHediffsFor 上的 Finalizer。
            new Entry("ravenChooseImplantZeroWeight", GroupSpam,
                "【66】帝国头衔生成时刷「总权重 0」",
                "「Raven Race - Embers in Shadow」挑植入体的那一步（ChooseImplant）里，"
                + "候选集经过预算筛选后可能一个「市值为正」的都不剩，"
                + "于是它调用原版 RandomElementByWeight 时总权重为 0 —— "
                + "原版会打一条 ERROR 并返回 null，那只 pawn 这次就一个植入体都不装。"
                + "本项在它前面先看一遍候选：只要没有任何一个权重为正的项，"
                + "就直接返回 null 并安静跳过，**不再打那条 ERROR**。"
                + "\n\n★ 返回 null 与引擎自己 TryRandomElementByWeight 失败时的结果完全一致，"
                + "该 pawn 的装备状态与「原版没报错时」一模一样；"
                + "\n\n★ 只要存在正权重候选就原样放行，抽谁仍然完全交给原版；"
                + "\n\n★ 2026-12-16 安全加固：若 pawn 是 Fusang_Hidden 派系的 Raven_Race 渡鸦，"
                + "本项一律放行原方法（交给作者的扶桑植入体偏好分支），不抢答；"
                + "\n\n★ 模组没装 / 作者改了实现 → 本项自动让位，只打一行 Message；"
                + "\n\n★ 关掉本项 → 回到「每次头衔生成刷一行 ERROR」的原状。"),
            // 【67】2026-11-16 第四轮全局日志诊断 §6 新增。
            new Entry("tsindGarageDoorsQuiet", GroupSpam,
                "【67】车库门的可选增强找不到目标 def",
                "「TSIND Garage Doors QA」是给车库门加气密保温的可选增强，但它那两条 XPath "
                + "没有守卫 —— 车库门本体没装时，每次启动都会刷 4 条 ERROR"
                + "（XmlExtensions 说「Failed to find a node referenced by <xpath>」）。"
                + "本机 ModsConfig 的 1,178 条启用项里只有这个 QA 补丁、没有车库门本体，"
                + "所以那两条一条都命中不了。"
                + "本项只在**日志层**把它静音，第一次静音时会打一条说明写清原因。"
                + "\n\n★ 不改作者的 XPath、也不替他加守卫 —— 那是他的功能设计（报告 §6.4 明确列为「不做」）；"
                + "\n\n★ 若你真装了车库门本体、保温仍不生效，说明作者的 XPath 需要更新：关掉本项即可让错误重新出现；"
                + "\n\n★ 关掉本项 → 回到每次启动刷 4 条 ERROR 的原状。"),
            // 【68】2026-11-16 第五轮日志诊断新增。
            new Entry("descriptionWhitespaceTrim", GroupSpam,
                "【68】翻译给描述多带了首尾空白",
                "有些模组的 DefInjected 翻译在 <description> 结尾多留了一个空格或换行。"
                + "翻译是**原样 SetValue 进字段**的（不像源 def 那样由引擎处理缩进），"
                + "于是那个空格就留在了 def.description 里；DevMode 下每次加载都会刷"
                + "「Config error in X: description has trailing whitespace」。"
                + "本机全库扫描出 20 条这种翻译（日志里只见到 1 条，因为很多 Def 子类"
                + "override 了 ConfigErrors 却没调 base，把其余 19 条藏住了）。"
                + "本项在**翻译注入完成之后、DevMode 校验之前**（即"
                + " LoadedLanguage.InjectIntoData_BeforeImpliedDefs 的 Postfix）"
                + "把所有 Def 的 description 首尾空白裁掉。"
                + "\n\n★ 只去掉不可见字符，一个可见的字都不改，译文语义零变化；"
                + "\n\n★ 这是把数据修成引擎认可的状态（Def.ConfigErrors 本就把首尾空白判为错误），不是捂住报警；"
                + "\n\n★ 不动 label —— label 会参与字符串拼接，作者可能故意留空格当分隔符；"
                + "\n\n★ 整条全是空白的 description 不动，否则会把「首尾空白」升级成「empty description」；"
                + "\n\n★ 作者哪天自己改对了，本项就什么都不做；关掉本项 → 红字原样回来。"),

            new Entry("subSoundGrainsQuiet", GroupSpam,
                "【73】鼠标悬停音效刷红字（只静默日志，不恢复声音）",
                "2026-11-29 实机：一进主菜单，鼠标划过按钮就刷「Cannot play Mouseover_Standard ... "
                + "No resolved grains」，整局 466 条，光点开一次设置界面就几十条。"
                + "根因在 1.7 引擎：Mouseover_Standard 是原版 SoundDef，它的 AudioGrain_Folder 靠 "
                + "ContentFinder<AudioClip>.GetAllInFolder 取音频，而那个 API 走 Resources.LoadAll —— "
                + "在 Waylith 下对打包音频返回空（音频其实就在 Assets.zip 里，"
                + "实测 MouseoverButtonCategory_2a~2d.ogg 四个文件都在）。"
                + "\n\n★ 本项【不恢复声音】—— 那些音效依然不会响，只是不再刷红字；"
                + "官方修好引擎后本项自动不再触发（只在 grains 真的为空时才拦）。"),
            new Entry("optionsIconCacheWarm", GroupSpam,
                "【74】设置界面图标刷红字（清 Waylith 失败缓存并预热）",
                "2026-11-30 实机：停在「设置 → 视频」页时，日志每帧刷 "
                + "「Could not load Texture2D at 'UI/Icons/Options/OptionsVideo'」，20 秒 1,329 条。"
                + "根因在 Waylith：Resources.TryLoadFileBackedResource 用 "
                + "FileBackedResourceCache.GetOrAdd(...) 缓存结果 —— **null 也被缓存**。"
                + "OptionsVideo 第一次被查询时资源系统还没就绪，失败后 null 永久留在缓存里。"
                + "\n\n★ 已排除：资源缺失（Assets.zip 里有、bake.manifest 登记且哈希匹配）、"
                + "模组提供（全库 0 个）、显存（8GB 只用 3.4GB）。"
                + "本项在所有资源就绪后清一次该缓存再预热 9 个图标，把有效纹理写回去。"
                + "探针实测：加载完成后这 9 个图标全部能读出（64×64）。"),


            new Entry("apparelFalseConflictQuiet", GroupSpam,
                "【79】服装「假冲突」报错（两件同层但干扰部位不相交）", "问题：原版对「不能同穿」前后使用不同判据，导致无共同层的围裙＋短裙反复误报。\n本项：仅静音这类误报；真实冲突照常报告，穿衣逻辑与数值不改。",
                "GNH.LocalFixes.Patch_GiveToPawn_QuietFalseConflict"),

            new Entry("skipShadowedPsdTextures", GroupSpam,
                "【101】跳过被同名常规贴图遮蔽的重复 .psd 贴图",
                "问题：部分模组在同目录同时存放 .png 与同名源 .psd，1.6/1.7 引擎按扩展名顺序加载完常规贴图后，"
                + "仍会重读 .psd 上传 GPU 再丢弃并刷出重复纹理警告，造成显存泄漏。\n"
                + "本项：在文件扫描字典与预取列表里跳过已有同名常规后缀（.png/.jpg/.jpeg/.dds）的冗余 .psd，"
                + "无同名常规贴图时照常保留。不改第三方模组文件，关闭或上游清理后自动让路。"),

            new Entry("ariandelDiscreteTickIntNormalize", GroupSpam,
                "【102】AriandelLibrary 离散关键帧 <tick> 小数等价规整",
                "问题：AriandelLibrary 的动画定义在离散整型通道（facing 等）把 8 个帧时刻写成小数，"
                + "加载时触发 48 条 Parsed as int 警告（原版按向零截断强制读为整数）。\n"
                + "本项：仅在 XML 加载期对 AriandelLibrary 已知离散整型通道中绝对值不小于 1 的 <tick> 小数按原版等价规整为整数，"
                + "绝不触碰浮点曲线与小于 1 截断为 0 的潜在真缺陷；上游改写为整数后自动让路。",
                "GNH.LocalFixes.Patch_LoadModXML_AriandelDiscreteTickFix"),

            // ---------------- 兼容与判定 ----------------
            new Entry("patchVerbPropertiesAdjustedRange", GroupCompat,
                "【2】射程计算空引用",
                "原版算射程时有两处直接使用「攻击者」却没有先判空，特定情况下会刷空引用。本项补上判空。", "GNH.LocalFixes.Patch_VerbProperties_AdjustedRange"),

            new Entry("patchModListerHasActiveModWithName", GroupCompat,
                "【4】XML 补丁按名字判定 DLC 失效",
                "中文环境里 DLC 的显示名会被语言包翻译（Royalty → 皇权），"
                + "于是补丁里写 <li>Royalty</li> 的判定会静默失败、整块补丁被跳过（而且一条日志都不打）。"
                + "本项让英文短名与中文显示名都能匹配。", "GNH.LocalFixes.Patch_ModLister_HasActiveModWithName"),

            new Entry("patchListerThingsRejectMislabeledInstrument", GroupCompat,
                "【11】非乐器不许进「乐器」分组",
                "在物品登记进分组的那一刻检查「def 说是乐器、真实类型却不是」的对象并挡回去，"
                + "于是根本不会有东西混进去。与「音乐淡出每帧报错」那一项配套，建议一起开。", "GNH.LocalFixes.Patch_ListerThings_Add_RejectMislabeledInstrument"),

            new Entry("xmlExtensionsFindMod", GroupCompat,
                "【14】XmlExtensions 的 FindMod 判定失效",
                "同样是「按名字判定 DLC」的毛病，但走的是 XmlExtensions 自己那条代码路径"
                + "（与本补丁包另一处修复互不重叠，两者都要开才完整）。"),

            new Entry("patchLoadModXMLFilterTelandaGenes", GroupCompat,
                "【24】ElToro Patches 与 telanda 抢 defName",
                "两个模组各自定义了一整套 RaceGeneDef，而且 25 个完全重名、互相覆盖。"
                + "本项让它们不再互抢；telanda 缺席时还会顺手把无人消费的那批数据表安静地摘掉。", "GNH.LocalFixes.Patch_LoadModXML_FilterTelandaGenes"),

            new Entry("patchGenTypesPreferTelanda", GroupCompat,
                "【34】RaceGeneDef 类型名解析到正确的一份",
                "当 telanda 的动物遗传模组与 ElToro Patches 同时在场时，同一个类型名会同时存在于两个程序集。"
                + "本项保证解析到 telanda 的那一份；telanda 不在场时什么都不做。", "GNH.LocalFixes.Patch_GenTypes_PreferTelanda"),

            // ── 2026-11-05 新增（ExtraWeapon2，来自玩家求助的复现线索）──
            //    【42】死亡路径护栏 —— 给 EW2 的 Notify_KilledPawn postfix 加 Finalizer，
            //         让它自己的异常不再中断排在后面的死亡处理。
            //
            //  ⚠ 2026-11-05 复审订正：本条最初的说明写成「EW2 的遍历既没判空、也会撞上集合
            //    被改动」，**与反编译事实不符**。实际 EW2 那层遍历是
            //      for (i…) if (weapons[i]?.Weapon is ThingWithComps x) yield return x;
            //    —— 索引遍历、逐项判空，比原版自己的 foreach 还稳。
            //    真正的风险在被调的 ThingWithComps.Notify_KilledPawn：它读 pawn.Ideo、
            //    再遍历这武器身上所有 comp，第三方 comp 一抛就中断整条 postfix 链。
            //    文案已按事实改写；护栏本身仍然成立，只是理由换了。
            new Entry("ew2DeathPathRepair", GroupCompat,
                "【42】ExtraWeapon2 击杀回调兜底",
                "ExtraWeapon2 在「角色死亡」的统一通知点（Pawn_EquipmentTracker.Notify_KilledPawn）挂了"
                + "一个 postfix，遍历额外武器、逐个调原版的 Notify_KilledPawn。"
                + "它自己那层遍历已经做了防护（按索引走、每项判空），真正的风险落在被调的那个原版方法上："
                + "它会读 pawn.Ideo，再遍历这件武器的所有 comp —— 任何一个第三方 comp 抛异常，"
                + "都会中断整条 postfix 链，排在它后面的死亡处理"
                + "（掉装备、尸体生成、记录与关系更新）就全部跳过，一次死亡会停在半截。"
                + "本项给那层 postfix 加一层 Finalizer：捕获、留日志、吞掉。"
                + "\n\n★ 不改 ExtraWeapon2 的任何逻辑，只保证它的异常不外溢；"
                + "前 3 次打完整堆栈，之后只计数，不会刷屏。"),

            // 【55】与【54】是同一类：日志里只有一行红字，实际是一整块功能没跑起来。
            //   区别是它自己能 fail-soft（上层有 try/catch），所以危害只到「那一次背景修正没做成」。
            new Entry("rqpFactionLeaderGuard", GroupCompat,
                "【55】帝国头衔生成时的集合改动异常",
                "「Real Faction Guest」在给派系领袖校正背景故事时，"
                + "会在遍历某个集合的过程中改动它 —— 于是抛"
                + "「Collection was modified」，被它自己的上层 catch 掉、"
                + "记成一条「FactionLeaderValidator Failed」加整段堆栈。"
                + "这条异常只在世界生成「初始化帝国头衔」那一步出现一次，"
                + "它自己的 try/catch 本来就会接住，所以**游戏不会中断**；"
                + "真正的影响是那一次背景修正没做成，外加日志里多一段吓人的红字。"
                + "本项只把这一种异常单独摘掉并合并成一条提示。"
                + "\n\n★ 如实说明：这属于「让日志说实话」，不是「把功能修好了」——"
                + "要真修得改那个模组的遍历写法，风险远高于收益，故不做；"
                + "\n\n★ 别的异常（含真正的空引用）原样上抛，一个都不替别人兜。",
                "GNH.LocalFixes.RqpFactionLeaderValidatorGuardFix"),
            // 【69】2026-11-16 玩家实测反馈（两轮会话确认，附截图与改年龄对照实验）。
            new Entry("nmmTabCustomRaceMissing", GroupCompat,
                "【69】人工种族的「裸体评价」页签不出现",
                "有些种族（实测 Aya 系列 13 个全中）在自己的 XML 里**另起一个根**，"
                + "并手抄了一份 15 项的原版 inspectorTabs —— 既不继承原版 `BasePawn`，"
                + "那份拷贝里也没有本页签。而本页签是靠 patch 挂到 `BasePawn` 上的，"
                + "所以这类种族天然拿不到：页签压根没进 `inspectorTabs`。"
                + "结果是模组机制一切正常（全裸照常遮体、走光照常掉心情），只有这个页签没有，"
                + "而且**与年龄无关**。"
                + "本项在语言注入之后、ResolveReferences 之前，给「自己写了页签列表、"
                + "但漏了这一项」**人形**种族补上 —— 不止 Aya 系列，任何这样写的种族都会被你补到。"
                + "\n\n★ 判据用原版必有的 `ITab_Pawn_Health`：只补本来就是「人形 pawn 页签栏」的 def；"
                + "\n\n★ 动物没有健康页签、物品建筑没有 race、非人形种族也被提前排除，都不在范围内；"
                + "\n\n★ 原版人类、鼠族这类正常继承的种族本来就含本页签，会被直接跳过，零影响；"
                + "\n\n★ **不写死页签类名**：合并版注册的是 `ITab_Pawn_NMMRouter`、两个独立模组注册的是 "
                + "`ITab_Pawn_NMMOpinions`，两者并存；本项从 Def 数据里把**实际在用的那个类型**"
                + "原样取出来用，所以 1.5/1.6/1.7、合并版与独立版都能对上；"
                + "\n\n★ 关掉本项 → 页签回到原状。"),

            new Entry("lhBodyTypesOwnTextureOnly", GroupCompat,
                "【80】LH 胸腹扩展误放大其他种族高清 SA 贴图",
                "问题：LH 胸腹扩展把其他种族正常的 1024／1200 像素等高清 SA 部件误当成自身大画布，按宽度÷512放大，导致雪兔等胸部、臀部与对位异常。\n"
                + "本项：仅放行 LH 自身贴图使用原放大逻辑，其他模组的贴图保持原尺寸；不改 LH 文件，未启用 LH 或关闭本项时不介入。",
                "GNH.LocalFixes.LHBodyTypesTextureScopeFix"),

            new Entry("rimefellerReloadOnMainThread", GroupCompat,
                "【81】Rimefeller 后台线程刷新建筑师面板导致报错",
                "问题：Rimefeller 经 HugsLib 在后台线程刷新建筑师面板，启动时触发 12 条跨线程贴图报错和 1 条 BAM 异常。\n"
                + "本项：把刷新延后到主线程；还没进入游戏时跳过，避免 BAM 启动期空引用。",
                "GNH.LocalFixes.RimefellerReloadThreadFix"),

            new Entry("lovePartnerNullRelationsGuard", GroupCompat,
                "【82】ShameAndDesire 机械族目击触发恋人查询空引用",
                "问题：ShameAndDesire 在机械族目击或互动时查询恋人，但机械族没有社交关系表，触发 NullReferenceException（实测一次目击 19 条）。\n"
                + "本项：无社交关系表的角色一律按「没有恋人／前任」处理；正常角色逻辑不变，不改 ShameAndDesire 原文件。",
                "GNH.LocalFixes.LovePartnerNullRelationsGuard"),

            new Entry("ravenRjwCompatSexHelperFix", GroupCompat,
                "【83】RavenRace NSFW 的 RJW 兼容补丁引用旧 API 导致性行为失败",
                "问题：RavenRace NSFW 的 RJW 兼容补丁按旧版 RJW 编译，引用了已不存在的 SexInteraction.get_Sextype()，性行为一进入互动选择就抛 MissingMethodException。\n"
                + "本项：只解绑这一条坏 Prefix，换上兼容新版 RJW 的等价 Prefix，保留「手动选定互动强制应用」；作者重编修复后自动让路。",
                "GNH.LocalFixes.RavenRjwCompatSexInteractionFix"),

            new Entry("milianChancellorShroudInitGuard", GroupCompat,
                "【84】MilianChancellor（代行者）初始化被新版 AriandelLibrary 补丁异常中断",
                "问题：AriandelLibrary 更新后，MilianChancellor 初始化时对 AL_ShroudPower.CanCast 的补丁被 Harmony 拒绝，静态构造抛出 ArgumentException，导致代行者后续初始化全部中断。\n"
                + "本项：仅拦下这一条异常，让其余初始化继续；ShroudPower 子功能仍待上游修复。AL_ShroudPower 恢复自行声明 CanCast 或该属性消失时自动让路。",
                "GNH.LocalFixes.MilianChancellorShroudInitGuardFix"),

            new Entry("eltoroBestialLoversNullRelationsGuard", GroupCompat,
                "【85】ElToro_BAddon 的 BestialLovers Postfix 未判 relations 为空导致机械族目击报错",
                "问题：ElToro_BAddon 给原版恋人查询挂的 BestialLovers Postfix 没有判 first.relations 为空；S&D 让机械族目击时【82】已安全返回 false，但该 Postfix 仍解引用 relations，触发 NullReferenceException。\n"
                + "本项：只在 first/second 为空或 first.relations 为空时跳过这个 Postfix，保留原有结果；正常 Pawn 的人兽恋三种关系判定不变。",
                "GNH.LocalFixes.ElToroBestialLoversNullRelationsGuard"),

            new Entry("autoTranslatorLegacyMeasureSummaryGuard", GroupCompat,
                "【86】AutoTranslator 旧版 UI 测量拦截在世界生成模组摘要窗内触发原生崩溃",
                "问题：AutoTranslator 4.6 的旧版 UI 测量拦截（ResolveLegacyTextForMeasurement.Prefix）在生成世界加载界面绘制 ModSummaryWindow 时被 Text.CalcSize 高频调用，多份崩溃转储显示其 UIInterceptor 内触发原生 0xC0000005 访问违例。\n"
                + "本项：仅在 ModSummaryWindow.DrawContents 绘制期间临时跳过这条旧版测量拦截，文本度量回到游戏原版；绘制结束即恢复，普通游戏界面照常。只针对已知受影响的 AutoTranslator MVID，作者更新后自动让路；若更新后生成世界仍崩，请反馈新版本日志与 MVID。\n注意：原生 AV 的确切根因尚待作者确认，本项只避开已定位的崩溃窗口，不保证其它界面或其它根因不再崩，仍需长期观察。",
                "GNH.LocalFixes.AutoTranslatorLegacyMeasureSummaryGuard"),

            new Entry("voidUniverseFootprintCurrentMapGuard", GroupCompat,
                "【87】VoidUniverseVGE 生成新地图时误用当前地图导致空引用",
                "问题：VoidUniverseVGE 的引擎足印补丁在生成地图时读取 Find.CurrentMap，而此时当前地图为空，触发空引用。\n"
                + "本项：只在这条空引用发生且传入的地图有效时，改用该地图按原逻辑完成足印判定；普通地图仍执行作者原补丁。",
                "GNH.LocalFixes.VoidUniverseFootprintCurrentMapGuard"),

            new Entry("filterRemovedAriandelExt", GroupCompat,
                "【88】AriandelLibrary 1.7 移除旧扩展导致特质与补丁条目丢失",
                "问题：AriandelLibrary 1.7 删掉了 AL_PsychicShockReflect_Extension，勇者艾娜、米莉拉角色拓展"
                + "及米莉拉金羽特殊招募恢复补丁仍直接或通过 Patch 引用它，导致特质加载失败并刷 6 条红字。\n"
                + "本项：仅当该类型不存在时在 LoadModXML 与 ApplyPatches 合并期摘除该已移除死引用节点，"
                + "保住特质本体与其余有效扩展（轻微让步：缺已移除的反弹心灵冲击效果）；1.6 或作者加回类型后自动让路。",
                "GNH.LocalFixes.Patch_LoadModXML_FilterRemovedAriandelExt"),

            new Entry("cqfPrefixCapturedVarCompat", GroupCompat,
                "【93】Custom Quest Framework 任务参数写法导致参数被丢弃",
                "问题：CQF 的 RKU_GuerrillaSurvivor 将任务参数写成 <name>/<value> 双子节点，原版 PrefixCapturedVar 只收单子节点，报 2 条错并丢弃参数。\n"
                + "本项：仅对 <name>/<value> 双子节点按原版等价方式赋值并保留 TKeySystem.MarkTreatAsList；作者改回标准写法后自动让路。",
                "GNH.LocalFixes.CqfPrefixCapturedVarCompatFix"),

            new Entry("roeTwoHanderWeaponsOnly", GroupCompat,
                "【94】Rules of Engagement 的 Mass>=2.6 补丁误污染全库建筑",
                "问题：ROE 的 tacticsPatches.xml 漏限武器范围，把所有重量 >= 2.6 的建筑/家具强塞 TwoHander 扩展，占掉 modExtensions 并导致渡鸦 3 栋 T3 建筑丢失研究前置、报 2 条红字。\n"
                + "本项：沿 XML 继承链仅给真武器追加 TwoHander，拦截建筑与非武器误注入；作者收紧 XPath 后自动让路。",
                "GNH.LocalFixes.RoeTwoHanderWeaponsOnlyFix"),

            new Entry("cqfRimTalkDialogCloseCompat", GroupCompat,
                "【95】CQF RimTalk 对话窗口关闭回调新旧版签名失配致联动中断",
                "问题：RimTalk 更新后把对话关闭事件改为双参数签名，旧版 CQF 联动包仍按单参数绑定，触发绑定异常并导致整包联动失效。\n"
                + "本项：在联动模组初始化后自动补齐双参数兼容转发回调；上游改用新签名后自动让路。",
                "GNH.LocalFixes.CqfRimTalkDialogCloseCompatFix"),

            new Entry("oarkRatkinXenotypeIdempotent", GroupCompat,
                "【96】OARK 鼠族基因扩展对 Baseliner 异种补丁未做幂等检查",
                "问题：OARK 鼠族基因扩展与非官方鼠族包先后改写同一处 Baseliner 异种配置，因未先检查目标节点是否已改过而报 2 条补丁失败红字。\n"
                + "本项：在执行该两步补丁前判断目标状态已满足时幂等放行；上游加条件守卫后自动让路。",
                "GNH.LocalFixes.OarkRatkinXenotypeIdempotentFix"),

            new Entry("dedupThirdPartySameModDefs", GroupCompat,
                "【97】Retentacled 与 UAP 各自包内重复定义同名 Def",
                "问题：Retentacled 与 UAP 各自在同模组内重复写了完全相同的 Def 定义，每次启动固定报 2 条重名覆盖红字。\n"
                + "本项：在 XML 汇总期仅对同模组内指定重名项保留首份并跳过后续重复副本；上游去重后零命中静默让路。",
                "GNH.LocalFixes.Patch_LoadModXML_DedupThirdPartyDefs"),

            new Entry("autoTranslatorDefReloadGuard", GroupCompat,
                "【98】AutoTranslator 热重载把占位词条与重复键误判为注入失败",
                "问题：实时翻译核心热重载词库时，把未翻译占位词条和同类型重复键也计入致命失败标志，误报整批词库重载失败红字。\n"
                + "本项：把占位跳过与重复键归入不可用路径计数，保留真实异常告警；上游升级改判后自动让路。",
                "GNH.LocalFixes.AutoTranslatorDefReloadGuardFix"),

            new Entry("ariandelPsylinkShortDescGuard", GroupCompat,
                "【100】Ariandel Library「启灵调和」把整段描述误填进短标题位置",
                "问题：Ariandel Library 的仪式模板 AL_RitualPattern_PsylinkAttunement 把 shortDescOverride（文化列表第一行的短标题）写成了整段描述；VEF 自动补回隐藏仪式时经 RitualPatternDef.Fill 带入文化，并随旧 .rid / 存档持久化，导致「启灵调和」第一行被撑成一大段、提示框重复整段描述。\n"
                + "本项：只在内存中对这个仪式做归一，把被污染的长描述换回规范短标题（灵能调和 / Psylink Attunement），并清掉短描述缓存；不改第三方文件、不改 .rid、不写存档，下次正常保存自然写回。上游修成规范短标题后自动让路。",
                "GNH.LocalFixes.AriandelPsylinkShortDescGuardFix"),

            new Entry("whorebedsCumworksCompsContainer", GroupCompat,
                "【103】RJW - Whorebeds 三张窑子床缺失 <comps> 容器致精液管网挂载失败",
                "问题：Ed86.RJW.Whorebeds 的 RJW_Bed / RJW_DoubleBed / RJW_RoyalBed 未显式声明 <comps> 子节点，Unlimited Cumworks 的 XML 补丁找不到目标节点并报 2 条红字，使窑子床丢失精液管网收集组件。\n"
                + "本项：在 LoadModXML 阶段仅当两模组同时启用且节点尚未拥有 <comps> 时补上一个空 <comps /> 容器，让原补丁自然生效；不改第三方文件。作者补齐后自动让路。",
                "GNH.LocalFixes.Patch_LoadModXML_WhorebedsCompsContainerFix"),

            new Entry("dragonianDedupXenotypeIcons", GroupCompat,
                "【104】龙娘种族（DragonianRaceMod）同模组自重名 XenotypeIconDef 报错",
                "问题：DragonianRaceMod 在同一份 XML 内连续定义了两次同名的 4 个 XenotypeIconDef（普通龙娘与黑龙娘各一组），原版加载器仅保留首次定义并稳定报 4 条重名红字。\n"
                + "本项：在 LoadModXML 阶段保留首次定义（与原版实际入库 100% 一致），仅跳过同模组内第二次及后续重复声明；不改第三方文件。上游去重后自动让路。",
                "GNH.LocalFixes.Patch_LoadModXML_DragonianDedupIconsFix"),

            new Entry("magicStorageRavenDroneV119Compat", GroupCompat,
                "【105】Magic Storage 与渡鸦种族 v1.1.9 无人机物流签名变更兼容",
                "问题：渡鸦 v1.1.9 将 IsIndexedPhysicalSourceValid 改为 3 参 IsPhysicalCandidate，将 VanillaStorageCapacity 改为 5 参重载，使 Magic Storage 兼容模块整体抛出异常并放弃安装全部 7 条无人机物流补丁。\n"
                + "本项：仅当旧签名已移除且新版 7 处目标完整匹配时接管 RavenDroneCompatibility.Apply，桥接新版签名并完整复用原补丁链；任一上游改版即自动让路。",
                "GNH.LocalFixes.MagicStorageRavenDroneCompatFix"),

            new Entry("msxMagicStorageTopologyBridge", GroupCompat,
                "【106】MSX 跨区传送器对新版 Magic Storage 拓扑变更即时刷新桥接",
                "问题：新版 Magic Storage 移除了 MapComponent_StorageNetworks.FinishTopologyChange，改由 NotifyNetworkClients 发通知；MSX 启动找不到旧方法并报错，导致跨区网络退化为仅靠慢轮询刷新。\n"
                + "本项：仅在确认旧方法缺失且 MSX 仍探测该方法时，将 MSXBridge.OnTopologyChanged 静态绑定到 NotifyNetworkClients 恢复即时刷新，并降级首条失效红字；上游对齐后自动让路。",
                "GNH.LocalFixes.MsxMagicStorageTopologyBridgeFix"),

            new Entry("ravenRjwCumpilationFluidFix", GroupCompat,
                "【107】渡鸦 RJWCompat 与新版 Cumpilation 体液收集 3 参签名失配",
                "问题：新版 Cumpilation 将 HandleFluidGatherer 扩展为 3 参并带默认值，渡鸦 RJWCompat 的 TargetMethod 仍按旧 2 参严格查找而抛异常并被隔离。\n"
                + "本项：仅当旧 2 参已不存在、新 3 参存在且原 TargetMethod 抛出 MissingMethodException 时，在 Finalizer 中将其安全重定向至 3 参目标方法；上游升级后自动让路。",
                "GNH.LocalFixes.RavenRjwCumpilationFluidCompatFix"),

            new Entry("rsmfMechDispatcherCompatFix", GroupCompat,
                "【108】RSMFInventoryGoodsFilter 与新版 SimManagementLib 机械体派工签名兼容",
                "问题：新版 SimManagementLib 将 ShouldTryDispatch 改为单参 (Pawn)，RSMF 补丁仍声明未使用的 int now 参数导致参数解析失败并被隔离。\n"
                + "本项：仅当旧双参不存在且原补丁仍带失效参数时屏蔽原坏补丁的 Prepare，并挂载零分配等价 Postfix 到单参 ShouldTryDispatch 恢复工作模式判断；上游更新后自动让路。",
                "GNH.LocalFixes.RsmfMechDispatcherCompatFix"),

            new Entry("slaveKimonoTextureCaseFix", GroupCompat,
                "【109】SA 奴隶服装 Slavekimono 贴图文件名大小写不符致缺图红字",
                "问题：Sized Apparel for Slaves 的 Apparel_Slave.xml 声明小写 Slavekimono，而磁盘 Fat／Hulk／Male 主图与 Thin 遮罩共 15 张 PNG 文件名误写大写 SlaveKimono_，导致穿戴报错缺图且遮罩失效。\n"
                + "本项：仅在内存纹理索引与前缀树中将这批错位键原地重映射为小写 Slavekimono_，不改第三方磁盘文件、不覆盖已存在小写键；上游统一文件名后自动让路。",
                "GNH.LocalFixes.SlaveKimonoTextureCaseFix"),

            new Entry("veeAnimalMutatorCompatFix", GroupCompat,
                "【110】Vanilla Landmarks Expanded 动物生态突变器缺失校验与空引用修复",
                "问题：Vanilla Landmarks Expanded 的毒系等 6 个动物生态突变器未在世界生成期校验群系是否确有对应野生动物，且复用永不刷新的单例缓存列表；遇到无匹配动物的群系时毒系报红字，捕食者／猎物／飞禽／沿海／夜行 5 类更会因返回 null 直接抛出空引用异常。\n"
                + "本项：为这 6 个类补齐世界生成期群系有效动物前置校验，并按群系与沿海状态线程安全缓存动物列表（空表返回空列表而非 null），完整保留原筛选规则与子类倍率，不改第三方文件；上游补齐校验或重构缓存后自动让路。",
                "GNH.LocalFixes.VeeAnimalMutatorFix"),

            new Entry("hugsQuickstartCoverageCompat", GroupCompat,
                "【112】HugsLib 快速测试硬编码 5% 球面致多派系基地选址饱和报错",
                "问题：HugsLib 的快速测试加载器硬编码传入 0.05 极微星球覆盖率，千余模组环境下几十个非隐藏初始派系首府与道路节点会瞬间占满可建陆地，连续报多条「Failed to find faction base tile」。\n"
                + "本项：在传给 WorldGenerator.GenerateWorld 前按实际非隐藏初始派系定居点数量自适应上调测试球面覆盖率，轻度环境保持原样 5%；上游提供配置或提升覆盖率后自动让路。",
                "GNH.LocalFixes.HugsQuickstartCoverageCompatFix"),

            new Entry("deityNameRuleCaseAndExhaustionFix", GroupCompat,
                "【113】原版基督教神明语法小写 [color] 失效与单神名池耗尽报错",
                "问题：原版基督教神明命名规则包 NamerDeityChristian 误把 GlobalUtility 大写颜色规则写作小写 [color]，导致 40 个着色名称全部作废仅余上帝与基督两词；同时模因在跨文化生成神明时禁用数字后缀，小词池全部占满后必报「Could not get new name」。\n"
                + "本项：将 NamerDeityChristian 内存规则中的小写 [color] 修正为 [Color] 并重置规则缓存，在确认神名词池真实耗尽时才按原版编号规则生成唯一神名；上游修正大小写或放开后缀后自动让路。",
                "GNH.LocalFixes.DeityNameRuleCaseAndExhaustionFix"),

            new Entry("retentacledTStripStubGeneFix", GroupCompat,
                "【114】触手之爱遗留残桩基因 TStrip 缺图标与污染异种人外观栏",
                "问题：Amor Tentaculum - Re-Tentacled 的废案残桩基因 TStrip 未挂载任何实际扩展效果，却把图标指向已归档路径 Genes/Tentacle_Body，且误归入外观分类，导致创建异种人界面出现洋红缺图方块、可被随机抽进基因包，并被旧机翻包覆写为「面对爱欲打击者」。\n"
                + "本项：仅当 TStrip 仍为空壳残桩时，将其图标路径修正为同模组实际存在的 TexturesOld/Tentacle_Body，归入该模组自身的隐藏分类 HiddenTentacleGenes 并退出随机基因包池（保留定义不破坏旧存档），同时在旧机翻覆写该词条时还原标准简中译名；上游实装效果或自行调整后自动让路。",
                "GNH.LocalFixes.RetentacledTStripStubGeneFix"),
            new Entry("fpaUndressPreserveHairVisibility", GroupCompat,
                "【117】FantasyPornAnimation 脱衣期覆写露发掩码导致女方变光头",
                "问题：FPA 性爱脱衣期间会直接重算并整字段覆写 PawnDrawParms.skipFlags，抹除 HAT 等头饰模组已清掉的 Hair 跳过位，使原本正常露发的角色一脱衣就变光头。\n"
                + "本项：采用单调子集约束，保证脱衣重算仅减少被脱衣物遮挡位、绝不新增进入 FPA 前原本未触发的遮挡位；上游不再覆写掩码后零副作用让路。",
                "GNH.LocalFixes.FpaUndressPreserveHairVisibilityFix"),
            new Entry("fpaDoggyWalkTimerAndLoopFix", GroupCompat,
                "【118】FantasyPornAnimation 边走边做负高潮、切动画重置与高潮后无限续命",
                "问题：FPA 在边走边做或靠墙时拉高 sex_ticks 未同步抬高 orgasmStartTick 致高潮计数跌成负数（如 -14/-22）；每 250 ticks 自动漫步反复重置计时，停下切换其他动画还把全部计数清零并被 HornyTracker 乒乓拉回，高潮结束又因 KeepJobAlive 反向拔高 ticks_left 无限续做直到倒地。\n"
                + "本项：同步校准高潮起点杜绝负计数，限制非超频模式单场自动漫步次数并阻止切动画归零与乒乓回切，高潮后温柔收尾结束；同时实时探测 RJW「超频做爱（neverendingsex）」按钮并 100% 保护其持续不停做特性。",
                "GNH.LocalFixes.FpaDoggyWalkTimerAndLoopFix"),
            new Entry("multipleOrgasmClimaxFxCompat", GroupCompat,
                "【119】MultipleOrgasm 与 ClimaxFX 冲突致高潮条卡 100 及每秒 60 次无限喷水",
                "问题：RJW多重高潮默认 min_ticks_to_orgasm=180 恰好等于 RJW 阈值 orgasmstick，导致 sex_ticks 被钳到 180 且未同步 orgasmStartTick，每 Tick 重入 Orgasm() 让高潮条卡死在 100/100；叠加高潮特效缺少帧间隔节流时触发每秒 60 次无限喷水。\n"
                + "本项：按距阈值的有效行程缩放并保底不低于阈值+30 同步校准起点，且对 ClimaxFX 同一角色补充 30 ticks 节流；双侧各自独立探测与让路，保留多重高潮加速减速与正常喷水体验。",
                "GNH.LocalFixes.MultipleOrgasmClimaxFxCompatFix"),
            new Entry("autoTranslatorRespectLaterModOverrides", GroupCompat,
                "【120】阻止 AutoTranslationCore MemoryDrop 回盖排在之后的汉化模组",
                "问题：AutoTranslationCore 会在启动预热与异步 MemoryDrop 阶段把 !Translation_AI_Pack 旧机翻词条强制注入内存，覆写加载顺序明明确认排在其后的手动汉化与补译模组。\n"
                + "本项：在早期预热及每次 MemoryDrop 完成时按原版加载顺序重放排在其后的 Keyed 与 DefInjected 覆盖并刷新静态缓存；无后置覆盖或上游已原生保护时零修改让路。",
                "GNH.LocalFixes.AutoTranslatorRespectLaterModOverridesFix"),
            new Entry("rjwGenesPheromoneMainThread", GroupCompat,
                "【121】RimMT 并行执行 RJW_Genes 催情信息素基因跨线程读取 MapPawns 报错",
                "问题：RimMT 在并行工作线程调用 Gene_Aphrodisiac_Pheromones.Tick，触发原版 MapPawns.get_AllPawnsUnspawned 跨线程禁止异常（每触发点持续刷红字并使信息素判定失效）。\n"
                + "本项：并行线程下先零分配筛除非触发帧，仅每 1250 ticks 命中帧经 RimMT.MainThreadInvoker 排回主线程执行，完整保留信息素逻辑；上游自带主线程判断后自动让路。",
                "GNH.LocalFixes.RjwGenesRimMtMainThreadFix"),
            new Entry("colonistBarBelowDevColonyGroupsCompat", GroupCompat,
                "【122】ColonistBarBelowDev 与 LTO Colony Groups 1.7 签名失配致启动报错",
                "问题：LTO Colony Groups 1.7 将 CalculateDrawLocs 重构为 2 参，仍按 1.6 旧 4 参查找的 ColonistBarBelowDev 将 null 传给 Harmony.Patch，触发 Static..cctor 空引用红字并使面板调节失效。\n"
                + "本项：仅当旧 4 参不存在、新版 2 参 CalculateDrawLocs(List<Rect>, out float) 存在且原补丁未自行更新时，安全重定向挂载至 2 参版本与 PlaceBesidePortraits；1.6 环境或上游修复后自动让路。",
                "GNH.LocalFixes.ColonistBarBelowDevColonyGroupsCompatFix"),

            // ---------------- 行为与设置 ----------------
            // ── 2026-12-18 合并原独立「GNH-SA 身体部位字段修复」为统一开关（不占修复编号）──
            //    保留 GNHSABodyPartFix.SAFixGameComponent / SAFixMapComponent 全名，旧存档组件引用可解析。
            //    非 Harmony 补丁：组件由 RimWorld 自动创建，但入口第一行检查本开关，关闭即零日志/零扫描。
            new Entry("saBodyPartFieldRestore", GroupCompat,
                "SA 身体部位字段被 AI 翻译写坏（原独立 SA 修复，已并入）",
                "AI 翻译把 Sized Apparel 的枚举/字段/骨骼名注入成中文后，智人阴部、阴茎不绘制，睾丸错位到躯干；乳房看似正常。\r\n\r\n"
                + "本项按五个体型固定的骨骼与部位顺序，先在偏移计算前恢复被翻译的骨骼名/部位字段并补回骨骼绑定。"
                + "只对 Human 与 SnowRabbit 生效（各用独立原始骨骼/部位表）；另在启动时还原原生 DefInjected 翻成中文的 SkeletonDef 骨骼名（aya/NL/希尔薇/战舰少女等全种族），并挂 AutoTranslator 4.6 运行时内存注入入口守卫，拦截已确认的 SizedApparel.* 逻辑字段（partName/boneName/defaultHediffName/bodyPartOf/customPath 等11类与 SkeletonDef.name；保留 label/description 机翻）；AutoTranslator 不在场或改版/字段未污染时安静跳过零写入。"
                + "原独立模组 gnh.cn.cys.sabodypartfix 已停止开发并推荐停用，由本项接管。"),

            new Entry("keepLeaderTitle", GroupBehaviour,
                "【15】保护自定义的领袖头衔",
                "开启时：你已经定好的领袖头衔（主席、教宗……这类）不会再被游戏重新随机，"
                + "改模因、点「随机符号」都不会动它。关闭后：完全恢复原版行为。"
                + "想给某个文化换头衔，把头衔清空（或临时关掉本开关）再点一次「随机符号」即可。", "GNH.LocalFixes.Patch_IdeoFoundation_KeepLeaderTitle"),

            new Entry("cumpilationSettingsRestore", GroupBehaviour,
                "【27】抵消「月经体液」强制关闭 Cumpilation 设置",
                "「RJW Menstruation Fluids」每次启动都会把 Cumpilation 的 9 个开关无条件写成关闭，"
                + "你在设置界面里打开也没用（下次启动又被按回去，而且它只改内存、从不写盘）。"
                + "本项在它之后按你自己存过的值恢复，不写死任何开关。"),

            // ── 2026-11-05 新增（ExtraWeapon2，来自玩家求助的复现线索）──
            //    【42】死亡路径护栏 —— 给 EW2 的 Notify_KilledPawn postfix 加 Finalizer，
            //         让它自己的异常不再中断排在后面的死亡处理。
            //
            //  ⚠ 编号说明：同批的「详细错误勘探」是**诊断工具、不是修复**（用户 2026-11-05 明确要求），
            //    已挪到列表最前面的「诊断工具」分组、且不占修复编号。
            //    因此这一项由 44 顶成 43，修复清单保持连续、不留空号。
            //
            //  ⚠ 2026-11-05 复审订正：本条最初的说明写成「EW2 的遍历既没判空、也会撞上集合
            //    被改动」，**与反编译事实不符**。实际 EW2 那层遍历是
            //      for (i…) if (weapons[i]?.Weapon is ThingWithComps x) yield return x;
            //    —— 索引遍历、逐项判空，比原版自己的 foreach 还稳。
            //    真正的风险在被调的 ThingWithComps.Notify_KilledPawn：它读 pawn.Ideo、
            //    再遍历这武器身上所有 comp，第三方 comp 一抛就中断整条 postfix 链。
            //    文案已按事实改写；护栏本身仍然成立，只是理由换了。
            new Entry("rjwOrgasmPacing", GroupBehaviour,
                "【35】修复 RJW 高潮节奏被弄乱",
                "症状：性行为时高潮值要么一直锁 0，"
                + "要么几秒内ྷ到 100 无限循环。"
                + "\n\n根因：「更自然的性欲（Organic Sexuality）」"
                + "用 Prefix + return false 把 RJW 的 SetupOrgasmTicks 整个接管，"
                + "换成它自己的公式 sex_ticks = 180 + duration ÷ (性交次数 × 0.1)，"
                + "而次数为 0 时直接给 int.MaxValue（永远不高潮）、"
                + "次数刷高后又只剩 12 tick 一轮（疯狂轮转）。"
                + "本项在它之后重算这两个数："
                + "检测到它在场就按它的公式算、只修两个 bug"
                + "（次数下限从 0 改为 1、上限从 100 降到 10），"
                + "它的精液系统完全不动；"
                + "没检测到就按 RJW 原文重算。"
                + "两种情况都把一轮钳进 [门槛+240, 门槛+总时长]，"
                + "即不短于 4 秒。关掉后完全恢复原行为。"),

            // ---------------- XML 补丁（可单独关闭） ----------------
            //
            // 这一组解决的是「Patches\ 下的 XML 补丁以前只能靠删文件关掉」这个体验问题。
            // 做法：给 PatchOperation.Apply 挂一个前缀，按 sourceFile 的文件名判断
            // 这一条属于哪个文件、对应哪个开关，关掉就直接跳过（不执行）。
            //
            // ⚠ 总控那一项（xmlPatchGate，本组最后一条、无编号）控制的是「这套开关机制本身是否生效」：
            //   关掉它 = 不跳过任何 XML 补丁 = 全部执行。它本身不修任何问题，所以不占修复编号。
            //
            // 组内一律按编号从小到大排；XML 补丁之间若有「补丁打补丁」的硬顺序，
            // 靠 About.xml 的 loadAfter 保证，见各条自己的说明。
            new Entry("xmlVfeeRoyalTitleExt", GroupXmlPatches,
                "【3】VFE Empire 爵位扩展被清空",
                "disroom.mashiro 把爵位的 modExtensions 整片换空，"
                + "而 WorldComponent_Hierarchy 取扩展时不判空 —— 会中断整轮世界组件初始化。"
                + "本项按「实际生效的 def」逐个补回。"
                + "⚠ 属于补丁打补丁：必须排在 disroom.mashiro 之后，见 About.xml 的 loadAfter。",
                xmlPatchFile: "VFEE_RoyalTitleExtFix.xml"),

            new Entry("xmlElToroAnimsRottiRef", GroupXmlPatches,
                "【7】通用动物动画指向已删的 Rotti",
                "动画定义里还列着已经被删掉的 Rotti 种族，加载时刷悬空引用。",
                xmlPatchFile: "ElToroAnimsRottiRefFix.xml"),

            new Entry("xmlVfePianoFirepit", GroupXmlPatches,
                "【8】VFE 钢琴/营火/石棺补丁没执行",
                "VFE 自己的 PatchOperationFindMod 比的是显示名，中文下 Royalty 被译成「皇权」而匹配不上。"
                + "本项补做那 8 条操作。"
                + "\n\n★ 若「中文名判定」那一项（findModLanguage）开着，VFE 自己就会执行，本项会自动匹配 0 个节点、不动作。",
                xmlPatchFile: "VFEPianoFirepitRestore.xml"),

            // 2026-10-29 补登记：下面两项原先与「HediffStage.visible」那条一起挤在
            // RJW17_XmlFieldCleanup.xml 一个文件里。而一个 Entry 只能挂一个文件名
            // （Entry.XmlPatchFile 是单个字符串），于是两项都进不了设置界面、也进不了统计。
            // 已把那个文件拆成两个（各留原注释），这里各建一个开关。
            new Entry("xmlTY2ValleyArtillery", GroupXmlPatches,
                "【13】溪谷联邦炮塔引用已删类型",
                "该模组往炮塔里塞了 VFE Security 1.6 已删除的 CompProperties_LongRangeArtillery，"
                + "整个 Def 加载失败、炮塔消失。本项把这个节点摘掉。",
                xmlPatchFile: "FixTY2ValleyLongRangeArtillery.xml"),

            new Entry("xmlOasfcTsarXenotype", GroupXmlPatches,
                "【18】金鸢尾兰「不知名的沙皇」缺 xenotypeSet",
                "该模板没有 xenotypeSet，生成出来会变成普通智人（没有鼠耳尾巴、脸还发黑）。"
                + "本项补一个固定的 Ratkin_OA —— 所以除了金鸢尾兰本体，还需要 "
                + "「[OA]Ratkin Faction: Oberonia aurea」这个框架模组在场（Ratkin_OA 由它提供）。"
                + "两者缺一，本项什么都不会做（补丁外层就是用那个模组名做守卫的）。",
                xmlPatchFile: "OASFC_TsarXenotypeFix.xml"),

            new Entry("xmlSnowRabbitTattooIcon", GroupXmlPatches,
                "【19】雪兔纹身图标大小写不符",
                "iconPath 与磁盘文件名大小写不一致，文化界面刷红字。本项改回真实文件名。",
                xmlPatchFile: "SnowRabbitTattooIconFix.xml"),

            new Entry("xmlIncestuosIssueRestore", GroupXmlPatches,
                "【30】补回被删掉的戒律 issue",
                "「乱伦许可」把 Incestuos_Disapproved_CloseOnly 的 issue 节点删了，"
                + "而它自己的 preceptClass 是空的 —— 打开文化界面一次刷 350 条空引用。"
                + "本项只把 issue 补回来，不复活被一并删掉的 comps。",
                xmlPatchFile: "IncestuosCloseOnlyIssueRestore.xml"),

            new Entry("xmlMiliraNavigatorUniform", GroupXmlPatches,
                "【31】米莉拉领航员制服的 layers / comps",
                "那件制服把父类的 apparel/layers 与 comps 写成了含空白文本的空元素，"
                + "导致每次染色都报「Failed to get last layer」，还丢了「避免友伤」。",
                xmlPatchFile: "MiliraNavigatorUniformFix.xml"),

            new Entry("xmlDamageDefPurificationBurn", GroupXmlPatches,
                "【32】把 HediffDef 当 DamageDef 引用",
                "Fortification Industrial - Citadel 在 damageMultipliers 里写了 PurificationBurn，"
                + "而它在 Monolyn Race 里是 HediffDef —— 每次都报「No Verse.DamageDef named」。"
                + "摘掉那条从来没生效过的倍率条目。",
                xmlPatchFile: "DamageDefPurificationBurnFix.xml"),

            new Entry("xmlConfigErrorCleanup", GroupXmlPatches,
                "【33】配置自检噪音 + 字段级清理",
                "一个文件里装着 11 节彼此独立的小修复（文件内用 A~K 编号，不用【N】—— 那会和全局修复编号撞车）："
                + "A 量子温控设备的通行性与射击/视线豁免、B softresin 被当成可装备物、"
                + "C Sex_MC_UAP 标签里的方括号（问题出在汉化，不在模组本身）、"
                + "D LT 贞操带/胸罩漏写耐久与可燃、E 两个基因分类的显示优先级撞号、"
                + "F OA 会计记录写了不存在的字段、G 三条指向「本机不存在的 def」的交叉引用、"
                + "H 缇瓦莱特两件贞操装备引用的缺失层补回、I 无限精液工坊漏加载的 PleasureDamage 伤害定义补回、J 餐厅套餐排除不能原版进食的营养凝胶（保留其物品、分类与原套餐算法）、K 墨诺灵：中世纪教会两条专属背景故事补 shuffleable=false 消除「no spawn categories」自检红字（只被固定剧本点名使用，不进随机池）。"
                + "\n\n每节都自带「目标不存在就整段不执行」的守卫，所以哪个模组没装都不会刷红字。",
                xmlPatchFile: "ConfigErrorCleanup.xml"),

            new Entry("xmlRjw17SraeLibField", GroupXmlPatches,
                "【36】1.7 下 SRAELib 字段缺失刷红字",
                "雪兔服装扩展（工坊 3668025052）的 1.6\\Assemblies 里躺着两个程序集名都是 "
                + "SRAELib 1.0.0.0 的 dll —— SRAELib.dll（19,456 字节，有 targetNullifyingHediffs）"
                + "与 SRAELib_old.dll（18,944 字节，没有），游戏加载到旧的那个，"
                + "于是 ThoughtDef_HediffAttraction 报「doesn't correspond to any field」。"
                + "\n\n本项在 1.7+ 删掉那个字段；1.6 下**不执行**（守卫用 Verse.MaterialDef 判版本）—— "
                + "因为 1.6 的 SRAELib 里该字段有效，无条件删会把「认知护盾免疫」一起删掉。",
                xmlPatchFile: "RJW17_SraeLibFieldCleanup.xml"),

            new Entry("xmlRjw17HediffVisible", GroupXmlPatches,
                "【37】HediffStage.visible 字段不存在",
                "某些模组给 HediffStage 写了 visible 字段，而 1.6 与 1.7 的 Verse.HediffStage 都没有这个字段"
                + "（只有 becomeVisible）→ 每次加载刷「doesn't correspond to any field in type HediffStage」。"
                + "删掉不改变任何行为，只消日志。两个版本都成立，无需版本守卫。",
                xmlPatchFile: "RJW17_HediffStageVisibleRemoval.xml"),

            // 2026-11-07 新增（来自全局日志排错，完整报告见
            //   docs\RimWorld-日志排错报告-20261107.md）
            //
            // ⚠ 这一项**必须**排在 dord.nuditymattersmore 之后执行 ——
            //   它删的是那个模组自己 XML patch 加进去的东西（补丁打补丁，硬约束）。
            //   目前已写进 About.xml 的 loadAfter；改顺序会让它变成空转。
            new Entry("xmlNmmStaleCompCleanup", GroupXmlPatches,
                "【43】裸体评价 1.7 重构后的过期 comp",
                "「[OWL] NMM Combined Edition」的 1.7 patch 仍在给 BasePawn/comps 追加 10 个旧架构的"
                + " CompProperties_*（BugsTracker / CoverBody / BraStatus / ExhibScore / NipSlip /"
                + " PrudeScore / VoyScore / WetShirt / NakedTime / Fixation），"
                + "而 1.7 的 dll 里那 10 个类型一个都不存在 —— 作者已重构成单一 CompProperties_NMM。"
                + "BasePawn 是 Human、全部动物、全部机械族的公共基类，而 comps 是整表解析："
                + "任意一项解析失败就整只 def 被丢弃，不是跳过那一项。"
                + "实测代价：344 个 ThingDef 消失（含 Human 本人）、8,304 条 cross-reference 报错、"
                + "连带 [DefOf] 绑定中断、主菜单每秒 1 次 NRE 持续 35 分钟。"
                + "本项只删掉那 10 个死引用，绝不补任何类型 —— "
                + "2026-11-09 就是因为补了一个「只有部分版本才有的」CompProperties_NMM，"
                + "把用旧版 NMM 的玩家整片炸掉（工坊评论区成片报找不到该类型）。"
                + "只有 success=Always：作者日后自己修好了会安静空转。"
                + "\n\n★ 不改那个模组的任何原始文件 —— 一切都在本补丁里做。",
                xmlPatchFile: "NMM_StaleCompCleanup.xml"),

            // ── 2026-11-10 第二轮新增（【45】【46】【47】）──
            //
            // 这三条原本是「直接改第三方模组文件」做的（见交接报告 2.1/2.2/3.4.2），
            // 本轮把它们**全部还原**并改成补丁。理由只有一条，而且是铁律：
            //   绝不去改别人模组目录里的东西，一切改动都写进本补丁包。
            // 直改 `Mods\` 下第三方 XML 的三个后果：玩家重装/模组管理器更新会静默覆盖、
            // GitHub 上没有记录、出问题时没有可追溯的 diff。
            new Entry("xmlHotwifeInverse", GroupXmlPatches,
                "【45】淫妻与公牛：10 个关系 def 写了不存在的字段",
                "「淫妻与公牛」（HotwifeRJW）的 10 个 PawnRelationDef 都写了一行 "
                + "<inverse>…</inverse>，而 RimWorld 的 PawnRelationDef **从来没有这个字段** —— "
                + "1.6 与 1.7 两份程序集都是 21 个字段、都没有它，原版数据 0 处引用。"
                + "所以这是作者写错，1.6 上一样报 10 条「doesn't correspond to any field」。"
                + "\n\n关系反向逻辑走 PawnRelationWorker、不读 def 上的字段，删掉这 10 个节点"
                + "不改变任何游戏行为，只是不再刷红字。",
                xmlPatchFile: "Hotwife_InverseFieldCleanup.xml"),

            new Entry("xmlHotwifeJobDriver", GroupXmlPatches,
                "【46】淫妻与公牛：一个 JobDef 指向不存在的类",
                "该模组的 FWQ_FamilyCheckIn 把 driverClass 写成了 "
                + "FamilyWitnessQuirks.JobDriver_FamilyCheckIn，而它的 dll 里根本没有这个命名空间 —— "
                + "真实存在的 JobDriver 只有 HotwifeRJW.Relationships.JobDriver_RelationshipConversation。"
                + "\n\n本项把它改指向那个真实类：def 保留、存档安全、日志干净。"
                + "（不删 def 是因为存档里若有小人在跑这个 job，删了会让 Scribe 找不到定义。）",
                xmlPatchFile: "Hotwife_JobDriverFix.xml"),

            new Entry("xmlRjwSkillSexOrder", GroupXmlPatches,
                "【47】RJW 的 Sex 技能缺排序扩展",
                "「角色编辑器 - 技能排序修复」（Character Editor - Skill Order Fix）要求每个 SkillDef "
                + "都带 SkillOrderExtension，否则那条技能**根本不进它的排序表**、编辑器的技能列表会错位。"
                + "RJW 的 Sex 技能没有这个扩展，于是每次启动刷一条 "
                + "「Skill Sex missing SkillOrderExtension」。本项按它自己的格式补一条 order=5 —— "
                + "原版技能是 120 到 10 每档 10，取 5 表示排在所有原版技能之后。"
                + "\n\n★ 三层守卫：目标修复模组不在场 / RJW 没装 / 扩展已存在，都不动作。",
                xmlPatchFile: "RJW_SkillSexOrderFix.xml"),

            new Entry("xmlCumworksBadCompRef", GroupXmlPatches,
                "【48】无限精液工坊：两个储液桶写了不存在的组件",
                "它的两个储液桶（CumworksNet_CumBucket / _Advanced_）各写了一行 "
                + "Class=\"RJW_Menstruation_Fluids.CompProperties_CumGatherer\"，"
                + "而那个类型在 ELT 月经体液模组的三个 dll 里都不存在 —— "
                + "MayRequire 只查模组是否启用、不查类型是否存在，所以这两行一路走到解析阶段才炸。"
                + "comps 是整表解析，一失效连宿主 ThingDef 一起丢，也就是说这两个桶本体里根本不存在。"
                + "本项把这两行删掉，宿主与其它组件都不动。"
                + "\n\n★ 按类型存在性让路：作者哪天把该类型加回来，本项自动不动作。",
                xmlPatchFile: "CumworksBadCompRefFix.xml"),

            new Entry("xmlMiliraApparelPaths", GroupXmlPatches,
                "【51】米莉拉服装贴图表里有重复条目",
                "米莉拉的「穿这件衣服就换成自家贴图」表里，BodyStrap 与 TribalA 这两条各出现了两次。"
                + "游戏往字典里塞第二条时会抛重复键异常，被 catch 吞掉 —— 表面上只是两条红字，"
                + "实际后果是**这张表的内容与作者预期不一致，该种族整套服装贴图替换会退回人类默认贴图**。"
                + "本项只在「真的重复了」的时候动手：先删掉该键的全部条目，再加回恰好一条。"
                + "\n\n★ 正常只有一条时 xpath 不命中，整段不执行，一个字节都不改 —— 所以上游修好后本项自动让路。"
                + "\n\n★ 本模组必须排在外星人SA纹理适配（adk.sar.alien）之后才有意义，About 里已写 loadAfter。",
                xmlPatchFile: "MiliraApparelPathsDedupe.xml"),

            // 【57】是 XML 层的：上游把 8 种寿司合并成 4 种，VOE 那个前哨没跟上。
            //   由 Patches\Patch_VoeSushiMigration.xml 执行，所以归在本组。
new Entry("xmlVoeSushiMigration", GroupXmlPatches,
                "【57】餐厅前哨还在产已被合并的 8 种寿司",
                "Vanilla Cooking Expanded - Sushi 在 1.6/1.7 把原来的 8 种寿司合并成 4 种，"
                + "旧 defName 全部删掉，并提供了官方的迁移定义。"
                + "但那份迁移只管**存档**里的引用，管不到模组 XML 之间的引用 ——"
                + "而 VOE 附加前哨的「餐厅」子模块正好是把 8 个旧名字直接写进产出列表里的，"
                + "于是加载期会连打 8 条「找不到 ThingDef」的 cross-reference 错误，"
                + "那个前哨的寿司产出也一并失效。"
                + "本项按上游给出的合并关系把 8 条换成 4 条，数值照抄原文件。"
                + "\n\n★ 如实写明让步：能产的寿司品种从 8 种变成 4 种 —— "
                + "这不是我们砍的，是上游自己合并的，我们只是让前哨跟上；产出数值一个都没动。"
                + "\n\n★ 上游哪天自己修好、或把新 def 改名，本项会自动让路（每条操作都设了「无论成败都继续」）。",
                xmlPatchFile: "Patch_VoeSushiMigration.xml"),

            // 【58】纯美术：texPath 少了一层子目录，图其实就在同族主包里。
            new Entry("xmlNivarianStarfallBeaconTexPath", GroupXmlPatches,
                "【58】涅瓦莲星陨信标贴图路径少一层目录",
                "涅瓦莲的附加包给「星陨信标」写的贴图路径是"
                + "「Nivarian/Building/starfall_beacon」，"
                + "而主包 keeptpa.NivarianRace 里那张图的实际位置是"
                + "「Nivarian/Building/StarfallBeacon/starfall_beacon.png」——"
                + "中间少了 StarfallBeacon 这一层。于是加载期报两条"
                + "「Could not load Texture2D」，游戏里那个建筑显示成紫白方块。"
                + "本项只把路径改成真正存在的那一条。"
                + "\n\n★ 图是同一套涅瓦莲美术、文件名一致，视觉呈现与作者原意完全一致；"
                + "\n\n★ 主包没启用时整段跳过（路径指向的是主包的 Textures）。"
                + "\n\n★ 「翠绿祝福」引用 lotus 的那条同样是少一层目录（正确位置是 "
                + "Nivarian/Building/VerdantLocus/lotus），已一并修好；"
                + "两条都只是把路径补全，用的都是本体自己那份原件，视觉与作者原意一致。",
                xmlPatchFile: "Patch_NivarianStarfallBeaconTexPath.xml"),

            new Entry("xmlAncientThreatIntField", GroupXmlPatches,
                "【59】一个整数字段被写成小数，每次加载刷 38 条",
                "「Ancient amorphous threat」用一条补丁往所有叙事者的父类里加了个组件，"
                + "其中「第几天触发」那一项写成了 0.5 —— 而它在引擎里是**整数**字段。"
                + "引擎不会报错，而是把 0.5 截断成 0，再打一条「Parsed 0.5 as int.」；"
                + "因为那条补丁加在「所有叙事者的父类」上，每个叙事者解析时各报一次，"
                + "于是 1 处写错被放大成每次加载 38 条。"
                + "本项把那个值写成显式整数 0。"
                + "\n\n★ 行为一点没变：原来那 0.5 本来就被截断成 0，这个事件一直就是「第 0 天触发」；"
                + "\n\n★ 没有改成 1，是因为那会把触发时间往后推一天，属于改作者的数值设计；"
                + "\n\n★ 作者哪天自己改成整数，本项自动让路（xpath 只匹配文本为 0.5 的那一处）。",
                xmlPatchFile: "Patch_AncientThreatIntFieldFix.xml"),

            // 【61】第三轮日志诊断 P1-1：LDR（边缘弹道导弹:【地球科技】）把 141 个
            //   Int32 字段写成了小数 —— 全被静默截断成 0。
            //   ★ 第三轮报告把这条标成「写入方未定位（C 级）」，本轮定位到了：
            //     IRBM 本体那份 XML 是干净的，写小数的是 LDR 的 Buildings_MissileSilo_LDR.xml。
            new Entry("xmlSiloTubeIntField", GroupXmlPatches,
                "【61】发射井的管子尺寸与开盖动画被截断成 0", "问题：发射井模组把 141 个整数字段写成了小数，导致管子尺寸和开盖动画被截断为 0。\n本项：把这些值写成显式整数，数值含义与原来相同；不改贴图或存档。",
                xmlPatchFile: "SiloTubeIntFieldFix.xml"),
            new Entry("xmlChangzhengDestroySound", GroupXmlPatches,
                "【77】长征工业写错的破坏音效名", "问题：长征工业的两栋建筑引用了不存在的破坏音效 BuildingDestroyed_Metal_Large，加载时反复报错。\n本项：把音效名改为原版相近的 _Big，保留破坏音效语义；不改数值或存档。",
                xmlPatchFile: "ChangzhengDestroySoundFix.xml"),

            // 【78】2026-12-05：美狐族（Miho）的两个童年背景把原版机械师植入物
            // RemoteRepairerImplant 直接写进 forcedHediffs，而 HAR 的
            // GenerateInitialHediffsPostfix 是「找到 addsHediff 的 RecipeDef 才给部位」——
            // 这个植入物在原版走的是「自植入物品」（部位写在 ThingDef RemoteRepairer 的
            // CompProperties_UseEffectInstallImplant/bodyPart = Brain 里），根本没有手术配方，
            // 于是 HAR 传 null，Hediff_Level.PostAdd 每次生成都报「has null Part」。
            //
            // ★ 修法是给 HediffDef 补 defaultInstallPart=Brain，而不是删掉 forcedHediffs 那行：
            //   删了会把「远程修理」能力一起拿走（那个 Hediff 带着 GiveAbility），
            //   补部位才保住原作者意图。
            new Entry("xmlMihoRemoteRepairerPart", GroupXmlPatches,
                "【78】美狐族背景故事塞了无部位的机械师植入物", "问题：美狐族两个童年背景把原版植入物直接塞入 forcedHediffs，缺少安装部位，加载时反复报「has null Part」。\n本项：为该植入物补上 defaultInstallPart = Brain，保留「远程修理」能力并挂到正确部位；不删背景或能力。",
                xmlPatchFile: "MihoRemoteRepairerPartFix.xml"),

            new Entry("xmlElToroBovineXrayKey", GroupXmlPatches,
                "【89】通用动物动画牛 X-Ray 透视键名多写 _2 后缀",
                "问题：ElToro 通用动物动画的牛动画 6_2 与 7_2 把透视节点键名误写成 RenderNodeTag_EltXrayBovineFuck_2，加载刷 4 条交叉引用错。\n"
                + "本项：仅在 _2 标签不存在且正确标签存在时改回 RenderNodeTag_EltXrayBovineFuck，恢复 X-Ray 贴图渲染。",
                xmlPatchFile: "ElToroBovineXrayKeyFix.xml"),

            new Entry("xmlIrbmLdrSpaceTorpedoes", GroupXmlPatches,
                "【90】边缘弹道导弹三个导弹组件漏守卫 SOS2 分类",
                "问题：nekotee.irbmldr 把 MayRequire 误写在外层 thingCategories 上，未装 SOS2 时仍报 3 条 SpaceTorpedoes 缺失错。\n"
                + "本项：仅当 SpaceTorpedoes 不存在时去掉该不存在的分类死引用；装上 SOS2 后自动让路。",
                xmlPatchFile: "IrbmLdrSpaceTorpedoesFix.xml"),

            new Entry("xmlTentaclecatRaceTag", GroupXmlPatches,
                "【91】触手猫引用不存在的 RJW 种族标签 animal",
                "问题：触手猫种族组写了不存在的标签 animal，加载报 1 条交叉引用错。\n"
                + "本项：仅当 rjw.RaceTagDef animal 不存在时去掉该死引用，保留 Skin 与全部原参数。",
                xmlPatchFile: "TentaclecatRaceTagFix.xml"),

            new Entry("xmlPanielIncestuousThought", GroupXmlPatches,
                "【92】Paniel_Race 免疫清单引用已被移除的 Incestuous 想法",
                "问题：乱伦许可移除了原版 Incestuous 想法，Paniel_Race 免疫清单仍引用它导致 1 条交叉引用错。\n"
                + "本项：仅当 ThoughtDef Incestuous 不存在时去掉该死引用；禁用乱伦许可后自动让路。",
                xmlPatchFile: "PanielIncestuousThoughtFix.xml"),

            new Entry("xmlRimImmortalZenMeditationIcon", GroupXmlPatches,
                "【99】仙路诡奇的禅定技能图标路径漏写 UI/ 且错写单数目录",
                "问题：仙路诡奇的禅定技能把图标路径漏写了 UI/ 前缀且错写成单数目录，导致进图时报缺贴图红字。\n"
                + "本项：仅在该技能仍为旧错路径时改为仙路核心实际存在的图标路径；上游改名后自动让路。",
                xmlPatchFile: "RimImmortalZenMeditationIconFix.xml"),

            new Entry("xmlUfliThrusterEmptyRelatedBuildCommand", GroupXmlPatches,
                "【115】清理 UFLI 推进器 relatedBuildCommands 空列表项",
                "问题：旧版联合轻工家具拓展在推进器 ThingDef 的 relatedBuildCommands 下留有空白 <li></li> 占位项，导致跨引用解析固定报 2 条空 DefName 红字。\n"
                + "本项：仅在检测到 relatedBuildCommands 下存在纯空白 <li> 时摘除，保留全部真实关联建筑指令；上游更新清理后零命中自动让路。",
                xmlPatchFile: "UfliThrusterEmptyRelatedBuildCommandFix.xml"),

            new Entry("xmlMiliraPortableConsoleApparelMerge", GroupXmlPatches,
                "【116】合并米莉拉便携控制台双 <apparel> 节点解决无层级报错",
                "问题：米莉拉帝国拓展的便携控制台 MiliraImperium_PortableConsole 声明了两个 <apparel> 节点，首个节点缺 <layers> 覆盖后续反序列化结果，穿戴后持续触发 Failed to get last layer 红字。\n"
                + "本项：将首个节点的 MiliraImperium_PortableConsole 标签补齐进第二个完整 <apparel> 后摘除首个残缺节点；作者合并后自动让路。",
                xmlPatchFile: "MiliraPortableConsoleApparelMergeFix.xml"),


            new Entry("xmlPatchGate", GroupXmlPatches,
                "让 XML 补丁也能单独关闭", "问题：XML 补丁原本没有独立开关，出问题只能整包关闭。\n本项：启用后为每个 XML 补丁提供单独开关；关闭本项则全部照常执行。本项不修具体缺陷。",
                "GNH.LocalFixes.Patch_PatchOperation_Apply"),

            // ──────────────────────────────────────────────────────────────────
            // 历史记录：曾经在本模组里、已经移除的条目（不是任何一个开关，读代码时别找它）
            // ──────────────────────────────────────────────────────────────────
            // ⚠ RimUnityPostFxUnpatch 曾经也在这一组里，2026-10-17 由用户指示移除。
            //
            // 原因：那场崩溃（crash-20261016-132826.txt）的根因是**本机引擎快照落后** ——
            //      D:\RimWorld-1.7 是 2026-10-13 的构建，而 RimUnity 0.1.7 是按**更新的**
            //      Waylith 引擎编译的，于是 CLR 找不到 PostEffectPass 的新重载。
            //      这是本地环境版本落后，**不是模组之间的兼容问题** —— 引擎快照更新后自愈，
            //      不该在兼容补丁里长期兜着。
            //
            // ⚠ 但「**不要停用 RimUnity**」这条警告仍然有效：ZuoYao_RavenRace 在编译时引用了
            //    RimUnity 的类型，停用会让整份程序集不可用，进而使大量 Def 解析失败
            //    （实测 3 分钟 5.7 万条 ERROR）。快照更新前若又崩，先升级快照 —— 别去停用 RimUnity。
            //
            // 完整推导见备份 _backup/pre-rimunity-postfx-20261016-134657/ 与当时的 RimUnityPostFxUnpatch.cs。


        };

        // ======================================================================
        // 查询
        // ======================================================================
        private static Dictionary<string, Entry> byId;
        private static Dictionary<string, string> idByPatchClass;

        // 建 `byId` / `idByPatchClass` 两个查询索引，惰性、只建一次。
        // `All` 里 Id 重复时保留第一条并打日志，**不抛** —— 索引坏了顶多查不到，不该让模组加载失败。
        private static void BuildIndex()
        {
            // 双检锁：设置界面与补丁安装可能在两个线程上同时走到这里。
            if (byId != null)
            {
                return;
            }
            lock (typeof(FixToggles))
            {
                if (byId != null)
                {
                    return;
                }
                Dictionary<string, Entry> ids = new Dictionary<string, Entry>();
                Dictionary<string, string> classes = new Dictionary<string, string>();
                for (int i = 0; i < All.Length; i++)
                {
                    Entry e = All[i];
                    ids[e.Id] = e;
                    if (!e.PatchClassName.NullOrEmpty())
                    {
                        classes[e.PatchClassName] = e.Id;
                    }
                }
                idByPatchClass = classes;
                byId = ids;
            }
        }

        /// <summary>语言键：标题。</summary>
        internal static string LabelKeyOf(string id)
        {
            return "GNH_LocalFixes_Toggle_" + id;
        }

        /// <summary>语言键：说明。</summary>
        internal static string DescKeyOf(string id)
        {
            return "GNH_LocalFixes_Toggle_" + id + "_Desc";
        }

        /// <summary>
        /// 某个 [HarmonyPatch] 类对应的开关 Id；没有对应项时返回 null
        /// （返回 null 表示「不受开关管辖，照常安装」—— 而不是「禁用」）。
        /// </summary>
        internal static string IdForPatchClass(string fullTypeName)
        {
            if (fullTypeName.NullOrEmpty())
            {
                return null;
            }
            BuildIndex();
            string id;
            return idByPatchClass.TryGetValue(fullTypeName, out id) ? id : null;
        }

        // ======================================================================
        // 设置界面的状态提示
        // ======================================================================
        //
        // 【为什么需要这个】
        //
        // 玩家看不出「这一项现在到底还有没有活干」。两种情况尤其容易困惑：
        //   ① 自己关掉了，但界面只有一个没勾的框，翻半天才发现；
        //   ② **被修的模组根本没装** —— 这一项从头到尾都在空转，
        //      却和真正在干活的项长得一模一样。
        //
        // 所以界面上只对**异常状态**做提示，正常项一律不标（避免噪音）。
        //
        // 【为什么不用「作者修好了」作为状态】
        //
        // 那需要每项各自写一套「目标现在是好的还是坏的」检测逻辑，
        // 三十六项没有统一判据，猜错方向反而会骗人。
        // 这里只做**能确定**的两件事：开关值、前置模组在不在场。
        // ======================================================================
        internal enum FixStatus
        {
            /// <summary>开关开着、前置也在场 —— 正常，界面不标注。</summary>
            Active,

            /// <summary>玩家在设置里关掉了。</summary>
            Disabled,

            /// <summary>这一项的前置模组没装 / 没启用 —— 修了也没对象。</summary>
            TargetMissing,
        }

        /// <summary>
        /// 开关 Id → 前置模组的 packageId。
        /// 只登记**依赖单一模组**的项；依赖多个来源、或修的是原版行为的，
        /// 一律不登记（不登记就不会误报「目标未安装」）。
        /// </summary>
        private static readonly Dictionary<string, string> requiresModById =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
        {
            { "nmmIdeoTrackerNull", "dord.nuditymattersmore" },
            // 【70】目标类型 BackstoryConstructor.BackstoryTemplate 属于
            // 「Cybranian - Backstory Constructor」（作者 DimonSever000，
            // 工坊 2907131508，packageId 带 .Specific 后缀）。
            { "backstoryTraitsNullGuard", "DimonSever000.BackstoryConstructor.Specific" },
            // 【69】目标方法 ITab_Pawn_NMMOpinions.get_IsVisible 在
            // NudityMattersMore_opinions.dll 里，那个 DLL 属于
            // packageId = shark510.nuditymattersmoreopinions（目录 NudityMattersMore_opinions）。
            //
            // ⚠ 2026-11-16 订正：初版这里登记成了 dord.nuditymattersmore ——
            //   那是**另一个**模组（目录 RJW-功能-裸体评价，[OWL] NMM Combined Edition，
            //   它提供的是 NudityMattersMore.dll 即本体）。两者 packageId 与目录是交叉的：
            //     NudityMattersMore_opinions  → shark510.nuditymattersmoreopinions
            //     RJW-功能-裸体评价           → dord.nuditymattersmore
            //   登记错会让设置界面误报「目标模组未启用」。
            // ⚠ 2026-11-16 第二轮订正（D-10，用户截图）：原先这里只填了
            //   shark510.nuditymattersmoreopinions（1.6 独立版）。但 v1.4.63 已经改成
            //   「从 Def 数据里读实际注册的页签类型」，于是**两套装法都能命中**：
            //     合并版 [OWL] NMM Combined Edition → NudityMattersMore.ITab_Pawn_NMMRouter
            //     独立版 NMM opinions            → NudityMattersMore_opinions.ITab_Pawn_NMMOpinions
            //   只填一个，另一套的用户就会看到「目标模组未启用」的假提示（实测就是本机：
            //   合并版已启用、独立版没装，界面却标未启用）。
            //   现在用 `;` 分隔多值，**任一在场**即算可用。
            { "nmmTabCustomRaceMissing", "dord.nuditymattersmore;shark510.nuditymattersmoreopinions" },
            // RimJobWorld 本体；它挂的 Postfix 就在 rim.job.world 里
            { "rjwPawnGenPostfixNull", "rim.job.world" },
            // RJW 高潮取证探针：三个取样点全挂在 rjw.SexUtility / rjw.Need_Sex /
            // rjw.JobDriver_Sex 上，没有 RimJobWorld 就什么都挂不上。
            { "rjwOrgasmProbe", "rim.job.world" },
            // 【18】高潮节奏修复：目标方法全在 rjw.JobDriver_Sex 上，
            // 没有 RimJobWorld 就既没有目标也没有意义。
            { "rjwOrgasmPacing", "rim.job.world" },
            // 边缘仙路本体（工坊 3296476341）；被守卫的 Postfix 在这个模组的 MOD.dll 里
            { "xiuxianCopyBookGuard", "RI.RimImmortal.Core" },
            // 米莉拉种族；被去重的 individualPaths 在它的 alienRace 定义里
            { "xmlMiliraApparelPaths", "Ancot.MiliraRace" },
            { "alliesAreHelpfulCurJobNull", "ninagoblin.alliesarehelpful" },
            // ⚠ 这一项修的是 SRCELib.dll 的并发缺陷，而 SRCELib.dll 由
            //   「Snow Rabbit Commodities Expansion——Playbunny Corporation」
            //   （工坊 3748316169，packageId SnowRabbit.CommodityExpansionPB）提供，
            //   不是雪兔种族本体。全库实测只有它一家带这个 dll。
            //   早先这里误填了 Gugustar.SnowRabbitRaceBeta，会让界面误报「目标模组未启用」。
            { "srceLibConcurrency", "SnowRabbit.CommodityExpansionPB" },
            { "gfmIdleCombatDeepCopy", "arandomkiwi.guardsforme" },
            { "ccoeReflection", "keahuy.rjw.ccoe" },
            { "fixVfeeInstrumentSpace", "OskarPotocki.VFE.Empire" },
            { "vehicleFrameworkDebug", "SmashPhil.VehicleFramework" },
            // Ancient amorphous threat：写错字段的那条补丁由它提供
            // Just A Flesh Wound：被守卫的那个 Postfix 在它的 dll 里
            { "jafwLethalDamageGenGuard", "kittahkhan.justafleshwound" },
            // 【61】改的是 LDR（边缘弹道导弹:【地球科技】）自己写错的小数
            { "xmlSiloTubeIntField", "nekotee.irbmldr" },
            // 【77】改的是「长征工业合作社——电力系统」自己写错的音效名
            { "xmlChangzhengDestroySound", "ChangzhengCoop.Power" },

            { "xmlAncientThreatIntField", "XMB.AncientThreat.MO" },
            // 【62】改的是 SnowRabbit 的贴图加载时机
            { "snowRabbitGraphicThread", "Gugustar.SnowRabbitRaceBeta" },

            // ---- 2026-11-12 第二轮全局日志诊断新增 ----
            // 贞操科技：被补建的那个 GameComponent 在这个模组的 dll 里
            { "twilightGameComponentRebuild", "LT.TwilightChastityTechnology" },
            // Raven Race（工坊 3781005562）：被补的 ChooseImplant 在它的 dll 里
            { "ravenChooseImplantZeroWeight", "ZuoYao.RavenRace" },
            // Real Faction Guest：背景校验器在这个模组的 dll 里
            { "rqpFactionLeaderGuard", "rtxyd.RealFactionGuest" },
            // 涅瓦莲附加包：写错 texPath 的那个 def 由它提供
            { "xmlNivarianStarfallBeaconTexPath", "LeatherRingFox.RimSMFramework.NivarianRaceAddon" },
            // VOE 附加前哨：餐厅前哨的产出列表由它提供
            { "xmlVoeSushiMigration", "MrHydralisk.VOEAdditionalOutposts" },
            // ⚠ 2026-11-05 复审订正：这一项原来填的是 readyforjeff.rjwpeculiarinstitution
            //   （Peculiar Institution / 小妾项圈）—— **填错了模组**。
            //   本项修的 `rjwpe.SoundReplacementDef` 来自「RimJobWorld Pedophilia Extension」
            //   （packageId rim.job.world.pe，本机目录 Mods\RJW_功能_重金属冶炼核心），
            //   与 Peculiar Institution 毫无关系。填错的后果是：PE 装着、Peculiar 没装时，
            //   界面会一直标暗黄「目标模组未启用」，而补丁其实正常在干活 —— 纯误报。
            //   判据与 Patch_LoadModXML_FilterRjwpeStaleDefs.cs 里的 PePackageId 保持一致。
            { "filterRjwpeStaleDefs", "rim.job.world.pe" },
            { "patchVerbPropertiesAdjustedRange", "TOT.CeleTech.MKIII" },
            { "patchGenTypesPreferTelanda", "telanda.rjw.animalgeneinheritance" },
            { "patchLoadModXMLFilterTelandaGenes", "telanda.rjw.animalgeneinheritance" },
            { "cumpilationSettingsRestore", "vegapnk.cumpilation" },
            { "rjwGenesSpamQuiet", "vegapnk.rjw.genes" },

            { "xmlDamageDefPurificationBurn", "Aoba.Fortress.Industrial.Citadel" },
            { "xmlElToroAnimsRottiRef", "ElToro.Anims" },
            { "xmlTY2ValleyArtillery", "TYll.valley" },
            { "xmlIncestuosIssueRestore", "worldie.allowconsensualincest" },
            { "xmlMiliraNavigatorUniform", "Ariandel.MiliraImperium" },
            { "xmlOasfcTsarXenotype", "WW.OberoniaAurea.SteppedFlowerCake" },
            { "xmlSnowRabbitTattooIcon", "Gugustar.SnowRabbitRaceBeta" },
            { "xmlVfeeRoyalTitleExt", "OskarPotocki.VFE.Empire" },
            { "xmlVfePianoFirepit", "VanillaExpanded.VFECore" },

            // ── 2026-10-29 补登记：10-28 加的三项修复此前没登记前置，
            //    所以「目标模组未启用」这个状态对它们永远不会出现。
            //    【37】不登记：它删的是「任何模组写错的 HediffStage.visible」，
            //    没有单一目标模组，硬填一个会误报。
            { "xmlRjw17SraeLibField", "HahaSnowRabbitPB.ApparelPatch" },

            // ── 2026-11-09 补登记：用户报「【43】明明没装 NMM，界面却不标『目标模组未启用』」。
            //    原因是这张表是手工登记的，新加修复项如果忘了登记，
            //    界面根本不知道该去查哪个 packageId，那个状态就**永远不会出现**。
            //    （2026-10-29 已经因为同一原因补过三项，这是第二次。）
            //    以下 packageId 全部从 RimCrow 的 modasset 表查得，不凭印象 ——
            //    填错会造成反向误报（目标装着却一直标暗黄），比不登记更糟。
            { "xmlNmmStaleCompCleanup", "dord.nuditymattersmore" },   // 【43】NMM Combined Edition
            // ── 2026-11-10 补登记：【40】fixPawnScribeNull 修的正是 NMM 的 Fixation 组件
            //    （PostExposeData 里无条件 Scribe_References.Look(ref fixPawn, "fixPawn")），
            //    目标模组只有 dord.nuditymattersmore 一个。此前漏登记，界面就永远显示不出
            //    「目标模组未启用」这一档 —— 玩家装了别的模组时看不出本项在空转。
            { "fixPawnScribeNull", "dord.nuditymattersmore" },
            // 【2026-11-13 撤销】原先这里登记了 { "ew2TranspilerProbe", "mrk.extraweapon2" }，
            // 那是**错的**：`Ew2HarmonyId` 在 Ew2CompatProbe.Collect 里只用来
            // 「数出外来 transpiler 的个数」（owner != "EW2_Patch" 就 foreignTranspilers++），
            // **不是用来筛选要扫哪些方法**。它扫的是固定的那几个目标方法（EW2 本来会改的），
            // 所以 **EW2 没装时它照样能干活** —— 那些方法上依然可能有别的模组在 patch，
            // 正是要查的东西。登记 requiresModById 会让界面上挂一句
            // 「目标模组未启用」，玩家打开后以为白开了。
            { "ew2DeathPathRepair", "mrk.extraweapon2" },             // 【42】同上
            { "xmlExtensionsFindMod", "imranfish.xmlextensions" },    // 工坊 2574315206
            { "realtimeDrawNreSwallow", "zuoyao.ravenrace" },              // 【38】Raven Race - Embers in Shadow
            { "riFurnitureRoyalCompatQuiet", "RI.RimImmortal.Furniture" }, // 工坊 3478098371（源码注释里写着）

            // ── 2026-11-10 第二轮补登记（【45】【46】）──
            //    【47】不登记：它的真正目标是「CharacterEditorSkillFix + RJW 两个模组」，
            //    单填一个会误报（填 SkillOrderFix 则 RJW 没装时也显示正常）。
            { "xmlHotwifeInverse", "betaforher.hotwiferjw" },
            { "xmlHotwifeJobDriver", "betaforher.hotwiferjw" },
            // 【71】目标类型 rjw.RacePartDef 属于 RJW 本体（packageId rim.job.world）。
            { "rjwRacePartHediffNameFix", "rim.job.world" },
            { "saBodyPartFieldRestore", "otyoty.sizedapparel" },
            // 【80】目标类型 SizedApparelBodyTypes.CanvasScale 属于 LordHades 的 LH 胸腹扩展。
            { "lhBodyTypesOwnTextureOnly", "hades.SizedApparelBodyTypes" },
            // 【81】目标方法 Rimefeller.RimefellerMod.Postfix 属于 Dubs Rimefeller（工坊 1321849735）。
            { "rimefellerReloadOnMainThread", "Dubwise.Rimefeller" },
            // 【83】坏 Prefix 来自 RavenRace NSFW 的 RJWCompat 子模块（packageId zuoyao.ravenracensfw）。
            { "ravenRjwCompatSexHelperFix", "zuoyao.ravenracensfw" },
            // 【84】新版 AriandelLibrary 使 AL_ShroudPower.CanCast 变为继承 getter，Harmony 3 拒绝补丁；需要 MilianChancellor（eddie.milianchancellor）在场。
            { "milianChancellorShroudInitGuard", "eddie.milianchancellor" },
            // 【85】ElToro_BAddon 的 BestialLovers Postfix 未判 first.relations 为空；需要 ElToro 的人兽杂交插件（eltoro.baddon）在场。
            { "eltoroBestialLoversNullRelationsGuard", "eltoro.baddon" },
            // 【86】AutoTranslator 4.6 旧版 UI 测量拦截在世界生成模组摘要窗内触发原生 AV；需要 AI 智能漢化網絡 / AutoTranslatorCore 在场。
            { "autoTranslatorLegacyMeasureSummaryGuard", "auto.aitranslation.core" },
            // 【87】VoidUniverseVGE 的引擎足印 Postfix 在新地图生成阶段读 Find.CurrentMap 为空；需要 VoidUniverse（HaiLuan.VoidUniverse）。
            { "voidUniverseFootprintCurrentMapGuard", "hailuan.voiduniverse" },
            // 【88】AriandelLibrary 1.7 移除 AL_PsychicShockReflect_Extension 导致附属模组 TraitDef 丢弃。
            { "filterRemovedAriandelExt", "Ariandel.AriandelLibrary" },
            // 【89】ElToro.Anims 牛 X-Ray 透视键名错写 _2。
            { "xmlElToroBovineXrayKey", "ElToro.Anims" },
            // 【90】边缘弹道导弹三个导弹组件漏守卫 SpaceTorpedoes。
            { "xmlIrbmLdrSpaceTorpedoes", "nekotee.irbmldr" },
            // 【91】触手猫种族组引用不存在的 RJW RaceTagDef animal。
            { "xmlTentaclecatRaceTag", "1013.VK.Zero.zhizhiZZ" },
            // 【92】Paniel_Race 免疫清单引用已被移除的 ThoughtDef Incestuous。
            { "xmlPanielIncestuousThought", "kalospacer.AhnDemi.PanieltheAutomata" },
            // 【93】Custom Quest Framework 双子节点 PrefixCapturedVar 兼容。
            { "cqfPrefixCapturedVarCompat", "HaiLuan.CustomQuestFramework" },
            // 【94】Rules of Engagement 的 Mass>=2.6 补丁误污染建筑。
            { "roeTwoHanderWeaponsOnly", "asunib.RulesOfEngagement" },
            { "cqfRimTalkDialogCloseCompat", "HaiLuan.CustomQuestFramework.RimTalk" },
            { "oarkRatkinXenotypeIdempotent", "OARK.RatkinFaction.GeneExpand" },
            { "dedupThirdPartySameModDefs", "pahandabear.retentacled;Teacher.UAP" },
            { "autoTranslatorDefReloadGuard", "Auto.AITranslation.Core" },
            { "xmlRimImmortalZenMeditationIcon", "nz.RimImmortal.bizarre" },
            // 【100】Ariandel Library「启灵调和」shortDescOverride 上游误填长描述，内存归一。
            { "ariandelPsylinkShortDescGuard", "Ariandel.AriandelLibrary" },
            // 【102】AriandelLibrary 离散关键帧 <tick> 小数按等价截断规整。
            { "ariandelDiscreteTickIntNormalize", "Ariandel.AriandelLibrary" },
            // 【82】调用点分布在 ShameAndDesire 五件套（核心/不忠/暴露/后宫/癖好）；任一子包在场都算目标可用（AnyModActive 支持 ; 分隔）。
            { "lovePartnerNullRelationsGuard", "eagleowl.sd.core;eagleowl.sd.infidelity;eagleowl.sd.exposure;eagleowl.sd.harem;eagleowl.sd.preferences" },
            // 【103】Ed86.RJW.Whorebeds + Worldie.UnlimitedCumworks（双必需）
            { "whorebedsCumworksCompsContainer", "Ed86.RJW.Whorebeds+Worldie.UnlimitedCumworks" },
            // 【104】RooAndGloomy.DragonianRaceMod 内部自重名 XenotypeIconDef 去重
            { "dragonianDedupXenotypeIcons", "RooAndGloomy.DragonianRaceMod" },
            // 【105】Magic Storage + ZuoYao.RavenRace 无人机物流签名兼容（双必需）
            { "magicStorageRavenDroneV119Compat", "mjcg.magicstorage+ZuoYao.RavenRace" },
            // 【106】MSX 跨区传送器 + Magic Storage 拓扑变更即时刷新桥接（双必需）
            { "msxMagicStorageTopologyBridge", "tanks.msx.crossregionteleporter+mjcg.magicstorage" },
            // 【107】ZuoYao.RavenRaceNSFW (RJWCompat) + Cumpilation 体液收集 3 参兼容（双必需）
            { "ravenRjwCumpilationFluidFix", "ZuoYao.RavenRaceNSFW+vegapnk.cumpilation" },
            // 【108】RSMFInventoryGoodsFilter + RimSimManagementFramework 机械体派工签名兼容（双必需）
            { "rsmfMechDispatcherCompatFix", "yyyyy.rsmf.restockfix+chezhou.Framework.RimSimManagementFramework" },
            // 【109】SA 奴隶服装 Slavekimono 大小写错位纹理修复
            { "slaveKimonoTextureCaseFix", "hehehew.SizedApparelforSlaves" },
            // 【110】Vanilla Landmarks Expanded 动物生态突变器缺失校验与空引用修复
            { "veeAnimalMutatorCompatFix", "VanillaExpanded.VExplorationE" },
            // 【111】Rimworld-Animations 缺 offsetDefs 动画空引用守卫
            { "rjwAnimGroupOffsetNullGuard", "c0ffee.rimworld.animations" },
            // 【112】HugsLib 快速测试硬编码 5% 球面致多派系基地选址饱和报错
            { "hugsQuickstartCoverageCompat", "UnlimitedHugs.HugsLib" },
            // 【114】触手之爱遗留残桩基因 TStrip 图标断链、外观分类错放与旧机翻覆写修复
            { "retentacledTStripStubGeneFix", "pahandabear.retentacled" },
            // 【115】UFLI 推进器 relatedBuildCommands 空列表项清理
            { "xmlUfliThrusterEmptyRelatedBuildCommand", "kindseal.ufli" },
            // 【116】米莉拉帝国便携控制台双 <apparel> 节点合并
            { "xmlMiliraPortableConsoleApparelMerge", "ariandel.miliraimperium" },
            // 【117】FPA 脱衣状态保留头饰/头发可见掩码
            { "fpaUndressPreserveHairVisibility", "fio.fantasypornanimation" },
            // 【118】FPA 边走边做负高潮、切动画重置与非超频无限续命修复
            { "fpaDoggyWalkTimerAndLoopFix", "fio.fantasypornanimation+rim.job.world" },
            // 【119】MultipleOrgasm 与 ClimaxFX 卡 100 死循环及每秒 60 次喷水节流
            { "multipleOrgasmClimaxFxCompat", "vegapnk.multipleorgasm;fio.rjwclimaxfx" },
            // 【120】阻止 AutoTranslationCore MemoryDrop 回盖后置汉化模组
            { "autoTranslatorRespectLaterModOverrides", "auto.aitranslation.core" },
            // 【121】RimMT 并行执行 RJW_Genes 催情信息素基因跨线程访问修复
            { "rjwGenesPheromoneMainThread", "vegapnk.rjw.genes+aiassistant.rimmt" },
            // 【122】ColonistBarBelowDev × LTO Colony Groups 1.7 签名失配重定向兼容（双必需）
            { "colonistBarBelowDevColonyGroupsCompat", "Foxy.ColonistBarBelowDev+DerekBickley.LTOColonyGroupsFinal" },
        };

        /// <summary>
        /// `requiresModById` 的值支持：
        ///   - 单个 packageId；
        ///   - `;` 分隔多个（OR：任一在场即算目标可用，如 NMM 双版或 S&amp;D 五件套）；
        ///   - `+` 分隔多个（AND：全部同时在场才算目标可用，如双模组兼容桥接补丁；缺任一即标未启用）。
        /// </summary>
        private static bool IsModOrSteamActive(string packageId)
        {
            if (packageId.NullOrEmpty())
            {
                return false;
            }
            string id = packageId.Trim();
            return ModsConfig.IsActive(id) || ModsConfig.IsActive(id + "_steam");
        }

        /// <summary>按单值、分号 OR 与加号 AND 规则判定前置模组集合是否满足激活条件。</summary>
        private static bool AnyModActive(string spec)
        {
            if (spec.NullOrEmpty())
            {
                return false;
            }
            // 单值路径（绝大多数）：优先直接查询，仅未命中时回退 _steam 后缀
            if (spec.IndexOf(';') < 0 && spec.IndexOf('+') < 0)
            {
                return IsModOrSteamActive(spec);
            }
            if (spec.IndexOf('+') >= 0)
            {
                string[] andParts = spec.Split('+');
                bool hasClause = false;
                for (int i = 0; i < andParts.Length; i++)
                {
                    string clause = andParts[i];
                    if (clause.NullOrEmpty())
                    {
                        continue;
                    }
                    string trimmed = clause.Trim();
                    if (trimmed.Length == 0)
                    {
                        continue;
                    }
                    hasClause = true;
                    if (!AnyModActive(trimmed))
                    {
                        return false;
                    }
                }
                return hasClause;
            }
            string[] parts = spec.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string one = parts[i];
                if (one.NullOrEmpty())
                {
                    continue;
                }
                if (IsModOrSteamActive(one))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 某个开关 id 登记的前置模组**是不是确实不在场**。
        ///
        /// <para>
        /// 命名故意是「Missing」而不是「Present」：调用方要的是一份**证据** ——
        /// 「我能证明这个补丁的目标模组没装」。只有 true 才是证据。
        /// </para>
        /// <para>
        /// **没登记过前置的项返回 false**（= 证明不了），调用方必须保守处理：
        /// 不能因为「证明不了」就当成「目标不在场」，那样会把 xpath 写错之类的真缺陷一起放过。
        /// </para>
        /// <para>
        /// 2026-12-04 新增。起因是独立代码复核指出：`XmlPatchGate` 的 `Complete()` 过滤
        /// 原先只看「Apply 返回了 false」，而 false 既可能是「目标模组没装」，
        /// 也可能是「xpath 写错了」—— 两者被一视同仁地降级成普通 Message，
        /// 真缺陷就此静默。修法就是拿这个函数当**唯一**的兜底依据。
        /// </para>
        /// </summary>
        /// <param name="toggleId">开关 id（来自 <c>XmlPatchGate.Resolve</c>）。</param>
        /// <returns>true = 登记过前置且确实不在场（可以静默兜底）；false = 在场或无法证明。</returns>
        internal static bool IsRequiredModMissing(string toggleId)
        {
            try
            {
                if (toggleId.NullOrEmpty())
                {
                    return false;
                }
                string modId;
                if (!requiresModById.TryGetValue(toggleId, out modId) || modId.NullOrEmpty())
                {
                    // 压根没登记前置 —— 证明不了任何事。
                    // 【37】就是这种：它删的是「任何模组写错的 HediffStage.visible」，
                    // 没有单一目标模组，硬填一个反而会误报。
                    return false;
                }
                return !AnyModActive(modId);
            }
            catch (System.Exception)
            {
                // 判定本身出错时按「证明不了」处理 —— 宁可多一条红字，也不掩盖真缺陷。
                return false;
            }
        }

        /// <summary>
        /// 某一项当前的状态。判据只有两条，且都是**能确定**的：
        ///   ① 开关是不是关着；
        ///   ② 登记过的前置模组在不在场（值可以是 `;` 分隔的多个，任一在场即算可用 —— 见 `AnyModActive`）。
        /// 任何异常都当作 Active（不显示提示），宁可少标也不误标。
        /// </summary>
        internal static FixStatus StatusOf(Entry entry)
        {
            try
            {
                if (entry == null)
                {
                    return FixStatus.Active;
                }

                if (!LocalFixesMod.IsFixEnabled(entry.Id))
                {
                    return FixStatus.Disabled;
                }

                string modId;
                if (requiresModById.TryGetValue(entry.Id, out modId) && !modId.NullOrEmpty())
                {
                    if (!AnyModActive(modId))
                    {
                        return FixStatus.TargetMissing;
                    }
                }
            }
            catch (System.Exception)
            {
                // 状态提示本身绝不能影响开关的读写，出错就当作正常。
            }
            return FixStatus.Active;
        }
    }
}
