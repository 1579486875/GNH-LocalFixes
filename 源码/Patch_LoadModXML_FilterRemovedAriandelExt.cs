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
    // 【88】过滤已被 AriandelLibrary 1.7 移除的 AL_PsychicShockReflect_Extension 残留扩展节点
    // ==========================================================================
    //
    // 【症状】（2026-12-29 基线 ERROR #4/#5/#17/#18/#21/#23，共 6 条）
    //   Could not find type named AriandelLibrary.AL_PsychicShockReflect_Extension
    //   → 抛出 ArgumentException 后整条 TraitDef 被丢弃：
    //     · Kiiro_MallGuardian（PikaJo.KiiroValorAina / 3755316605\1.6\Defs\TraitDef\Traits_Aina.xml L66）
    //     · MiliraXianNeiyu_Love（HeChuanRiver.MiliraXian.NeiyuLaw / 3684504594\1.6\Defs\TraitDef\Traits_Sample.xml L35）
    //   并连带引发 4 条跨引用报错（#17/#18/#21/#23）。
    //
    // 【根因（反编译实证）】
    //   1.6 版 AriandelLibrary.dll 含 DefModExtension 类型 AL_PsychicShockReflect_Extension；
    //   1.7 版（3665997350，2026-12-27 更新）已移除该类型，仅保留 AL_NoSkillDecay_Extension、
    //   AL_LockSkill_Extension 与 AL_IgnoreGenePenalty_Extension。
    //   MiliraImperium 1.7 已自行删除该行；上述两个 1.6 附属模组没有 1.7 目录，回退加载 1.6
    //   Defs 后因该扩展类型缺失导致整个 TraitDef 加载失败并连带损失另外 3 种有效扩展。
    //
    // 【修法（轻微让步）】
    //   挂在 LoadedModManager.LoadModXML Postfix（与【28】Patch_LoadModXML_FilterRjwpeStaleDefs 同手法）：
    //   在 XML 送入 DirectXmlLoader 解析前，仅当 Ariandel.AriandelLibrary 已启用且当前已加载程序集中
    //   不存在 AriandelLibrary.AL_PsychicShockReflect_Extension 时，精准摘除目标模组
    //   （pikajo.kiirovaloraina / hechuanriver.miliraxian.neiyulaw / 以及旧版兜底 ariandel.miliraimperium）
    //   中父节点为 modExtensions 且 Class 属性精确等于该类型名的 <li> 节点。
    //   让步说明：缺失已移除的「反弹心灵冲击枪」扩展效果，换回两条完整特殊角色特质及另外 3 种有效扩展。
    //
    // 【自动让路】
    //   · 独立开关 filterRemovedAriandelExt 关闭 → 不安装，Postfix 内亦二次复核（防热重载漏关）；
    //   · Ariandel.AriandelLibrary 未启用 → 跳过；
    //   · 直接枚举 LoadedModManager.RunningMods 已加载程序集（避开 GenTypes.typeCache 静态缓存污染）：
    //     1.6 环境或作者日后加回 AL_PsychicShockReflect_Extension → 返回存在，整段静默让路；
    //   · 探测抛异常时保守返回 true（当作存在、不删除），绝不误删合法数据；
    //   · 仅限上述 3 个 packageId 且父节点必须为 modExtensions，先收集再删除，异常隔离绝不阻断加载。
    // ==========================================================================
    [HarmonyPatch(typeof(LoadedModManager), "LoadModXML")]
    public static class Patch_LoadModXML_FilterRemovedAriandelExt
    {
        private const string AriandelPackageId = "ariandel.ariandellibrary";
        private const string RemovedExtTypeName = "AriandelLibrary.AL_PsychicShockReflect_Extension";

        private static readonly HashSet<string> TargetPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pikajo.kiirovaloraina",
            "hechuanriver.miliraxian.neiyulaw",
            "ariandel.miliraimperium",
            "pakerwot.miliragoldenfeatherrecruitrestore"
        };

        /// <summary>
        /// 在 XML 合并送入 DirectXmlLoader 前摘除已被 AriandelLibrary 1.7 移除的扩展节点；
        /// 若类型仍存在（1.6 环境或作者恢复）或前置未启用，则安静放行。
        /// </summary>
        [HarmonyPostfix]
        public static void Postfix(ref List<LoadableXmlAsset> __result)
        {
            if (__result == null || __result.Count == 0)
            {
                return;
            }

            try
            {
                if (!LocalFixesMod.IsFixEnabled("filterRemovedAriandelExt"))
                {
                    return;
                }

                if (!IsModActive(AriandelPackageId))
                {
                    return;
                }

                // 直接查当前运行模组已加载程序集，避免 GenTypes.typeCache 残留旧 null 或提前缓存误判。
                if (TypeExistsUncached(RemovedExtTypeName))
                {
                    return;
                }

                int removed = 0;
                HashSet<string> touchedMods = null;

                for (int i = 0; i < __result.Count; i++)
                {
                    LoadableXmlAsset asset = __result[i];
                    if (asset == null || asset.mod == null || asset.xmlDoc == null)
                    {
                        continue;
                    }

                    string pid = asset.mod.PackageIdPlayerFacing ?? asset.mod.PackageId;
                    if (string.IsNullOrEmpty(pid) || !TargetPackageIds.Contains(StripSteamSuffix(pid)))
                    {
                        continue;
                    }

                    int count = StripRemovedExtensionNodes(asset.xmlDoc);
                    if (count > 0)
                    {
                        removed += count;
                        if (touchedMods == null)
                        {
                            touchedMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        }
                        touchedMods.Add(pid);
                    }
                }

                if (removed > 0)
                {
                    string modList = touchedMods == null ? string.Empty : string.Join(", ", new List<string>(touchedMods).ToArray());
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【88】已摘除 " + removed
                        + " 个已移除的 " + RemovedExtTypeName + " 扩展节点（模组：" + modList + "）。"
                        + "原因：AriandelLibrary 1.7 已移除该类型，保留会导致整条 TraitDef 被丢弃；"
                        + "摘除后仅缺少已移除的反弹心灵冲击效果，完整保住特质本体与其余有效扩展。"
                        + "若在 1.6 环境或作者加回该类型，本项会自动静默让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【88】过滤已移除 Ariandel 扩展节点时出错，本次跳过：" + ex.Message);
            }
        }

        /// <summary>先收集再删除父节点为 modExtensions 且 Class 精确匹配的 li 节点。</summary>
        private static int StripRemovedExtensionNodes(XmlDocument doc)
        {
            XmlNodeList nodes = doc.GetElementsByTagName("li");
            if (nodes == null || nodes.Count == 0)
            {
                return 0;
            }

            List<XmlNode> doomed = null;
            for (int i = 0; i < nodes.Count; i++)
            {
                XmlNode node = nodes[i];
                if (node == null || node.Attributes == null || node.ParentNode == null)
                {
                    continue;
                }
                if (!string.Equals(node.ParentNode.Name, "modExtensions", StringComparison.Ordinal))
                {
                    continue;
                }
                XmlAttribute cls = node.Attributes["Class"];
                if (cls != null && string.Equals(cls.Value == null ? null : cls.Value.Trim(), RemovedExtTypeName, StringComparison.Ordinal))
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
                    XmlNode parent = node.ParentNode;
                    parent.RemoveChild(node);
                    // 若整组 <modExtensions> 仅剩这一个失效节点且再无其它子扩展，顺带移除空容器保持结构整洁。
                    if (string.Equals(parent.Name, "modExtensions", StringComparison.Ordinal)
                        && !parent.HasChildNodes
                        && parent.ParentNode != null)
                    {
                        parent.ParentNode.RemoveChild(parent);
                    }
                }
            }
            return doomed.Count;
        }

        /// <summary>供 LoadModXML 与 ApplyPatches 后置调用的统一摘除入口，通过前置与类型存在性检查后执行清理。</summary>
        internal static int StripFromMergedDocument(XmlDocument xmlDoc)
        {
            if (xmlDoc == null)
            {
                return 0;
            }
            if (!LocalFixesMod.IsFixEnabled("filterRemovedAriandelExt"))
            {
                return 0;
            }
            if (!IsModActive(AriandelPackageId))
            {
                return 0;
            }
            if (TypeExistsUncached(RemovedExtTypeName))
            {
                return 0;
            }
            return StripRemovedExtensionNodes(xmlDoc);
        }

        /// <summary>绕开 GenTypes.typeCache 直接枚举当前运行模组程序集；查询异常时保守返回 true（不摘除）。</summary>
        private static bool TypeExistsUncached(string typeName)
        {
            try
            {
                bool sawAriandelAsm = false;
                foreach (ModContentPack pack in LoadedModManager.RunningMods)
                {
                    if (pack == null || pack.assemblies == null || pack.assemblies.loadedAssemblies == null)
                    {
                        continue;
                    }
                    bool isAriandelPack = MatchesPackageId(pack, AriandelPackageId);
                    List<Assembly> asms = pack.assemblies.loadedAssemblies;
                    for (int i = 0; i < asms.Count; i++)
                    {
                        Assembly asm = asms[i];
                        if (asm == null)
                        {
                            continue;
                        }
                        if (isAriandelPack)
                        {
                            sawAriandelAsm = true;
                        }
                        try
                        {
                            Type t = asm.GetType(typeName, throwOnError: false, ignoreCase: true);
                            if (t != null)
                            {
                                return true;
                            }
                        }
                        catch (Exception)
                        {
                            // 跳过单个不可反射的第三方程序集，不中断后续 Ariandel 程序集探测。
                        }
                    }
                }
                // AriandelLibrary 在场却连一份程序集都没挂上时，保守当作未知不删除。
                return !sawAriandelAsm;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>判断指定 packageId 是否在当前运行模组列表中（兼容 _steam 后缀）。</summary>
        private static bool IsModActive(string packageId)
        {
            foreach (ModContentPack pack in LoadedModManager.RunningMods)
            {
                if (MatchesPackageId(pack, packageId))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>比较 ModContentPack 与目标 packageId（优先 playerFacing 并剥离 _steam 后缀）。</summary>
        private static bool MatchesPackageId(ModContentPack pack, string packageId)
        {
            if (pack == null)
            {
                return false;
            }
            string pf = pack.PackageIdPlayerFacing;
            if (!string.IsNullOrEmpty(pf) && string.Equals(pf, packageId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string id = StripSteamSuffix(pack.PackageId);
            return !string.IsNullOrEmpty(id) && string.Equals(id, packageId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>剥离 RimWorld 为重复工坊副本追加的 _steam 后缀。</summary>
        private static string StripSteamSuffix(string packageId)
        {
            if (!string.IsNullOrEmpty(packageId) && packageId.EndsWith("_steam", StringComparison.OrdinalIgnoreCase))
            {
                return packageId.Substring(0, packageId.Length - 6);
            }
            return packageId;
        }
    }

    /// <summary>
    /// 【88 升级】在 LoadedModManager.ApplyPatches 合并补丁后二次清扫残留的
    /// AriandelLibrary.AL_PsychicShockReflect_Extension 节点（覆盖 PatchOperationAdd 等跨模组注入路径）。
    /// </summary>
    [HarmonyPatch(typeof(LoadedModManager), "ApplyPatches")]
    public static class Patch_ApplyPatches_FilterRemovedAriandelExt
    {
        /// <summary>在 ApplyPatches 合并补丁后二次清扫第三方注入的失效 Ariandel 扩展节点。</summary>
        [HarmonyPostfix]
        public static void Postfix(XmlDocument xmlDoc)
        {
            try
            {
                int removed = Patch_LoadModXML_FilterRemovedAriandelExt.StripFromMergedDocument(xmlDoc);
                if (removed > 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【88】已在 ApplyPatches 合并后额外摘除 "
                        + removed + " 个由第三方 Patch 注入的已移除 Ariandel 扩展节点，保住全部相关 TraitDef 与 DefOf 绑定。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【88】ApplyPatches 二次清扫 Ariandel 扩展节点时出错，本次跳过：" + ex.Message);
            }
        }
    }
}
