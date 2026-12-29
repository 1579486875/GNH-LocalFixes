// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using System.Threading;
using System.Xml;
using HarmonyLib;
using RimWorld.QuestGen;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【93】兼容 Custom Quest Framework 任务脚本中 <name>/<value> 写法的 PrefixCapturedVar
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #28/#29，共 2 条）
    //   Misconfigured PrefixCapturedVar: <li><name>hiddenSitePartsPossible</name><value>true</value></li>
    //   Misconfigured PrefixCapturedVar: <li><name>points</name><value>$sitePoints</value></li>
    //
    // 【根因（反编译实证）】
    //   HaiLuan.CustomQuestFramework（2978572782\Quests\RKU_GuerrillaSurvivor.xml L43-48 与 L61-66）
    //   由 CQFQuestDefBootstrap.LoadAll() 在启动时动态加载，其中 QuestNode_SubScript 的 <parms>
    //   误写为 <li><name>...</name><value>...</value></li> 双子节点形式。
    //   反编译 RimWorld.QuestGen.PrefixCapturedVar.LoadDataFromXmlCustom(XmlNode xmlRoot) 可见：
    //     if (xmlRoot.ChildNodes.Count != 1) { Log.Error("Misconfigured PrefixCapturedVar: ..."); return; }
    //     name = xmlRoot.Name;
    //     value = new SlateRef<object>(DirectXmlToObject.InnerTextWithReplacedNewlinesOrXML(xmlRoot));
    //     TKeySystem.MarkTreatAsList(xmlRoot.ParentNode);
    //   原版只接受 <参数名>参数值</参数名> 单子节点格式，于是报 2 条红字并直接丢弃这两个任务参数。
    //
    // 【修法（保意图）】
    //   挂 RimWorld.QuestGen.PrefixCapturedVar.LoadDataFromXmlCustom(XmlNode) 的 Harmony Prefix：
    //   严格限定 xmlRoot.Name == "li"、恰好含两个元素子节点（name 与 value，无非空白游离文本、name 纯文本非空）、
    //   且 valueNode 符合原版单子节点且不带 IsNull="True" 时，按原意赋值 __instance.name、
    //   __instance.value = new SlateRef<object>(DirectXmlToObject.InnerTextWithReplacedNewlinesOrXML(valueNode))，
    //   并调用 TKeySystem.MarkTreatAsList(xmlRoot.ParentNode)，随后返回 false 跳过原版错误；
    //   其余任何格式一律返回 true 交回原版逻辑处理。
    //
    // 【自动让路】
    //   · 独立开关 cqfPrefixCapturedVarCompat 关闭 → 不安装；
    //   · HaiLuan.CustomQuestFramework 未启用 → 安静跳过，零开销；
    //   · 作者日后把 RKU_GuerrillaSurvivor.xml 改回标准 <名>值</名> 写法 → Prefix 自动放行返回 true，零干预；
    //   · 目标方法缺失/签名变化 → INFO 跳过；挂载后用 GetPatchInfo 复核，失败回滚并交 FixReport 记 Failed。
    // ==========================================================================
    internal static class CqfPrefixCapturedVarCompatFix
    {
        private const string CqfPackageId = "hailuan.customquestframework";
        private static bool installed;
        private static int loggedHitCount;

        /// <summary>仅当 Custom Quest Framework 在场时为 PrefixCapturedVar.LoadDataFromXmlCustom 挂兼容 Prefix。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            if (!IsPackageActive(CqfPackageId))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【93】Custom Quest Framework 未启用，跳过 PrefixCapturedVar 兼容补丁。");
                return;
            }

            MethodInfo target = AccessTools.Method(typeof(PrefixCapturedVar), "LoadDataFromXmlCustom", new Type[] { typeof(XmlNode) });
            if (target == null || target.IsStatic || target.ReturnType != typeof(void))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【93】PrefixCapturedVar.LoadDataFromXmlCustom(XmlNode) 已缺失或签名变化，跳过兼容补丁。");
                return;
            }

            MethodInfo prefix = typeof(CqfPrefixCapturedVarCompatFix).GetMethod(
                nameof(LoadDataFromXmlCustomPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
            {
                throw new MissingMethodException("【93】找不到 LoadDataFromXmlCustomPrefix");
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
                    throw new InvalidOperationException("【93】Prefix 安装后复核未在补丁表中找到自身");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(target, prefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【93】挂载 PrefixCapturedVar 兼容补丁失败，已回滚", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【93】已安装 PrefixCapturedVar 双节点兼容补丁：仅将 <li><name>…</name><value>…</value></li> 还原为原版参数并保留 TKeySystem.MarkTreatAsList，其余写法交回原版。");
        }

        /// <summary>识别 <li><name>/<value></li> 写法并按原版等价方式赋值；其余情况返回 true 交回原版。</summary>
        private static bool LoadDataFromXmlCustomPrefix(PrefixCapturedVar __instance, XmlNode xmlRoot)
        {
            if (__instance == null || xmlRoot == null || !string.Equals(xmlRoot.Name, "li", StringComparison.Ordinal))
            {
                return true;
            }

            XmlNode nameNode = null;
            XmlNode valueNode = null;
            int elementCount = 0;
            XmlNodeList children = xmlRoot.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode child = children[i];
                if (child == null)
                {
                    continue;
                }
                if (child.NodeType == XmlNodeType.Comment || child.NodeType == XmlNodeType.Whitespace || child.NodeType == XmlNodeType.SignificantWhitespace)
                {
                    continue;
                }
                if (child.NodeType == XmlNodeType.Text)
                {
                    if (!string.IsNullOrWhiteSpace(child.Value))
                    {
                        return true;
                    }
                    continue;
                }
                if (child.NodeType != XmlNodeType.Element)
                {
                    return true;
                }
                elementCount++;
                if (elementCount > 2)
                {
                    return true;
                }
                if (string.Equals(child.Name, "name", StringComparison.Ordinal))
                {
                    nameNode = child;
                }
                else if (string.Equals(child.Name, "value", StringComparison.Ordinal))
                {
                    valueNode = child;
                }
                else
                {
                    return true;
                }
            }

            if (elementCount != 2 || nameNode == null || valueNode == null)
            {
                return true;
            }
            if (nameNode.ChildNodes.Count != 1 || nameNode.FirstChild.NodeType != XmlNodeType.Text)
            {
                return true;
            }
            if (valueNode.Attributes != null)
            {
                XmlAttribute isNullAttr = valueNode.Attributes["IsNull"];
                if (isNullAttr != null && string.Equals(isNullAttr.Value, "True", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            if (valueNode.ChildNodes.Count != 1 || valueNode.FirstChild.NodeType == XmlNodeType.Comment)
            {
                return true;
            }

            string varName = nameNode.InnerText == null ? null : nameNode.InnerText.Trim();
            if (string.IsNullOrEmpty(varName))
            {
                return true;
            }

            __instance.name = varName;
            __instance.value = new SlateRef<object>(DirectXmlToObject.InnerTextWithReplacedNewlinesOrXML(valueNode));
            TKeySystem.MarkTreatAsList(xmlRoot.ParentNode);

            int hit = Interlocked.Increment(ref loggedHitCount);
            if (hit <= 2)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【93】已按原版等价方式解析 <name>/<value> 任务参数：" + varName + "（不再丢弃参数或报 Misconfigured）。");
            }
            return false;
        }

        /// <summary>判断指定 packageId 是否已启用（兼容 _steam 后缀）。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }
    }
}
