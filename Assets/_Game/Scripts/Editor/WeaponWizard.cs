#if UNITY_EDITOR
// ============================================================
// WeaponWizard — 职业武器修正向导
// 职责：
//   ① 程序化生成低多边形长弓（工程内没有弓箭模型，Synty/Quaternius 各包都查过）
//   ② 把射手的"安卡法杖"换成弓、把法师的"小木棍"换成宝石法杖
//
// 【为什么程序化生成】全工程（Synty 全 7 个包 + Quaternius + SimpleFarm）都没有 Bow 模型，
//   只有箭矢（SM_Arrow_01）与远程动画 FBX。与其等外部素材，不如按 Synty 的低多边形风格
//   用代码拉一个弓出来：弓臂按抛物线弯曲 + 弦。顶点数 < 100，风格统一、体积为零。
//
// 【怎么挂】武器在角色预制体里是"右手骨骼的子物体"：
//   Visual/<角色网格>/Root/Hips/Spine_01/.../Hand_R/<武器节点>
//   武器节点的 localRot 固定为 (270,0,0)，网格长轴朝 +Y —— 新武器沿用同一套约定即可对齐。
//
// 菜单：Tools → SuperSmashLike → 职业武器修正/生成弓模型（写入）
//                              /应用到手部（写入）
// ============================================================
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SuperSmashLike.EditorTools
{
    public static class WeaponWizard
    {
        #region 1. 常量

        private const string WeaponDir = "Assets/_Game/Art/Weapon";
        private const string MatDir = "Assets/_Game/Art/Weapon/Materials";
        private const string BowPrefabPath = WeaponDir + "/SM_Wep_Bow_01.prefab";
        private const string BowMeshPath = WeaponDir + "/SM_Wep_Bow_01_Mesh.asset";
        private const string StringMeshPath = WeaponDir + "/SM_Wep_Bow_String_Mesh.asset";
        private const string WoodMatPath = MatDir + "/M_Bow_Wood.mat";
        private const string StringMatPath = MatDir + "/M_Bow_String.mat";
        private const string SyntyShader = "Synty/Generic_Basic";

        // 弓的几何参数（单位：米，与角色 2 米身高同一量纲）
        private const float HalfLen = 0.95f;      // 上下弓臂各 0.95，总长 1.9 ≈ 法杖长度
        private const float GripX = 0.05f;        // 弓梢（离弦）在 x 上的位置
        private const float BellyX = 0.36f;       // 弓背（握把处）在 x 上的位置
        private const int Segments = 14;          // 弓臂分段数

        private static readonly Color WoodColor = new Color(0.42f, 0.26f, 0.13f, 1f);
        private static readonly Color StringColor = new Color(0.88f, 0.86f, 0.80f, 1f);

        // 哪件武器换成什么
        private static readonly string[,] SwapTable =
        {
            // 角色       旧武器节点名                    新武器
            { "Archer", "SM_Wep_AncientQueen_01", BowPrefabPath },
            { "Mage",   "SM_Wep_Mystic_01",       "Assets/Synty/PolygonDungeon/Prefabs/Weapons/SM_Wep_Staff_Gem_01.prefab" },
        };

        #endregion

        #region 2. 菜单

        [MenuItem("Tools/SuperSmashLike/职业武器修正/生成弓模型（写入）", false, 210)]
        private static void MenuBuildBow() { BuildBowPrefab(); }

        [MenuItem("Tools/SuperSmashLike/职业武器修正/应用到手部（写入）", false, 211)]
        private static void MenuSwap() { SwapWeapons(); }

        [MenuItem("Tools/SuperSmashLike/职业武器修正/全部执行（写入）", false, 212)]
        private static void MenuAll() { BuildBowPrefab(); SwapWeapons(); }

        [MenuItem("Tools/SuperSmashLike/职业武器修正/还原原武器（写入）", false, 213)]
        private static void MenuRevert() { RevertWeapons(); }

        #endregion

        #region 3. 生成弓

        private static Material MakeMaterial(string path, string name, Color color)
        {
            EnsureFolder("Assets/_Game/Art", "Weapon");
            EnsureFolder(WeaponDir, "Materials");
            var shader = Shader.Find(SyntyShader);
            if (shader == null) shader = Shader.Find("Standard");
            var mat = new Material(shader) { name = name };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Albedo_Map")) mat.SetTexture("_Albedo_Map", Texture2D.whiteTexture);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.12f);
            if (mat.HasProperty("_Normal_Amount")) mat.SetFloat("_Normal_Amount", 0f);
            if (mat.HasProperty("_Enable_Emission")) mat.SetFloat("_Enable_Emission", 0f);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void BuildBowPrefab()
        {
            EnsureFolder("Assets/_Game/Art", "Weapon");

            var limb = BuildLimbMesh();
            var str = BuildStringMesh();

            AssetDatabase.DeleteAsset(BowMeshPath);
            AssetDatabase.DeleteAsset(StringMeshPath);
            AssetDatabase.CreateAsset(limb, BowMeshPath);
            AssetDatabase.CreateAsset(str, StringMeshPath);

            var wood = MakeMaterial(WoodMatPath, "M_Bow_Wood", WoodColor);
            var sMat = MakeMaterial(StringMatPath, "M_Bow_String", StringColor);

            var root = new GameObject("SM_Wep_Bow_01");
            var limbGo = new GameObject("Limb");
            limbGo.transform.SetParent(root.transform, false);
            limbGo.AddComponent<MeshFilter>().sharedMesh = limb;
            limbGo.AddComponent<MeshRenderer>().sharedMaterial = wood;

            var strGo = new GameObject("String");
            strGo.transform.SetParent(root.transform, false);
            strGo.AddComponent<MeshFilter>().sharedMesh = str;
            strGo.AddComponent<MeshRenderer>().sharedMaterial = sMat;

            PrefabUtility.SaveAsPrefabAsset(root, BowPrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();

            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(BowPrefabPath);
            int vc = 0;
            foreach (var mf in pf.GetComponentsInChildren<MeshFilter>()) vc += mf.sharedMesh.vertexCount;
            Debug.Log($"[WeaponWizard] 弓已生成：{BowPrefabPath}（顶点 {vc}，弓臂段数 {Segments}）");
        }

        /// <summary>
        /// 弓臂：沿 +Y 扫出一段抛物线（t ∈ [-1,1]），x = GripX + (BellyX-GripX)*(1-t²)。
        /// 每段是一个 4 顶点的方截面环，末端收细 —— Synty 风格的低多边形棱面弓。
        /// </summary>
        private static Mesh BuildLimbMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();

            for (int i = 0; i <= Segments; i++)
            {
                float t = (float)i / Segments * 2f - 1f;
                float y = t * HalfLen;
                float x = GripX + (BellyX - GripX) * (1f - t * t);
                float th = Mathf.Lerp(0.070f, 0.022f, Mathf.Abs(t));   // 径向厚度
                float w = Mathf.Lerp(0.090f, 0.034f, Mathf.Abs(t));    // 侧向宽度
                verts.Add(new Vector3(x - th * 0.5f, y, -w * 0.5f));
                verts.Add(new Vector3(x + th * 0.5f, y, -w * 0.5f));
                verts.Add(new Vector3(x + th * 0.5f, y, w * 0.5f));
                verts.Add(new Vector3(x - th * 0.5f, y, w * 0.5f));
            }

            for (int i = 0; i < Segments; i++)
            {
                int a = i * 4, b = (i + 1) * 4;
                for (int k = 0; k < 4; k++)
                {
                    int k2 = (k + 1) % 4;
                    tris.Add(a + k); tris.Add(b + k); tris.Add(b + k2);
                    tris.Add(a + k); tris.Add(b + k2); tris.Add(a + k2);
                }
            }
            // 两端的封口
            tris.Add(0); tris.Add(1); tris.Add(2);
            tris.Add(0); tris.Add(2); tris.Add(3);
            int e = Segments * 4;
            tris.Add(e + 2); tris.Add(e + 1); tris.Add(e + 0);
            tris.Add(e + 3); tris.Add(e + 2); tris.Add(e + 0);

            return Finish("SM_Wep_Bow_01_Mesh", verts, tris);
        }

        /// <summary>弓弦：从下梢到上梢的一条细方柱（比弓臂细一个数量级）</summary>
        private static Mesh BuildStringMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            const float r = 0.011f;
            float y0 = -HalfLen + 0.04f, y1 = HalfLen - 0.04f;
            for (int i = 0; i <= 1; i++)
            {
                float y = i == 0 ? y0 : y1;
                verts.Add(new Vector3(-r, y, -r));
                verts.Add(new Vector3(r, y, -r));
                verts.Add(new Vector3(r, y, r));
                verts.Add(new Vector3(-r, y, r));
            }
            for (int k = 0; k < 4; k++)
            {
                int k2 = (k + 1) % 4;
                tris.Add(k); tris.Add(4 + k); tris.Add(4 + k2);
                tris.Add(k); tris.Add(4 + k2); tris.Add(k2);
            }
            tris.Add(0); tris.Add(1); tris.Add(2);
            tris.Add(0); tris.Add(2); tris.Add(3);
            tris.Add(6); tris.Add(5); tris.Add(4);
            tris.Add(7); tris.Add(6); tris.Add(4);
            return Finish("SM_Wep_Bow_String_Mesh", verts, tris);
        }

        private static Mesh Finish(string name, List<Vector3> verts, List<int> tris)
        {
            var m = new Mesh { name = name };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            var uv = new List<Vector2>(verts.Count);
            for (int i = 0; i < verts.Count; i++) uv.Add(Vector2.zero);   // 统一取色，避免吃到图集杂色
            m.SetUVs(0, uv);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        #endregion

        #region 4. 换武器

        private static void SwapWeapons()
        {
            for (int i = 0; i < SwapTable.GetLength(0); i++)
            {
                string charName = SwapTable[i, 0];
                string oldNode = SwapTable[i, 1];
                string newPrefab = SwapTable[i, 2];
                SwapOne(charName, oldNode, newPrefab);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[WeaponWizard] 武器替换完成。");
        }

        private static void SwapOne(string charName, string oldNodeName, string newPrefabPath)
        {
            string prefabPath = $"Assets/_Game/Prefabs/Fighters/Fighter_{charName}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(newPrefabPath);
            if (src == null)
            {
                Debug.LogWarning($"[WeaponWizard] 找不到新武器 {newPrefabPath}");
                return;
            }

            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Transform old = null;
                foreach (var t in contents.GetComponentsInChildren<Transform>(true))
                    if (t.name == oldNodeName) { old = t; break; }

                if (old == null)
                {
                    // 已经换过了：找出挂在新武器名下的节点，直接返回
                    foreach (var t in contents.GetComponentsInChildren<Transform>(true))
                        if (t.name == src.name) { Debug.Log($"[WeaponWizard] {charName} 已是 {src.name}，跳过。"); return; }
                    Debug.LogWarning($"[WeaponWizard] {charName} 找不到旧武器节点 {oldNodeName}");
                    return;
                }

                var parent = old.parent;
                var lp = old.localPosition;
                var lr = old.localRotation;
                var ls = old.localScale;
                Object.DestroyImmediate(old.gameObject);

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, parent);
                inst.name = src.name;
                inst.transform.localPosition = lp;
                inst.transform.localRotation = lr;
                inst.transform.localScale = ls;

                // 法杖类素材自带网格，长轴不一定朝 +Y，量一下自动对齐到弓/杖的标准长度 1.9
                var mf = inst.GetComponentInChildren<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    float h = mf.sharedMesh.bounds.size.y;
                    if (h > 0.01f)
                    {
                        float k = 1.9f / h;
                        if (k < 0.3f || k > 3f) k = 1f;   // 离谱就不缩放，避免材质/位置爆掉
                        inst.transform.localScale = ls * k;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                Debug.Log($"[WeaponWizard] {charName}：{oldNodeName} → {src.name}（localRot={lr.eulerAngles}）");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>还原成工程原本的武器（Synty Fantasy Rivals 原装）</summary>
        private static void RevertWeapons()
        {
            var map = new Dictionary<string, string>
            {
                { "Archer", "SM_Wep_AncientQueen_01" },
                { "Mage",   "SM_Wep_Mystic_01" },
            };
            foreach (var kv in map)
            {
                string prefabPath = $"Assets/_Game/Prefabs/Fighters/Fighter_{kv.Key}.prefab";
                string meshPath = $"Assets/Synty/PolygonFantasyRivals/Models/{kv.Value}.fbx";
                var contents = PrefabUtility.LoadPrefabContents(prefabPath);

                Transform hand = null;
                foreach (var t in contents.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Hand_R") { hand = t; break; }
                if (hand == null) { PrefabUtility.UnloadPrefabContents(contents); continue; }

                var existing = hand.Find(kv.Value);
                if (existing != null) { PrefabUtility.UnloadPrefabContents(contents); continue; }

                foreach (var t in hand.Cast<Transform>().ToArray()) Object.DestroyImmediate(t.gameObject);

                var go = new GameObject(kv.Value);
                go.transform.SetParent(hand, false);
                go.transform.localRotation = Quaternion.Euler(270f, 0f, 0f);
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (mesh != null)
                {
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Synty/PolygonFantasyRivals/Materials/FantasyRivals_01_A.mat");
                    go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                }
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                PrefabUtility.UnloadPrefabContents(contents);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[WeaponWizard] 已还原原装武器。");
        }

        #endregion

        #region 5. 工具

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{child}"))
                AssetDatabase.CreateFolder(parent, child);
        }

        #endregion
    }
}
#endif
