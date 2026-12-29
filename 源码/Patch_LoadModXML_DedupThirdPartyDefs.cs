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
    // 【97】跳过两个第三方模组内部重复定义的 TentacleCollar 与 Sex_MC_UAP 后续副本
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #8/#9/#10，共 3 条）
    //   · Mod pahandabear.retentacled has multiple Verse.BuildableDefs named TentacleCollar. Skipping.
    //   · Mod pahandabear.retentacled has multiple Verse.ThingDefs named TentacleCollar. Skipping.
    //   · Mod Teacher.UAP has multiple RimWorld.InteractionDefs named Sex_MC_UAP. Skipping.
    //
    // 【根因（源文件逐字节与 XML 实证）】
    //   1) 触手之爱重置版（pahandabear.retentacled）同时在 1.7\Defs\Things\ThingsApparel.xml 与
    //      1.7\Defs\Things\ThingsEquipment.xml 中定义了同名 <ThingDef><defName>TentacleCollar</defName>；
    //      原版 DefDatabase.AddAllInMods 加载顺序仅让首个（ThingsApparel.xml）入库，第二个报两条重复并跳过；
    //   2) UAP 终极动画包（Teacher.UAP）同时存在内容与 SHA-256（1141 B / 52f2803fae96aa25）完全相同的两份文件
    //      Sex_Missionary (Chained).xml 与 Sex_Missionary [Chained].xml，均定义 InteractionDef Sex_MC_UAP。
    //
    // 【修法（保意图）】
    //   不改动任何第三方原始文件；挂 LoadedModManager.LoadModXML Postfix，在保持原加载顺序下：
    //   对上述两个模组各自保留第 1 个定义节点（与原版 DefDatabase 实际入库定义 100% 一致），
    //   仅跳过同一模组内第 2 个及后续重复节点。
    //
    // 【自动让路】
    //   · 独立开关 dedupThirdPartySameModDefs 关闭 → 不安装，Postfix 内亦复核；
    //   · 目标模组未启用或作者日后清理掉重复文件（同一模组仅出现 <= 1 次）→ 零修改、零日志让路。
    // ==========================================================================
    [HarmonyPatch(typeof(LoadedModManager), "LoadModXML")]
    public static class Patch_LoadModXML_DedupThirdPartyDefs
    {
        private const string RetentacledPackageId = "pahandabear.retentacled";
        private const string UapPackageId = "teacher.uap";

        /// <summary>在 XML 送入 Def 解析前跳过指定模组内部的重复定义副本，保留首个生效条目。</summary>
        [HarmonyPostfix]
        public static void Postfix(ref List<LoadableXmlAsset> __result)
        {
            if (__result == null || __result.Count == 0)
            {
                return;
            }

            try
            {
                if (!LocalFixesMod.IsFixEnabled("dedupThirdPartySameModDefs"))
                {
                    return;
                }

                bool sawTentacleCollar = false;
                bool sawSexMcUap = false;
                int skippedCollar = 0;
                int skippedUap = 0;

                for (int i = 0; i < __result.Count; i++)
                {
                    LoadableXmlAsset asset = __result[i];
                    if (asset == null || asset.mod == null || asset.xmlDoc == null)
                    {
                        continue;
                    }

                    if (MatchesPackageId(asset.mod, RetentacledPackageId))
                    {
                        skippedCollar += DedupTopLevelDef(asset.xmlDoc, "ThingDef", "TentacleCollar", ref sawTentacleCollar);
                    }
                    else if (MatchesPackageId(asset.mod, UapPackageId))
                    {
                        skippedUap += DedupTopLevelDef(asset.xmlDoc, "InteractionDef", "Sex_MC_UAP", ref sawSexMcUap);
                    }
                }

                if (skippedCollar > 0 || skippedUap > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【97】已跳过同模组内重复定义的后续 Def 副本（"
                        + "pahandabear.retentacled/TentacleCollar 跳过 " + skippedCollar
                        + " 份，Teacher.UAP/Sex_MC_UAP 跳过 " + skippedUap
                        + " 份），完整保留首个生效定义并消除重复报错；作者清理后自动让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【97】去重第三方重复 Def 时出错，本次跳过：" + ex.Message);
            }
        }

        /// <summary>扫描 Defs 根下指定节点名与 defName，首次见到保留，后续同模组重复副本先收集再摘除。</summary>
        private static int DedupTopLevelDef(XmlDocument doc, string tagName, string targetDefName, ref bool seenFirst)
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
                if (node == null || node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, tagName, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!HasDefName(node, targetDefName))
                {
                    continue;
                }
                if (!seenFirst)
                {
                    seenFirst = true;
                }
                else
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

        /// <summary>检查 Def 元素的直接子节点 defName 文本是否匹配目标名称。</summary>
        private static bool HasDefName(XmlNode defNode, string targetDefName)
        {
            XmlNodeList children = defNode.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode ch = children[i];
                if (ch != null && ch.NodeType == XmlNodeType.Element && string.Equals(ch.Name, "defName", StringComparison.Ordinal))
                {
                    string txt = ch.InnerText == null ? null : ch.InnerText.Trim();
                    return string.Equals(txt, targetDefName, StringComparison.Ordinal);
                }
            }
            return false;
        }

        /// <summary>比较 ModContentPack 与目标 packageId（兼容 _steam 后缀）。</summary>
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

        /// <summary>剥离 RimWorld 为工坊重复副本追加的 _steam 后缀。</summary>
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
