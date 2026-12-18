using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XFramework.Tasks;
using UObject = UnityEngine.Object;

namespace XFramework.Resource
{
    /// <summary>
    /// 资源管理器
    /// </summary>
    [ModuleLifecycle(ModuleLifecycle.Persistent)]
    public partial class ResourceManager : MonoGameModuleBase<ResourceManager>
    {
        public const string BuildConfigAssetPath = "Assets/Configs/AssetBundleBuildConfig.asset";
        
        private readonly IResourceLoadHelper m_LoadHelper;      // 实际加载资源的处理器
        private readonly Dictionary<string, string> m_PathMap;  // 资源路径映射
        public bool HasPathMap { get; }
        
        private readonly ResourceInstantiateHelper m_InstantiateHelper;
        private readonly Dictionary<string, UObject> m_ManualResources = new();
        private readonly Dictionary<string, string> m_ManualPoolKeys = new();
        private long m_NextManualResourceId;
        
        public ResourceManager()
        {
#if UNITY_EDITOR
            if (XApplication.Setting.UseABInEditor)
            {
                m_LoadHelper = new AssetBundleLoadHelper();
            }
            else
            {
                m_LoadHelper = new AssetDataBaseLoadHelper();
            }
#else
            m_LoadHelper = new AssetBundleLoadHelper();
#endif
            m_InstantiateHelper = new ResourceInstantiateHelper(this, m_LoadHelper);
            
            var mapInfoPath = "";
            if (File.Exists(mapInfoPath))
            {
                m_PathMap = new Dictionary<string, string>();
                InitPathMapWithText(mapInfoPath);
                HasPathMap = true;
            }
            else
            {
                HasPathMap = false;
            }
        }

        private void InitPathMapWithText(string mapInfoPath)
        {
            string pathMapInfo = File.ReadAllText(mapInfoPath);
            string[] keyValues = pathMapInfo.Split('\n');
            foreach (var item in keyValues)
            {
                string[] keyValue = item.Split(':');
                m_PathMap.Add(keyValue[0], keyValue[1]);
            }
        }

        /// <summary>
        /// 资源路径
        /// </summary>
        public string AssetPath => m_LoadHelper.AssetPath;

        public bool IsAssetExist(string assetName)
        {
            if (!string.IsNullOrEmpty(assetName) && m_ManualResources.ContainsKey(assetName))
            {
                return true;
            }

            return m_LoadHelper.IsAssetExist(assetName);
        }

        /// <summary>
        /// 手动添加资源，加载时优先返回手动添加的资源。
        /// </summary>
        public void AddResource(string key, UObject resource)
        {
            if (string.IsNullOrEmpty(key))
            {
                throw new XFrameworkException("[Resource] manual resource key is null");
            }

            if (resource == null)
            {
                throw new XFrameworkException($"[Resource] manual resource is null. key:{key}");
            }

            if (m_ManualResources.ContainsKey(key))
            {
                throw new XFrameworkException($"[Resource] manual resource key already exists. key:{key}");
            }

            m_ManualResources.Add(key, resource);
            m_ManualPoolKeys.Add(key, $"\0manual:{++m_NextManualResourceId}:{key}");
        }

        /// <summary>
        /// 移除手动添加的资源。不销毁资源对象，也不影响已实例化的对象。
        /// </summary>
        public bool RemoveResource(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            m_ManualPoolKeys.Remove(key);
            return m_ManualResources.Remove(key);
        }

        private string GetPoolKey(string assetName)
        {
            return m_ManualPoolKeys.TryGetValue(assetName, out string poolKey) ? poolKey : assetName;
        }

        private bool TryGetManualResource(string key, out UObject resource)
        {
            return m_ManualResources.TryGetValue(key, out resource);
        }

        private bool IsManualResource(UObject unityObject)
        {
            foreach (UObject resource in m_ManualResources.Values)
            {
                if (resource == unityObject)
                {
                    return true;
                }
            }

            return false;
        }

        #region 资源加载
        
