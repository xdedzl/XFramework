using System;
using System.Collections.Generic;

namespace XFramework.Entity
{
    public class LogicEntity
    {
        public string Id { get; internal set; }

        public string Alias { get; internal set; }

        public IEntityData Data { get; internal set; }

        public EntityViewComponent View => TryGetComponent(out EntityViewComponent view) ? view : null;

        public bool IsValid => EntityManager.Instance.IsEntityValid(Id);

        public virtual void OnCreate() { }

        public virtual void OnViewAttach() { }

        public virtual void OnViewDetach() { }

        public virtual void OnAllocate() { }

        public virtual void OnUpdate() { }

        public virtual void OnRecycle() { }

        public virtual void OnRelease() { }

        public virtual void OnDestroy() { }

        private Dictionary<Type, LogicEntityComponent> m_Components;
        private List<LogicEntityComponent> m_ComponentOrder;
        private List<LogicEntityComponent> m_ComponentUpdateBuffer;
        private bool m_IsDestroying;

        /// <summary>
        /// 创建并挂载无参构造的组件，立即初始化并启用。
        /// </summary>
        public T AddComponent<T>() where T : LogicEntityComponent, new()
        {
            return AddComponent(new T());
        }

        /// <summary>
        /// 挂载已构造的组件，立即初始化并启用。构造参数就是该组件的私有配置。
        /// </summary>
        public T AddComponent<T>(T component) where T : LogicEntityComponent
        {
            ThrowIfDestroying();
            if (component == null)
            {
                throw new ArgumentNullException(nameof(component));
            }

            if (component.HasAttached)
            {
                throw new XFrameworkException($"[Entity] Component instance {component.GetType().FullName} has already been attached and cannot be reused.");
            }

            Type type = component.GetType();
            if (m_Components != null && m_Components.ContainsKey(type))
            {
                throw new XFrameworkException($"[Entity] Entity {Id} already has component {type.FullName}.");
            }

            if (m_Components == null)
            {
                m_Components = new Dictionary<Type, LogicEntityComponent>();
                m_ComponentOrder = new List<LogicEntityComponent>();
            }

            m_Components.Add(type, component);
            m_ComponentOrder.Add(component);
            component.Attach(this);
            component.Enable();
            if (View != null && component is not EntityViewComponent)
            {
                component.NotifyViewAttach();
            }

            return component;
        }

        /// <summary>
        /// 按具体组件类型获取，不存在时抛出异常。
        /// </summary>
        public T GetComponent<T>() where T : LogicEntityComponent
        {
            if (TryGetComponent(out T component))
            {
                return component;
            }

            throw new XFrameworkException($"[Entity] Entity {Id} has no component {typeof(T).FullName}.");
        }

