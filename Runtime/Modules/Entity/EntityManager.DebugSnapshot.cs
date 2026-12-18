using System;
using System.Collections.Generic;
using UnityEngine;

namespace XFramework.Entity
{
    /// <summary>
    /// EntityManager runtime snapshot for editor debugging.
    /// </summary>
    public readonly struct EntityManagerDebugSnapshot
    {
        public EntityManagerDebugSnapshot(IReadOnlyList<EntityContainerDebugSnapshot> containers, IReadOnlyList<EntityDebugSnapshot> entities, int aliasCount)
        {
            Containers = containers ?? Array.Empty<EntityContainerDebugSnapshot>();
            Entities = entities ?? Array.Empty<EntityDebugSnapshot>();
            AliasCount = aliasCount;
        }

        public IReadOnlyList<EntityContainerDebugSnapshot> Containers { get; }
        public IReadOnlyList<EntityDebugSnapshot> Entities { get; }
        public int AliasCount { get; }
    }

    /// <summary>
    /// Runtime container state excluding recycled entities.
    /// </summary>
    public readonly struct EntityContainerDebugSnapshot
    {
        public EntityContainerDebugSnapshot(string name, Type entityType, GameObject template, int activeEntityCount)
        {
            Name = name ?? string.Empty;
            EntityType = entityType;
            Template = template;
            ActiveEntityCount = activeEntityCount;
        }

        public string Name { get; }
        public Type EntityType { get; }
        public GameObject Template { get; }
        public int ActiveEntityCount { get; }
    }

    /// <summary>
    /// Runtime entity state while the entity is still registered in EntityManager.
    /// </summary>
    public readonly struct EntityDebugSnapshot
    {
        public EntityDebugSnapshot(LogicEntity logic)
        {
            Logic = logic;
            EntityViewComponent view = logic?.View;
            GameObject = view != null ? view.GameObject : null;
            Id = logic?.Id ?? string.Empty;
            ContainerName = logic != null ? logic.GetType().Name : string.Empty;
            Alias = logic?.Alias ?? string.Empty;
            LogicType = logic?.GetType();
            DataType = logic?.Data?.GetType();
            Name = GameObject != null ? GameObject.name : string.Empty;
            ActiveSelf = GameObject != null && GameObject.activeSelf;
            ActiveInHierarchy = GameObject != null && GameObject.activeInHierarchy;
            SceneName = GameObject != null && GameObject.scene.IsValid() ? GameObject.scene.name : string.Empty;
        }

        public LogicEntity Logic { get; }
        public GameObject GameObject { get; }
        public string Id { get; }
        public string ContainerName { get; }
        public string Alias { get; }
        public Type LogicType { get; }
        public Type DataType { get; }
        public string Name { get; }
        public bool ActiveSelf { get; }
        public bool ActiveInHierarchy { get; }
        public string SceneName { get; }
    }

    public partial class EntityManager
    {
        /// <summary>
        /// Gets a read-only editor debug snapshot of currently valid entities.
        /// </summary>
        public EntityManagerDebugSnapshot GetDebugSnapshot()
        {
            var containerCounts = new Dictionary<Type, int>();
            var entities = new List<EntityDebugSnapshot>(m_LogicEntityDic.Count);
            foreach (LogicEntity logic in m_LogicEntityDic.Values)
            {
                if (!IsDebugLogicValid(logic))
                {
                    continue;
                }

                entities.Add(new EntityDebugSnapshot(logic));
                Type logicType = logic.GetType();
                containerCounts.TryGetValue(logicType, out int count);
                containerCounts[logicType] = count + 1;
            }

            var containers = new List<EntityContainerDebugSnapshot>(containerCounts.Count);
            foreach (KeyValuePair<Type, int> pair in containerCounts)
            {
                containers.Add(new EntityContainerDebugSnapshot(pair.Key.Name, pair.Key, null, pair.Value));
            }

            containers.Sort(CompareContainerSnapshots);
            entities.Sort(CompareEntitySnapshots);
            return new EntityManagerDebugSnapshot(containers, entities, m_EntityAliasDic.Count);
        }

        private bool IsDebugLogicValid(LogicEntity logic)
        {
            if (logic == null
                || string.IsNullOrEmpty(logic.Id)
                || !m_LogicEntityDic.TryGetValue(logic.Id, out LogicEntity registeredLogic)
                || registeredLogic != logic)
            {
                return false;
            }

            EntityViewComponent view = logic.View;
            return view == null || (view.Owner == logic && view.GameObject != null);
        }

        private static int CompareContainerSnapshots(EntityContainerDebugSnapshot left, EntityContainerDebugSnapshot right)
        {
            return string.Compare(left.Name, right.Name, StringComparison.Ordinal);
        }

        private static int CompareEntitySnapshots(EntityDebugSnapshot left, EntityDebugSnapshot right)
        {
            int containerResult = string.Compare(left.ContainerName, right.ContainerName, StringComparison.Ordinal);
            if (containerResult != 0)
            {
                return containerResult;
            }

            int nameResult = string.Compare(left.Name, right.Name, StringComparison.Ordinal);
            return nameResult != 0
                ? nameResult
                : string.Compare(left.Id, right.Id, StringComparison.Ordinal);
        }
    }
}
