using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using XFramework.Resource;

namespace XFramework.Entity
{
    /// <summary>
    /// 逻辑实体的视图句柄组件，持有池化 GameObject 并管理视图协程。
    /// </summary>
    public sealed class EntityViewComponent : LogicEntityComponent
    {
        private readonly List<Coroutine> m_Coroutines = new();

        public EntityViewComponent(GameObject gameObject)
        {
            GameObject = gameObject;
            Transform = gameObject.transform;
        }

        public GameObject GameObject { get; }

        public Transform Transform { get; }

        public string Name
        {
            get => GameObject.name;
            set => GameObject.name = value;
        }

        public bool IsActiveAndEnabled => GameObject.activeInHierarchy;

        public void SetActive(bool active)
        {
            GameObject.SetActive(active);
        }

        public T GetComponent<T>() where T : Component
        {
            return GameObject.GetComponent<T>();
        }

        public T GetComponentInChildren<T>(bool includeInactive = false) where T : Component
        {
            return GameObject.GetComponentInChildren<T>(includeInactive);
        }

        public T[] GetComponentsInChildren<T>(bool includeInactive = false) where T : Component
        {
            return GameObject.GetComponentsInChildren<T>(includeInactive);
        }

        public T AddComponent<T>() where T : Component
        {
            return GameObject.AddComponent<T>();
        }

        public Coroutine StartCoroutine(IEnumerator routine)
        {
            Coroutine coroutine = MonoEvent.Instance.StartCoroutine(routine);
            m_Coroutines.Add(coroutine);
            return coroutine;
        }

        public void StopCoroutine(Coroutine coroutine)
        {
            if (coroutine == null)
            {
                return;
            }

            MonoEvent.Instance.StopCoroutine(coroutine);
            m_Coroutines.Remove(coroutine);
        }

        public void StopAllCoroutines()
        {
            for (int i = 0; i < m_Coroutines.Count; i++)
            {
                if (m_Coroutines[i] != null)
                {
                    MonoEvent.Instance.StopCoroutine(m_Coroutines[i]);
                }
            }

            m_Coroutines.Clear();
        }

        protected override void OnInitialize()
        {
            EntityManager.Instance.RegisterViewOwner(GameObject, Owner);
        }

        protected override void OnEnable()
        {
            GameObject.SetActive(true);
        }

        protected override void OnDisable()
        {
            StopAllCoroutines();
            GameObject.SetActive(false);
        }

        protected override void OnDestroy()
        {
            StopAllCoroutines();
            EntityManager.Instance.UnregisterViewOwner(GameObject, Owner);
            ResourceManager.Instance.Release(GameObject);
        }
    }
}
