// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Xml;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【104】跳过龙娘种族（DragonianRaceMod）同文件自重名 XenotypeIconDef 后续副本
    // ==========================================================================
    //
    // 【症状】（2026-12-30 午后工坊更新及 2027-01-01 实机日志 L9550/9568/9586/9604，稳定 4 条 ERROR）
    //   · Mod RooAndGloomy.DragonianRaceMod has multiple RimWorld.XenotypeIconDefs named DragonianXenotypeIconDef. Skipping.
    //   · Mod RooAndGloomy.DragonianRaceMod has multiple RimWorld.XenotypeIconDefs named DragonianXenotypeIconDef_A_CustomA. Skipping.
    //   · Mod RooAndGloomy.DragonianRaceMod has multiple RimWorld.XenotypeIconDefs named DragonianXenotypeIconDef_A_CustomB. Skipping.
    //   · Mod RooAndGloomy.DragonianRaceMod has multiple RimWorld.XenotypeIconDefs named DragonianXenotypeIconDef_A_CustomC. Skipping.
    //
    // 【根因（工坊 2960593459 XML 实证）】
    //   RooAndGloomy.DragonianRaceMod 的 Compatibility\DLC\Bio1.6\Defs\DragonianBioTitle.xml
    //   在同一份 XML 内连续定义了两次同名 4 个 XenotypeIconDef（先普通龙娘 DR_Icon*，后黑龙娘 DRB_Icon*）；
    //   原版 DefDatabase.AddAllInMods 按文件顺序仅保留首次出现的 DR_Icon* 定义，对第二次全部报重名红字并跳过。
    //
    // 【修法（保意图、零破坏）】
    //   不改动第三方工坊源文件。在 LoadedModManager.LoadModXML Postfix 中仅针对 RooAndGloomy.DragonianRaceMod：
    //   对上述 4 个 XenotypeIconDef 各自保留首次定义（与原版 DefDatabase 实际入库图标 100% 一致），
    //   仅摘除同一模组内的第二次及后续重复声明，零存档断链风险。
    //
    // 【自动让路】
    //   · 独立开关 dragonianDedupXenotypeIcons 关闭 → 不生效；
    //   · RooAndGloomy.DragonianRaceMod 未启用 → Prepare() 返回 false 零开销让路；
    //   · 上游作者日后修正重名或改名 → removedCount == 0 零修改、零日志让路。
    // ==========================================================================
    [HarmonyPatch(typeof(LoadedModManager), "LoadModXML")]
    public static class Patch_LoadModXML_DragonianDedupIconsFix
    {
        private const string DragonianPackageId = "rooandgloomy.dragonianracemod";

        /// <summary>安装前检查目标模组是否启用；未启用时安静跳过。</summary>
        [HarmonyPrepare]
        public static bool Prepare()
        {
            try
            {
                return ModsConfig.IsActive(DragonianPackageId) || ModsConfig.IsActive(DragonianPackageId + "_steam");
            }
            catch (Exception)
            {
                // 早期读取 ModsConfig 异常时保守放行挂载，由 Postfix 内开关与包名检查兜底。
                return true;
            }
        }

        /// <summary>在 XML 入库前跳过龙娘同模组内部 4 个重复 XenotypeIconDef 的后续副本，保留首次声明。</summary>
        [HarmonyPostfix]
        public static void Postfix(ref List<LoadableXmlAsset> __result)
        {
            if (__result == null || __result.Count == 0)
            {
                return;
            }

            try
            {
                if (!LocalFixesMod.IsFixEnabled("dragonianDedupXenotypeIcons"))
                {
                    return;
                }

                bool seenBase = false;
                bool seenCustomA = false;
                bool seenCustomB = false;
                bool seenCustomC = false;
                int skippedCount = 0;

                for (int i = 0; i < __result.Count; i++)
                {
                    LoadableXmlAsset asset = __result[i];
                    if (asset == null || asset.mod == null || asset.xmlDoc == null)
                    {
                        continue;
                    }
                    if (!MatchesPackageId(asset.mod, DragonianPackageId))
                    {
                        continue;
                    }

                    skippedCount += DedupIconNodes(
                        asset.xmlDoc,
                        ref seenBase,
                        ref seenCustomA,
                        ref seenCustomB,
                        ref seenCustomC);
                }

                if (skippedCount > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【104】已跳过 RooAndGloomy.DragonianRaceMod 内部自重名的 " + skippedCount
                        + " 份重复 XenotypeIconDef 副本，完整保留首次定义并消除 4 条重复图标红字；上游修正后自动让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【104】去重龙娘重复 XenotypeIconDef 时出错，本次跳过：" + ex.Message);
            }
        }

        /// <summary>扫描单个 XML 文档，剔除同包中第二次及后续出现的 4 个重名 XenotypeIconDef。</summary>
        private static int DedupIconNodes(
            XmlDocument doc,
            ref bool seenBase,
            ref bool seenCustomA,
            ref bool seenCustomB,
            ref bool seenCustomC)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || !string.Equals(root.Name, "Defs", StringComparison.Ordinal))
            {
                return 0;
            }

            List<XmlNode> doomed = null;
            XmlNodeList children = root.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode node = children[i];
                if (node == null || node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, "XenotypeIconDef", StringComparison.Ordinal))
                {
                    continue;
                }

                int kind = MatchTargetIconDefName(ReadDefName(node));
                if (kind < 0)
                {
                    continue;
                }

                bool alreadySeen;
                if (kind == 0)
                {
                    alreadySeen = seenBase;
                    seenBase = true;
                }
                else if (kind == 1)
                {
                    alreadySeen = seenCustomA;
                    seenCustomA = true;
                }
                else if (kind == 2)
                {
                    alreadySeen = seenCustomB;
                    seenCustomB = true;
                }
                else
                {
                    alreadySeen = seenCustomC;
                    seenCustomC = true;
                }

                if (alreadySeen)
                {
                    if (doomed == null)
                    {
                        doomed = new List<XmlNode>();
                    }
                    doomed.Add(node);
                }
            }

            if (doomed == null)
            {
                return 0;
            }

            for (int i = 0; i < doomed.Count; i++)
            {
                XmlNode node = doomed[i];
                if (node.ParentNode != null)
                {
                    node.ParentNode.RemoveChild(node);
                }
            }
            return doomed.Count;
        }

        /// <summary>匹配目标重名 XenotypeIconDef 名称并返回对应状态槽索引。</summary>
        private static int MatchTargetIconDefName(string defName)
        {
            if (string.Equals(defName, "DragonianXenotypeIconDef", StringComparison.Ordinal))
            {
                return 0;
            }
            if (string.Equals(defName, "DragonianXenotypeIconDef_A_CustomA", StringComparison.Ordinal))
            {
                return 1;
            }
            if (string.Equals(defName, "DragonianXenotypeIconDef_A_CustomB", StringComparison.Ordinal))
            {
                return 2;
            }
            if (string.Equals(defName, "DragonianXenotypeIconDef_A_CustomC", StringComparison.Ordinal))
            {
                return 3;
            }
            return -1;
        }

        /// <summary>读取 XML 定义节点下的 defName 文本。</summary>
        private static string ReadDefName(XmlNode defNode)
        {
            XmlNodeList children = defNode.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode ch = children[i];
                if (ch != null && ch.NodeType == XmlNodeType.Element && string.Equals(ch.Name, "defName", StringComparison.Ordinal))
                {
                    return ch.InnerText == null ? null : ch.InnerText.Trim();
                }
            }
            return null;
        }

        /// <summary>判断 ModContentPack 是否匹配龙娘种族 packageId。</summary>
        private static bool MatchesPackageId(ModContentPack pack, string packageId)
        {
            if (pack == null)
            {
                return false;
            }
            string pf = pack.PackageIdPlayerFacing;
            if (!string.IsNullOrEmpty(pf) && string.Equals(StripSteamSuffix(pf), packageId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string id = StripSteamSuffix(pack.PackageId);
            return !string.IsNullOrEmpty(id) && string.Equals(id, packageId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>剥离 packageId 末尾的 _steam 后缀以便比对。</summary>
        private static string StripSteamSuffix(string packageId)
        {
            if (!string.IsNullOrEmpty(packageId) && packageId.EndsWith("_steam", StringComparison.OrdinalIgnoreCase))
            {
                return packageId.Substring(0, packageId.Length - 6);
            }
            return packageId;
        }
    }
}
