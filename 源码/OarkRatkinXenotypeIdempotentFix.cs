// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【96】化解 [OA]Ratkin Gene Expand 与 Ratkin Gene Expanded 的白名单/黑名单冲突
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #2/#6，共 2 条）
    //   [[OA]Ratkin Gene Expand] PatchOperationRemove(
    //     Defs/AlienRace.ThingDef_AlienRace[defName = "Ratkin"]/alienRace/raceRestriction/whiteXenotypeList/li[text()=\"Baseliner\"]
    //   ) failed
    //
    // 【根因（跨模组 XML 补丁链实测）】
    //   1) [444] eoralmilk.ratkingeneexpanded 的 RKRacePatch.xml 先用 PatchOperationReplace
    //      整段替换 Ratkin 的 whiteXenotypeList 与 blackXenotypeList（其中白名单不再含 Baseliner，
    //      黑名单已包含 <li>Baseliner</li>）；
    //   2) [446] oark.ratkinfaction.geneexpand 的 Ratkin_XenoType_Patch.xml 随后裸跑两条操作：
    //      · 第 1 条 PatchOperationRemove：从 whiteXenotypeList 删 Baseliner → 已不存在故失败报 #2/#6；
    //      · 第 2 条 PatchOperationAdd：向 blackXenotypeList 追加 <li>Baseliner</li> → 会重复写入第二个 Baseliner。
    //
    // 【修法（保意图）】
    //   不改动任何第三方源文件；在 PatchOperationRemove.ApplyWorker 与 PatchOperationAdd.ApplyWorker
    //   挂 Harmony Prefix，仅精准匹配 oark.ratkinfaction.geneexpand 的 Ratkin_XenoType_Patch.xml 那两条语句：
    //   · whiteXenotypeList 容器存在且已不含 Baseliner → 幂等放行（__result = true, return false）；
    //   · blackXenotypeList 容器存在且已包含 Baseliner → 幂等去重（__result = true, return false）；
    //   其余任何条件（如未装 eoralmilk 时 Baseliner 仍在白名单、不在黑名单）一律 return true 交回原版执行。
    //
    // 【自动让路】
    //   · 独立开关 oarkRatkinXenotypeIdempotent 关闭 → 不安装；
    //   · oark.ratkinfaction.geneexpand 未启用 → 安静跳过；
    //   · 若白名单中仍有 Baseliner 或黑名单中尚无 Baseliner → 交回原版照常增删；
    //   · 若作者改写为 PatchOperationConditional → 本 Prefix 自动不介入。
    // ==========================================================================
    internal static class OarkRatkinXenotypeIdempotentFix
    {
        private const string OarkGenePackageId = "oark.ratkinfaction.geneexpand";
        private const string TargetFileSuffix = "Ratkin_XenoType_Patch.xml";
        private const string WhiteContainerXpath = "Defs/AlienRace.ThingDef_AlienRace[defName=\"Ratkin\"]/alienRace/raceRestriction/whiteXenotypeList";
        private const string BlackContainerXpath = "Defs/AlienRace.ThingDef_AlienRace[defName=\"Ratkin\"]/alienRace/raceRestriction/blackXenotypeList";
        private const string RemoveBaselinerXpath = WhiteContainerXpath + "/li[text()=\"Baseliner\"]";

        private static bool installed;
        private static AccessTools.FieldRef<PatchOperation, string> sourceFileRef;
        private static AccessTools.FieldRef<PatchOperationPathed, string> xpathRef;
        private static FieldInfo sourceFileField;
        private static FieldInfo xpathField;
        private static FieldInfo addValueField;
        private static FieldInfo containerNodeField;
        private static bool loggedRemove;
        private static bool loggedAdd;

        /// <summary>仅当 [OA]Ratkin Gene Expand 启用时挂载幂等守卫 Prefix。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            if (!IsPackageActive(OarkGenePackageId))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【96】[OA]Ratkin Gene Expand 未启用，跳过鼠族异种白/黑名单幂等兼容补丁。");
                return;
            }

            MethodInfo removeTarget = AccessTools.Method(typeof(PatchOperationRemove), "ApplyWorker", new Type[] { typeof(XmlDocument) });
            MethodInfo addTarget = AccessTools.Method(typeof(PatchOperationAdd), "ApplyWorker", new Type[] { typeof(XmlDocument) });
            sourceFileField = AccessTools.Field(typeof(PatchOperation), "sourceFile");
            xpathField = AccessTools.Field(typeof(PatchOperationPathed), "xpath");
            addValueField = AccessTools.Field(typeof(PatchOperationAdd), "value");
            containerNodeField = AccessTools.Field(typeof(XmlContainer), "node");

            if (removeTarget == null || addTarget == null || sourceFileField == null || xpathField == null
                || addValueField == null || containerNodeField == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【96】PatchOperation 字段或方法签名变化，跳过鼠族异种白/黑名单幂等兼容补丁。");
                return;
            }

            try
            {
                sourceFileRef = AccessTools.FieldRefAccess<PatchOperation, string>("sourceFile");
            }
            catch (Exception)
            {
                sourceFileRef = null;
            }
            try
            {
                xpathRef = AccessTools.FieldRefAccess<PatchOperationPathed, string>("xpath");
            }
            catch (Exception)
            {
                xpathRef = null;
            }

            MethodInfo removePrefix = typeof(OarkRatkinXenotypeIdempotentFix).GetMethod(
                nameof(RemovePrefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo addPrefix = typeof(OarkRatkinXenotypeIdempotentFix).GetMethod(
                nameof(AddPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (removePrefix == null || addPrefix == null)
            {
                throw new MissingMethodException("【96】找不到 RemovePrefix 或 AddPrefix");
            }

            bool patchedRemove = false;
            bool patchedAdd = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(removeTarget, prefix: new HarmonyMethod(removePrefix));
                patchedRemove = true;
                LocalFixesMod.HarmonyInstance.Patch(addTarget, prefix: new HarmonyMethod(addPrefix));
                patchedAdd = true;

                if (!ContainsPrefix(removeTarget, removePrefix) || !ContainsPrefix(addTarget, addPrefix))
                {
                    throw new InvalidOperationException("【96】补丁安装后复核未在补丁表中找到自身");
                }
            }
            catch (Exception ex)
            {
                if (patchedRemove)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(removeTarget, removePrefix); } catch (Exception) { }
                }
                if (patchedAdd)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(addTarget, addPrefix); } catch (Exception) { }
                }
                throw new InvalidOperationException("【96】挂载鼠族异种白/黑名单幂等兼容补丁失败，已回滚", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【96】已安装 [OA]Ratkin Gene Expand 幂等兼容补丁：当 whiteXenotypeList 已不含 Baseliner 或 blackXenotypeList 已含 Baseliner 时幂等放行并阻止重复条目。");
        }

        /// <summary>当 Ratkin_XenoType_Patch.xml 尝试从已不含 Baseliner 的 whiteXenotypeList 删去 Baseliner 时幂等返回 true。</summary>
        private static bool RemovePrefix(PatchOperationRemove __instance, XmlDocument xml, ref bool __result)
        {
            try
            {
                if (__instance == null || xml == null)
                {
                    return true;
                }

                string src = sourceFileRef != null ? sourceFileRef(__instance) : (sourceFileField.GetValue(__instance) as string);
                if (!EndsWithTargetFile(src))
                {
                    return true;
                }

                if (!LocalFixesMod.IsFixEnabled("oarkRatkinXenotypeIdempotent"))
                {
                    return true;
                }

                string xpath = xpathRef != null ? xpathRef(__instance) : (xpathField.GetValue(__instance) as string);
                if (!EqualsIgnoreWhitespace(xpath, RemoveBaselinerXpath))
                {
                    return true;
                }

                XmlNode container = xml.SelectSingleNode(WhiteContainerXpath);
                if (container == null)
                {
                    return true;
                }

                if (container.SelectSingleNode("li[text()=\"Baseliner\"]") != null)
                {
                    return true;
                }

                __result = true;
                if (!loggedRemove)
                {
                    loggedRemove = true;
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【96】Ratkin whiteXenotypeList 已被前置模组替换且不含 Baseliner，幂等放行 [OA]Ratkin Gene Expand 的 Remove 操作（消除 2 条红字）。");
                }
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>当 Ratkin_XenoType_Patch.xml 往已包含 Baseliner 的 blackXenotypeList 再追加单一 Baseliner 时幂等跳过。</summary>
        private static bool AddPrefix(PatchOperationAdd __instance, XmlDocument xml, ref bool __result)
        {
            try
            {
                if (__instance == null || xml == null)
                {
                    return true;
                }

                string src = sourceFileRef != null ? sourceFileRef(__instance) : (sourceFileField.GetValue(__instance) as string);
                if (!EndsWithTargetFile(src))
                {
                    return true;
                }

                if (!LocalFixesMod.IsFixEnabled("oarkRatkinXenotypeIdempotent"))
                {
                    return true;
                }

                string xpath = xpathRef != null ? xpathRef(__instance) : (xpathField.GetValue(__instance) as string);
                if (!EqualsIgnoreWhitespace(xpath, BlackContainerXpath))
                {
                    return true;
                }

                XmlContainer containerObj = addValueField.GetValue(__instance) as XmlContainer;
                XmlNode valNode = containerObj == null ? null : (containerNodeField.GetValue(containerObj) as XmlNode);
                if (!IsSingleBaselinerLi(valNode))
                {
                    return true;
                }

                XmlNode blackList = xml.SelectSingleNode(BlackContainerXpath);
                if (blackList == null)
                {
                    return true;
                }

                if (blackList.SelectSingleNode("li[text()=\"Baseliner\"]") == null)
                {
                    return true;
                }

                __result = true;
                if (!loggedAdd)
                {
                    loggedAdd = true;
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【96】Ratkin blackXenotypeList 已包含 Baseliner，跳过 [OA]Ratkin Gene Expand 的重复写入以防双份条目。");
                }
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>零分配判断路径是否以路径分隔符后的 Ratkin_XenoType_Patch.xml 结尾。</summary>
        private static bool EndsWithTargetFile(string sourceFile)
        {
            if (string.IsNullOrEmpty(sourceFile) || !sourceFile.EndsWith(TargetFileSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (sourceFile.Length == TargetFileSuffix.Length)
            {
                return true;
            }
            char prev = sourceFile[sourceFile.Length - TargetFileSuffix.Length - 1];
            return prev == '/' || prev == '\\';
        }

        /// <summary>验证 XmlContainer 节点剔除注释和空白后恰好只含单个 &lt;li&gt;Baseliner&lt;/li&gt;。</summary>
        private static bool IsSingleBaselinerLi(XmlNode valNode)
        {
            if (valNode == null)
            {
                return false;
            }
            XmlNode single = null;
            for (XmlNode ch = valNode.FirstChild; ch != null; ch = ch.NextSibling)
            {
                if (ch.NodeType == XmlNodeType.Comment || ch.NodeType == XmlNodeType.Whitespace || ch.NodeType == XmlNodeType.SignificantWhitespace)
                {
                    continue;
                }
                if (ch.NodeType == XmlNodeType.Text)
                {
                    if (!string.IsNullOrWhiteSpace(ch.Value))
                    {
                        return false;
                    }
                    continue;
                }
                if (ch.NodeType != XmlNodeType.Element || single != null)
                {
                    return false;
                }
                single = ch;
            }
            if (single == null || !string.Equals(single.Name, "li", StringComparison.Ordinal))
            {
                return false;
            }
            string txt = single.InnerText == null ? null : single.InnerText.Trim();
            return string.Equals(txt, "Baseliner", StringComparison.Ordinal);
        }

        /// <summary>无分配跳过全部空白字符比较两段 XPath。</summary>
        private static bool EqualsIgnoreWhitespace(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }
            int ia = 0;
            int ib = 0;
            while (true)
            {
                while (ia < a.Length && char.IsWhiteSpace(a[ia])) ia++;
                while (ib < b.Length && char.IsWhiteSpace(b[ib])) ib++;
                if (ia >= a.Length || ib >= b.Length)
                {
                    return ia >= a.Length && ib >= b.Length;
                }
                if (a[ia] != b[ib])
                {
                    return false;
                }
                ia++;
                ib++;
            }
        }

        /// <summary>核实指定方法的 Prefix 列表已包含目标补丁。</summary>
        private static bool ContainsPrefix(MethodInfo target, MethodInfo prefix)
        {
            Patches info = Harmony.GetPatchInfo(target);
            if (info == null || info.Prefixes == null)
            {
                return false;
            }
            for (int i = 0; i < info.Prefixes.Count; i++)
            {
                if (info.Prefixes[i] != null && info.Prefixes[i].PatchMethod == prefix)
                {
                    return true;
                }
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
