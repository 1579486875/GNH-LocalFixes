// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【114】触手之爱遗留残桩基因 TStrip 缺图标与污染异种人外观栏
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机「创建异种人」界面实测）
    //   在「创建异种人」界面外观（Cosmetic）分类中出现一个顶着洋红缺图 X 方块、
    //   名称显示为「面对爱欲打击者」、复杂度为 1 的无效果基因。
    //
    // 【根因（触手之爱 XML + EBSGFramework + AutoTranslationCore 反编译实证）】
    //   1) pahandabear.retentacled（Amor Tentaculum - Re-Tentacled）在
    //      1.7\Defs\Hediffs\HediffsGrabStriker.xml 中遗留了一个未实装任何
    //      EBSGExtension/能力/渲染节点的空壳废案 GeneDef「TStrip」；
    //   2) 其 <iconPath>Genes/Tentacle_Body</iconPath> 已断链（原图被原作者移入
    //      Textures\TexturesOld\Tentacle_Body.png），且 <displayCategory> 误设为
    //      Cosmetic、未设 canGenerateInGeneSet=false，导致在编辑器与随机基因包中暴露；
    //   3) 虽然原作及补译包已提供标准简中译名「面部附着爱神突击者」，但
    //      AutoTranslationCore 启动末尾异步执行 MemoryDrop（ApplyDefBatch ->
    //      ApplyChangedDefBatch）时仅比对自身运行时包，仍会用 !Translation_AI_Pack
    //      历史缓存中的旧机翻「面对爱欲打击者」再次覆写内存中的 GeneDef.label。
    //
    // 【修法（保意图、最小侵入、不改第三方文件）】
    //   · 不修改任何第三方模组磁盘文件；
    //   · 待 Defs 与资源就绪后（ExecuteWhenFinished 主线程），先严格验证 TStrip 仍为
    //     没有任何扩展、能力、特质或属性加成的空壳残桩，且属于 pahandabear.retentacled：
    //     1) 将断链的 iconPath 由 Genes/Tentacle_Body 指向同模组实际存在的
    //        TexturesOld/Tentacle_Body 并清 cachedIcon，消除洋红缺图；
    //     2) 将 displayCategory 从 Cosmetic 归入该模组自身的隐藏分类 HiddenTentacleGenes
    //        并清空 GeneUtility.cachedGeneDefsInOrder 缓存，同时设 canGenerateInGeneSet=false
    //        与 selectionWeight=0f（保留 defName 与 biostatCpx，确保旧存档完全兼容）；
    //     3) 对 TStrip 做启动收尾与 AutoTranslatorScanner.ApplyChangedDefBatch 后置校验
    //        （仅在 batch.defType == typeof(GeneDef) 且 label 被覆写为旧机翻时 O(1) 还原），
    //        确保显示为标准简中译名。
    //
    // 【自动让路】
    //   · 独立开关 retentacledTStripStubGeneFix 关闭 → 不安装、不修改；
    //   · pahandabear.retentacled 未启用，或 TStrip 被上游清除/归属变化 → 安静让路；
    //   · 若上游未来给 TStrip 实装了任何扩展/能力/特质/加成等效果，立刻判定为非残桩
    //     并完整让路，绝不私自隐藏或禁用作者的新功能；
    //   · 若上游自己修复了图标路径或分类 → 对应字段幂等检测跳过；AutoTranslator 不在场
    //     或签名改变时跳过 Postfix 挂接，不影响静态修复流程。
    // ==========================================================================
    internal static class RetentacledTStripStubGeneFix
    {
        private const string TargetPackageId = "pahandabear.retentacled";
        private const string AutoTranslatorPackageId = "auto.aitranslation.core";
        private const string TargetGeneDefName = "TStrip";
        private const string BrokenIconPath = "Genes/Tentacle_Body";
        private const string FallbackIconPath = "TexturesOld/Tentacle_Body";
        private const string CosmeticCategoryDefName = "Cosmetic";
        private const string HiddenCategoryDefName = "HiddenTentacleGenes";
        private const string StaleMachineLabel = "面对爱欲打击者";
        private const string CanonicalZhLabel = "面部附着爱神突击者";
        private const string CanonicalZhDescription = "一只爱神突击者缠在了受害者身上。抓附发生时衣物可能被撕扯掉。";

        private static bool installed;
        private static bool s_loggedLabelRestore;
        private static GeneDef s_targetGene;

        private static FieldInfo s_geneCachedIconField;
        private static FieldInfo s_geneCachedDescField;
        private static FieldInfo s_genesInOrderCacheField;
        private static bool s_fieldsResolved;

        /// <summary>由开关 retentacledTStripStubGeneFix 控制：排队启动收尾修正并可选挂接 AutoTranslator 基因批次防覆写后置补丁。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            if (!IsPackageActive(TargetPackageId))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】Amor Tentaculum - Re-Tentacled 未启用，跳过 TStrip 残桩基因修复。");
                return;
            }

            ResolveReflectionFields();
            LongEventHandler.ExecuteWhenFinished(ApplyOnStartupFinished);

            if (IsPackageActive(AutoTranslatorPackageId))
            {
                TryHookAutoTranslatorBatch();
            }
        }

        /// <summary>惰性缓存 GeneDef 与 GeneUtility 私有缓存字段的反射句柄。</summary>
        private static void ResolveReflectionFields()
        {
            if (s_fieldsResolved)
            {
                return;
            }
            s_fieldsResolved = true;
            s_geneCachedIconField = AccessTools.Field(typeof(GeneDef), "cachedIcon");
            s_geneCachedDescField = AccessTools.Field(typeof(GeneDef), "cachedDescription");
            s_genesInOrderCacheField = AccessTools.Field(typeof(GeneUtility), "cachedGeneDefsInOrder");
        }

        /// <summary>探测并挂接 AutoTranslatorScanner.ApplyChangedDefBatch 后置防覆写守卫；签名变化时静默让路。</summary>
        private static void TryHookAutoTranslatorBatch()
        {
            try
            {
                Type scannerType = StartupTypeCache.FindType("AutoTranslator_Core.AutoTranslatorScanner");
                if (scannerType == null)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】未找到 AutoTranslatorScanner 类型，仅执行启动收尾静态修复。");
                    return;
                }

                MethodInfo target = FindApplyChangedDefBatch(scannerType);
                if (target == null)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】AutoTranslatorScanner.ApplyChangedDefBatch 签名已变更，跳过机翻覆写挂接并自动让路。");
                    return;
                }

                MethodInfo postfix = typeof(RetentacledTStripStubGeneFix).GetMethod(
                    nameof(OnAutoTranslatorBatchApplied), BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null)
                {
                    return;
                }

                LocalFixesMod.HarmonyInstance.Patch(target, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【114】挂接 AutoTranslator 基因词条防覆写守卫时跳过（不影响核心修复）：" + ex.Message);
            }
        }

        /// <summary>按方法名与第 3 形参类型 DefInjectionPackage 查找 ApplyChangedDefBatch，避免硬编码易变参数名。</summary>
        private static MethodInfo FindApplyChangedDefBatch(Type scannerType)
        {
            MethodInfo[] methods = scannerType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (!string.Equals(m.Name, "ApplyChangedDefBatch", StringComparison.Ordinal))
                {
                    continue;
                }
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 4 && ps[2].ParameterType == typeof(DefInjectionPackage))
                {
                    return m;
                }
            }
            return null;
        }

        /// <summary>启动资源就绪后在主线程修复空壳残桩 TStrip 的图标路径、隐藏分类归位与随机包池状态。</summary>
        private static void ApplyOnStartupFinished()
        {
            try
            {
                ResolveReflectionFields();

                GeneDef gene = DefDatabase<GeneDef>.GetNamedSilentFail(TargetGeneDefName);
                if (gene == null || !BelongsToTargetMod(gene))
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】未发现属于 pahandabear.retentacled 的 GeneDef TStrip，自动让路。");
                    return;
                }

                s_targetGene = gene;

                if (!IsStillEmptyStub(gene))
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】检测到上游已为 TStrip 实装实际基因效果，保留作者功能并自动让路。");
                    return;
                }

                bool modifiedAny = false;

                // 1) 修复断链图标路径（仅当旧路径确无纹理且归档路径真实存在纹理时替换）
                if (string.Equals(gene.iconPath, BrokenIconPath, StringComparison.Ordinal)
                    && ContentFinder<Texture2D>.Get(BrokenIconPath, reportFailure: false) == null
                    && ContentFinder<Texture2D>.Get(FallbackIconPath, reportFailure: false) != null)
                {
                    gene.iconPath = FallbackIconPath;
                    if (s_geneCachedIconField != null)
                    {
                        s_geneCachedIconField.SetValue(gene, null);
                    }
                    modifiedAny = true;
                }

                // 2) 从 Cosmetic 移入模组自身的隐藏分类 HiddenTentacleGenes
                if (gene.displayCategory != null
                    && string.Equals(gene.displayCategory.defName, CosmeticCategoryDefName, StringComparison.Ordinal))
                {
                    GeneCategoryDef hiddenCat = DefDatabase<GeneCategoryDef>.GetNamedSilentFail(HiddenCategoryDefName);
                    if (hiddenCat != null)
                    {
                        gene.displayCategory = hiddenCat;
                        if (s_genesInOrderCacheField != null)
                        {
                            s_genesInOrderCacheField.SetValue(null, null);
                        }
                        modifiedAny = true;
                    }
                }

                // 3) 退出随机基因包抽取池，保留复杂度与 defName 不破坏旧存档
                if (gene.canGenerateInGeneSet || gene.selectionWeight > 0f)
                {
                    gene.canGenerateInGeneSet = false;
                    gene.selectionWeight = 0f;
                    modifiedAny = true;
                }

                // 4) 若此刻已被旧机翻覆写，立即还原标准简中译名
                TryRestoreMistranslatedChinese(gene);

                if (modifiedAny)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】已修正 pahandabear.retentacled 遗留空壳基因 TStrip（图标指向 TexturesOld/Tentacle_Body、移入 HiddenTentacleGenes 并退出随机基因包池）；上游实装或清理后自动让路。");
                }
                else
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】上游已修复 TStrip 图标与分类或已在目标状态，无需介入并自动让路。");
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【114】执行 TStrip 残桩基因启动修复时发生异常（已跳过）：" + ex.Message);
            }
        }

        /// <summary>AutoTranslator 批量应用运行时 Def 译文后的 Postfix：非 GeneDef 批次 O(1) 返回；发现 TStrip 被旧机翻覆写时立即还原，不拦截原方法。</summary>
        private static void OnAutoTranslatorBatchApplied(DefInjectionPackage __2)
        {
            if (__2 == null || __2.defType != typeof(GeneDef))
            {
                return;
            }
            try
            {
                GeneDef gene = s_targetGene ?? DefDatabase<GeneDef>.GetNamedSilentFail(TargetGeneDefName);
                if (gene != null && BelongsToTargetMod(gene))
                {
                    TryRestoreMistranslatedChinese(gene);
                }
            }
            catch (Exception)
            {
                // 后置译名校验失败时安静忽略，避免干扰 AutoTranslator 正常协程加载。
            }
        }

        /// <summary>仅当当前为简体中文环境且 TStrip.label 被旧机翻覆写为「面对爱欲打击者」时，还原标准简中译名与描述并刷新缓存。</summary>
        private static bool TryRestoreMistranslatedChinese(GeneDef gene)
        {
            LoadedLanguage lang = LanguageDatabase.activeLanguage;
            if (lang == null || lang.folderName == null
                || !lang.folderName.StartsWith("ChineseSimplified", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.Equals(gene.label, StaleMachineLabel, StringComparison.Ordinal))
            {
                return false;
            }

            gene.label = CanonicalZhLabel;
            if (!string.Equals(gene.description, CanonicalZhDescription, StringComparison.Ordinal))
            {
                gene.description = CanonicalZhDescription;
            }
            gene.ClearCachedData();
            if (s_geneCachedDescField != null)
            {
                s_geneCachedDescField.SetValue(gene, null);
            }

            if (!s_loggedLabelRestore)
            {
                s_loggedLabelRestore = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【114】已将 TStrip 被旧机翻包覆写的标签「面对爱欲打击者」还原为标准译名「面部附着爱神突击者」。");
            }
            return true;
        }

        /// <summary>严格校验 TStrip 是否仍为未实装任何效果与视觉节点的空壳残桩。</summary>
        private static bool IsStillEmptyStub(GeneDef gene)
        {
            return gene.modExtensions.NullOrEmpty()
                && gene.abilities.NullOrEmpty()
                && gene.renderNodeProperties.NullOrEmpty()
                && gene.forcedTraits.NullOrEmpty()
                && gene.suppressedTraits.NullOrEmpty()
                && gene.statOffsets.NullOrEmpty()
                && gene.statFactors.NullOrEmpty()
                && gene.conditionalStatAffecters.NullOrEmpty()
                && gene.capMods.NullOrEmpty()
                && gene.enablesNeeds.NullOrEmpty()
                && gene.disablesNeeds.NullOrEmpty()
                && gene.damageFactors.NullOrEmpty()
                && gene.aptitudes.NullOrEmpty()
                && gene.passionMod == null
                && gene.chemical == null
                && gene.fur == null
                && gene.forcedHair == null
                && gene.forcedHeadTypes.NullOrEmpty()
                && !gene.bodyType.HasValue;
        }

        /// <summary>核对 GeneDef 确切归属于 pahandabear.retentacled（兼容 _steam 后缀）。</summary>
        private static bool BelongsToTargetMod(GeneDef gene)
        {
            ModContentPack pack = gene.modContentPack;
            if (pack == null)
            {
                return false;
            }
            return MatchesPackageId(pack.PackageId) || MatchesPackageId(pack.PackageIdPlayerFacing);
        }

        /// <summary>去除可选 _steam 后缀后忽略大小写比对目标 packageId。</summary>
        private static bool MatchesPackageId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }
            if (id.EndsWith("_steam", StringComparison.OrdinalIgnoreCase))
            {
                id = id.Substring(0, id.Length - 6);
            }
            return string.Equals(id, TargetPackageId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>判断目标模组当前是否已启用（兼容 Steam 后缀）。</summary>
        private static bool IsPackageActive(string packageId)
        {
            return ModsConfig.IsActive(packageId) || ModsConfig.IsActive(packageId + "_steam");
        }
    }
}
