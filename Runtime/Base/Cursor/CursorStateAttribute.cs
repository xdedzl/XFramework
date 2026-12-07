using System;
using UnityEngine;

namespace XFramework
{
    /// <summary>
    /// 光标状态特性，用于流程或面板声明打开期间的鼠标可见性与锁定模式。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class CursorStateAttribute : Attribute
    {
        public CursorStateAttribute(CursorLockMode lockMode, bool visible = true)
        {
            LockMode = lockMode;
            Visible = visible;
        }

        public CursorLockMode LockMode { get; }
        public bool Visible { get; }
    }
}
