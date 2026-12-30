// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【102】AriandelLibrary 动画定义中离散整型 <tick> 小数按原版截断等价规整为整数
    // ==========================================================================
    //
    // 【症状】（2026-12-30 实机日志，每次启动稳定刷 48 条 WARN）
    //   · Parsed 96.25 as int. / Parsed 123.75 as int. / Parsed 133.5 as int. ...
    //   · 全部来自工坊 3665997350（Ariandel.AriandelLibrary）1.7\Defs\Animation\WeaponArts\SharedWeaponArts.xml
    //     的 AnimClipDef 离散关键帧 tracks/li/facing/li/tick（8 个小数值 × 6 组 = 48 条）。
    //
    // 【根因（AriandelLibrary.Animation.dll 与 Verse.ParseHelper 反编译实证）】
    //   1) AriandelLibrary.AnimFw.Core.AnimFacingKey 继承 AnimDiscreteKey，字段类型为 public int tick；
    //   2) DirectXmlToObjectNew 反序列化 int 时调用 ParseHelper.ParseIntPermissive，在 float.Parse 后
    //      直接强转 (int)f（向零截断）并打印 Log.Warning("Parsed " + str + " as int.")；
    //   3) 全日志其余 30 条 Parsed as int 含 0.1/0.2/0.5 等小于 1 被截断为 0 的潜在真缺陷，不能全局消音。
    //
    // 【修法（保意图、精准白名单）】
    //   不修改任何第三方 XML 文件，也不触碰 ParseIntPermissive 全局警告机制。
    //   在 LoadedModManager.LoadModXML Postfix 中仅针对 Ariandel.AriandelLibrary 的 AnimClipDef，
    //   严格按反编译确认的 5 类离散整型键（AnimDiscreteKey / AnimEventSpec）白名单路径清洗 <tick>：
    //     · tracks/li/facing/li/tick、tracks/li/pivot/li/tick、tracks/li/weaponDisplay/li/tick
    //     · tracks/li/{weaponMirror,weaponTrail,ikBendPositive,ikStretch,ikCompress}/keys/li/tick
    //     · events/li/tick
    //   绝对不碰 offset/rotation/scale/rgba/layer/ikWeight/ikSoftness 等浮点曲线的 <tick>。
    //   仅当 |f| >= 1（或 f == 0）时按 (int)f 改写为等价整数；保留 0 < |f| < 1 截断为 0 的真错告警。
    //
    // 【自动让路】
    //   · 独立开关 ariandelDiscreteTickIntNormalize 关闭 → 不安装，Postfix 内亦复核；
    //   · AriandelLibrary 未启用、版本无 AnimClipDef 或上游已改写为整数 → int.TryParse 直接通过，零修改让路。
    // ==========================================================================
    [HarmonyPatch(typeof(LoadedModManager), "LoadModXML")]
    public static class Patch_LoadModXML_AriandelDiscreteTickFix
    {
        private const string AriandelPackageId = "ariandel.ariandellibrary";
        private static readonly string[] BoolChannelNames =
        {
            "weaponMirror",
            "weaponTrail",
            "ikBendPositive",
            "ikStretch",
            "ikCompress",
        };

        /// <summary>安装前探测目标前置模组与 LoadModXML 入口是否存在；未启用 AriandelLibrary 时安静让路不挂补丁。</summary>
        [HarmonyPrepare]
        public static bool Prepare()
        {
            try
            {
                return ModsConfig.IsActive(AriandelPackageId) || ModsConfig.IsActive(AriandelPackageId + "_steam");
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>在 Def 解析前清洗 AriandelLibrary 动画定义中的离散整型 &lt;tick&gt; 小数，绝对不碰浮点曲线与小于 1 的潜在错误。</summary>
        [HarmonyPostfix]
        public static void Postfix(ref List<LoadableXmlAsset> __result)
        {
            if (__result == null || __result.Count == 0)
            {
                return;
            }

            try
            {
                if (!LocalFixesMod.IsFixEnabled("ariandelDiscreteTickIntNormalize"))
                {
                    return;
                }

                int fixedCount = 0;
                for (int i = 0; i < __result.Count; i++)
                {
                    LoadableXmlAsset asset = __result[i];
                    if (asset == null || asset.mod == null || asset.xmlDoc == null)
                    {
                        continue;
                    }
                    if (!MatchesPackageId(asset.mod, AriandelPackageId))
                    {
                        continue;
                    }
                    fixedCount += ProcessDocument(asset.xmlDoc);
                }

                if (fixedCount > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【102】已把 AriandelLibrary 动画定义中 " + fixedCount
                        + " 处离散整型 <tick> 小数按原版截断等价规整为整数，消除 Parsed as int 刷屏（浮点曲线与小于 1 的潜在真错未触碰）；上游改用整数后自动让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【102】规整 AriandelLibrary 离散 tick 时出错，本次跳过：" + ex.Message);
            }
        }

        /// <summary>扫描 Defs 根节点下的全部 AnimClipDef 定义。</summary>
        private static int ProcessDocument(XmlDocument doc)
        {
            XmlElement root = doc.DocumentElement;
            if (root == null || !string.Equals(root.Name, "Defs", StringComparison.Ordinal))
            {
                return 0;
            }

            int fixedCount = 0;
            XmlNodeList children = root.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode node = children[i];
                if (node != null && node.NodeType == XmlNodeType.Element
                    && string.Equals(node.Name, "AriandelLibrary.AnimFw.Core.AnimClipDef", StringComparison.Ordinal))
                {
                    fixedCount += ProcessClipDef(node);
                }
            }
            return fixedCount;
        }

        /// <summary>仅遍历 AnimClipDef 的 tracks 与 events 下的离散整数帧路径。</summary>
        private static int ProcessClipDef(XmlNode clipNode)
        {
            int fixedCount = 0;
            XmlNodeList children = clipNode.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode section = children[i];
                if (section == null || section.NodeType != XmlNodeType.Element)
                {
                    continue;
                }
                if (string.Equals(section.Name, "tracks", StringComparison.Ordinal))
                {
                    XmlNodeList tracks = section.ChildNodes;
                    for (int t = 0; t < tracks.Count; t++)
                    {
                        XmlNode track = tracks[t];
                        if (track != null && track.NodeType == XmlNodeType.Element
                            && string.Equals(track.Name, "li", StringComparison.Ordinal))
                        {
                            fixedCount += ProcessTrack(track);
                        }
                    }
                }
                else if (string.Equals(section.Name, "events", StringComparison.Ordinal))
                {
                    fixedCount += NormalizeDirectListItemsTick(section);
                }
            }
            return fixedCount;
        }

        /// <summary>仅对白名单离散通道（facing/pivot/weaponDisplay 与 5 个 bool 开关通道的 keys）清洗 tick。</summary>
        private static int ProcessTrack(XmlNode trackNode)
        {
            int fixedCount = 0;
            XmlNodeList children = trackNode.ChildNodes;
            for (int i = 0; i < children.Count; i++)
            {
                XmlNode ch = children[i];
                if (ch == null || ch.NodeType != XmlNodeType.Element)
                {
                    continue;
                }
                if (string.Equals(ch.Name, "facing", StringComparison.Ordinal)
                    || string.Equals(ch.Name, "pivot", StringComparison.Ordinal)
                    || string.Equals(ch.Name, "weaponDisplay", StringComparison.Ordinal))
                {
                    fixedCount += NormalizeDirectListItemsTick(ch);
                }
                else if (IsBoolChannel(ch.Name))
                {
                    XmlNodeList chanChildren = ch.ChildNodes;
                    for (int k = 0; k < chanChildren.Count; k++)
                    {
                        XmlNode sub = chanChildren[k];
                        if (sub != null && sub.NodeType == XmlNodeType.Element
                            && string.Equals(sub.Name, "keys", StringComparison.Ordinal))
                        {
                            fixedCount += NormalizeDirectListItemsTick(sub);
                        }
                    }
                }
            }
            return fixedCount;
        }

        /// <summary>检查字段名是否属于 AnimBoolChannel 离散开关通道。</summary>
        private static bool IsBoolChannel(string name)
        {
            for (int i = 0; i < BoolChannelNames.Length; i++)
            {
                if (string.Equals(name, BoolChannelNames[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>遍历列表容器的每个 li 元素并规整其直接子元素 tick。</summary>
        private static int NormalizeDirectListItemsTick(XmlNode listNode)
        {
            int fixedCount = 0;
            XmlNodeList items = listNode.ChildNodes;
            for (int i = 0; i < items.Count; i++)
            {
                XmlNode item = items[i];
                if (item == null || item.NodeType != XmlNodeType.Element
                    || !string.Equals(item.Name, "li", StringComparison.Ordinal))
                {
                    continue;
                }
                XmlNodeList itemChildren = item.ChildNodes;
                for (int j = 0; j < itemChildren.Count; j++)
                {
                    XmlElement tickEl = itemChildren[j] as XmlElement;
                    if (tickEl != null && string.Equals(tickEl.Name, "tick", StringComparison.Ordinal))
                    {
                        if (TryNormalizeTickElement(tickEl))
                        {
                            fixedCount++;
                        }
                    }
                }
            }
            return fixedCount;
        }

        /// <summary>按原版 ParseIntPermissive 的 (int)float 截断语义规整绝对值 >= 1 或为 0 的小数文本。</summary>
        private static bool TryNormalizeTickElement(XmlElement tickEl)
        {
            XmlNodeList sub = tickEl.ChildNodes;
            for (int i = 0; i < sub.Count; i++)
            {
                if (sub[i].NodeType == XmlNodeType.Element)
                {
                    return false;
                }
            }

            string raw = tickEl.InnerText;
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }
            string trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                return false;
            }

            int alreadyInt;
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out alreadyInt))
            {
                return false;
            }

            float f;
            if (!float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
            {
                return false;
            }
            if (float.IsNaN(f) || float.IsInfinity(f))
            {
                return false;
            }
            if (f != 0f && f > -1f && f < 1f)
            {
                return false;
            }
            if (f < int.MinValue || f > int.MaxValue)
            {
                return false;
            }

            tickEl.InnerText = ((int)f).ToString(CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>匹配目标模组 packageId（兼容 _steam 后缀）。</summary>
        private static bool MatchesPackageId(ModContentPack pack, string targetId)
        {
            if (pack == null)
            {
                return false;
            }
            string pf = pack.PackageIdPlayerFacing;
            if (!string.IsNullOrEmpty(pf) && string.Equals(StripSteamSuffix(pf), targetId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string id = StripSteamSuffix(pack.PackageId);
            return !string.IsNullOrEmpty(id) && string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>剥离工坊本地副本的 _steam 后缀。</summary>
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
