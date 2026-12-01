using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace XFramework
{
    [CreateAssetMenu(fileName = "XScene", menuName = "XFramework/Scene/XScene")]
    public sealed class XScene : ScriptableObject
    {
        [SerializeField]
        [TextDropdown(typeof(XScene), nameof(GetSceneTypeOptions), false)]
        private string sceneType = XSceneType.MainName;

#if UNITY_EDITOR
        [SerializeField, AssetPath(typeof(SceneAsset))]
#else
        [SerializeField]
#endif
        private string[] scenePaths = Array.Empty<string>();

        public string SceneType => sceneType;
        public IReadOnlyList<string> ScenePaths => scenePaths;

        private static IEnumerable<string> GetSceneTypeOptions()
        {
            return XApplication.Setting.GetSceneTypeNames();
        }
    }
}
