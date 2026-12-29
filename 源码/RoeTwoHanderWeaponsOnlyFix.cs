// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【94】限制 Rules of Engagement 的 Mass>=2.6 补丁仅作用于武器，避免污染建筑并修复渡鸦研究前置短路
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #3/#7，共 2 条 + 全库建筑被误标双手武器）
    //   [Raven Race - Embers in Shadow]
    //   PatchOperationAdd(xpath="Defs/ThingDef[defName="Raven_Building_MedicineMachine"][not(modExtensions)]"):
    //     Failed to find a node with the given xpath
    //   PatchOperationSequence: Error in the operation at position=9
    //   并短路跳过了 pos=10（Raven_Building_Planter）和 pos=11（Raven_Building_Obelisk），
    //   导致 3 栋 T3 高阶工业建筑丢失 RavenResearchRequirementExtension（绕过科技树前置）。
    //
    // 【根因（反编译 + XML 全量实测）】
    //   asunib.RulesOfEngagement（工坊 3809985752）的 Common\Patches\tacticsPatches.xml L27-38：
    //     Defs/ThingDef[contains(label, "bow") or contains(label, "shotgun") or
    //       contains(label, "warcasket") or contains(label, "launcher") or
    //       defName="MeleeWeapon_BreachAxe" or statBases/Mass >= 2.6]
    //     → 无条件 PatchOperationAddModExtension <li Class="ArmouryTactics.TwoHander" />。
    //   因遗漏武器范围限定，全库所有 Mass >= 2.6 的建筑/家具/装备（仅渡鸦就 124 个）都被强塞
    //   ArmouryTactics.TwoHander；渡鸦 11 栋工业建筑中前 8 栋未写 Mass 而逃过，后 3 栋
    //   （MedicineMachine=120 / Planter=180 / Obelisk=240）中招被占掉 modExtensions，
    //   直接引爆 Raven_IndustrialBuildingResearch.xml pos=9 短路。
    //   反编译 AsuRimArmoury.dll 确认 TwoHander 为空 DefModExtension，仅用于
    //   DualWieldExtensions.IsTwoHanded/HasTwoHander（查询 pawn.equipment.Primary）。
    //
    // 【修法（保意图）】
    //   不改动 ROE 或 Raven 任何源文件；在加载期挂 PatchOperationAddModExtension.ApplyWorker Prefix：
    //   仅当 xpath 精确包含 "statBases/Mass >= 2.6"、未包含 "equipmentType"/"weaponTags"/"category"、
    //   且 value 仅添加 ArmouryTactics.TwoHander 时介入。沿 XML ParentName 继承链（ApplyPatches 早于
    //   ResolveInheritance）判定每个命中 ThingDef 是否为真武器：
    //     · 真武器（含继承自 BaseWeapon 的双手武器）照常追加 TwoHander；
    //     · 建筑、生物、植物、服饰、食物、弹体及无武器特征的非武器 Def 一律跳过不注入。
    //   结果：全库非武器不再被污染，渡鸦 3 栋 T3 建筑保持干净并成功拿到研究前置，#3/#7 彻底消失。
    //
    // 【自动让路】
    //   · 独立开关 roeTwoHanderWeaponsOnly 关闭 → 不安装；
    //   · asunib.RulesOfEngagement 未启用 → 安静跳过，零开销；
    //   · 作者日后收紧 XPath（移除裸 Mass >= 2.6 或补上 equipmentType/weaponTags/category 限定）→
    //     Prefix 直接返回 true 交回原版，零干预；
    //   · 仅影响启动加载期唯一一条 PatchOperationAddModExtension，无运行期热路径开销。
    // ==========================================================================
    internal static class RoeTwoHanderWeaponsOnlyFix
    {
        private const string RoePackageId = "asunib.rulesofengagement";
        private const string TargetXpathMarker = "statBases/Mass >= 2.6";
        private const string TwoHanderTypeName = "ArmouryTactics.TwoHander";

        private static bool installed;
        private static FieldInfo xpathField;
        private static FieldInfo valueField;
        private static FieldInfo containerNodeField;

        /// <summary>仅当 Rules of Engagement 启用时挂载 PatchOperationAddModExtension.ApplyWorker 守卫 Prefix。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            if (!IsPackageActive(RoePackageId))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【94】Rules of Engagement 未启用，跳过 TwoHander 武器范围限定补丁。");
                return;
            }

            MethodInfo target = AccessTools.Method(typeof(PatchOperationAddModExtension), "ApplyWorker", new Type[] { typeof(XmlDocument) });
            xpathField = AccessTools.Field(typeof(PatchOperationPathed), "xpath");
            valueField = AccessTools.Field(typeof(PatchOperationAddModExtension), "value");
            containerNodeField = AccessTools.Field(typeof(XmlContainer), "node");
            if (target == null || xpathField == null || valueField == null || containerNodeField == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【94】PatchOperationAddModExtension 结构变化，跳过 TwoHander 武器范围限定补丁。");
                return;
            }

            MethodInfo prefix = typeof(RoeTwoHanderWeaponsOnlyFix).GetMethod(
                nameof(ApplyWorkerPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
            {
                throw new MissingMethodException("【94】找不到 ApplyWorkerPrefix");
            }

            bool patched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(target, prefix: new HarmonyMethod(prefix));
                patched = true;
                Patches info = Harmony.GetPatchInfo(target);
                bool present = false;
                if (info != null && info.Prefixes != null)
                {
                    for (int i = 0; i < info.Prefixes.Count; i++)
                    {
                        if (info.Prefixes[i] != null && info.Prefixes[i].PatchMethod == prefix)
                        {
                            present = true;
                            break;
                        }
                    }
                }
                if (!present)
                {
                    throw new InvalidOperationException("【94】Prefix 安装后复核未在补丁表中找到自身");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(target, prefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【94】挂载 ROE TwoHander 守卫失败，已回滚", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【94】已安装 Rules of Engagement TwoHander 武器范围限定守卫：仅对真武器追加 ArmouryTactics.TwoHander，阻止污染建筑/家具与中断渡鸦研究前置补丁。");
        }

        /// <summary>拦截 ROE 那条漏限武器范围的 Mass>=2.6 AddModExtension，沿 XML 继承链仅给武器追加。</summary>
        private static bool ApplyWorkerPrefix(PatchOperationAddModExtension __instance, XmlDocument xml, ref bool __result)
        {
            try
            {
                if (__instance == null || xml == null)
                {
                    return true;
                }

                string xpath = xpathField.GetValue(__instance) as string;
                if (string.IsNullOrEmpty(xpath) || xpath.IndexOf(TargetXpathMarker, StringComparison.Ordinal) < 0)
                {
                    return true;
                }
                // 作者日后加上武器或分类限定后自动让路，不再介入。
                if (xpath.IndexOf("equipmentType", StringComparison.OrdinalIgnoreCase) >= 0
                    || xpath.IndexOf("weaponTags", StringComparison.OrdinalIgnoreCase) >= 0
                    || xpath.IndexOf("category=", StringComparison.OrdinalIgnoreCase) >= 0
                    || xpath.IndexOf("category =", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }

                object container = valueField.GetValue(__instance);
                XmlNode valueNode = container == null ? null : containerNodeField.GetValue(container) as XmlNode;
                if (valueNode == null || !IsSingleTwoHanderPayload(valueNode))
                {
                    return true;
                }

                XmlNodeList matched = xml.SelectNodes(xpath);
                if (matched == null || matched.Count == 0)
                {
                    __result = false;
                    return false;
                }

                Dictionary<string, List<IndexedDef>> namedThingDefs;
                Dictionary<XmlNode, int> nodeOrder;
                BuildNamedThingDefIndex(xml, out namedThingDefs, out nodeOrder);
                int applied = 0;
                int skipped = 0;
                List<string> skippedSamples = null;

                for (int i = 0; i < matched.Count; i++)
                {
                    XmlNode targetNode = matched[i];
                    if (targetNode == null || !IsWeaponThingDef(targetNode, namedThingDefs, nodeOrder))
                    {
                        skipped++;
                        if (skippedSamples == null)
                        {
                            skippedSamples = new List<string>();
                        }
                        if (skippedSamples.Count < 8 && targetNode != null)
                        {
                            XmlNode dn = targetNode["defName"];
                            skippedSamples.Add(dn == null ? targetNode.Name : dn.InnerText);
                        }
                        continue;
                    }

                    XmlNode modExts = targetNode["modExtensions"];
                    if (modExts == null)
                    {
                        modExts = targetNode.OwnerDocument.CreateElement("modExtensions");
                        targetNode.AppendChild(modExts);
                    }
                    for (int c = 0; c < valueNode.ChildNodes.Count; c++)
                    {
                        modExts.AppendChild(targetNode.OwnerDocument.ImportNode(valueNode.ChildNodes[c], true));
                    }
                    applied++;
                }

                // 全部命中的都是合法拦截的非武器时也返回 true，避免无 <success>Always</success> 的 Sequence 短路报红字。
                __result = matched.Count > 0;
                string sampleText = skippedSamples == null ? string.Empty : string.Join(", ", skippedSamples.ToArray());
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【94】ROE TwoHander 范围限定生效：保留武器 " + applied
                    + " 个，拦截非武器误注入 " + skipped + " 个"
                    + (sampleText.Length > 0 ? "（例：" + sampleText + "）" : string.Empty) + "。");
                return false;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【94】ROE TwoHander 范围限定执行出错，交回原版：" + ex.Message);
                return true;
            }
        }

        /// <summary>确认 value 仅含单一元素 ArmouryTactics.TwoHander，避免拦截作者日后合并的多扩展操作。</summary>
        private static bool IsSingleTwoHanderPayload(XmlNode valueNode)
        {
            int elemCount = 0;
            bool matched = false;
            for (int i = 0; i < valueNode.ChildNodes.Count; i++)
            {
                XmlNode ch = valueNode.ChildNodes[i];
                if (ch == null || ch.NodeType == XmlNodeType.Comment || ch.NodeType == XmlNodeType.Whitespace || ch.NodeType == XmlNodeType.SignificantWhitespace)
                {
                    continue;
                }
                if (ch.NodeType != XmlNodeType.Element)
                {
                    return false;
                }
                elemCount++;
                if (elemCount > 1)
                {
                    return false;
                }
                XmlAttribute cls = ch.Attributes == null ? null : ch.Attributes["Class"];
                matched = string.Equals(ch.Name, "li", StringComparison.Ordinal)
                    && cls != null
                    && string.Equals(cls.Value == null ? null : cls.Value.Trim(), TwoHanderTypeName, StringComparison.Ordinal);
            }
            return elemCount == 1 && matched;
        }

        private struct IndexedDef
        {
            public XmlNode Node;
            public int Order;
        }

        /// <summary>判断指定 packageId 是否已启用（兼容 _steam 后缀）。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }

        /// <summary>构建 Defs/ThingDef[@Name] 多值索引与节点加载顺序表（对齐 XmlInheritance 取 <= 自身顺序的最晚祖先）。</summary>
        private static void BuildNamedThingDefIndex(XmlDocument xml, out Dictionary<string, List<IndexedDef>> index, out Dictionary<XmlNode, int> nodeOrder)
        {
            index = new Dictionary<string, List<IndexedDef>>(StringComparer.Ordinal);
            nodeOrder = new Dictionary<XmlNode, int>();
            XmlNode root = xml.DocumentElement;
            if (root == null)
            {
                return;
            }
            XmlNodeList children = root.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode node = children[i];
                if (node == null || node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, "ThingDef", StringComparison.Ordinal))
                {
                    continue;
                }
                nodeOrder[node] = i;
                XmlAttribute nameAttr = node.Attributes == null ? null : node.Attributes["Name"];
                if (nameAttr != null && !string.IsNullOrEmpty(nameAttr.Value))
                {
                    List<IndexedDef> list;
                    if (!index.TryGetValue(nameAttr.Value, out list))
                    {
                        list = new List<IndexedDef>(1);
                        index[nameAttr.Value] = list;
                    }
                    list.Add(new IndexedDef { Node = node, Order = i });
                }
            }
        }

        /// <summary>沿自身 → ParentName 祖先链（防环、上限 16 层）判断 ThingDef 是否为真武器。</summary>
        private static bool IsWeaponThingDef(XmlNode start, Dictionary<string, List<IndexedDef>> namedIndex, Dictionary<XmlNode, int> nodeOrder)
        {
            string category = null;
            string thingClass = null;
            string equipmentType = null;
            bool hasNonWeaponSection = false;
            bool hasWeaponTags = false;
            bool hasWeaponClasses = false;
            bool hasWeaponVerbs = false;

            HashSet<XmlNode> visited = new HashSet<XmlNode>();
            XmlNode cur = start;
            for (int depth = 0; cur != null && depth < 16; depth++)
            {
                if (!visited.Add(cur))
                {
                    break;
                }

                XmlNodeList children = cur.ChildNodes;
                for (int i = 0; i < children.Count; i++)
                {
                    XmlNode ch = children[i];
                    if (ch == null || ch.NodeType != XmlNodeType.Element)
                    {
                        continue;
                    }
                    string tag = ch.Name;
                    if (category == null && tag == "category")
                    {
                        string v = ch.InnerText == null ? null : ch.InnerText.Trim();
                        if (!string.IsNullOrEmpty(v)) category = v;
                    }
                    else if (thingClass == null && tag == "thingClass")
                    {
                        string v = ch.InnerText == null ? null : ch.InnerText.Trim();
                        if (!string.IsNullOrEmpty(v)) thingClass = v;
                    }
                    else if (equipmentType == null && tag == "equipmentType")
                    {
                        string v = ch.InnerText == null ? null : ch.InnerText.Trim();
                        if (!string.IsNullOrEmpty(v)) equipmentType = v;
                    }
                    else if (tag == "building" || tag == "race" || tag == "plant" || tag == "apparel" || tag == "ingestible" || tag == "projectile" || tag == "filth" || tag == "mote")
                    {
                        hasNonWeaponSection = true;
                    }
                    else if (tag == "weaponTags" && ch.HasChildNodes)
                    {
                        hasWeaponTags = true;
                    }
                    else if (tag == "weaponClasses" && ch.HasChildNodes)
                    {
                        hasWeaponClasses = true;
                    }
                    else if (tag == "verbs" && ch.HasChildNodes)
                    {
                        string inner = ch.InnerXml ?? string.Empty;
                        if (inner.IndexOf("Verb_Shoot", StringComparison.Ordinal) >= 0
                            || inner.IndexOf("Verb_LaunchProjectile", StringComparison.Ordinal) >= 0
                            || inner.IndexOf("Verb_Melee", StringComparison.Ordinal) >= 0)
                        {
                            hasWeaponVerbs = true;
                        }
                    }
                }

                XmlAttribute parentAttr = cur.Attributes == null ? null : cur.Attributes["ParentName"];
                if (parentAttr == null || string.IsNullOrEmpty(parentAttr.Value))
                {
                    break;
                }
                List<IndexedDef> candidates;
                if (!namedIndex.TryGetValue(parentAttr.Value, out candidates))
                {
                    break;
                }
                int curOrder;
                bool hasCurOrder = nodeOrder.TryGetValue(cur, out curOrder);
                XmlNode best = null;
                for (int ci = candidates.Count - 1; ci >= 0; ci--)
                {
                    if (!hasCurOrder || candidates[ci].Order <= curOrder)
                    {
                        best = candidates[ci].Node;
                        break;
                    }
                }
                if (best == null)
                {
                    best = candidates[candidates.Count - 1].Node;
                }
                cur = best;
            }

            if (category != null)
            {
                if (string.Equals(category, "Building", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Pawn", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Plant", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Filth", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Projectile", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Ethereal", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Mote", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(category, "Gas", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // 非武器节段判定优先于 equipmentType="Primary"，防止 BaseWeaponTurret 等炮塔/建筑武器被误标。
            if (hasNonWeaponSection)
            {
                return false;
            }

            if (string.Equals(equipmentType, "Primary", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (thingClass != null && (string.Equals(thingClass, "Building", StringComparison.OrdinalIgnoreCase)
                || thingClass.StartsWith("Building_", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            return hasWeaponTags || hasWeaponClasses || hasWeaponVerbs;
        }
    }
}
