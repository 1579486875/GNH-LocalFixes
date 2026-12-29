// ---------------------------------------------------------------------------
// 文档数字自检（DocStatsSelfCheck）
//
// 【这个文件解决什么问题】
//   About.xml 的简介里写着「现在 N 条」，README 里写着「N 项 / N 个开关」。
//   这些是**静态文本**，游戏不会去改它；而修复项是**活数据**（FixToggles.All）。
//   两边的唯一联系就是「有人记得手改一下」—— 而人一定会忘。
//
//   实测事故：2026-10-28 加了【36】【37】【38】三项修复，代码、About 的项数清单
//   都改了，但忘了在 FixToggles.All 里建条目 —— 界面显示「共 35 项」、实际装了 38 项，
//   其中 3 项在设置界面**根本看不到**，也关不掉。这件事直到 2026-10-29 才被发现。
//
// 【做法】
//   每次启动把「About.xml 里声明的条数」与「FixToggles.All 的真实长度」比一次，
//   不一致就打一条 WARNING 指名差多少。
//
//   为什么不把期望值写死在代码里：那等于把「会失同步的东西」从文档搬进代码，
//   问题原封不动。读文件才能真的发现「文档没跟上实现」。
//
//   为什么不直接改文档：About.xml 是静态文件，游戏运行时改它既不可靠也不礼貌
//   （玩家可能只读安装、或工坊版是只读的）。所以这里**只报不改**，
//   真正的改写交给 tools/docstats.py，人跑一次就行。
//
// 【它不做的事】
//   不修正任何东西、不阻止加载、不影响任何开关。最坏情况就是一条 WARNING。
// ---------------------------------------------------------------------------

using System;
using System.IO;
using System.Text.RegularExpressions;
using Verse;

namespace GNH.LocalFixes
{
    [StaticConstructorOnStartup]
    internal static class DocStatsSelfCheck
    {
        private const string OurPackageId = "gnh.cn.cys.localfixes";

        /// <summary>已跑过标志：静态构造与 TryInstall 两条路都调 Run()，靠它去重。</summary>
        private static bool ran;

        /// <summary>
        /// 静态构造函数：把「文档里写的数字」与「仓库里的实际文件」对一次账。
        /// 只打日志、不改任何东西 —— 用它的原因是 About.xml / README 里的数字
        /// 曾经多次与实物脱节，手抄很容易漏。
        /// </summary>
        static DocStatsSelfCheck()
        {
            try
            {
                Run();
            }
            catch (Exception ex)
            {
                // 自检本身绝不能影响加载。出错就安静收场。
                Log.Warning("[GNH LocalFixes] 文档数字自检自身出错（已忽略）：" + ex.Message);
            }
        }

