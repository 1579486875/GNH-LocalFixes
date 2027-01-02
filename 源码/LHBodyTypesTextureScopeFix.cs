// ---------------------------------------------------------------------------
// 本文件由 AI 助手「DeepSeek娘·汐蓝」辅助编写。
// 设计、需求、审阅与人类作者（大赢经直插白皮赢道）决定。
// AI-assisted: written with DeepSeek Niang · Xi Lan (AI);
// designed, reviewed and validated by the human author.
// ---------------------------------------------------------------------------

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GNH.LocalFixes
{
    // ==========================================================================
    // 【80】LH 胸腹扩展把其他种族的高清 SA 贴图误乘 width / 512
    // ==========================================================================
    //
    // ── 现象与证据 ──
    //
    //   LH Sized Apparel Bodies and Parts Extended 1.3.0 的
    //   SizedApparelBodyTypes.CanvasScale.Postfix 会对每一个 SA 渲染节点取实际材质贴图：
    //
    //       if (texture.width > 512f && !PartCrops.Has(graphic, facing))
    //           scale = texture.width / 512f;
    //
    //   它假设所有宽于 512 的贴图都是 LH 自己的大画布（768／1024 像素，中间 512 是人体）。
    //   但雪兔 SA 等种族补丁使用的是正常取景的高清贴图：本地雪兔包实测宽 1280 或 2048，
    //   按这条规则会被错误乘 2.5 或 4；1200 像素的种族则是 ×2.34375。
    //   Postfix 还会把同一因子写进 CanvasScale.factors，PartCrops／弹跳的坐标换算继续读它，
    //   所以不只是画得大，位置也会偏。
    //
    // ── 修法 ──
    //
    //   不改第三方 LH 的 DLL，也不直接改它的贴图，而是在本模组构造期给
    //   CanvasScale.Postfix 本身加一个 Harmony Prefix：
    //
    //     · 只检查 LH 的 SizedApparelRenderNode，且只检查宽度大于 512 的贴图；
    //     · 通过 LH 自己的 TextureSource.Ours 取得它的 ModContentPack 纹理持有器；
    //     · 仅当当前材质的 mainTexture 与“LH 持有器中该 graphic.path + 朝向后缀”是同一个对象，
    //       或朝西借用 _east 镜像时是同一个对象，才放行原 Postfix；
    //     · 其他模组的高清贴图直接跳过原 Postfix。原缓存因此不会填入错误因子，
    //       CanvasScale.Factor 找不到记录时返回 1，尺寸与坐标都回到 SA 的原尺度；
    //     · LH 自己的大画布仍走原逻辑，原作者的大胸／孕肚尺寸与弹跳都保留。
    //
    //   判定按 (Graphic, facing) 缓存：每个图形每个朝向最多取一次材质并比较纹理，
    //   后续渲染帧只有一次查表。任何检测异常都放行原逻辑并只提示一次，
    //   不由“修复器”接管或破坏 LH 原本能正常显示的路径。
    //
    // ── 自动让路／边界 ──
    //
    //   · LH 未启用：类型找不到，安静跳过，界面由 requiresModById 标“目标模组未启用”。
    //   · LH 只有 1.7 版本；1.6 下不存在目标类型，不会安装。
    //   · 用户关闭本开关：TryInstall 不调用 Install，零 Harmony 改动。
    //   · 未来 LH 重构了目标方法：安装失败会进入 FixReport 的 Failed 账本，不静默假装修好。
    // ==========================================================================

    /// <summary>
    /// 【80】限制 LH 的画布放大只作用于它自己的贴图，不误伤雪兔等种族的正常高清 SA 部件。
    /// </summary>
    internal static class LHBodyTypesTextureScopeFix
    {
        private const string CanvasScaleTypeName = "SizedApparelBodyTypes.CanvasScale";
        private const string TextureSourceTypeName = "SizedApparelBodyTypes.TextureSource";
        private const string RenderNodeTypeName = "SizedApparel.SizedApparelRenderNode";
        private const string PostfixName = "Postfix";
        private const string OwnPackPropertyName = "Ours";
        private const float BaseCanvas = 512f;

        private static readonly string[] FacingSuffix = { "_north", "_east", "_south", "_west" };

        private static bool installed;
        private static Type renderNodeType;
        private static PropertyInfo ownPackProperty;
        private static ModContentHolder<Texture2D> ownTextures;

        // 每个 Graphic 对应北／东／南／西四个槽：0=尚未判定，1=放行原逻辑，2=拦下错误放大。
        private static readonly ConditionalWeakTable<Graphic, byte[]> decisions =
            new ConditionalWeakTable<Graphic, byte[]>();

        private static int loggedSuppressed;
        private static int loggedOwnAllowed;
        private static int loggedGuardError;

        /// <summary>
        /// 解析 LH 1.3.0 的画布缩放 Postfix 与纹理持有器入口，并给前者挂上来源判定 Prefix。
        /// LH 未启用时安静跳过；目标存在但成员不符时抛异常交给 TryInstall 记账为失败。
        /// </summary>
        internal static void Install()
        {
            if (installed)
            {
                return;
            }

            Type canvasScale = StartupTypeCache.FindType(CanvasScaleTypeName);
            if (canvasScale == null)
            {
                installed = true;
                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【80】未找到 LH 胸腹扩展，跳过外来高清 SA 贴图缩放修复。");
                return;
            }

            renderNodeType = StartupTypeCache.FindType(RenderNodeTypeName);
            if (renderNodeType == null)
            {
                throw new MissingMemberException(RenderNodeTypeName + " 不存在，LH 的渲染节点类型与预期不符");
            }

            Type textureSource = StartupTypeCache.FindType(TextureSourceTypeName);
            ownPackProperty = textureSource == null
                ? null
                : textureSource.GetProperty(OwnPackPropertyName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (ownPackProperty == null || ownPackProperty.GetGetMethod(true) == null)
            {
                throw new MissingMemberException(TextureSourceTypeName + "." + OwnPackPropertyName + " 不存在，无法区分 LH 自身与外来贴图");
            }

            Type[] targetParameters =
            {
                typeof(PawnRenderNode),
                typeof(PawnDrawParms),
                typeof(Vector3).MakeByRefType()
            };
            MethodInfo target = AccessTools.Method(canvasScale, PostfixName, targetParameters, null);
            if (target == null)
            {
                throw new MissingMemberException(CanvasScaleTypeName + "." + PostfixName + " 不存在，LH 可能已重构画布缩放逻辑");
            }

            MethodInfo prefix = AccessTools.Method(
                typeof(LHBodyTypesTextureScopeFix),
                nameof(CanvasScalePostfixPrefix),
                new[] { typeof(PawnRenderNode), typeof(PawnDrawParms) },
                null);
            if (prefix == null)
            {
                throw new MissingMethodException("内部错误：找不到画布缩放守卫 Prefix");
            }

            LocalFixesMod.HarmonyInstance.Patch(target, new HarmonyMethod(prefix), null, null, null);
            installed = true;
            LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【80】已给 LH 胸腹扩展的画布缩放增加来源判定：外来高清 SA 贴图不再被乘 width/512，LH 自身大画布仍走原逻辑。");
        }

        /// <summary>
        /// 挂在 LH 的 CanvasScale.Postfix 前。返回 false 时跳过原 Postfix，
        /// 从而不写入错误的 factors 缓存，也不修改 __result。
        /// </summary>
        private static bool CanvasScalePostfixPrefix(PawnRenderNode node, PawnDrawParms __1)
        {
            try
            {
                if (node == null || node.GetType() != renderNodeType)
                {
                    return true;
                }

                Graphic graphic = node.PrimaryGraphic;
                if (graphic == null)
                {
                    return true;
                }

                Rot4 facing = __1.facing;
                int facingInt = facing.AsInt;
                if (facingInt < 0 || facingInt >= FacingSuffix.Length)
                {
                    return true;
                }

                byte[] slots = decisions.GetValue(graphic, CreateDecisionSlots);
                byte known = slots[facingInt];
                if (known != 0)
                {
                    return known != 2;
                }

                bool suppress = false;
                bool cacheable = true;
                Material material = graphic.MatAt(facing, null);
                Texture texture = material == null ? null : material.mainTexture;
                if (texture != null && texture.width > BaseCanvas)
                {
                    string path = graphic.path;
                    if (string.IsNullOrEmpty(path))
                    {
                        // 没有资源路径就无法证明是 LH 自己的大画布，不能按宽度猜测并放大。
                        suppress = true;
                    }
                    else
                    {
                        ModContentHolder<Texture2D> holder = GetOwnTextureHolder();
                        if (holder == null)
                        {
                            // LH 模组对象或其内容持有器此刻不可用：本次放行并不落缓存，下次再判定。
                            cacheable = false;
                        }
                        else if (IsOwnTexture(holder, path, facingInt, facing, texture))
                        {
                            if (Interlocked.Exchange(ref loggedOwnAllowed, 1) == 0)
                            {
                                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【80】LH 自身超大贴图放行原逻辑：" + path + "（" + texture.width + "px）。");
                            }
                        }
                        else
                        {
                            suppress = true;
                            if (Interlocked.Exchange(ref loggedSuppressed, 1) == 0)
                            {
                                LocalFixesMod.SafeLogMessage("[GNH LocalFixes] 【80】已拦下 LH 对外来高清贴图的错误放大：" + path + "（" + texture.width + "px，LH 原会乘 " + ((float)texture.width / BaseCanvas).ToString("0.###") + "）。");
                            }
                        }
                    }
                }

                if (cacheable)
                {
                    slots[facingInt] = suppress ? (byte)2 : (byte)1;
                }
                return !suppress;
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref loggedGuardError, 1) == 0)
                {
                    LocalFixesMod.SafeLogWarning("[GNH LocalFixes] 【80】贴图来源判定异常，已放行 LH 原逻辑：" + ex.GetType().Name + ": " + ex.Message);
                }
                return true;
            }
        }

        /// <summary>为单个 Graphic 创建四个朝向的判定槽位，初值 0 表示尚未检测。</summary>
        private static byte[] CreateDecisionSlots(Graphic graphic)
        {
            return new byte[4];
        }

        /// <summary>取并缓存 LH 自己注册的纹理持有器；LH 模组对象尚未就绪时返回 null，由调用方延后重试。</summary>
        private static ModContentHolder<Texture2D> GetOwnTextureHolder()
        {
            ModContentHolder<Texture2D> holder = ownTextures;
            if (holder != null)
            {
                return holder;
            }
            ModContentPack pack = ownPackProperty.GetValue(null, null) as ModContentPack;
            if (pack == null)
            {
                return null;
            }
            holder = pack.GetContentHolder<Texture2D>();
            ownTextures = holder;
            return holder;
        }

        /// <summary>
        /// 以对象身份比较实际材质贴图是否属于 LH：先查当前朝向的后缀，朝西时再查 _east
        /// （LH 同样用东向贴图镜像西向）。只有同一张贴图对象才算自家画布。
        /// </summary>
        private static bool IsOwnTexture(ModContentHolder<Texture2D> holder, string path, int facingInt, Rot4 facing, Texture actual)
        {
            Texture2D own = holder.Get(path + FacingSuffix[facingInt]);
            if (ReferenceEquals(own, actual))
            {
                return true;
            }
            if (facing == Rot4.West)
            {
                own = holder.Get(path + "_east");
                return ReferenceEquals(own, actual);
            }
            return false;
        }
    }
}
