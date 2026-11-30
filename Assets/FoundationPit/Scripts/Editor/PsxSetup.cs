using FoundationPit.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FoundationPit.EditorTools
{
    /// <summary>
    /// PSX 参数在 URP 渲染器的 Psx Post Feature 上（和 fishshop 一样）。
    /// 这个脚本在打开工程时自动把它加到所有 Universal Renderer Data 上（已经有的跳过），
    /// 菜单 FoundationPit → PSX Settings 选中当前用的渲染器，Inspector 里就是全部参数（Post = 降分辨率 / 颜色量化 / 抖色，Surface = 顶点吸附 / 仿射贴图 / UV 量化 / 光照分阶）。
    /// </summary>
    [InitializeOnLoad]
    static class PsxSetup
    {
        static PsxSetup() => EditorApplication.delayCall += () => AddToAll(false);

        [MenuItem("FoundationPit/PSX Settings")]
        static void Select()
        {
            AddToAll(true);
            var data = FindRenderers();
            if (data.Length == 0)
            {
                Debug.LogWarning("[FoundationPit] No Universal Renderer Data found. Is the project using URP?");
                return;
            }
            // 优先选 PC 的渲染器（编辑器默认用的那一档）
            var pick = data[0];
            foreach (var d in data) if (d.name.Contains("PC")) pick = d;
            Selection.activeObject = pick;
            EditorGUIUtility.PingObject(pick);
        }

        [MenuItem("FoundationPit/Add PSX Feature To Renderers")]
        static void AddMenu() => AddToAll(true);

        static UniversalRendererData[] FindRenderers()
        {
            var guids = AssetDatabase.FindAssets("t:UniversalRendererData");
            var list = new UniversalRendererData[guids.Length];
            for (int i = 0; i < guids.Length; i++) list[i] = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guids[i]));
            return list;
        }

        static void AddToAll(bool verbose)
        {
            foreach (var data in FindRenderers())
            {
                if (data == null) continue;
                bool has = false;
                foreach (var f in data.rendererFeatures) if (f is PsxPostFeature) has = true;
                if (has)
                {
                    if (verbose) Debug.Log($"[FoundationPit] {data.name} already has the Psx Post Feature.");
                    continue;
                }
                // 和 URP 自己的 "Add Renderer Feature" 按钮做法一样：子资源 + m_RendererFeatures + m_RendererFeatureMap
                var feature = ScriptableObject.CreateInstance<PsxPostFeature>();
                feature.name = "PsxPostFeature";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId);
                var so = new SerializedObject(data);
                var features = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssets();
                Debug.Log($"[FoundationPit] Added the Psx Post Feature to {data.name}. PSX settings: menu FoundationPit → PSX Settings.");
            }
        }
    }
}
