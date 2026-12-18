using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using XFramework.Resource;

namespace XFramework.Entity
{
    /// <summary>
    /// 实体管理器
    /// </summary>
    [ModuleLifecycle(ModuleLifecycle.RuntimePersistent)]
    public partial class EntityManager : MonoGameModuleBase<EntityManager>
    {
        private readonly Dictionary<string, LogicEntity> m_LogicEntityDic = new();
        private readonly Dictionary<string, LogicEntity> m_EntityAliasDic = new();
        private readonly Dictionary<int, LogicEntity> m_ViewOwners = new();
        private readonly List<LogicEntity> m_LogicUpdateBuffer = new();

        #region 增删改

        // 无 resourceKey：纯逻辑，不挂 EntityViewComponent

        public TLogic Allocate<TLogic>() where TLogic : LogicEntity, new()
        {
            return Allocate(null, typeof(TLogic), null, null, default, default, null) as TLogic;
        }

        public TLogic Allocate<TLogic>(IEntityData data, string alias = null) where TLogic : LogicEntity, new()
        {
            return Allocate(null, typeof(TLogic), alias, data, default, default, null) as TLogic;
        }

        public TLogic Allocate<TLogic>(Type logicType) where TLogic : LogicEntity
        {
            return Allocate(null, logicType, null, null, default, default, null) as TLogic;
        }

        public TLogic Allocate<TLogic>(Type logicType, IEntityData data, string alias = null) where TLogic : LogicEntity
        {
            return Allocate(null, logicType, alias, data, default, default, null) as TLogic;
        }

        public LogicEntity Allocate(Type logicType)
        {
            return Allocate(null, logicType, null, null, default, default, null);
        }

        public LogicEntity Allocate(Type logicType, IEntityData data, string alias = null)
        {
            return Allocate(null, logicType, alias, data, default, default, null);
        }

        // 有 resourceKey：实例化视图并自动挂载 EntityViewComponent

        public TLogic Allocate<TLogic>(string resourceKey, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null) where TLogic : LogicEntity, new()
        {
            return Allocate(resourceKey, typeof(TLogic), alias, null, pos, quaternion, parent) as TLogic;
        }

        public TLogic Allocate<TLogic>(string resourceKey, IEntityData data, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null) where TLogic : LogicEntity, new()
        {
            return Allocate(resourceKey, typeof(TLogic), alias, data, pos, quaternion, parent) as TLogic;
        }

        public TLogic Allocate<TLogic>(Type logicType, string resourceKey, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null) where TLogic : LogicEntity
        {
            return Allocate(resourceKey, logicType, alias, null, pos, quaternion, parent) as TLogic;
        }

        public TLogic Allocate<TLogic>(Type logicType, string resourceKey, IEntityData data, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null) where TLogic : LogicEntity
        {
            return Allocate(resourceKey, logicType, alias, data, pos, quaternion, parent) as TLogic;
        }

        public LogicEntity Allocate(Type logicType, string resourceKey, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null)
        {
            return Allocate(resourceKey, logicType, alias, null, pos, quaternion, parent);
        }

        public LogicEntity Allocate(Type logicType, string resourceKey, IEntityData data, Vector3 pos = default, Quaternion quaternion = default, Transform parent = null, string alias = null)
        {
            return Allocate(resourceKey, logicType, alias, data, pos, quaternion, parent);
        }

        private LogicEntity Allocate(string resourceKey, Type logicType, string alias, IEntityData entityData, Vector3 pos, Quaternion quaternion, Transform parent)
        {
            LogicEntity logic;
            if (!string.IsNullOrEmpty(resourceKey))
            {
                GameObject gameObject = ResourceManager.Instance.InstantiateByPool<GameObject>(resourceKey, pos, quaternion, parent);
                if (gameObject == null)
                {
                    throw new XFrameworkException($"[EntityError] resource instantiate failed. resourceKey:{resourceKey}");
                }
                
                logic = CreateLogic(logicType, alias, entityData);
                EntityViewComponent view = new EntityViewComponent(gameObject);
                view.Name = logic.GetType().Name;
                    logic.AddComponent(view);
                    logic.NotifyViewAttach();
                }
            else
            {
                logic = CreateLogic(logicType, alias, entityData);
            }

            logic.OnAllocate();
            return logic;
        }

        public bool Recycle(LogicEntity logic)
        {
            if (!IsRegisteredLogic(logic))
            {
                return false;
            }

            logic.OnRecycle();
            logic.OnRelease();
            DestroyLogic(logic);
            return true;
        }

        public bool Recycle(string id)
        {
            return !string.IsNullOrEmpty(id) && m_LogicEntityDic.TryGetValue(id, out LogicEntity logic) && Recycle(logic);
        }

        public void RecycleAll<TLogic>() where TLogic : LogicEntity
        {
            RecycleAll(typeof(TLogic));
        }

        public void RecycleAll(Type logicType)
        {
            if (logicType is null)
            {
                return;
            }

            LogicEntity[] logics = m_LogicEntityDic.Values.Where(logic => logic.GetType() == logicType).ToArray();
            foreach (LogicEntity logic in logics)
            {
                Recycle(logic);
            }
        }

        public void RecycleAll()
        {
            foreach (LogicEntity logic in m_LogicEntityDic.Values.ToList())
            {
                Recycle(logic);
            }
        }

        #endregion

        #region 查

        public bool IsEntityValid(string id)
        {
            return !string.IsNullOrEmpty(id) && m_LogicEntityDic.ContainsKey(id);
        }

        public bool IsEntityAliasValid(string alias)
        {
            return !string.IsNullOrEmpty(alias) && m_EntityAliasDic.ContainsKey(alias);
        }