        /// <summary>
        /// 按具体组件类型查询。基类或接口不会匹配其派生组件。
        /// </summary>
        public bool TryGetComponent<T>(out T component) where T : LogicEntityComponent
        {
            component = null;
            if (m_Components != null && m_Components.TryGetValue(typeof(T), out LogicEntityComponent found))
            {
                component = (T)found;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 移除指定组件实例。不是当前实体的组件返回 false。
        /// </summary>
        public bool RemoveComponent(LogicEntityComponent component)
        {
            ThrowIfDestroying();
            if (component == null || !component.IsAttached || m_Components == null)
            {
                return false;
            }

            Type type = component.GetType();
            if (!m_Components.TryGetValue(type, out LogicEntityComponent registered) || registered != component)
            {
                return false;
            }

            if (View != null)
            {
                if (component is EntityViewComponent)
                {
                    NotifyViewDetach();
                }
                else
                {
                    component.NotifyViewDetach();
                }
            }

            if (component.IsEnabled)
            {
                component.Disable();
            }

            component.Detach();
            m_Components.Remove(type);
            m_ComponentOrder.Remove(component);
            return true;
        }

        internal void UpdateComponents()
        {
            if (m_IsDestroying || m_ComponentOrder == null || m_ComponentOrder.Count == 0)
            {
                return;
            }

            if (m_ComponentUpdateBuffer == null)
            {
                m_ComponentUpdateBuffer = new List<LogicEntityComponent>();
            }

            List<LogicEntityComponent> buffer = m_ComponentUpdateBuffer;
            buffer.Clear();
            buffer.AddRange(m_ComponentOrder);
            for (int i = 0; i < buffer.Count; i++)
            {
                if (m_IsDestroying)
                {
                    break;
                }

                LogicEntityComponent component = buffer[i];
                if (!component.IsAttached || !component.IsEnabled)
                {
                    continue;
                }

                if (!m_Components.TryGetValue(component.GetType(), out LogicEntityComponent registered) || registered != component)
                {
                    continue;
                }

                component.Update();
            }

            buffer.Clear();
        }

        internal void BeginDestroy()
        {
            m_IsDestroying = true;
        }

        internal void NotifyViewAttach()
        {
            if (View == null)
            {
                return;
            }

            LogicEntityComponent[] components = m_ComponentOrder != null
                ? m_ComponentOrder.ToArray()
                : Array.Empty<LogicEntityComponent>();
            OnViewAttach();
            for (int i = 0; i < components.Length; i++)
            {
                LogicEntityComponent component = components[i];
                if (component.IsAttached && component is not EntityViewComponent)
                {
                    component.NotifyViewAttach();
                }
            }
        }

        internal void NotifyViewDetach()
        {
            if (View == null)
            {
                return;
            }

            LogicEntityComponent[] components = m_ComponentOrder != null
                ? m_ComponentOrder.ToArray()
                : Array.Empty<LogicEntityComponent>();
            for (int i = 0; i < components.Length; i++)
            {
                LogicEntityComponent component = components[i];
                if (component.IsAttached && component is not EntityViewComponent)
                {
                    component.NotifyViewDetach();
                }
            }

            OnViewDetach();
        }

        internal void DestroyComponents()
        {
            if (m_ComponentOrder != null)
            {
                for (int i = m_ComponentOrder.Count - 1; i >= 0; i--)
                {
                    LogicEntityComponent component = m_ComponentOrder[i];
                    if (component.IsEnabled)
                    {
                        component.Disable();
                    }
                }

                NotifyViewDetach();

                for (int i = m_ComponentOrder.Count - 1; i >= 0; i--)
                {
                    m_ComponentOrder[i].Detach();
                }

                m_ComponentOrder.Clear();
                m_ComponentOrder = null;
                m_Components.Clear();
                m_Components = null;
            }

            if (m_ComponentUpdateBuffer != null)
            {
                m_ComponentUpdateBuffer.Clear();
                m_ComponentUpdateBuffer = null;
            }
        }

        internal void SetComponentEnabled(LogicEntityComponent component, bool enabled)
        {
            ThrowIfDestroying();
            EnsureComponentOwned(component);
            if (component.IsEnabled == enabled)
            {
                return;
            }

            if (enabled)
            {
                component.Enable();
            }
            else
            {
                component.Disable();
            }
        }

        private void EnsureComponentOwned(LogicEntityComponent component)
        {
            if (component == null
                || !component.IsAttached
                || m_Components == null
                || !m_Components.TryGetValue(component.GetType(), out LogicEntityComponent registered)
                || registered != component)
            {
                throw new XFrameworkException($"[Entity] Component {component?.GetType().FullName} is not attached to entity {Id}.");
            }
        }

        private void ThrowIfDestroying()
        {
            if (m_IsDestroying)
            {
                throw new XFrameworkException($"[Entity] Entity {Id} is being destroyed and no longer accepts component lifecycle changes.");
            }
        }
    }

    public abstract class LogicEntity<TData> : LogicEntity where TData : IEntityData
    {
        public new TData Data => (TData)base.Data;
    }
}