        // 把「About.xml 声明的修复条数」与「`FixToggles.All` 的真实条数」比一次。
        // **只在不一致时打 WARNING** —— 所以平时日志里看不到它，别以为它没跑。
        // 找不到 About.xml（工坊版被改名等）就直接返回，不当成缺陷报。
        internal static void Run()
        {
            if (ran) return;
            ran = true;
            // 只数「修复项」：About 里那句「现在 N 条」说的是**修复**条数。
            //
            // 【2026-11-16 订正】工具的口径 = **诊断工具整组 + 性能剖析那一项**。
            //   原先只排除 GroupDiagnostics，于是 72 − 5 = 67；而 About / README /
            //   编号体系一直是 **66**（有编号的 65 条 + xmlPatchGate 这个总控）。
            //   差的正是 GroupAdvanced 里的 deepProfilerQuiet —— 它关掉的是
            //   **游戏自带的 DeepProfiler**，不修任何模组的缺陷，
            //   与诊断工具同属「占一个开关、不算一条修复」。
            //   tools/docstats.py 用同一个口径，两边必须一致，否则脚本与运行时自检会互相打架。
            int actual = 0;
            if (FixToggles.All != null)
            {
                for (int i = 0; i < FixToggles.All.Length; i++)
                {
                    string g = FixToggles.All[i].Group;
                    if (g == FixToggles.GroupDiagnostics || g == FixToggles.GroupAdvanced)
                    {
                        continue;
                    }
                    // 【2026-11-30 订正】`xmlPatchGate` 也要排除。
                    //   它在 GroupXmlPatches，描述里明写「★ 这一项只决定「开关是否生效」，
                    //   本身不修任何问题」—— 与诊断工具、DeepProfilerQuiet 同属
                    //   「占一个开关、不算一条修复」。
                    //   漏排它的后果：actual 算成 75，而 About/README/编号体系都是 74，
                    //   于是每次启动都刷一条假的「文档与实际不一致：74 vs 75」。
                    //   实测见 2026-11-30 20:56:36 的日志。
                    if (string.Equals(FixToggles.All[i].Id, "xmlPatchGate",
                                      StringComparison.Ordinal))
                    {
                        continue;
                    }
                    actual++;
                }
            }
            if (actual <= 0)
            {
                return;
            }

            string rootDir = FindOurRootDir();
            if (rootDir.NullOrEmpty())
            {
                // 通常意味着这是工坊版被改名后的场景，或者本地目录结构异常。
                // 这种情况下没有可比对的 About.xml，直接不报。
                return;
            }

            string aboutPath = Path.Combine(Path.Combine(rootDir, "About"), "About.xml");
            if (!File.Exists(aboutPath))
            {
                return;
            }

            string text;
            try
            {
                text = File.ReadAllText(aboutPath);
            }
            catch (Exception ex)
            {
                Log.Warning("[GNH LocalFixes] 读不到自己的 About.xml，文档数字自检跳过：" + ex.Message);
                return;
            }

            // 简介里的写法换过一次，两种都要认：
            //   旧：「……现在 42 条，条条独立。」
            //   新：「■ 修复速览（73 条，编号与设置界面一一对应）」
            // 【2026-12-05 订正 · 2026-12-30 与 工具\docstats.py 同步】
            //   两种措辞的口径不同，必须分开比：
            //     「现在 N 条」       → 总修复项数（actual，含无编号的图集/墙门等兜底项）
            //     「修复速览（N 条…」 → 有编号项的编号上限（100，对应【1】…【100】）
            //   旧实现把两者塞进同一个 declared 去比 actual，About 写「修复速览（100 条）」
            //   而实际修复项 103 时，每次启动都误报「文档过期」。工具已在 2026-12-05 订正，
            //   运行时自检现在同步：对旧写法比总修复项，对新写法比编号上限。
            Match mOld = Regex.Match(text, @"现在\s*(\d+)\s*条");
            Match mSurvey = Regex.Match(text, @"修复速览\s*[（(]\s*(\d+)\s*条");
            if (!mOld.Success && !mSurvey.Success)
            {
                Log.Warning("[GNH LocalFixes] About.xml 简介里既没有「现在 N 条」也没有"
                    + "「修复速览（N 条」，文档数字自检跳过。实际修复项 " + actual + " 项。");
                return;
            }

            int declared;
            if (mOld.Success && int.TryParse(mOld.Groups[1].Value, out declared) && declared != actual)
            {
                Log.Warning("[GNH LocalFixes] 文档与实际不一致：About.xml 简介旧写法「现在 "
                    + declared + " 条」，而 FixToggles.All 实际修复项 " + actual + " 项，"
                    + "相差 " + (actual - declared) + " 项。设置界面按实际注册数显示，"
                    + "请运行仓库里的 工具\\docstats.py 核对并改齐简介。");
            }

            int declaredNumbered;
            if (mSurvey.Success && int.TryParse(mSurvey.Groups[1].Value, out declaredNumbered))
            {
                // 编号上限只数带【数字】的条目；图集兜底、墙与门等无编号修复不算编号。
                int actualNumbered = 0;
                if (FixToggles.All != null)
                {
                    for (int i = 0; i < FixToggles.All.Length; i++)
                    {
                        string label = FixToggles.All[i]?.Label;
                        if (label.NullOrEmpty()) continue;
                        Match nm = Regex.Match(label, @"^【(\d+)】");
                        int num;
                        if (nm.Success && int.TryParse(nm.Groups[1].Value, out num) && num > actualNumbered)
                        {
                            actualNumbered = num;
                        }
                    }
                }
                if (actualNumbered > 0 && declaredNumbered != actualNumbered)
                {
                    Log.Warning("[GNH LocalFixes] 文档与实际不一致：About.xml 修复速览写「"
                        + declaredNumbered + " 条」，而 FixToggles.All 实际编号上限是【1】…【"
                        + actualNumbered + "】共 " + actualNumbered + " 条，相差 "
                        + (actualNumbered - declaredNumbered) + " 条。请运行仓库里的 工具\\docstats.py 核对并改齐简介。");
                }
            }
        }

        /// <summary>
        /// 找到本模组自己的根目录。
        /// 先按 packageId 在已加载模组里找；找不到再退化到「本 dll 所在目录的上一级」。
        /// 后者能兜住「本地副本被改了 packageId」这种少见情况。
        /// </summary>
        private static string FindOurRootDir()
        {
            try
            {
                var mods = LoadedModManager.RunningModsListForReading;
                if (mods != null)
                {
                    for (int i = 0; i < mods.Count; i++)
                    {
                        ModContentPack pack = mods[i];
                        if (pack != null && pack.PackageId == OurPackageId)
                        {
                            return pack.RootDir;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 落到下面的退化方案。
            }

            try
            {
                // dll 在 <RootDir>\Assemblies\ 下。
                string asmDir = Path.GetDirectoryName(typeof(DocStatsSelfCheck).Assembly.Location);
                if (asmDir.NullOrEmpty())
                {
                    return null;
                }
                DirectoryInfo parent = Directory.GetParent(asmDir);
                return parent?.FullName;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