        public LogicEntity GetLogicEntityInParent(Component component)
        {
            if (component == null)
            {
                return null;
            }

            Transform current = component.transform;
            while (current != null)
            {
                if (m_ViewOwners.TryGetValue(current.gameObject.GetInstanceID(), out LogicEntity logic))
                {
                    return logic;
                }

                current = current.parent;
            }

            return null;
        }

        public LogicEntity GetLogicEntity(string entityId)
        {
            if (!string.IsNullOrEmpty(entityId) && m_LogicEntityDic.TryGetValue(entityId, out LogicEntity logic))
            {
                return logic;
            }

            throw new XFrameworkException($"[Entity] There is no logic entity with an id of {entityId}");
        }

        public TLogic GetLogicEntity<TLogic>(string entityId) where TLogic : LogicEntity
        {
            LogicEntity logic = GetLogicEntity(entityId);
            if (logic is TLogic typedLogic)
            {
                return typedLogic;
            }

            throw new XFrameworkException($"[Entity] logic entity type mismatch. id:{entityId}, expectedType:{typeof(TLogic).FullName}, actualType:{logic.GetType().FullName}");
        }

        public bool TryGetLogicEntity(string entityId, out LogicEntity logic)
        {
            logic = null;
            return !string.IsNullOrEmpty(entityId) && m_LogicEntityDic.TryGetValue(entityId, out logic);
        }

        public LogicEntity GetLogicEntityByAlias(string alias)
        {
            if (TryGetLogicEntityByAlias(alias, out LogicEntity logic))
            {
                return logic;
            }

            throw new XFrameworkException($"[Entity] There is no logic entity with an alias of {alias}");
        }

        public bool TryGetLogicEntityByAlias(string alias, out LogicEntity logic)
        {
            logic = null;
            return !string.IsNullOrEmpty(alias) && m_EntityAliasDic.TryGetValue(alias, out logic);
        }

        public LogicEntity[] GetLogicEntities(Type logicType)
        {
            if (logicType is null)
            {
                return Array.Empty<LogicEntity>();
            }

            return m_LogicEntityDic.Values.Where(logic => logic.GetType() == logicType).ToArray();
        }

        #endregion

        #region 接口实现

        public override int Priority => 10000;

        public override void Shutdown()
        {
            RecycleAll();
            m_LogicEntityDic.Clear();
            m_EntityAliasDic.Clear();
            m_ViewOwners.Clear();
        }

        public override void Update()
        {
            m_LogicUpdateBuffer.Clear();
            m_LogicUpdateBuffer.AddRange(m_LogicEntityDic.Values);
            foreach (LogicEntity logic in m_LogicUpdateBuffer)
            {
                if (m_LogicEntityDic.ContainsValue(logic))
                {
                    logic.OnUpdate();
                    logic.UpdateComponents();
                }
            }
        }

        #endregion

        #region Logic 生命周期

        private LogicEntity CreateLogic(Type logicType, string alias, IEntityData entityData)
        {
            ValidateLogicType(logicType);
            LogicEntity logic = Activator.CreateInstance(logicType) as LogicEntity;
            logic.Id = Guid.NewGuid().ToString();
            logic.Data = entityData;
            if (!string.IsNullOrEmpty(alias) && m_EntityAliasDic.ContainsKey(alias))
            {
                throw new XFrameworkException($"[EntityError] alias is already occupied. Alias {alias}");
            }

            logic.Alias = string.IsNullOrEmpty(alias) ? null : alias;
            m_LogicEntityDic.Add(logic.Id, logic);
            if (logic.Alias != null)
            {
                m_EntityAliasDic.Add(logic.Alias, logic);
            }

            try
            {
                logic.OnCreate();
                return logic;
            }
            catch
            {
                logic.BeginDestroy();
                m_LogicEntityDic.Remove(logic.Id);
                if (!string.IsNullOrEmpty(logic.Alias))
                {
                    m_EntityAliasDic.Remove(logic.Alias);
                }

                logic.Alias = null;
                logic.DestroyComponents();
                throw;
            }
        }

        private void DestroyLogic(LogicEntity logic)
        {
            logic.BeginDestroy();
            m_LogicEntityDic.Remove(logic.Id);
            if (!string.IsNullOrEmpty(logic.Alias))
            {
                m_EntityAliasDic.Remove(logic.Alias);
            }

            logic.Alias = null;
            logic.OnDestroy();
            logic.DestroyComponents();
        }

        private static void ValidateLogicType(Type logicType)
        {
            if (logicType == null)
            {
                throw new XFrameworkException("[EntityError] logic type is null");
            }

            if (!typeof(LogicEntity).IsAssignableFrom(logicType) || logicType.IsAbstract)
            {
                throw new XFrameworkException($"[EntityError] logic type must be a non-abstract LogicEntity subtype. type:{logicType.FullName}");
            }
        }

        private bool IsRegisteredLogic(LogicEntity logic)
        {
            return logic != null
                && !string.IsNullOrEmpty(logic.Id)
                && m_LogicEntityDic.TryGetValue(logic.Id, out LogicEntity registeredLogic)
                && registeredLogic == logic;
        }

        internal void RegisterViewOwner(GameObject gameObject, LogicEntity logic)
        {
            m_ViewOwners.Add(gameObject.GetInstanceID(), logic);
        }

        internal void UnregisterViewOwner(GameObject gameObject, LogicEntity logic)
        {
            int instanceId = gameObject.GetInstanceID();
            if (m_ViewOwners.TryGetValue(instanceId, out LogicEntity owner) && owner == logic)
            {
                m_ViewOwners.Remove(instanceId);
            }
        }

        #endregion
    }
}
