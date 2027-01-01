// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Grammar;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【113】原版基督教神明语法小写 [color] 失效与单神名池耗尽报错
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机调试日志 18:15:04）
    //   世界生成阶段创建多个基督教结构文化（Structure_OriginChristian）或单一神名规则包
    //   文化时报错：
    //     Could not get new name (first rule pack: NamerDeityChristian)
    //     at RimWorld.NameGenerator.GenerateName(...)
    //     at RimWorld.IdeoFoundation_Deity.FillDeity(...)
    //
    // 【根因（Assembly-CSharp.dll + Ideology XML + 语言包逐行实证）】
    //   1) 语法关键字大小写错配（Ludeon 原版缺陷）：
    //      原版 Core/RulePacks_Global.xml 的 GlobalUtility 定义的颜色规则名是首字母大写的
    //      Color->Words/Nouns/Colors（20 种颜色），而 Ideology 的 NamerDeityChristian
    //      （及简中/繁中官翻与机翻）在最后两条规则误写成了小写 [color] Jesus / [color] Christ
    //      （[color]耶稣 / [color]基督）。Verse.Grammar.GrammarResolver 的 rules 字典区分大小写，
    //      查找小写 "color" 返回 null 并标为 knownUnresolvable 作废，导致 40 个着色组合全数失效，
    //      简中仅剩「上帝」「基督」2 个名称；一旦本地 .rid 或他派占满这 2 个词便必炸报错。
    //   2) 全局唯一名校验无后缀容错（引擎逻辑限制）：
    //      IdeoFoundation_Deity.FillDeity 调用 NameGenerator.GenerateName 时硬编码传入
    //      appendNumberIfNameUsed: false，并以 !AllExistingDeities().Contains(x) 校验全世界跨文化
    //      神明不重名。不仅退化后的 NamerDeityChristian 第 3 次抽样必耗尽，所有仅有 1 个固定词条的
    //      模组规则包（如 NamerDeityMiliraImperium / NamerDeity_PnLindistry）也会在 150 次重试后
    //      报 Could not get new name 并返回重复神名。
    //
    // 【修法（根源修复 [Color] + 仅限神名池耗尽后的温和后缀容错）】
    //   1) 当 GlobalUtility 确实提供大写 "Color" 而无小写 "color"、且 NamerDeityChristian 未自行定义
    //      "color" 规则时，在内存中把 NamerDeityChristian 规则字符串里的 [color] 规范为 [Color]
    //      并清空 RulePackDef/RulePack 解析缓存，立刻恢复全部 40 个彩色组合。
    //   2) 在 NameGenerator.GenerateName 五参重载即将打印 "Could not get new name" 之前，通过精准 IL
    //      仅针对 rootKeyword == "r_deityName" 且携带 validator 的神明命名调用介入：
    //      先补试 10 次最新词表；若全池仍全部被既有文化占满，按原版 appendNumberIfNameUsed 规则
    //      依次生成「<基名> 2 / 3 ...」直到通过 validator，返回合法唯一神名并记日志代替报错。
    //      非神明命名或语法本身出错（ERR/ErrorName）绝不拦截，保留原版日志暴露真实故障。
    //
    // 【自动让路】
    //   · 独立开关 deityNameRuleCaseAndExhaustionFix 关闭 → 不安装；
    //   · 上游补齐小写 color 规则或把 NamerDeityChristian 改写为 [Color] → 零替换静默让路；
    //   · 若 NameGenerator.GenerateName 未来变更耗尽错误文本或尾支结构 → Transpiler 原样返回并自动让路。
    // ==========================================================================
    public static class DeityNameRuleCaseAndExhaustionFix
    {
        private static bool installed;
        private static bool s_christianChecked;
        private static bool s_caseYieldLogged;
        private static bool s_transpilerYielded;
        private static readonly object s_sync = new object();

        private static readonly FieldInfo fi_RulePackDef_rulePack = AccessTools.Field(typeof(RulePackDef), "rulePack");
        private static readonly FieldInfo fi_RulePackDef_cachedRules = AccessTools.Field(typeof(RulePackDef), "cachedRules");
        private static readonly FieldInfo fi_RulePackDef_cachedUntranslated = AccessTools.Field(typeof(RulePackDef), "cachedUntranslatedRules");

        private static readonly FieldInfo fi_RulePack_rulesStrings = AccessTools.Field(typeof(RulePack), "rulesStrings");
        private static readonly FieldInfo fi_RulePack_rulesFiles = AccessTools.Field(typeof(RulePack), "rulesFiles");
        private static readonly FieldInfo fi_RulePack_untranslatedStrings = AccessTools.Field(typeof(RulePack), "untranslatedRulesStrings");
        private static readonly FieldInfo fi_RulePack_untranslatedFiles = AccessTools.Field(typeof(RulePack), "untranslatedRulesFiles");
        private static readonly FieldInfo fi_RulePack_rulesResolved = AccessTools.Field(typeof(RulePack), "rulesResolved");
        private static readonly FieldInfo fi_RulePack_untranslatedResolved = AccessTools.Field(typeof(RulePack), "untranslatedRulesResolved");

        private static readonly MethodInfo s_tryResolveExhaustedMethod = AccessTools.Method(
            typeof(DeityNameRuleCaseAndExhaustionFix),
            nameof(TryResolveExhaustedDeityName),
            new Type[]
            {
                typeof(GrammarRequest),
                typeof(Predicate<string>),
                typeof(string),
                typeof(string),
                typeof(string).MakeByRefType()
            });

        /// <summary>由开关 deityNameRuleCaseAndExhaustionFix 控制，安装神明语法修复与池耗尽容错守卫。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;
            s_christianChecked = false;
            s_caseYieldLogged = false;
            s_transpilerYielded = false;

            if (fi_RulePackDef_rulePack == null || fi_RulePack_rulesStrings == null || fi_RulePack_untranslatedStrings == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】RulePackDef/RulePack 内部字段签名与预期不符，保守自动让路。");
                return;
            }

            MethodInfo generateNameMethod = AccessTools.Method(
                typeof(NameGenerator),
                "GenerateName",
                new Type[]
                {
                    typeof(GrammarRequest),
                    typeof(Predicate<string>),
                    typeof(bool),
                    typeof(string),
                    typeof(string)
                });

            if (generateNameMethod == null || s_tryResolveExhaustedMethod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】未找到 NameGenerator.GenerateName 五参目标签名，保守自动让路。");
                return;
            }

            HarmonyMethod prefix = new HarmonyMethod(typeof(DeityNameRuleCaseAndExhaustionFix), nameof(GenerateNamePrefix));
            prefix.priority = Priority.Low;
            LocalFixesMod.HarmonyInstance.Patch(
                generateNameMethod,
                prefix: prefix,
                transpiler: new HarmonyMethod(typeof(DeityNameRuleCaseAndExhaustionFix), nameof(GenerateNameTranspiler)));

            MethodInfo selectLanguageMethod = AccessTools.Method(typeof(LanguageDatabase), "SelectLanguage", new Type[] { typeof(LoadedLanguage) });
            if (selectLanguageMethod != null)
            {
                LocalFixesMod.HarmonyInstance.Patch(
                    selectLanguageMethod,
                    postfix: new HarmonyMethod(typeof(DeityNameRuleCaseAndExhaustionFix), nameof(SelectLanguagePostfix)));
            }

            // 若当前已加载完毕可直接执行首轮修补，否则待 SelectLanguagePostfix 或首次 r_deityName 生成时触发
            EnsureChristianColorSymbolFixed();

            if (!s_transpilerYielded)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】DeityNameRuleCaseAndExhaustionFix 已启用：自动修正 NamerDeityChristian 小写 [color] 并为耗尽神名池提供编号回退。");
            }
        }

        /// <summary>语言加载或切换完成后重置检查标记并立即核验一次 NamerDeityChristian 规则。</summary>
        public static void SelectLanguagePostfix()
        {
            lock (s_sync)
            {
                s_christianChecked = false;
            }
            EnsureChristianColorSymbolFixed();
        }

        /// <summary>在首次解析 r_deityName 神明命名之前确保已检查并修正 [color] 大小写缺陷。</summary>
        public static void GenerateNamePrefix(string rootKeyword)
        {
            if (!s_christianChecked && string.Equals(rootKeyword, "r_deityName", StringComparison.Ordinal))
            {
                EnsureChristianColorSymbolFixed();
            }
        }

        /// <summary>定位 NameGenerator.GenerateName 末尾 "Could not get new name" 报错分支并挂载神明词池耗尽后备回退。</summary>
        public static IEnumerable<CodeInstruction> GenerateNameTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original, ILGenerator il)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            MethodBody body = original != null ? original.GetMethodBody() : null;
            if (body == null || body.LocalVariables == null || body.LocalVariables.Count == 0 || body.LocalVariables[0].LocalType != typeof(string))
            {
                s_transpilerYielded = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】NameGenerator.GenerateName 局部变量 V_0 类型不再为 string，自动让路。");
                return list;
            }

            int errIdx = -1;
            int errCount = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ci = list[i];
                if (ci.opcode == OpCodes.Ldstr && string.Equals(ci.operand as string, "Could not get new name (first rule pack: ", StringComparison.Ordinal))
                {
                    errIdx = i;
                    errCount++;
                }
            }

            if (errCount != 1 || errIdx < 0)
            {
                s_transpilerYielded = true;
                LocalFixesMod.SafeLogMessage(string.Format("[GNH LocalFixes] 【113】未唯一命中 \"Could not get new name\" 错误路径（命中={0}），自动让路。", errCount));
                return list;
            }

            int retLoadIdx = -1;
            for (int r = errIdx + 1; r < list.Count - 1; r++)
            {
                if (IsLdloc0(list[r]) && list[r + 1].opcode == OpCodes.Ret)
                {
                    retLoadIdx = r;
                    break;
                }
            }

            if (retLoadIdx < 0)
            {
                s_transpilerYielded = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】未匹配到 GenerateName 错误路径后的返回指令 ldloc.0; ret，自动让路。");
                return list;
            }

            Label returnLabel = il.DefineLabel();
            list[retLoadIdx].labels.Add(returnLabel);

            CodeInstruction first = new CodeInstruction(OpCodes.Ldarg_0);
            if (list[errIdx].labels.Count > 0)
            {
                first.labels.AddRange(list[errIdx].labels);
                list[errIdx].labels.Clear();
            }
            if (list[errIdx].blocks.Count > 0)
            {
                first.blocks.AddRange(list[errIdx].blocks);
                list[errIdx].blocks.Clear();
            }

            List<CodeInstruction> injected = new List<CodeInstruction>(7)
            {
                first,
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_3),
                new CodeInstruction(OpCodes.Ldarg_S, (byte)4),
                new CodeInstruction(OpCodes.Ldloca_S, (byte)0),
                new CodeInstruction(OpCodes.Call, s_tryResolveExhaustedMethod),
                new CodeInstruction(OpCodes.Brtrue, returnLabel)
            };

            list.InsertRange(errIdx, injected);
            return list;
        }

        /// <summary>在仅限 r_deityName 且带去重校验器的神明命名耗尽时，复抽或按原版规则追加序号生成唯一神名。</summary>
        public static bool TryResolveExhaustedDeityName(
            GrammarRequest request,
            Predicate<string> validator,
            string rootKeyword,
            string untranslatedRootKeyword,
            ref string text)
        {
            if (!string.Equals(rootKeyword, "r_deityName", StringComparison.Ordinal) || validator == null)
            {
                return false;
            }

            try
            {
                if (!s_christianChecked)
                {
                    EnsureChristianColorSymbolFixed();
                }

                string effectiveUntranslated = untranslatedRootKeyword ?? rootKeyword;

                for (int r = 0; r < 10; r++)
                {
                    string fresh = GenText.CapitalizeAsTitle(
                        GrammarResolver.Resolve(rootKeyword, request, null, forceLog: false, effectiveUntranslated));
                    if (IsValidGeneratedName(fresh) && validator(fresh))
                    {
                        text = fresh;
                        return true;
                    }
                }

                for (int i = 1; i < 100; i++)
                {
                    for (int j = 0; j < 5; j++)
                    {
                        string baseName = GenText.CapitalizeAsTitle(
                            GrammarResolver.Resolve(rootKeyword, request, null, forceLog: false, effectiveUntranslated));
                        if (!IsValidGeneratedName(baseName))
                        {
                            continue;
                        }

                        string candidate = baseName + " " + (i + 1);
                        if (validator(candidate))
                        {
                            text = candidate;
                            string firstPack = (request.IncludesAllowNull != null && request.IncludesAllowNull.Count > 0 && request.IncludesAllowNull[0] != null)
                                ? request.IncludesAllowNull[0].ToStringSafe()
                                : "unknown";
                            LocalFixesMod.SafeLogMessage(string.Format(
                                "[GNH LocalFixes] 【113】规则包 {0} 的全部神明基础词条已被现有文化占用（真实耗尽），已平滑追加序号分配唯一神名：{1}",
                                firstPack, candidate));
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【113】神明重名回退解析发生异常，交回原版路径：" + ex.Message);
            }

            return false;
        }

        /// <summary>检查并在内存中将 NamerDeityChristian 规则中的小写 [color] 规范为 [Color] 后清理对应解析缓存。</summary>
        public static void EnsureChristianColorSymbolFixed()
        {
            lock (s_sync)
            {
                if (s_christianChecked)
                {
                    return;
                }

                // 启动极早期 DefDatabase 尚未填充，暂不锁定标记，待语言就绪或首次神明命名时再检
                if (DefDatabase<RulePackDef>.DefCount == 0)
                {
                    return;
                }

                s_christianChecked = true;

                if (!ModsConfig.IdeologyActive)
                {
                    return;
                }

                RulePackDef christian = DefDatabase<RulePackDef>.GetNamedSilentFail("NamerDeityChristian");
                RulePackDef globalUtil = DefDatabase<RulePackDef>.GetNamedSilentFail("GlobalUtility");
                if (christian == null || globalUtil == null)
                {
                    return;
                }

                // 自动让路边界：若 GlobalUtility 已没有大写 "Color"、或本身已支持小写 "color"、
                // 或 NamerDeityChristian 自身已声明 "color" 规则，则绝不篡改。
                if (!HasRawKeyword(globalUtil, "Color")
                    || HasRawKeyword(globalUtil, "color")
                    || HasRawKeyword(christian, "color"))
                {
                    if (!s_caseYieldLogged)
                    {
                        s_caseYieldLogged = true;
                        LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【113】检测到 GlobalUtility/NamerDeityChristian 已具备对应颜色规则结构，[color] 替换逻辑自动让路。");
                    }
                    return;
                }

                RulePack rp = fi_RulePackDef_rulePack.GetValue(christian) as RulePack;
                if (rp == null)
                {
                    return;
                }

                int replaced = 0;
                replaced += ReplaceLowerColorToken(fi_RulePack_rulesStrings.GetValue(rp) as List<string>);
                replaced += ReplaceLowerColorToken(fi_RulePack_untranslatedStrings.GetValue(rp) as List<string>);

                if (replaced <= 0)
                {
                    // 原生/语言包自身已修复为 [Color]，静默让路
                    return;
                }

                fi_RulePack_rulesResolved?.SetValue(rp, null);
                fi_RulePack_untranslatedResolved?.SetValue(rp, null);
                fi_RulePackDef_cachedRules?.SetValue(christian, null);
                fi_RulePackDef_cachedUntranslated?.SetValue(christian, null);

                // 若存在其他 RulePackDef 将 NamerDeityChristian 列入 include，一并清空其组合缓存
                List<RulePackDef> allRulePacks = DefDatabase<RulePackDef>.AllDefsListForReading;
                if (allRulePacks != null)
                {
                    int rpCount = allRulePacks.Count;
                    for (int i = 0; i < rpCount; i++)
                    {
                        RulePackDef other = allRulePacks[i];
                        if (other != null && other != christian && other.include != null && other.include.Contains(christian))
                        {
                            fi_RulePackDef_cachedRules?.SetValue(other, null);
                            fi_RulePackDef_cachedUntranslated?.SetValue(other, null);
                        }
                    }
                }

                LocalFixesMod.SafeLogMessage(string.Format(
                    "[GNH LocalFixes] 【113】已在内存中将 NamerDeityChristian 中的 {0} 处小写 [color] 引用规范为 [Color] 并重置规则缓存，恢复着色神名池。",
                    replaced));
            }
        }

        /// <summary>在不触发 RulePack.Rules 缓存解析的前提下检查 RulePackDef 原生或译文条目中是否定义了指定关键字。</summary>
        private static bool HasRawKeyword(RulePackDef def, string exactKeyword)
        {
            if (def == null || string.IsNullOrEmpty(exactKeyword))
            {
                return false;
            }

            RulePack rp = fi_RulePackDef_rulePack != null ? fi_RulePackDef_rulePack.GetValue(def) as RulePack : null;
            if (rp == null)
            {
                return false;
            }

            return ListContainsKeyword(fi_RulePack_rulesStrings?.GetValue(rp) as List<string>, exactKeyword)
                || ListContainsKeyword(fi_RulePack_rulesFiles?.GetValue(rp) as List<string>, exactKeyword)
                || ListContainsKeyword(fi_RulePack_untranslatedStrings?.GetValue(rp) as List<string>, exactKeyword)
                || ListContainsKeyword(fi_RulePack_untranslatedFiles?.GetValue(rp) as List<string>, exactKeyword);
        }

        /// <summary>检查规则文本列表每行箭头左侧去掉权重参数后的关键字是否精确匹配指定名称。</summary>
        private static bool ListContainsKeyword(List<string> lines, string exactKeyword)
        {
            if (lines == null)
            {
                return false;
            }

            int count = lines.Count;
            for (int i = 0; i < count; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                int arrow = line.IndexOf("->", StringComparison.Ordinal);
                if (arrow <= 0)
                {
                    continue;
                }

                string lhs = line.Substring(0, arrow).Trim();
                int paren = lhs.IndexOf('(');
                if (paren >= 0)
                {
                    lhs = lhs.Substring(0, paren).Trim();
                }

                if (string.Equals(lhs, exactKeyword, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>将列表条目中确切的小写 [color] 标记替换为 [Color]，并返回发生替换的条目数。</summary>
        private static int ReplaceLowerColorToken(List<string> lines)
        {
            if (lines == null)
            {
                return 0;
            }

            int count = 0;
            int total = lines.Count;
            for (int i = 0; i < total; i++)
            {
                string s = lines[i];
                if (!string.IsNullOrEmpty(s) && s.IndexOf("[color]", StringComparison.Ordinal) >= 0)
                {
                    lines[i] = s.Replace("[color]", "[Color]");
                    count++;
                }
            }

            return count;
        }

        /// <summary>过滤语法解算失败占位串（ERR / ErrorName），确保真正的语法坏规则依然交由原版报错。</summary>
        private static bool IsValidGeneratedName(string value)
        {
            return !string.IsNullOrEmpty(value)
                && !string.Equals(value, "ErrorName", StringComparison.Ordinal)
                && !string.Equals(value, "ERR", StringComparison.Ordinal)
                && !value.StartsWith("ERR:", StringComparison.Ordinal);
        }

        /// <summary>判定 IL 指令是否为读取 0 号局部变量（text）。</summary>
        private static bool IsLdloc0(CodeInstruction ci)
        {
            if (ci.opcode == OpCodes.Ldloc_0)
            {
                return true;
            }

            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
            {
                if (ci.operand is LocalBuilder lb)
                {
                    return lb.LocalIndex == 0;
                }
                if (ci.operand is byte b)
                {
                    return b == 0;
                }
                if (ci.operand is int n)
                {
                    return n == 0;
                }
            }

            return false;
        }
    }
}
