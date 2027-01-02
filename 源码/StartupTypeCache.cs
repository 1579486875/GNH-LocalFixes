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

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 启动期全局类型查找缓存（StartupTypeCache）
    // ==========================================================================
    //
    // 【症状】
    //   在 1,200+ 模组大库（1.7）下，LocalFixesMod 构造函数累计耗时约 2.82 秒；
    //   在仅启用少量模组的 1.6 兼容测试环境下，构造函数耗时更飙升至 8.40 秒。
    //   日志分段计时显示，单单跳过未安装模组（如 NMM、ExtraWeapon2、MultipleOrgasm）的
    //   一两处类型探测就会各自吃掉 250–530 ms。
    //
    // 【根因】
    //   HarmonyLib.AccessTools.TypeByName(string) 在目标类型存在于已加载程序集时能快速返回；
    //   但一旦目标模组未启用导致精确查找全部落空，它会触发第二轮回退扫描：对
    //   AppDomain.CurrentDomain.GetAssemblies() 里的每一个程序集调用 GetTypes() 并逐一比对
    //   短名。125 项修复共有 139 处类型探测，只要缺失目标模组就会反复全量扫描数十万个 Type。
    //
    // 【修法】
    //   1) 首次按需遍历一次 AppDomain.CurrentDomain.GetAssemblies()，跳过动态生成程序集
    //      （asm.IsDynamic），对单程序集捕获 ReflectionTypeLoadException 并保留非空已加载类型，
    //      一次性构建两张只读哈希表：ByFullName（完整名及 Outer+Nested）与 ByShortName（短类名）。
    //   2) 所有补丁改调 StartupTypeCache.FindType(string)：无论目标存在还是缺失均 O(1) 命中或
    //      立即返回 null，零重复全库扫描。
    //   3) 内存与时效双保险：LocalFixesMod 构造函数执行期间强引用钉住快照（免重复调用
    //      GetAssemblies() 产生数组分配）；构造结束后立即解钉转为 WeakReference，进图后随 GC
    //      自动回收不占常驻内存。后期若动态加载了新程序集（AssemblyCount 变化），自动重建索引。
    //
    // 【自动让路】
    //   · 传入空/空白名称直接返回 null；
    //   · 传入带逗号的程序集限定名且缓存未命中时，回退至 CLR 原生 Type.GetType(name, false)；
    //   · 单一损坏程序集抛出的任何加载异常均在局部吞并并继续扫描其余程序集，绝不阻断启动。
    // ==========================================================================
    internal static class StartupTypeCache
    {
        /// <summary>某时刻全量已加载静态程序集的类型索引快照（构建后只读，线程安全并发查询）。</summary>
        private sealed class Snapshot
        {
            public readonly int AssemblyCount;
            public readonly Dictionary<string, Type> ByFullName;
            public readonly Dictionary<string, Type> ByShortName;

            /// <summary>封装快照对应的程序集总数以及完整名/短名两张只读索引表。</summary>
            public Snapshot(int assemblyCount, Dictionary<string, Type> byFullName, Dictionary<string, Type> byShortName)
            {
                AssemblyCount = assemblyCount;
                ByFullName = byFullName;
                ByShortName = byShortName;
            }
        }

        private static readonly object s_sync = new object();
        private static volatile Snapshot s_pinnedSnapshot;
        private static volatile bool s_startupPinned;
        private static WeakReference<Snapshot> s_weakSnapshot;
        private static bool s_loggedOnce;

        /// <summary>
        /// 进入 LocalFixesMod 构造期钉住窗口：期间快照保持强引用，避免中途被 GC 回收，
        /// 同时免去每次查询重复调用 AppDomain.GetAssemblies() 带来的数组分配。
        /// </summary>
        internal static void BeginStartupPin()
        {
            lock (s_sync)
            {
                s_startupPinned = true;
            }
        }

        /// <summary>
        /// 退出构造期钉住窗口：解除强引用仅保留弱引用，让后续静态构造回调尽量复用，
        /// 同时允许游戏进图后由 GC 自动回收字典内存。
        /// </summary>
        internal static void EndStartupPin()
        {
            lock (s_sync)
            {
                s_startupPinned = false;
                s_pinnedSnapshot = null;
            }
        }

        /// <summary>
        /// 按完整名（如 Namespace.Type 或 Namespace.Outer+Nested）或短类名 O(1) 查找类型；
        /// 未找到或参数无效时安全返回 null，与 AccessTools.TypeByName 语义一致但无缺失慢回退。
        /// </summary>
        internal static Type FindType(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            Snapshot snap = GetOrBuildSnapshot();
            if (snap == null)
            {
                return null;
            }

            Type found;
            if (snap.ByFullName.TryGetValue(name, out found))
            {
                return found;
            }

            bool hasDelimiter = name.IndexOf('.') >= 0
                || name.IndexOf('+') >= 0
                || name.IndexOf(',') >= 0;

            if (!hasDelimiter)
            {
                if (snap.ByShortName.TryGetValue(name, out found))
                {
                    return found;
                }
                return null;
            }

            // 仅当调用方传入带逗号的程序集限定名（AssemblyQualifiedName）时回退至 CLR 原生解析。
            if (name.IndexOf(',') >= 0)
            {
                try
                {
                    return Type.GetType(name, false);
                }
                catch (Exception)
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>获取有效索引快照；首次调用、弱引用已回收或后期新增程序集时加锁一次性重建。</summary>
        private static Snapshot GetOrBuildSnapshot()
        {
            // 快路径：构造钉住期内无锁直读强引用，零额外分配。
            Snapshot pinned = s_pinnedSnapshot;
            if (pinned != null && s_startupPinned)
            {
                return pinned;
            }

            int currentAssemblyCount = -1;
            if (!s_startupPinned)
            {
                try
                {
                    currentAssemblyCount = AppDomain.CurrentDomain.GetAssemblies().Length;
                }
                catch (Exception)
                {
                    currentAssemblyCount = -1;
                }
            }

            lock (s_sync)
            {
                if (s_startupPinned && s_pinnedSnapshot != null)
                {
                    return s_pinnedSnapshot;
                }

                Snapshot existing;
                if (s_weakSnapshot != null && s_weakSnapshot.TryGetTarget(out existing) && existing != null)
                {
                    if (s_startupPinned || currentAssemblyCount < 0 || existing.AssemblyCount == currentAssemblyCount)
                    {
                        if (s_startupPinned)
                        {
                            s_pinnedSnapshot = existing;
                        }
                        return existing;
                    }
                }

                Snapshot built = BuildSnapshot();
                if (built != null)
                {
                    s_weakSnapshot = new WeakReference<Snapshot>(built);
                    if (s_startupPinned)
                    {
                        s_pinnedSnapshot = built;
                    }
                }
                return built;
            }
        }

        /// <summary>安全扫描全部已加载静态程序集并构建完整名与短名两张只读字典；单程序集损坏不影响全局。</summary>
        private static Snapshot BuildSnapshot()
        {
            Stopwatch sw = Stopwatch.StartNew();
            Assembly[] assemblies;
            try
            {
                assemblies = AppDomain.CurrentDomain.GetAssemblies();
            }
            catch (Exception ex)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] StartupTypeCache 获取已加载程序集失败：" + ex.Message);
                return null;
            }

            Dictionary<string, Type> byFullName = new Dictionary<string, Type>(32768, StringComparer.Ordinal);
            Dictionary<string, Type> byShortName = new Dictionary<string, Type>(32768, StringComparer.Ordinal);
            int scannedAssemblies = 0;

            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null || asm.IsDynamic)
                {
                    continue;
                }

                Type[] types = GetTypesSafe(asm);
                if (types == null)
                {
                    continue;
                }
                scannedAssemblies++;

                for (int j = 0; j < types.Length; j++)
                {
                    Type t = types[j];
                    if (t == null)
                    {
                        continue;
                    }

                    string fullName = t.FullName;
                    if (!string.IsNullOrEmpty(fullName) && !byFullName.ContainsKey(fullName))
                    {
                        byFullName[fullName] = t;
                    }

                    string shortName = t.Name;
                    if (!string.IsNullOrEmpty(shortName) && !byShortName.ContainsKey(shortName))
                    {
                        byShortName[shortName] = t;
                    }
                }
            }

            sw.Stop();
            if (!s_loggedOnce)
            {
                s_loggedOnce = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] StartupTypeCache 已建立全局类型索引：扫描 "
                    + scannedAssemblies + " 个静态程序集，索引 " + byFullName.Count + " 个类型，耗时 "
                    + sw.ElapsedMilliseconds + " ms（构造期结束后自动转弱引用释放内存）。");
            }

            return new Snapshot(assemblies.Length, byFullName, byShortName);
        }

        /// <summary>安全提取单个程序集内的类型列表；遇 ReflectionTypeLoadException 时保留所有可加载项，其余异常返回 null。</summary>
        private static Type[] GetTypesSafe(Assembly asm)
        {
            try
            {
                return asm.GetTypes();
            }
            catch (ReflectionTypeLoadException rtle)
            {
                return rtle.Types;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
