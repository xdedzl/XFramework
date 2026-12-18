namespace XFramework.Entity
{
    /// <summary>
    /// 可挂载到 LogicEntity 的独立功能组件。
    /// </summary>
    public abstract class LogicEntityComponent
    {
        private LogicEntity m_Owner;
        private bool m_HasAttached;
        private bool m_IsEnabled;

        /// <summary>
        /// 当前是否仍挂载在实体上。
        /// </summary>
        public bool IsAttached => m_Owner != null;

        /// <summary>
        /// 当前是否启用。只有启用的组件会收到更新。
        /// </summary>
        public bool IsEnabled
        {
            get => m_IsEnabled;
            set
            {
                if (m_Owner == null)
                {
                    throw new XFrameworkException("[Entity] Component is not attached.");
                }

                m_Owner.SetComponentEnabled(this, value);
            }
        }

        /// <summary>
        /// 拥有该组件的实体，解绑后为空。
        /// </summary>
        public LogicEntity Owner => m_Owner;

        internal bool HasAttached => m_HasAttached;

        /// <summary>
        /// 绑定实体后调用一次，此时组件尚未启用。
        /// </summary>
        protected virtual void OnInitialize() { }

        /// <summary>
        /// 组件启用期间轮询。
        /// </summary>
        protected virtual void OnUpdate() { }

        /// <summary>
        /// 初始化完成后以及每次从禁用恢复时调用。
        /// </summary>
        protected virtual void OnEnable() { }

        protected virtual void OnViewAttach() { }

        protected virtual void OnViewDetach() { }

        /// <summary>
        /// 禁用或销毁前调用。
        /// </summary>
        protected virtual void OnDisable() { }

        /// <summary>
        /// 组件被移除或实体销毁时调用一次。
        /// </summary>
        protected virtual void OnDestroy() { }

        internal void Attach(LogicEntity owner)
        {
            m_HasAttached = true;
            m_Owner = owner;
            OnInitialize();
        }

        internal void Update()
        {
            OnUpdate();
        }

        internal void NotifyViewAttach()
        {
            if (!IsAttached)
            {
                return;
            }

            OnViewAttach();
        }

        internal void NotifyViewDetach()
        {
            if (!IsAttached)
            {
                return;
            }

            OnViewDetach();
        }

        internal void Enable()
        {
            m_IsEnabled = true;
            OnEnable();
        }

        internal void Disable()
        {
            m_IsEnabled = false;
            OnDisable();
        }

        internal void Detach()
        {
            OnDestroy();
            m_Owner = null;
        }
    }
}
