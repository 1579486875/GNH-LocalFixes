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
    // 【103】为 RJW - Whorebeds 三张窑子床补齐缺失的 <comps /> 容器节点
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机日志 L8838 + L9518，每次启动稳定 2 条 ERROR）
    //   · [Unlimited Cumworks] Patch operation Verse.PatchOperationAdd(
    //       xpath="Defs/ThingDef[defName="RJW_Bed" or defName="RJW_DoubleBed" or defName="RJW_RoyalBed"]/comps"):
    //       Failed to find a node with the given xpath
    //
    // 【根因（XML 源与 XmlInheritance.RecursiveNodeCopyOverwriteElements 反编译实证）】
    //   Ed86.RJW.Whorebeds 的 Common\Defs\ThingDefs\Items_WhoreBeds.xml 中，
    //   RJW_Bed / RJW_DoubleBed / RJW_RoyalBed 继承自父抽象节点，自身均未显式声明 <comps> 子节点；
    //   而在 Verse.LoadedModManager.LoadModXML 阶段（XmlInheritance 解析之前），
    //   Unlimited Cumworks 的 Whorebeds.xml 直接对 .../comps 做 PatchOperationAdd，找不到 <comps> 容器而失败，
    //   导致三张窑子床失去 CumworksNet 管网与精液收集组件（PipeSystem.CompProperties_Resource / pipeNet=CumworksNet）。
    //   反编译 1.7.5041 Verse.XmlInheritance.RecursiveNodeCopyOverwriteElements 证实：
    //   空 <comps /> 无元素子节点且无 Inherit="false" 时，会完整保留父节点继承的 <comps>（如 EndTable/Dresser）。
    //
    // 【修法（保意图、零破坏）】
    //   不改动任何第三方原始文件。仅当 Ed86.RJW.Whorebeds 与 Worldie.UnlimitedCumworks 同时启用时，
    //   在 LoadModXML Postfix 中为上述 3 个尚未拥有 <comps> 子元素的 ThingDef 补上一个空 <comps /> 容器，
    //   让 Unlimited Cumworks 原补丁自然命中生效并恢复 CumworksNet 管网收集组件。
    //
    // 【自动让路】
    //   · 独立开关 whorebedsCumworksCompsContainer 关闭 → 不生效；
    //   · Ed86.RJW.Whorebeds 或 Worldie.UnlimitedCumworks 任一未启用 → Prepare() 返回 false 零开销让路；
    //   · 上游作者日后在 XML 中自行补齐 <comps> → 零修改、零日志自动让路。
    // ==========================================================================
    [HarmonyPatch(typeof(LoadedModManager), "LoadModXML")]
    public static class Patch_LoadModXML_WhorebedsCompsContainerFix
    {
        private const string WhorebedsPackageId = "ed86.rjw.whorebeds";
        private const string CumworksPackageId = "worldie.unlimitedcumworks";

        /// <summary>安装前确认两个目标模组均已启用，否则安静让路不挂载。</summary>
        [HarmonyPrepare]
        public static bool Prepare()
        {
            try
            {
                return IsPackageActive(WhorebedsPackageId) && IsPackageActive(CumworksPackageId);
            }
            catch (Exception)
            {
                // 早期环境读取异常时保守放行挂载，由 Postfix 内开关与包名检查兜底。
                return true;
            }
        }

        /// <summary>在 ApplyPatches 前为缺少 comps 子节点的 3 张窑子床补充空 comps 容器。</summary>
        [HarmonyPostfix]
        public static void Postfix(ref List<LoadableXmlAsset> __result)
        {
            if (__result == null || __result.Count == 0)
            {
                return;
            }

            try
            {
                if (!LocalFixesMod.IsFixEnabled("whorebedsCumworksCompsContainer"))
                {
                    return;
                }

                int addedCount = 0;
                for (int i = 0; i < __result.Count; i++)
                {
                    LoadableXmlAsset asset = __result[i];
                    if (asset == null || asset.mod == null || asset.xmlDoc == null)
                    {
                        continue;
                    }
                    if (!MatchesPackageId(asset.mod, WhorebedsPackageId))
                    {
                        continue;
                    }

                    addedCount += EnsureBedCompsContainer(asset.xmlDoc);
                }

                if (addedCount > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【103】已为 Ed86.RJW.Whorebeds 的 " + addedCount
                        + " 张窑子床补充缺失的 <comps /> 容器节点，恢复 Unlimited Cumworks 精液管网挂载；上游补齐后自动让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【103】检查 Whorebeds <comps /> 容器时出错，本次跳过：" + ex.Message);
            }
        }

        /// <summary>为 Whorebeds XmlDocument 中三个目标床位 Def 补入缺失的 comps 容器。</summary>
        private static int EnsureBedCompsContainer(XmlDocument doc)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || !string.Equals(root.Name, "Defs", StringComparison.Ordinal))
            {
                return 0;
            }

            int added = 0;
            XmlNodeList children = root.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode node = children[i];
                if (node == null || node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, "ThingDef", StringComparison.Ordinal))
                {
                    continue;
                }

                string defName = ReadDefName(node);
                if (!IsTargetBedDef(defName))
                {
                    continue;
                }
                if (HasDirectChild(node, "comps"))
                {
                    continue;
                }

                XmlElement compsEl = doc.CreateElement("comps");
                node.AppendChild(compsEl);
                added++;
            }
            return added;
        }

        /// <summary>判断是否为 Unlimited Cumworks 需挂载的三种窑子床 defName。</summary>
        private static bool IsTargetBedDef(string defName)
        {
            return string.Equals(defName, "RJW_Bed", StringComparison.Ordinal)
                || string.Equals(defName, "RJW_DoubleBed", StringComparison.Ordinal)
                || string.Equals(defName, "RJW_RoyalBed", StringComparison.Ordinal);
        }

        /// <summary>读取 ThingDef 节点下的 defName 文本。</summary>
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

        /// <summary>检查父节点下是否已存在指定名称的直接子元素。</summary>
        private static bool HasDirectChild(XmlNode parent, string childName)
        {
            XmlNodeList children = parent.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode ch = children[i];
                if (ch != null && ch.NodeType == XmlNodeType.Element && string.Equals(ch.Name, childName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>判断指定 packageId（含 _steam 后缀）是否处于激活状态。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }

        /// <summary>判断 ModContentPack 是否匹配目标 packageId。</summary>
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

        /// <summary>剥离 packageId 末尾的 _steam 后缀以便统一比对。</summary>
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
