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
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【106】恢复 MSX 跨区传送器对新版 Magic Storage 拓扑变更的即时刷新桥接
    // ==========================================================================
    //
    // 【症状】（2027-01-01 实机日志 L21633，稳定 1 条 ERROR 且跨地图网络拓扑刷新退化为慢轮询）
    //   · MSX: MapComponent_StorageNetworks.FinishTopologyChange not found; cross-region links fall back to the periodic pass only.
    //
    // 【根因（MSX_CrossRegionTeleporter.dll + MagicStorage.dll 反编译实证）】
    //   新版 Magic Storage 将 MapComponent_StorageNetworks 的拓扑更新与重建方法拆入 GameComponent_StorageNetworks，
    //   原 FinishTopologyChange() 方法已移除，每次网络拓扑重算完成时改由 MapComponent_StorageNetworks.NotifyNetworkClients()
    //   向在线客户端发通知；MSX.MSXLoader..cctor 仍尝试探测 FinishTopologyChange，找不到即打印上述红字并跳过 PostTopology 挂载，
    //   使跨区桥接 MSXBridge.OnTopologyChanged() 失去即时触发。
    //
    // 【修法（保意图、零破坏、热路径零反射）】
    //   在 LocalFixesMod 构造期（早于 MSXLoader..cctor）探测双方成员：
    //   1) 确认 FinishTopologyChange 确实不存在、MSXLoader..cctor 仍查找它，且 NotifyNetworkClients() 与
    //      MSXBridge.OnTopologyChanged() 均存在；
    //   2) 用 Delegate.CreateDelegate 静态绑定 MSXBridge.OnTopologyChanged()，挂载到 NotifyNetworkClients() Postfix
    //      （MSXBridge 内部自带 busy 防重入守卫）；
    //   3) 挂极窄一次性 Log.Error(string) Prefix：仅拦截首条 "MSX: MapComponent_StorageNetworks.FinishTopologyChange not found"
    //      并改以清晰 INFO 说明已由【106】桥接接管，随后立即自动失活（绝不拦截其他任何红字）。
    //
    // 【自动让路】
    //   · 独立开关 msxMagicStorageTopologyBridge 关闭 → 不安装；
    //   · 缺失 MSX / MagicStorage 任一、或上游恢复了 FinishTopologyChange、或 MSXLoader 不再查找该方法 → 自动让路。
    // ==========================================================================
    internal static class MsxMagicStorageTopologyBridgeFix
    {
        private const string ExpectedErrorPrefix = "MSX: MapComponent_StorageNetworks.FinishTopologyChange not found";

        private static bool installed;
        private static Action onTopologyChanged;
        private static MethodInfo hookedLogErrorMethod;
        private static MethodInfo selfLogErrorPrefix;
        private static bool firstErrorDemoted;
        private static bool logErrorUnpatched;
        private static bool runtimeErrorLogged;

        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type msxLoaderType = StartupTypeCache.FindType("MSX.MSXLoader");
            Type msxBridgeType = StartupTypeCache.FindType("MSX.MSXBridge");
            Type networksCompType = StartupTypeCache.FindType("MagicStorage.MapComponent_StorageNetworks");
            if (msxLoaderType == null || msxBridgeType == null || networksCompType == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】MSX 或 MagicStorage 未同时启用，跳过跨区拓扑桥接修复。");
                return;
            }

            MethodInfo finishMethod = AccessTools.Method(networksCompType, "FinishTopologyChange", Type.EmptyTypes, null);
            if (finishMethod != null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】检测到 MapComponent_StorageNetworks.FinishTopologyChange 已存在，自动让路。");
                return;
            }

            if (msxLoaderType.TypeInitializer == null || !MethodUsesStringLiteral(msxLoaderType.TypeInitializer, "FinishTopologyChange"))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】MSX.MSXLoader 已不再查找 FinishTopologyChange，自动让路。");
                return;
            }

            if (MethodUsesStringLiteral(msxLoaderType.TypeInitializer, "NotifyNetworkClients")
                || MethodUsesStringLiteral(msxLoaderType.TypeInitializer, "OnStorageNetworksRebuilt"))
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】检测到 MSX.MSXLoader 已内置新版拓扑通知回调，自动让路避免双倍重算。");
                return;
            }

            MethodInfo onTopologyMethod = AccessTools.Method(msxBridgeType, "OnTopologyChanged", Type.EmptyTypes, null);
            MethodInfo notifyClientsMethod = AccessTools.Method(networksCompType, "NotifyNetworkClients", Type.EmptyTypes, null);
            if (onTopologyMethod == null || onTopologyMethod.ReturnType != typeof(void) || !onTopologyMethod.IsStatic
                || notifyClientsMethod == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】MSXBridge.OnTopologyChanged 或 NotifyNetworkClients 签名不匹配，保守让路。");
                return;
            }

            MethodInfo logErrorMethod = AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }, null);
            MethodInfo prefixMethod = AccessTools.Method(typeof(MsxMagicStorageTopologyBridgeFix), nameof(LogErrorPrefix), new[] { typeof(string) }, null);
            if (logErrorMethod == null || prefixMethod == null)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【106】未找到 Verse.Log.Error(string)，跳过桥接。");
                return;
            }

            try
            {
                onTopologyChanged = (Action)Delegate.CreateDelegate(typeof(Action), onTopologyMethod);
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【106】绑定 MSXBridge.OnTopologyChanged 委托失败：" + ex.Message);
                return;
            }

            hookedLogErrorMethod = logErrorMethod;
            selfLogErrorPrefix = prefixMethod;

            LocalFixesMod.HarmonyInstance.Patch(
                notifyClientsMethod,
                postfix: new HarmonyMethod(typeof(MsxMagicStorageTopologyBridgeFix), nameof(NotifyNetworkClientsPostfix)));

            LocalFixesMod.HarmonyInstance.Patch(
                logErrorMethod,
                prefix: new HarmonyMethod(prefixMethod));

            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】已将 MSX.MSXBridge.OnTopologyChanged 桥接至 MapComponent_StorageNetworks.NotifyNetworkClients，并将消除失效报错。");
        }

        /// <summary>在 MagicStorage 通知在线客户端时触发 MSX 跨区拓扑刷新。</summary>
        private static void NotifyNetworkClientsPostfix()
        {
            Action cb = onTopologyChanged;
            if (cb == null)
            {
                return;
            }
            try
            {
                cb();
            }
            catch (Exception ex)
            {
                if (!runtimeErrorLogged)
                {
                    runtimeErrorLogged = true;
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【106】执行 MSXBridge.OnTopologyChanged 时出错（仅首报）：" + ex.Message);
                }
            }
        }

        /// <summary>仅拦截 MSX 首条 FinishTopologyChange 缺失红字并降级为 INFO。</summary>
        private static bool LogErrorPrefix(string text)
        {
            if (firstErrorDemoted || text == null || !text.StartsWith(ExpectedErrorPrefix, StringComparison.Ordinal))
            {
                return true;
            }

            firstErrorDemoted = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【106】已拦截并降级 MSX 找不到旧方法 FinishTopologyChange 的红字（已改用 NotifyNetworkClients 即时触发拓扑桥接）：" + text);
            LongEventHandler.ExecuteWhenFinished(UnpatchLogErrorSafely);
            return false;
        }

        /// <summary>首条失效红字降级完成后，从全局 Verse.Log.Error 上主动摘除一次性 Prefix。</summary>
        private static void UnpatchLogErrorSafely()
        {
            if (logErrorUnpatched || hookedLogErrorMethod == null || selfLogErrorPrefix == null)
            {
                return;
            }
            logErrorUnpatched = true;
            try
            {
                LocalFixesMod.HarmonyInstance.Unpatch(hookedLogErrorMethod, selfLogErrorPrefix);
            }
            catch (Exception)
            {
                // 若环境解绑异常，仍由 firstErrorDemoted 布尔短路保障后续零干扰。
            }
        }

        /// <summary>读取方法体 IL 判断是否仍加载指定字符串常量。</summary>
        private static bool MethodUsesStringLiteral(MethodBase method, string literal)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> insn in PatchProcessor.ReadMethodBody(method))
                {
                    if (insn.Key == OpCodes.Ldstr && string.Equals(insn.Value as string, literal, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【106】解析 MSXLoader IL 时出错，保守让路：" + ex.Message);
            }
            return false;
        }
    }
}