        public T LoadInResources<T>(string assetName) where T : UObject
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }
            assetName = assetName.Split('.')[0];
            return Resources.Load<T>(assetName);
        }
        
        public T[] LoadAllInResources<T>(string path, bool isTopOnly = true) where T : UObject
        {
            path = path.Split('.')[0];
            return Resources.LoadAll<T>(path);
        }
        
        public void LoadAsyncInResources<T>(string assetName, Action<T> callBack) where T : UObject
        {
            LoadAsyncInResources<T>(assetName).ContinueWith(callBack).Forget();
        }
        
        public XAwaitableTask<T> LoadAsyncInResources<T>(string assetName) where T : UObject
        {
            assetName = assetName.Split('.')[0];
            return Resources.LoadAsync(assetName).ToXAwaitableTask<T>();
        }
        
        /// <summary>
        /// Resources 路径片段，路径中包含该片段（如 Assets/Resources/xxx）时走 Resources.Load 加载
        /// </summary>
        private const string kResourcesSegment = "/Resources/";

        /// <summary>
        /// 同步加载资源
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="assetName"></param>
        /// <returns>资源</returns>
        public T Load<T>(string assetName) where T : UObject
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (m_ManualResources.TryGetValue(assetName, out UObject manualResource))
            {
                return manualResource as T;
            }

            // 路径包含 "/Resources/" 时走 Resources.Load（提取 Resources/ 之后的部分，无需后缀）
            int resIdx = assetName.IndexOf(kResourcesSegment, StringComparison.Ordinal);
            if (resIdx >= 0)
            {
                return LoadInResources<T>(assetName.Substring(resIdx + kResourcesSegment.Length));
            }

            assetName = Path2RealPath(assetName);
            return m_LoadHelper.Load<T>(assetName);
        }

        public T LoadSubAsset<T>(string assetName, string subAssetName) where T : UObject
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (string.IsNullOrEmpty(subAssetName))
            {
                throw new XFrameworkException("sub asset name is null");
            }

            assetName = Path2RealPath(assetName);
            return m_LoadHelper.LoadSubAsset<T>(assetName, subAssetName);
        }
        
        /// <summary>
        /// 异步加载资源
        /// </summary>
        /// <param name="assetName">资源名称</param>
        /// <returns>加载任务</returns>
        // public IProgressTask<T> LoadAsync<T>(string assetName) where T : Object
        // {
        //     assetName = Path2RealPath(assetName);
        //     return m_LoadHelper.LoadAsync<T>(assetName);
        // }
        
        public void LoadAsync<T>(string assetName, LoadAssetDelegate<T> callback) where T : UObject
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (m_ManualResources.TryGetValue(assetName, out UObject manualResource))
            {
                T asset = manualResource as T;
                callback(asset != null, asset);
                return;
            }

            int resIdx = assetName.IndexOf(kResourcesSegment, StringComparison.Ordinal);
            if (resIdx >= 0)
            {
                LoadAsyncInResources<T>(assetName.Substring(resIdx + kResourcesSegment.Length), x => callback(x != null, x));
                return;
            }

            m_LoadHelper.LoadAsync<T>(assetName, callback);
        }
        
        public XAwaitableTask<T> LoadAsync<T>(string assetName) where T : UObject
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (m_ManualResources.TryGetValue(assetName, out UObject manualResource))
            {
                var task = new XAwaitableTask<T>();
                task.SetResult(manualResource as T);
                return task;
            }

            int resIdx = assetName.IndexOf(kResourcesSegment, StringComparison.Ordinal);
            if (resIdx >= 0)
            {
                return LoadAsyncInResources<T>(assetName.Substring(resIdx + kResourcesSegment.Length));
            }

            return m_LoadHelper.LoadAsync<T>(assetName);
        }

        public bool PrepareAsset(string assetName)
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (m_ManualResources.ContainsKey(assetName))
            {
                return true;
            }

            assetName = Path2RealPath(assetName);
            return m_LoadHelper.PrepareAsset(assetName);
        }

        public XAwaitableTask<bool> PrepareAssetAsync(string assetName)
        {
            if (string.IsNullOrEmpty(assetName))
            {
                throw new XFrameworkException("load path is null");
            }

            if (m_ManualResources.ContainsKey(assetName))
            {
                var task = new XAwaitableTask<bool>();
                task.SetResult(true);
                return task;
            }

            assetName = Path2RealPath(assetName);
            return m_LoadHelper.PrepareAssetAsync(assetName);
        }

        /// <summary>
        /// 将传入路径转为Assets路径
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        private string Path2RealPath(string path)
        {
            if (HasPathMap)
            {
                if(m_PathMap.TryGetValue(path, out string realPath))
                {
                    return realPath;
                }
                else
                {
                    throw new XFrameworkException($"[Resource] There is no resource which path is {path} or PathMapInfo is obsolete");
                }
            }
            else
            {
                return path;
            }
        }

        #endregion
        
        # region 资源释放
        
        /// <summary>
        /// 释放实例（如果是池化对象则回收到池中）
        /// </summary>
        /// <param name="unityObject">要释放的对象</param>
        public void Release(UObject unityObject)
        {
            if (unityObject == null) return;
            
            if (m_InstantiateHelper.Release(unityObject))
            {
                // 已经被实例化对象池处理了，返回
            }
            else if (!IsManualResource(unityObject))
            {
                // 非池化对象，直接释放
                m_LoadHelper.Release(unityObject);
            }
        }

        # endregion
        
        #region 接口实现

        public override void Shutdown()
        {
            m_InstantiateHelper.Shutdown();
            m_LoadHelper.ReleaseAll();
            m_ManualResources.Clear();
            m_ManualPoolKeys.Clear();
        }

        public override int Priority => 1000;

        public override void Update()
        {
            m_LoadHelper.OnUpdate();
            m_InstantiateHelper.OnUpdate();
        }

        #endregion

    }
}
