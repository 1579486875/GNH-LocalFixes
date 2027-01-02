// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        private static AccessTools.FieldRef<PatchOperationPathed, string> xpathFieldRef;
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

            try
            {
                xpathFieldRef = AccessTools.FieldRefAccess<PatchOperationPathed, string>("xpath");
            }
            catch (Exception)
            {
                xpathFieldRef = null;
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

                string xpath = xpathFieldRef != null
                    ? xpathFieldRef(__instance)
                    : (xpathField.GetValue(__instance) as string);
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

                Stopwatch sw = Stopwatch.StartNew();
                XmlNodeList matched = xml.SelectNodes(xpath);
                if (matched == null)
                {
                    __result = false;
                    return false;
                }

                // 一次性快照匹配节点，避免循环中修改 DOM 或反复访问 XPathNodeList 索引器。
                List<XmlNode> matchedList = new List<XmlNode>(256);
                HashSet<XmlNode> matchedSet = new HashSet<XmlNode>();
                foreach (XmlNode m in matched)
                {
                    if (m != null)
                    {
                        matchedList.Add(m);
                        matchedSet.Add(m);
                    }
                }
                if (matchedList.Count == 0)
                {
                    __result = false;
                    return false;
                }

                Dictionary<string, List<IndexedDef>> namedThingDefs;
                Dictionary<XmlNode, int> nodeOrder;
                BuildNamedThingDefIndex(xml, matchedSet, out namedThingDefs, out nodeOrder);

                int applied = 0;
                int skipped = 0;
                List<string> skippedSamples = null;
                HashSet<XmlNode> visited = new HashSet<XmlNode>();

                for (int i = 0; i < matchedList.Count; i++)
                {
                    XmlNode targetNode = matchedList[i];
                    if (!IsWeaponThingDef(targetNode, namedThingDefs, nodeOrder, visited))
                    {
                        skipped++;
                        if (skippedSamples == null)
                        {
                            skippedSamples = new List<string>(8);
                        }
                        if (skippedSamples.Count < 8)
                        {
                            XmlNode dn = FindChildElement(targetNode, "defName");
                            skippedSamples.Add(dn == null ? targetNode.Name : dn.InnerText);
                        }
                        continue;
                    }

                    XmlNode modExts = FindChildElement(targetNode, "modExtensions");
                    if (modExts == null)
                    {
                        modExts = targetNode.OwnerDocument.CreateElement("modExtensions");
                        targetNode.AppendChild(modExts);
                    }
                    for (XmlNode ch = valueNode.FirstChild; ch != null; ch = ch.NextSibling)
                    {
                        modExts.AppendChild(targetNode.OwnerDocument.ImportNode(ch, true));
                    }
                    applied++;
                }

                sw.Stop();
                // 全部命中的都是合法拦截的非武器时也返回 true，避免无 <success>Always</success> 的 Sequence 短路报红字。
                __result = matchedList.Count > 0;
                string sampleText = skippedSamples == null ? string.Empty : string.Join(", ", skippedSamples.ToArray());
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【94】ROE TwoHander 范围限定生效：保留武器 " + applied
                    + " 个，拦截非武器误注入 " + skipped + " 个，耗时 " + sw.ElapsedMilliseconds + " ms"
                    + (sampleText.Length > 0 ? "（例：" + sampleText + "）" : string.Empty) + "。");
                return false;
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【94】ROE TwoHander 范围限定执行出错，交回原版：" + ex.Message);
                return true;
            }
        }

        /// <summary>按链表顺序查找指定名称的直接子元素，避免 XmlChildNodes 索引访问。</summary>
        private static XmlNode FindChildElement(XmlNode parent, string localName)
        {
            if (parent == null)
            {
                return null;
            }
            for (XmlNode ch = parent.FirstChild; ch != null; ch = ch.NextSibling)
            {
                if (ch.NodeType == XmlNodeType.Element && string.Equals(ch.Name, localName, StringComparison.Ordinal))
                {
                    return ch;
                }
            }
            return null;
        }

        /// <summary>确认 value 仅含单一元素 ArmouryTactics.TwoHander，避免拦截作者日后合并的多扩展操作。</summary>
        private static bool IsSingleTwoHanderPayload(XmlNode valueNode)
        {
            int elemCount = 0;
            bool matched = false;
            for (XmlNode ch = valueNode.FirstChild; ch != null; ch = ch.NextSibling)
            {
                if (ch.NodeType == XmlNodeType.Comment || ch.NodeType == XmlNodeType.Whitespace || ch.NodeType == XmlNodeType.SignificantWhitespace)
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

        /// <summary>以 O(N) 链表遍历构建带 Name 的 ThingDef 多值索引，并仅对模板与命中节点记录加载序（避免 O(N^2) 与巨型大对象堆字典）。</summary>
        private static void BuildNamedThingDefIndex(
            XmlDocument xml,
            HashSet<XmlNode> matchedSet,
            out Dictionary<string, List<IndexedDef>> index,
            out Dictionary<XmlNode, int> nodeOrder)
        {
            index = new Dictionary<string, List<IndexedDef>>(StringComparer.Ordinal);
            nodeOrder = new Dictionary<XmlNode, int>(matchedSet != null ? matchedSet.Count + 512 : 512);
            XmlNode root = xml.DocumentElement;
            if (root == null)
            {
                return;
            }
            // 绝不可使用 root.ChildNodes.Count 与 root.ChildNodes[i]：
            // XmlChildNodes 底层为单链表，索引与 Count 均为 O(N)，在 15 万+ Def 的全库根上会退化为 O(N^2)（卡死数分钟）。
            int order = 0;
            for (XmlNode node = root.FirstChild; node != null; node = node.NextSibling, order++)
            {
                if (node.NodeType != XmlNodeType.Element || !string.Equals(node.Name, "ThingDef", StringComparison.Ordinal))
                {
                    continue;
                }
                XmlAttribute nameAttr = node.Attributes == null ? null : node.Attributes["Name"];
                bool hasName = nameAttr != null && !string.IsNullOrEmpty(nameAttr.Value);
                if (hasName)
                {
                    nodeOrder[node] = order;
                    List<IndexedDef> list;
                    if (!index.TryGetValue(nameAttr.Value, out list))
                    {
                        list = new List<IndexedDef>(1);
                        index[nameAttr.Value] = list;
                    }
                    list.Add(new IndexedDef { Node = node, Order = order });
                }
                else if (matchedSet != null && matchedSet.Contains(node))
                {
                    nodeOrder[node] = order;
                }
            }
        }

        /// <summary>零序列化遍历 verbs 节点检查是否包含射击/抛射/近战武器 Verb，避免 ch.InnerXml 产生大量临时大字符串。</summary>
        private static bool HasWeaponVerb(XmlNode verbsNode)
        {
            for (XmlNode li = verbsNode.FirstChild; li != null; li = li.NextSibling)
            {
                if (li.NodeType != XmlNodeType.Element)
                {
                    continue;
                }
                XmlAttribute clsAttr = li.Attributes == null ? null : li.Attributes["Class"];
                if (clsAttr != null && IsWeaponVerbName(clsAttr.Value))
                {
                    return true;
                }
                for (XmlNode sub = li.FirstChild; sub != null; sub = sub.NextSibling)
                {
                    if (sub.NodeType == XmlNodeType.Element && string.Equals(sub.Name, "verbClass", StringComparison.Ordinal))
                    {
                        if (IsWeaponVerbName(sub.InnerText))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>判断 Verb 类名是否属于武器射击、抛射或近战动词。</summary>
        private static bool IsWeaponVerbName(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            return text.IndexOf("Verb_Shoot", StringComparison.Ordinal) >= 0
                || text.IndexOf("Verb_LaunchProjectile", StringComparison.Ordinal) >= 0
                || text.IndexOf("Verb_Melee", StringComparison.Ordinal) >= 0;
        }

        /// <summary>沿自身 → ParentName 祖先链（防环、上限 16 层，复用 visited 零分配）判断 ThingDef 是否为真武器。</summary>
        private static bool IsWeaponThingDef(
            XmlNode start,
            Dictionary<string, List<IndexedDef>> namedIndex,
            Dictionary<XmlNode, int> nodeOrder,
            HashSet<XmlNode> visited)
        {
            string category = null;
            string thingClass = null;
            string equipmentType = null;
            bool hasNonWeaponSection = false;
            bool hasWeaponTags = false;
            bool hasWeaponClasses = false;
            bool hasWeaponVerbs = false;

            visited.Clear();
            XmlNode cur = start;
            for (int depth = 0; cur != null && depth < 16; depth++)
            {
                if (!visited.Add(cur))
                {
                    break;
                }

                for (XmlNode ch = cur.FirstChild; ch != null; ch = ch.NextSibling)
                {
                    if (ch.NodeType != XmlNodeType.Element)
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
                    else if (!hasWeaponVerbs && tag == "verbs" && ch.HasChildNodes)
                    {
                        if (HasWeaponVerb(ch))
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
                if (candidates.Count == 1)
                {
                    cur = candidates[0].Node;
                    continue;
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
