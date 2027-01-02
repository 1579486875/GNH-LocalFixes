// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System.Collections.Generic;
using System.Threading;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 本补丁包的模组设置。
    // ==========================================================================
    //
    // 游戏会把这里的字段存成
    //     <配置目录>\Config\ModSettings\GNH.LocalFixes.xml
    // 也就是说设置跟着玩家走，换存档依然有效。
    //
    // 【为什么有两个「老字段」和一张字典】
    //
    //   最早只有两个开关（领袖头衔、VFE 乐器空间），各自是一个 bool 字段，
    //   键名 keepLeaderTitle / fixVfeeInstrumentSpace 已经写进了所有老玩家的配置文件。
    //   **动它们的键名 = 老玩家的这两项设置被丢弃**，所以原样保留成独立字段。
    //
    //   2026-10-12 起开关数量涨到二十多项，再一项一个字段就得写二十多行 Scribe；
    //   于是新增项统一走下面这张 toggles 字典（键就是 FixToggles 里的 Id）。
    //   查不到记录时一律按**开启**处理 —— 老配置升级上来、以及将来新增的项，
    //   默认都是修着的。本补丁包的定位是「装上就别管」，
    //   默认关闭只会让玩家莫名其妙地继续崩，而且根本想不到是这里要手动开。
    //
    // ⚠ 改这个文件时注意：ExposeData 里**每一个** Look 的第三个参数
    //   （缺省值）都必须是 true。写错成 false，等于给所有老玩家悄悄关掉一项修复。
    public class GNHLocalFixesSettings : ModSettings
    {
        // 默认 true：默认就保护玩家自己设好的领袖头衔。
        // 想恢复原版行为（点「随机符号」时连头衔一起重掷），把它关掉即可。
        public bool keepLeaderTitle = true;

        // 默认 true：默认启用「VFE Empire 乐器空间」的空引用修复。
        //
        // 为什么单独给它一个开关（2026-10-11 复审后加）：
        //   本补丁包里其余各项大多是「先问原版、真需要才插手」（Prefix 里一堆
        //   `return true` 把控制权交还原版），而这一项是**替原版做判断**。
        //   虽然它做的判断与原版完全等价（原版逻辑 + 一层 null 检查），
        //   但万一 VFE Empire 日后**改了那句判断本身**（例如支持更多种类的
        //   跳舞地板 worker），本补丁就会盖掉作者的改动。
        //   留一个开关：真遇到那种情况可以直接关掉，不必等本补丁包更新。
        //
        // 注意：本项**多数情况下不需要手动关** —— 它自带一个探测，
        //       一旦发现原版那句判断已经不会崩（多半就是作者修好了），
        //       它会自己让路。详见 VFEEInstrumentSpaceFix.OriginalPredicateIsSafe()。
        public bool fixVfeeInstrumentSpace = true;

        // 其余全部开关：FixToggles.All 里的 Id → 是否启用。
        //
        // 用字典而不是二十多个字段，是为了让「加一个新开关」不必再改本文件 ——
        // 漏改一次 Scribe 的后果很隐蔽：设置界面里能点、玩起来也生效，
        // 但重启游戏后那一项悄悄回到默认值，玩家只会觉得「这开关时灵时不灵」。
        public Dictionary<string, bool> toggles = new Dictionary<string, bool>();

        // 全局设置修订号：任何开关写操作或读盘重载后递增，供高频热路径 FastToggle 做零分配无锁同步。
        private static volatile int s_revision;

        /// <summary>当前设置版本号；只要有开关变化或重新读盘，该数值必定递增。</summary>
        internal static int Revision
        {
            get { return s_revision; }
        }

        /// <summary>递增设置修订号，使局内各热路径缓存的开关布尔值在下次检查时自动同步。</summary>
        internal static void NotifyChanged()
        {
            Interlocked.Increment(ref s_revision);
        }

        // ======================================================================
        // 读写
        // ======================================================================

        // 确保 `toggles` 非空：`ExposeData` 读完盘之后它可能还是 null（老存档里没有这个节点）。
        // 只补空引用，**不重置已有的值** —— 否则玩家的勾选会被悄悄清掉。
        private void EnsureDict()
        {
            if (toggles == null)
            {
                toggles = new Dictionary<string, bool>();
            }
        }

        /// <summary>
        /// 取某一项的开关状态。**查不到时返回 true（开启）**。
        /// </summary>
        public bool IsOn(string id)
        {
            // 两个老字段优先：它们在配置文件里是独立的键，不走字典。
            if (id == "keepLeaderTitle")
            {
                return keepLeaderTitle;
            }
            if (id == "fixVfeeInstrumentSpace")
            {
                return fixVfeeInstrumentSpace;
            }
            EnsureDict();
            bool value;
            if (toggles.TryGetValue(id, out value))
            {
                return value;
            }
            // 玩家从没动过这一项 —— 用它的出厂默认值。
            // 40 项默认开；「性能剖析」默认关（理由见 FixToggles.IsDefaultOff 的注释）。
            return !FixToggles.IsDefaultOff(id);
        }

        /// <summary>设置某一项。两个老字段写回它们自己的键，其余写字典。</summary>
        public void SetOn(string id, bool value)
        {
            if (id == "keepLeaderTitle")
            {
                keepLeaderTitle = value;
                NotifyChanged();
                return;
            }
            if (id == "fixVfeeInstrumentSpace")
            {
                fixVfeeInstrumentSpace = value;
                NotifyChanged();
                return;
            }
            EnsureDict();
            toggles[id] = value;
            NotifyChanged();
        }

        /// <summary>把所有已知项一次设成同一个值（界面上的「全部开启 / 全部关闭」）。</summary>
        public void SetAll(bool value)
        {
            // 【2026-12-01 修 —— 实战事故】
            //
            // 症状：玩家点了「全部开启」，进游戏后 TPS 直接掉到 0.0（115 ms/tick）。
            //
            // 根因：这个方法原来无条件遍历全部 81 个开关。而其中 6 个是**诊断探针**
            //       （allDiagnostics / rjwOrgasmProbe / pawnGenDeathProbe /
            //        parsedIntLocator / ew2TranspilerProbe / deepProfilerQuiet）。
            //       它们是只读取证工具，开销极大 —— 尤其 rjwOrgasmProbe 会在
            //       「需求衰减」钩子上**逐个生物**打一行日志，一局几百只动物
            //       就是每 tick 几百行 I/O，TPS 必然归零。
            //
            // 所以语义改成：
            //   · value == true  → **跳过诊断类**（修复全开，取证工具保持出厂关闭）
            //   · value == false → **全部关闭**（包括诊断；玩家想全关就该全关）
            //
            // 与界面文案一致：「全部开启」= 把修复都打开，不是「连取证工具也打开」。
            for (int i = 0; i < FixToggles.All.Length; i++)
            {
                string id = FixToggles.All[i].Id;
                if (value)
                {
                    // 【2026-12-01 第二次修 —— 潜伏隐患】
                    //
                    // ① 诊断类（IsDiagnostic 的 4 个探针）：开启时跳过，
                    //    它们是只读取证工具，不该被「全部开启」顺带打开。
                    //
                    // ② **总控 `allDiagnostics` 也要跳过** —— 它不在 IsDiagnostic 里
                    //    （避免自引用），所以第一版修复漏了它。
                    //    把它设成 true 本身不激活任何探针（它只是打一行日志），
                    //    但会留下一个**潜伏地雷**：
                    //    `MigrateAllDiagnosticsOnce` 的触发条件是
                    //    「总控为 true 且四个子项键一个都不存在」——
                    //    一旦玩家清掉/丢失那四个子项，下次读盘就会补写四条 true，
                    //    **四个探针全部打开**，回到 2026-12-01 那次事故的状态。
                    //    所以这里显式把它排除，从源头断掉这条路。
                    if (FixToggles.IsDiagnostic(id)
                        || string.Equals(id, "allDiagnostics", System.StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                SetOn(id, value);
            }
        }

        /// <summary>
        /// 一次性迁移：把「只有总控、没有子项」的旧配置补齐成「总控与四个子项都开」。
        ///
        /// <para>
        /// **为什么需要**：2026-11-13 那一版的设计是「总控开着就把子项抬成 true，不改子项存档值」。
        /// 那条抬升在 2026-11-16 被删掉了（它让界面出现「总控空着、下面四条全勾」的自相矛盾，
        /// 表现为「点了没反应，再点一次才全关」）。删掉之后，只存过 `allDiagnostics=true` 的
        /// 老玩家，四个子项会退回「默认关」—— 等于把他的「我要全开」这个意图丢了。
        /// 这里补一次：检测到「总控=true 且四个子项的键都没写过」时，把它们写成 true。
        /// </para>
        ///
        /// <para>
        /// **为什么会话只跑一次**：`PostLoadInit` 每次读盘都会进，但这段只在「四个键都不存在」
        /// 时才动手；补写之后键就存在了，第二次进来条件不成立。
        /// </para>
        /// </summary>
        private void MigrateAllDiagnosticsOnce()
        {
            // ==================================================================
            // 【2026-12-03 删除实现 —— 它会把用户手动打开的探针悄悄关掉】
            //
            // 这个方法原本做两件事：检测「只存过 allDiagnostics=true、四个子项键都不存在」
            // 的旧配置，然后把四个子项补上。它改过两次值：
            //   2026-11-13 版：补 true（配合当时「总控开就抬升子项」的语义）
            //   2026-12-01 版：补 false（因为 11-16 删了抬升，补 true 会主动打开探针）
            //
            // **但补 false 同样有问题** —— 玩家在设置界面里手动勾上的探针，
            // 只要配置文件里那四个键因为任何原因不在（换机器、拷配置、上次写盘中断、
            // 或者我们后来往诊断组加了新项比如 texAtlasProbe），
            // 这个方法就会把「玩家要的」全部落成 false。
            // 2026-12-03 玩家实测反馈：「我上一局明明把探针都打开了，怎么又关了」。
            //
            // **它要兼容的那个状态（11-13~11-16 之间写出来的配置）早已过期**，
            // 而它的副作用是「改写用户设置」。**留着的风险远大于收益，删掉。**
            //
            // 删掉之后的新语义：
            //   · 老配置里只有 allDiagnostics=true、子项没记录 → 子项走「出厂默认」（false）
            //     → 界面显示「总控勾着、子项没勾」，玩家一看就知道要自己补勾，
            //       但这**不会再被自动改写**；
            //   · 玩家手动勾过的值，只要文件里有，就**原样保留**，任何代码路径都不再改它。
            // ==================================================================
        }

        /// <summary>
        /// 存档读写：只存玩家在这一页改过的开关状态。读的时候缺字段按默认值补，
        /// 所以老存档升级上来不会丢设置，新增开关也不会让旧存档报错。
        /// </summary>
        public override void ExposeData()
        {
            base.ExposeData();

            // 第三个参数是「配置里找不到这一项时用什么值」——
            // 从还没有这个开关的旧版本升上来时，读到的就是 true（保持默认开启）。
            Scribe_Values.Look(ref keepLeaderTitle, "keepLeaderTitle", true);
            Scribe_Values.Look(ref fixVfeeInstrumentSpace, "fixVfeeInstrumentSpace", true);

            // 其余开关。LookMode.Value 表示「键和值都按普通值序列化」
            // （string / bool 都属于值类型范畴，不需要 LookMode.Deep）。
            Scribe_Collections.Look(ref toggles, "toggles", LookMode.Value, LookMode.Value);

            // 老配置里没有 toggles 这一段，读完是 null。
            // （本项不需要「读盘期间的非空保证」：IsOn / SetOn 里都先做了 EnsureDict。）
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                EnsureDict();
                MigrateAllDiagnosticsOnce();
                NotifyChanged();
            }
        }
    }
}
