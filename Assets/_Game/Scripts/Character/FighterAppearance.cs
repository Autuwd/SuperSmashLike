using System.Collections.Generic;
using UnityEngine;

// ============================================================
// FighterAppearance — 运行时把「配色」套到角色实例上（M17）
// 职责：
//   1. 遍历角色实例身上的所有渲染器，把**角色图集材质**替换成指定配色材质
//   2. 只换图集，不动武器 / 特效 / 护盾 的材质（它们的着色语义不同）
// 架构位置：Character 层（无状态静态工具）
//
// 【为什么可以这样换】
//   Synty PolygonFantasyRivals 的六个角色模型**全部共用同一张角色图集**
//   （FantasyRivals_01_A），官方另外提供了 B/C/D 三套调过色的同图集材质。
//   它们的 UV 布局完全一致，只换材质就能整只角色换色 —— 不需要重做模型、不需要改网格。
//
// 【注意·为什么必须 new 一份材质实例】
//   直接 `renderer.sharedMaterial = palette` 会把**资产本体**挂到实例上；
//   一旦别处（例如另一个玩家用了不同配色）改了它，就会互相污染。
//   官方材质本身不改，所以这里其实可以直接赋 sharedMaterial ——
//   但为了让"每个玩家可以有自己的配色"这件事在将来支持自定义 tint 时仍然成立，
//   统一走 `sharedMaterial = palette`（palette 是共享资产、只读），
//   不做 Instantiate（4 个玩家 × 10 个渲染器 × 每帧都不用改，实例化纯属浪费内存）。
// ============================================================
namespace SuperSmashLike.Core
{
    public static class FighterAppearance
    {
        /// <summary>角色图集材质的名字前缀（Synty 调色板材质都叫 FantasyRivals_01_X）。</summary>
        private static readonly string[] AtlasPrefixes =
        {
            "FantasyRivals_01_",
            "FantasyRivals_02_",
            "FantasyRivals_03_",
            "FantasyRivals_04_",
        };

        /// <summary>
        /// 把 instance 身上所有"角色图集材质"替换成 palette。
        /// palette 为 null 时不做任何事（= 保持该皮肤自带的原始配色）。
        /// 返回被替换的渲染器数量（便于自检打印证据）。
        /// </summary>
        public static int ApplyPalette(GameObject instance, Material palette)
        {
            if (instance == null || palette == null) return 0;

            int replaced = 0;
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;

                // 【注意】用 sharedMaterials 而不是 materials：
                //   materials 会为每个渲染器创建材质副本（内存暴涨），
                //   这里只是"引用换一下"，sharedMaterials 才是正确 API。
                var mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (!IsAtlasMaterial(mats[i])) continue;
                    mats[i] = palette;
                    changed = true;
                }

                if (changed)
                {
                    r.sharedMaterials = mats;
                    replaced++;
                }
            }
            return replaced;
        }

        /// <summary>这个材质是不是"角色图集"材质（决定它该不该被配色替换）。</summary>
        private static bool IsAtlasMaterial(Material m)
        {
            if (m == null) return false;
            string n = m.name;
            for (int i = 0; i < AtlasPrefixes.Length; i++)
                if (n.StartsWith(AtlasPrefixes[i], System.StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// 【给选人页 3D 预览用】把预览实例按 skin + palette 摆好。
        /// 与战斗里走同一套替换逻辑，保证"预览看到的"就是"进战场看到的"。
        /// </summary>
        public static int ApplyForPreview(GameObject instance, Material palette,
                                          out int replaced)
        {
            replaced = ApplyPalette(instance, palette);
            return replaced;
        }
    }
}
