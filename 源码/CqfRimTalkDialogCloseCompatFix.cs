// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【95】兼容 CQF_RT 任务对话树关闭联动 RimTalk 补丁的写法差异（1.6/1.7 均无 Close 重写）
    // ==========================================================================
    //
    // 【症状】（基线 【44】隔离日志 L20834）
    //   CQF_RT.Patch_Dialog 被 【44】隔离：
    //   ArgumentException: Undefined target method for patch method
    //     static System.Void CQF_RT.Patch_Dialog::postfix(QuestEditor_Library.CQFDialogTreeWindow __instance)
    //   导致玩家完成或关闭 Custom Quest Framework 任务对话树窗口后，无法把对话内容摘要推送给 RimTalk。
    //
    // 【根因（反编译 1.6 与 1.7 双版本实证）】
    //   CQF_RT.dll（3684497117）的 CQF_RT.Patch_Dialog 贴了
    //     [HarmonyPatch(typeof(CQFDialogTreeWindow), "Close")]
    //   而反编译 QuestEditor_Library.dll（1.6 与 1.7）证实：CQFDialogTreeWindow 从未声明或重写 Close()，
    //   仅声明了 override void PostClose() 与 bool IsClosed { get; } 属性与 Closed 事件，
    //   且在 PostClose() 内先调 base.PostClose() 后置 IsClosed = true 再触发 Closed。
    //   因 CQFDialogTreeWindow 未声明 Close，Harmony 3 解析目标方法失败，该联动自始未生效。
    //
    // 【修法（保意图）】
    //   不改动任何第三方模组源文件；挂 QuestEditor_Library.CQFDialogTreeWindow.PostClose() 的 Prefix + Postfix：
    //   在进入 PostClose 前用 Prefix 记录 !IsClosed 到 __state；仅当本次确实从开启状态关闭且无异常时，
    //   在 Postfix 中转发调用 CQF_RT.Patch_Dialog.postfix(__instance)，恢复任务对话总结推送给 RimTalk。
    //
    // 【自动让路】
    //   · 独立开关 cqfRimTalkDialogCloseCompat 关闭 → 不安装；
    //   · CQF / CQF_RT / RimTalk 任一未启用或相关类型/方法签名变化 → 安静跳过；
    //   · CQFDialogTreeWindow 日后自行声明了 Close 方法 → 自动让路；
    //   · CQF_RT.Patch_Dialog 的 [HarmonyPatch] 改挂非 "Close" 方法 → 自动让路不重复触发。
    // ==========================================================================
    internal static class CqfRimTalkDialogCloseCompatFix
    {
        private const string CqfRtPackageId = "hailuan.customquestframework.rimtalk";
        private const string CqfPackageId = "hailuan.customquestframework";
        private const string RimTalkPackageId = "cj.rimtalk";

        private static bool installed;
        private static Func<object, bool> getIsClosed;
        private static Action<object> callPatchPostfix;
        private static int loggedSuccess;
        private static int loggedError;

        /// <summary>在 CQF、CQF_RT 与 RimTalk 均启用且原挂钩仍卡在失效 Close 时挂载 PostClose 转发。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            if (!IsPackageActive(CqfRtPackageId) || !IsPackageActive(CqfPackageId) || !IsPackageActive(RimTalkPackageId))
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】CQF_RT / Custom Quest Framework / RimTalk 未同时启用，跳过对话树关闭联动兼容补丁。");
                return;
            }

            Type dialogType = StartupTypeCache.FindType("QuestEditor_Library.CQFDialogTreeWindow");
            Type patchType = StartupTypeCache.FindType("CQF_RT.Patch_Dialog");
            if (dialogType == null || patchType == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】未找到 CQFDialogTreeWindow 或 CQF_RT.Patch_Dialog 类型，跳过对话树关闭联动兼容补丁。");
                return;
            }

            // 自动让路 A：CQF 日后自行在 CQFDialogTreeWindow 声明了 Close 方法则让回原补丁。
            MethodInfo declaredClose = dialogType.GetMethod(
                "Close", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (declaredClose != null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】CQFDialogTreeWindow 已声明 Close 方法，本项自动让路。");
                return;
            }

            // 自动让路 B：CQF_RT 作者日后把 [HarmonyPatch] 改挂 PostClose 等有效方法则让路防重复触发。
            object[] attrs = patchType.GetCustomAttributes(typeof(HarmonyPatch), false);
            if (attrs != null)
            {
                for (int i = 0; i < attrs.Length; i++)
                {
                    HarmonyPatch hp = attrs[i] as HarmonyPatch;
                    if (hp != null && hp.info != null && !string.IsNullOrEmpty(hp.info.methodName)
                        && !string.Equals(hp.info.methodName, "Close", StringComparison.Ordinal))
                    {
                        installed = true;
                        LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】CQF_RT.Patch_Dialog 已改挂 " + hp.info.methodName + "，本项自动让路。");
                        return;
                    }
                }
            }

            MethodInfo postClose = dialogType.GetMethod(
                "PostClose", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            PropertyInfo isClosedProp = dialogType.GetProperty("IsClosed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo isClosedGetter = isClosedProp == null ? null : isClosedProp.GetGetMethod(true);
            MethodInfo patchPostfix = patchType.GetMethod(
                "postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, new Type[] { dialogType }, null);
            if (postClose == null || isClosedGetter == null || isClosedGetter.ReturnType != typeof(bool) || patchPostfix == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】CQFDialogTreeWindow.PostClose / IsClosed 或 CQF_RT.Patch_Dialog.postfix 签名变化，跳过兼容补丁。");
                return;
            }

            getIsClosed = BuildBoolGetter(dialogType, isClosedGetter);
            callPatchPostfix = BuildStaticVoidCall(dialogType, patchPostfix);
            if (getIsClosed == null || callPatchPostfix == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】构建强类型转发委托失败，跳过对话树关闭联动兼容补丁。");
                return;
            }

            MethodInfo prefix = typeof(CqfRimTalkDialogCloseCompatFix).GetMethod(
                nameof(PostClosePrefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(CqfRimTalkDialogCloseCompatFix).GetMethod(
                nameof(PostClosePostfix), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || postfix == null)
            {
                throw new MissingMethodException("【95】找不到 PostClosePrefix 或 PostClosePostfix");
            }

            bool patched = false;
            try
            {
                LocalFixesMod.HarmonyInstance.Patch(postClose, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                patched = true;
                Patches info = Harmony.GetPatchInfo(postClose);
                bool hasPre = ContainsPatchMethod(info == null ? null : info.Prefixes, prefix);
                bool hasPost = ContainsPatchMethod(info == null ? null : info.Postfixes, postfix);
                if (!hasPre || !hasPost)
                {
                    throw new InvalidOperationException("【95】PostClose 补丁安装后复核未在补丁表中找到自身");
                }
            }
            catch (Exception ex)
            {
                if (patched)
                {
                    try { LocalFixesMod.HarmonyInstance.Unpatch(postClose, HarmonyPatchType.Prefix, LocalFixesMod.HarmonyInstance.Id); } catch (Exception) { }
                    try { LocalFixesMod.HarmonyInstance.Unpatch(postClose, HarmonyPatchType.Postfix, LocalFixesMod.HarmonyInstance.Id); } catch (Exception) { }
                }
                throw new InvalidOperationException("【95】挂载 CQF_RT 对话树关闭联动兼容补丁失败，已回滚", ex);
            }

            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】已安装 CQF_RT 对话树关闭联动兼容补丁：在 CQFDialogTreeWindow.PostClose 首次关闭后转发至 CQF_RT.Patch_Dialog.postfix（RimTalk 对话总结联动已恢复）。");
        }

        /// <summary>进入 PostClose 前读取 IsClosed，防止重复调用 PostClose 时双发对话总结请求。</summary>
        private static void PostClosePrefix(object __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance != null && getIsClosed != null && LocalFixesMod.IsFixEnabled("cqfRimTalkDialogCloseCompat"))
                {
                    __state = !getIsClosed(__instance);
                }
            }
            catch (Exception)
            {
                __state = false;
            }
        }

        /// <summary>PostClose 成功结束且为首次关闭时，安全转发给 CQF_RT.Patch_Dialog.postfix。</summary>
        private static void PostClosePostfix(object __instance, bool __state, Exception __exception)
        {
            if (__exception != null || !__state || __instance == null || callPatchPostfix == null)
            {
                return;
            }
            if (!LocalFixesMod.IsFixEnabled("cqfRimTalkDialogCloseCompat"))
            {
                return;
            }

            try
            {
                callPatchPostfix(__instance);
                if (Interlocked.Exchange(ref loggedSuccess, 1) == 0)
                {
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【95】首次触发 CQF 对话树关闭联动 RimTalk 转发成功。");
                }
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref loggedError, 1) == 0)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【95】转发 CQF_RT.Patch_Dialog.postfix 时异常（不影响关闭窗口）：" + ex.Message);
                }
            }
        }

        /// <summary>构建强类型读取 IsClosed 的委托，避免热路径反射拆装箱。</summary>
        private static Func<object, bool> BuildBoolGetter(Type targetType, MethodInfo getter)
        {
            ParameterExpression param = Expression.Parameter(typeof(object), "instance");
            Expression call = Expression.Call(Expression.Convert(param, targetType), getter);
            return Expression.Lambda<Func<object, bool>>(call, param).Compile();
        }

        /// <summary>构建强类型调用静态单参方法 CQF_RT.Patch_Dialog.postfix 的委托。</summary>
        private static Action<object> BuildStaticVoidCall(Type argType, MethodInfo target)
        {
            ParameterExpression param = Expression.Parameter(typeof(object), "instance");
            Expression call = Expression.Call(target, Expression.Convert(param, argType));
            return Expression.Lambda<Action<object>>(call, param).Compile();
        }

        /// <summary>检查 Harmony 补丁列表是否包含指定补丁方法。</summary>
        private static bool ContainsPatchMethod(System.Collections.Generic.IList<Patch> patches, MethodInfo method)
        {
            if (patches == null)
            {
                return false;
            }
            for (int i = 0; i < patches.Count; i++)
            {
                if (patches[i] != null && patches[i].PatchMethod == method)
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
