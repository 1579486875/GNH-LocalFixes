// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与实机验证由人类作者（大赢经直插白皮赢道）完成。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【110】Vanilla Landmarks Expanded 动物生态突变器缺失校验与空引用修复
    // ==========================================================================
    //
    // 【症状】（2027-01-01 1.7 实机日志 L50921 / 反编译 VanillaExplorationExpanded.dll）
    //   1) 开局生成动物时频繁报错（ErrorOnce 123498）：
    //        TileMutatorWorker_Venomous: Could not find venomous animal in biome
    //   2) 同模组另外 5 个动物生态突变器（Predators / ReducedPredators / Prey /
    //      ReducedPrey / Aerie / MarineSanctuary / Nocturnal）在无匹配野生动物的群系
    //      会因 GetAnimalKind(tile) 返回 null，紧接着执行 .Contains(animal) 直接抛出
    //      NullReferenceException。
    //
    // 【根因（1.6/1.7 VanillaExplorationExpanded.dll 与 Assembly-CSharp.dll 反编译实证）】
    //   1) VEE_VenomousEcosystem 等 Def 未配置 biomeWhitelist 且未重写 TileMutatorWorker.IsValidTile，
    //      世界生成期只要 animalDensity 命中 0.3~7 就会往温带森林、寒带森林等无毒动物群系贴块。
    //   2) TileMutatorDef.Worker 在 RimWorld 中全局仅实例化一次；上述 6 个类各自持有一个从不清空、
    //      不分群系/沿海状态的实例字段 List<PawnKindDef> tmpAnimals：
    //      · 首站命中空群系后缓存始终为空，热路径每只动物权重都重复跑 LINQ；
    //      · 跨群系或跨读档时错误沿用首个群系缓存结果；
    //      · Venomous 扫描 allWildAnimal.race.tools 与 tool.capacities 时未判空。
    //
    // 【修法（保意图、零硬引用、多线程安全、不改第三方文件）】
    //   1) 世界生成前置拦截：Postfix 拦截 TileMutatorDef.IsValidTile(PlanetTile, PlanetLayer)，
    //      当目标 Worker 属于上述 6 个基类（自动覆盖子类 ReducedPredators/ReducedPrey）且上游尚未
    //      自行重写 IsValidTile 时，检查目标群系+沿海状态是否存在至少 1 只匹配动物，否则返回 false。
    //   2) 运行时全闭环：Prefix 接管 6 个基类的 GetAnimalKind(PlanetTile)，按
    //      (Kind, Biome, IsCoastal, MinCommonality, VenomousCapVersion) 线程安全缓存结果，
    //      无匹配动物时始终返回共享只读空 List<PawnKindDef>（每次返回前确保为空，绝不返回 null），
    //      同时消除 Venomous 红字、5 兄弟类 NRE、脏缓存污染及热路径 LINQ GC，并 100% 保留原倍率虚属性
    //      与第三方直接调用 GetAnimalKind。
    //
    // 【自动让路】
    //   · 独立开关 veeAnimalMutatorCompatFix 关闭 → 不安装；
    //   · 未启用 VanillaExpanded.VExplorationE（找不到目标类型）→ 安静跳过且零补丁；
    //   · 按类探测：某类后续自行声明重写 IsValidTile 则退出世界生成拦截；某类移除旧 tmpAnimals
    //     字段或改变 GetAnimalKind 签名则退出运行时接管并记录日志。
    // ==========================================================================
    internal static class VeeAnimalMutatorFix
    {
        private enum AnimalFilterKind
        {
            Venomous,
            Nocturnal,
            Aerie,
            MarineSanctuary,
            Prey,
            Predators
        }

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly AnimalFilterKind Kind;
            public readonly BiomeDef Biome;
            public readonly bool IsCoastal;
            public readonly float MinCommonality;
            public readonly int VenomousCapVersion;

            /// <summary>构造动物缓存复合键。</summary>
            public CacheKey(AnimalFilterKind kind, BiomeDef biome, bool isCoastal, float minCommonality, int venomousCapVersion)
            {
                Kind = kind;
                Biome = biome;
                IsCoastal = isCoastal;
                MinCommonality = minCommonality;
                VenomousCapVersion = venomousCapVersion;
            }

            /// <summary>比较两个缓存键是否完全相等（群系按引用比较，避免重复分配）。</summary>
            public bool Equals(CacheKey other)
                => Kind == other.Kind
                && ReferenceEquals(Biome, other.Biome)
                && IsCoastal == other.IsCoastal
                && MinCommonality.Equals(other.MinCommonality)
                && VenomousCapVersion == other.VenomousCapVersion;

            /// <summary>重写 Equals 以配合值类型装箱比对。</summary>
            public override bool Equals(object obj) => obj is CacheKey other && Equals(other);

            /// <summary>生成缓存键哈希值。</summary>
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)Kind;
                    hash = (hash * 397) ^ (Biome != null ? Biome.GetHashCode() : 0);
                    hash = (hash * 397) ^ (IsCoastal ? 1 : 0);
                    hash = (hash * 397) ^ MinCommonality.GetHashCode();
                    hash = (hash * 397) ^ VenomousCapVersion;
                    return hash;
                }
            }
        }

        private sealed class WorkerMeta
        {
            public Type BaseWorkerType;
            public AnimalFilterKind Kind;
            public bool GuardIsValidTile;
            public bool GuardRuntime;
        }

        private static bool installed;
        private static readonly List<PawnKindDef> SharedEmptyList = new List<PawnKindDef>(0);
        private static readonly Dictionary<Type, WorkerMeta> BaseMetas = new Dictionary<Type, WorkerMeta>();
        private static readonly ConcurrentDictionary<Type, WorkerMeta> ResolvedMetas = new ConcurrentDictionary<Type, WorkerMeta>();
        private static readonly ConcurrentDictionary<Type, Func<object, float>> MinCommonalityGetters = new ConcurrentDictionary<Type, Func<object, float>>();
        private static readonly ConcurrentDictionary<CacheKey, List<PawnKindDef>> AnimalCache = new ConcurrentDictionary<CacheKey, List<PawnKindDef>>();

        private static FieldInfo venomousCapacitiesField;
        private static Type internalDefOfType;
        private static Type vefExtendedRacePropsType;
        private static FieldInfo vefBodyClockField;
        private static object vefDiurnalValue;

        private static readonly string[] FallbackVenomousDefOfFields =
        {
            "ToxicBite",
            "ScratchToxic",
            "AEXP_GilaVenomousBite",
            "AEXP_RattleSnakeVenomousBite",
            "AEXP_MegascorpionVenomousBite",
            "AA_ToxicSting",
            "AA_ToxicBite",
            "AA_VeryToxicSting"
        };

        private static readonly (string FullName, AnimalFilterKind Kind)[] TargetSpecs =
        {
            ("VanillaExplorationExpanded.TileMutatorWorker_Venomous", AnimalFilterKind.Venomous),
            ("VanillaExplorationExpanded.TileMutatorWorker_Nocturnal", AnimalFilterKind.Nocturnal),
            ("VanillaExplorationExpanded.TileMutatorWorker_Aerie", AnimalFilterKind.Aerie),
            ("VanillaExplorationExpanded.TileMutatorWorker_MarineSanctuary", AnimalFilterKind.MarineSanctuary),
            ("VanillaExplorationExpanded.TileMutatorWorker_Prey", AnimalFilterKind.Prey),
            ("VanillaExplorationExpanded.TileMutatorWorker_Predators", AnimalFilterKind.Predators)
        };

        /// <summary>由开关 veeAnimalMutatorCompatFix 控制，安装 VLE 动物生态突变器世界生成拦截与线程安全缓存补丁。</summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;

            Type probe = StartupTypeCache.FindType("VanillaExplorationExpanded.TileMutatorWorker_Venomous");
            if (probe == null)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【110】未检测到 VanillaExpanded.VExplorationE，跳过动物生态突变器修复。");
                return;
            }

            venomousCapacitiesField = AccessTools.Field(probe, "toolCapacities");
            internalDefOfType = StartupTypeCache.FindType("VanillaExplorationExpanded.InternalDefOf");
            InitVefNocturnalReflection();

            bool anyValidTileGuard = false;
            int runtimePatched = 0;
            int yieldedCount = 0;

            MethodInfo getAnimalPrefix = AccessTools.Method(
                typeof(VeeAnimalMutatorFix),
                nameof(GetAnimalKind_Prefix),
                null,
                null);
            if (getAnimalPrefix == null)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【110】未找到内部 GetAnimalKind_Prefix 方法，保守跳过。");
                return;
            }

            for (int i = 0; i < TargetSpecs.Length; i++)
            {
                string fullName = TargetSpecs[i].FullName;
                AnimalFilterKind kind = TargetSpecs[i].Kind;

                Type workerType = StartupTypeCache.FindType(fullName);
                if (workerType == null || !typeof(TileMutatorWorker).IsAssignableFrom(workerType))
                {
                    continue;
                }

                MethodInfo ownIsValid = workerType.GetMethod(
                    "IsValidTile",
                    BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public);
                FieldInfo legacyTmpList = workerType.GetField(
                    "tmpAnimals",
                    BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo getAnimalMethod = AccessTools.DeclaredMethod(
                    workerType,
                    "GetAnimalKind",
                    new[] { typeof(PlanetTile) },
                    null);

                bool needIsValidGuard = ownIsValid == null;
                bool needRuntimeGuard = legacyTmpList != null
                    && legacyTmpList.FieldType == typeof(List<PawnKindDef>)
                    && getAnimalMethod != null
                    && getAnimalMethod.ReturnType == typeof(List<PawnKindDef>);

                if (!needIsValidGuard && !needRuntimeGuard)
                {
                    yieldedCount++;
                    LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【110】检测到 " + workerType.Name + " 上游已修好或重构，自动让路。");
                    continue;
                }

                WorkerMeta meta = new WorkerMeta
                {
                    BaseWorkerType = workerType,
                    Kind = kind,
                    GuardIsValidTile = needIsValidGuard,
                    GuardRuntime = needRuntimeGuard
                };

                BaseMetas[workerType] = meta;
                if (needIsValidGuard)
                {
                    anyValidTileGuard = true;
                }

                if (needRuntimeGuard)
                {
                    try
                    {
                        LocalFixesMod.HarmonyInstance.Patch(
                            getAnimalMethod,
                            prefix: new HarmonyMethod(getAnimalPrefix));
                        runtimePatched++;
                    }
                    catch (Exception ex)
                    {
                        meta.GuardRuntime = false;
                        LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【110】挂载 " + workerType.Name + ".GetAnimalKind 失败：" + ex.Message);
                    }
                }
            }

            if (anyValidTileGuard)
            {
                MethodInfo defIsValid = AccessTools.Method(
                    typeof(TileMutatorDef),
                    nameof(TileMutatorDef.IsValidTile),
                    new[] { typeof(PlanetTile), typeof(PlanetLayer) },
                    null);
                MethodInfo isValidPostfix = AccessTools.Method(
                    typeof(VeeAnimalMutatorFix),
                    nameof(TileMutatorDef_IsValidTile_Postfix),
                    null,
                    null);
                if (defIsValid != null && defIsValid.ReturnType == typeof(bool) && isValidPostfix != null)
                {
                    try
                    {
                        LocalFixesMod.HarmonyInstance.Patch(
                            defIsValid,
                            postfix: new HarmonyMethod(isValidPostfix));
                    }
                    catch (Exception ex)
                    {
                        anyValidTileGuard = false;
                        LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【110】挂载 TileMutatorDef.IsValidTile 失败：" + ex.Message);
                    }
                }
                else
                {
                    anyValidTileGuard = false;
                }
            }

            if (anyValidTileGuard || runtimePatched > 0)
            {
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【110】VeeAnimalMutatorFix 已启用（接管 "
                    + runtimePatched + " 个 GetAnimalKind，世界生成前置校验=" + anyValidTileGuard
                    + "，已让路=" + yieldedCount + "）。");
            }
            else if (yieldedCount == 0)
            {
                LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【110】未匹配到预期 VLE 目标类型或方法签名，保守退出。");
            }
        }

        /// <summary>初始化 VEF 夜行性扩展字段反射信息；缺失 VEF 时保持 null 以便安静返回 false。</summary>
        private static void InitVefNocturnalReflection()
        {
            vefExtendedRacePropsType = StartupTypeCache.FindType("VEF.AnimalBehaviours.ExtendedRaceProperties");
            if (vefExtendedRacePropsType == null)
            {
                return;
            }
            vefBodyClockField = AccessTools.Field(vefExtendedRacePropsType, "bodyClock");
            if (vefBodyClockField != null && vefBodyClockField.FieldType.IsEnum)
            {
                try
                {
                    vefDiurnalValue = Enum.Parse(vefBodyClockField.FieldType, "Diurnal");
                }
                catch
                {
                    vefDiurnalValue = null;
                }
            }
        }

        /// <summary>按基类或派生类解析对应的 WorkerMeta；未命中或入参为 null 时返回 null。</summary>
        private static WorkerMeta ResolveMeta(object worker)
        {
            if (worker == null || BaseMetas.Count == 0)
            {
                return null;
            }
            Type runtimeType = worker.GetType();
            return ResolvedMetas.GetOrAdd(runtimeType, t =>
            {
                for (Type cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)
                {
                    if (BaseMetas.TryGetValue(cur, out WorkerMeta found))
                    {
                        return found;
                    }
                }
                return null;
            });
        }

        /// <summary>按运行时类型通过 Expression 编译并缓存 MinAnimalCommonality 读取委托；不可读时兜底返回 0f。</summary>
        private static float GetMinCommonalitySafe(object worker)
        {
            if (worker == null)
            {
                return 0f;
            }
            Type runtimeType = worker.GetType();
            Func<object, float> getter = MinCommonalityGetters.GetOrAdd(runtimeType, BuildFloatGetter);
            try
            {
                return getter(worker);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>构造单个类型的 float 只读属性读取委托；失败返回常量 0f 委托。</summary>
        private static Func<object, float> BuildFloatGetter(Type ownerType)
        {
            try
            {
                PropertyInfo prop = AccessTools.Property(ownerType, "MinAnimalCommonality");
                MethodInfo getter = prop?.GetGetMethod(true);
                if (getter == null || getter.ReturnType != typeof(float) || getter.GetParameters().Length != 0)
                {
                    return _ => 0f;
                }
                ParameterExpression instanceParam = Expression.Parameter(typeof(object), "inst");
                Expression call = Expression.Call(Expression.Convert(instanceParam, ownerType), getter);
                return Expression.Lambda<Func<object, float>>(call, instanceParam).Compile();
            }
            catch
            {
                return _ => 0f;
            }
        }

        /// <summary>TileMutatorDef.IsValidTile Postfix：仅在原版判有效且目标属 VLE 6 类未重写 IsValidTile 时，验证群系是否存在匹配动物。</summary>
        private static void TileMutatorDef_IsValidTile_Postfix(
            TileMutatorDef __instance,
            PlanetTile tile,
            PlanetLayer layer,
            ref bool __result)
        {
            if (!__result || __instance == null || layer == null || !tile.Valid)
            {
                return;
            }

            try
            {
                TileMutatorWorker worker = __instance.Worker;
                WorkerMeta meta = ResolveMeta(worker);
                if (meta == null || !meta.GuardIsValidTile)
                {
                    return;
                }

                if (tile.tileId < 0 || tile.tileId >= layer.TilesCount)
                {
                    __result = false;
                    return;
                }

                Tile worldTile = layer[tile];
                BiomeDef biome = worldTile?.PrimaryBiome;
                if (biome == null)
                {
                    __result = false;
                    return;
                }

                bool isCoastal = SafeIsCoastal(worldTile);
                List<PawnKindDef> matched = GetOrBuildAnimals(meta, worker, biome, isCoastal);
                if (matched.Count == 0)
                {
                    __result = false;
                }
            }
            catch (Exception)
            {
                // 世界生成早期若底层尚未完备，保持原 __result 不强行干扰。
            }
        }

        /// <summary>GetAnimalKind Prefix：返回 true 放行原方法，返回 false 拦截原方法并由线程安全缓存直接给出非 null 动物列表。</summary>
        private static bool GetAnimalKind_Prefix(
            object __instance,
            PlanetTile tile,
            ref List<PawnKindDef> __result)
        {
            WorkerMeta meta = ResolveMeta(__instance);
            if (meta == null || !meta.GuardRuntime)
            {
                return true;
            }

            Tile worldTile = SafeResolveTile(tile);
            BiomeDef biome = worldTile?.PrimaryBiome;
            if (biome == null)
            {
                __result = GetEmptyListSafe();
                return false;
            }

            bool isCoastal = SafeIsCoastal(worldTile);
            __result = GetOrBuildAnimals(meta, __instance, biome, isCoastal);
            return false;
        }

        /// <summary>确保共享只读空列表始终为空（防止外部调用方误改后污染）。</summary>
        private static List<PawnKindDef> GetEmptyListSafe()
        {
            if (SharedEmptyList.Count != 0)
            {
                SharedEmptyList.Clear();
            }
            return SharedEmptyList;
        }

        /// <summary>安全通过 PlanetTile 获取 Tile 对象；地块或世界网格尚未就绪时返回 null。</summary>
        private static Tile SafeResolveTile(PlanetTile tile)
        {
            if (!tile.Valid || Find.WorldGrid == null)
            {
                return null;
            }
            try
            {
                PlanetLayer layer = tile.Layer;
                if (layer == null || tile.tileId < 0 || tile.tileId >= layer.TilesCount)
                {
                    return null;
                }
                return layer[tile];
            }
            catch
            {
                return null;
            }
        }

        /// <summary>安全检查地块是否沿海，避免 Find.World 为空时访问 Tile.IsCoastal 触发空引用。</summary>
        private static bool SafeIsCoastal(Tile worldTile)
        {
            if (worldTile == null || Find.World == null)
            {
                return false;
            }
            try
            {
                return worldTile.IsCoastal;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>读取或线程安全构建目标群系的匹配动物缓存列表；始终返回非 null 列表。</summary>
        private static List<PawnKindDef> GetOrBuildAnimals(
            WorkerMeta meta,
            object worker,
            BiomeDef biome,
            bool isCoastal)
        {
            float minCommonality = GetMinCommonalitySafe(worker);
            int capVersion = 0;
            if (meta.Kind == AnimalFilterKind.Venomous && venomousCapacitiesField?.GetValue(null) is List<ToolCapacityDef> capsList)
            {
                capVersion = capsList.Count;
            }

            CacheKey key = new CacheKey(meta.Kind, biome, isCoastal, minCommonality, capVersion);
            List<PawnKindDef> cached = AnimalCache.GetOrAdd(key, BuildAnimalsForBiome);
            if (cached == null || cached.Count == 0)
            {
                return GetEmptyListSafe();
            }
            return cached;
        }

        /// <summary>严格复现原模组 6 类过滤规则生成匹配动物列表；无匹配时返回 SharedEmptyList 哨兵。</summary>
        private static List<PawnKindDef> BuildAnimalsForBiome(CacheKey key)
        {
            IEnumerable<PawnKindDef> allWild = key.Biome?.AllWildAnimals;
            if (allWild == null)
            {
                return GetEmptyListSafe();
            }

            HashSet<ToolCapacityDef> venomousCaps = key.Kind == AnimalFilterKind.Venomous
                ? CollectVenomousCapacities()
                : null;
            if (key.Kind == AnimalFilterKind.Venomous && (venomousCaps == null || venomousCaps.Count == 0))
            {
                return GetEmptyListSafe();
            }

            List<PawnKindDef> result = null;
            foreach (PawnKindDef kind in allWild)
            {
                if (kind == null || kind.race == null)
                {
                    continue;
                }

                if (key.Kind == AnimalFilterKind.MarineSanctuary)
                {
                    if (key.IsCoastal && key.Biome.CommonalityOfCoastalAnimal(kind) > key.MinCommonality)
                    {
                        if (result == null)
                        {
                            result = new List<PawnKindDef>();
                        }
                        result.Add(kind);
                    }
                    continue;
                }

                if (!MatchesKind(kind, key.Kind, venomousCaps))
                {
                    continue;
                }

                if (key.Biome.CommonalityOfAnimal(kind) > key.MinCommonality
                    || (key.IsCoastal && key.Biome.CommonalityOfCoastalAnimal(kind) > key.MinCommonality))
                {
                    if (result == null)
                    {
                        result = new List<PawnKindDef>();
                    }
                    result.Add(kind);
                }
            }

            return result != null && result.Count > 0 ? result : GetEmptyListSafe();
        }

        /// <summary>按物种类型匹配对应过滤条件；缺乏必要数据时返回 false。</summary>
        private static bool MatchesKind(PawnKindDef animal, AnimalFilterKind filterKind, HashSet<ToolCapacityDef> venomousCaps)
        {
            switch (filterKind)
            {
                case AnimalFilterKind.Venomous:
                    return HasAnyToolCapacity(animal.race, venomousCaps);
                case AnimalFilterKind.Predators:
                    return animal.RaceProps != null && animal.RaceProps.predator;
                case AnimalFilterKind.Prey:
                    return animal.RaceProps != null && !animal.RaceProps.predator && animal.RaceProps.canBePredatorPrey;
                case AnimalFilterKind.Aerie:
                    return StatDefOf.MaxFlightTime != null
                        && animal.race.GetStatValueAbstract(StatDefOf.MaxFlightTime) > 0f;
                case AnimalFilterKind.Nocturnal:
                    return IsNocturnalOrCrepuscular(animal.race);
                default:
                    return false;
            }
        }

        /// <summary>收集当前生效的毒攻 ToolCapacityDef 集合；找不到任何能力时返回空集合。</summary>
        private static HashSet<ToolCapacityDef> CollectVenomousCapacities()
        {
            HashSet<ToolCapacityDef> set = new HashSet<ToolCapacityDef>();
            if (venomousCapacitiesField?.GetValue(null) is List<ToolCapacityDef> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null)
                    {
                        set.Add(list[i]);
                    }
                }
            }

            if (set.Count == 0 && internalDefOfType != null)
            {
                for (int i = 0; i < FallbackVenomousDefOfFields.Length; i++)
                {
                    FieldInfo f = AccessTools.Field(internalDefOfType, FallbackVenomousDefOfFields[i]);
                    if (f?.GetValue(null) is ToolCapacityDef cap)
                    {
                        set.Add(cap);
                    }
                }
            }

            return set;
        }

        /// <summary>安全检查动物近战工具是否包含目标毒攻能力；任何字段为空时返回 false。</summary>
        private static bool HasAnyToolCapacity(ThingDef race, HashSet<ToolCapacityDef> targets)
        {
            List<Tool> tools = race.tools;
            if (tools == null || targets == null || targets.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < tools.Count; i++)
            {
                List<ToolCapacityDef> caps = tools[i]?.capacities;
                if (caps == null)
                {
                    continue;
                }
                for (int j = 0; j < caps.Count; j++)
                {
                    if (caps[j] != null && targets.Contains(caps[j]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>检查种族是否具有 VEF 非日行生物钟属性；未安装或未配置时返回 false。</summary>
        private static bool IsNocturnalOrCrepuscular(ThingDef race)
        {
            if (vefExtendedRacePropsType == null || vefBodyClockField == null || race.modExtensions == null)
            {
                return false;
            }
            for (int i = 0; i < race.modExtensions.Count; i++)
            {
                DefModExtension ext = race.modExtensions[i];
                if (ext != null && vefExtendedRacePropsType.IsInstanceOfType(ext))
                {
                    object val = vefBodyClockField.GetValue(ext);
                    if (vefDiurnalValue != null)
                    {
                        return !Equals(val, vefDiurnalValue);
                    }
                    return val != null && !string.Equals(val.ToString(), "Diurnal", StringComparison.Ordinal);
                }
            }
            return false;
        }
    }
}
