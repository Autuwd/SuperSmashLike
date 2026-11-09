using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using SuperSmashLike.Core;

// ============================================================
// VfxSetupWizard — M10-D1 一键装配战斗特效
// 做的事：
//   1. 生成两个材质：M_HitFlash（Unlit/Color 纯白，用于命中闪白）、
//      M_KnockbackTrail（Alpha Blended 暖色，用于击飞拖尾）
//   2. 在当前场景挂 [VfxManager] 并赋值 4 个 FX 预制体与两个材质
//   3. 保存场景（菜单调用时）
// 用法：
//   菜单 Tools/SuperSmashLike/41. Setup VFX (M10-D1)
//   批处理 -executeMethod SuperSmashLike.EditorTools.VfxSetupWizard.SetupAndSave
// 【注意】幂等：重复执行只会刷新赋值，不会重复建对象/材质
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class VfxSetupWizard
    {
        private const string FxDir = "Assets/_Game/Prefabs/Effects";
        private const string MatDir = "Assets/_Game/Art/VFX";
        private const string FlashMatPath = MatDir + "/M_HitFlash.mat";
        private const string TrailMatPath = MatDir + "/M_KnockbackTrail.mat";

        [MenuItem("Tools/SuperSmashLike/41. Setup VFX (M10-D1)", false, 41)]
        private static void SetupMenu()
        {
            Setup(true);
        }

        // 批处理入口（-executeMethod 只能调用无参/单 string 的静态方法）
        public static void SetupAndSave()
        {
            Setup(true);
        }

        public static void Setup(bool saveScene)
        {
            EnsureFolder(MatDir);

            // 1. 材质
            Material flashMat = EnsureMaterial(FlashMatPath, "Unlit/Color", Color.white, "_Color");
            Material trailMat = EnsureTrailMaterial();

            // 2. VfxManager 场景对象
            VfxManager mgr = Object.FindObjectOfType<VfxManager>(true);
            if (mgr == null)
            {
                var go = new GameObject("[VfxManager]");
                mgr = go.AddComponent<VfxManager>();
                Undo.RegisterCreatedObjectUndo(go, "Create VfxManager");
                Debug.Log("[VFX] 已创建 [VfxManager] 场景对象");
            }

            // 3. 特效预制体赋值（分级 + 防御/击杀）
            mgr.hitLightFx = LoadFx("FX_Sparks_01");
            mgr.hitMediumFx = LoadFx("FX_Sparkles");
            mgr.hitHeavyFx = LoadFx("FX_Small_Energy_Soft_01");
            mgr.shieldHitFx = LoadFx("FX_Sparks_01");
            mgr.shieldBreakFx = LoadFx("FX_Small_Energy_Soft_01");
            mgr.parryFx = LoadFx("FX_Sparkles");
            mgr.koFx = LoadFx("FX_Small_Energy_Soft_01");
            mgr.hitFlashMaterial = flashMat;
            mgr.trailMaterial = trailMat;
            EditorUtility.SetDirty(mgr);

            // 4. 保存
            if (saveScene)
            {
                EditorSceneManager.MarkSceneDirty(mgr.gameObject.scene);
                EditorSceneManager.SaveOpenScenes();
            }

            Debug.Log($"[VFX] 装配完成：Light={Name(mgr.hitLightFx)} Medium={Name(mgr.hitMediumFx)} " +
                      $"Heavy={Name(mgr.hitHeavyFx)} KO={Name(mgr.koFx)} Flash={(flashMat != null)} Trail={(trailMat != null)}");
        }

        #region 私有工具

        private static GameObject LoadFx(string prefabName)
        {
            string path = $"{FxDir}/{prefabName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) Debug.LogWarning($"[VFX] 找不到特效预制体：{path}");
            return prefab;
        }

        private static string Name(GameObject go) => go != null ? go.name : "<null>";

        private static Material EnsureMaterial(string path, string shaderName, Color color, string colorProp)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[VFX] 找不到着色器 {shaderName}，材质将保持原样：{path}");
                return AssetDatabase.LoadAssetAtPath<Material>(path);
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (mat.HasProperty(colorProp)) mat.SetColor(colorProp, color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 拖尾材质：优先 Legacy Alpha Blended（内置管线自带），找不到退回 Particles/Standard Unlit
        private static Material EnsureTrailMaterial()
        {
            Color tint = new Color(1f, 0.72f, 0.25f, 0.85f);   // 暖金色

            var mat = AssetDatabase.LoadAssetAtPath<Material>(TrailMatPath);
            if (mat == null) mat = new Material(Shader.Find("Legacy Shaders/Particles/Alpha Blended"));

            if (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
            {
                var fallback = Shader.Find("Particles/Standard Unlit");
                if (fallback == null) fallback = Shader.Find("Sprites/Default");
                if (fallback != null) mat.shader = fallback;
            }

            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);

            if (AssetDatabase.LoadAssetAtPath<Material>(TrailMatPath) == null)
                AssetDatabase.CreateAsset(mat, TrailMatPath);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            string parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            if (!string.IsNullOrEmpty(parent)) AssetDatabase.CreateFolder(parent, leaf);
        }

        #endregion
    }
}
