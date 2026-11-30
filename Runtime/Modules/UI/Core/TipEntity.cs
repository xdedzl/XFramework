using TMPro;
using UnityEngine;
using XFramework.Entity;

namespace XFramework.UI
{
    public class TipEntity : Entity.Entity
    {
        private const float LifeTime = 0.6f;
        private const float PopTime = 0.12f;
        private const float PopScale = 1.6f;
        private const float FadeTime = 0.2f;
        private const float RiseDistance = 70f;

        private TextMeshProUGUI tmp;
        private float elapsed;
        private float scaleMultiplier = 1f;
        private Color baseColor = Color.white;
        private Vector3 startPosition;
        private bool started;

        public string text
        {
            get
            {
                return tmp.text;
            }
            set
            {
                tmp.text = value;
            }
        }

        public Color color
        {
            get
            {
                return tmp.color;
            }
            set
            {
                baseColor = value;
                tmp.color = value;
            }
        }

        /// <summary>
        /// 飘字基准缩放，1 为模板默认大小
        /// </summary>
        public float scale
        {
            get
            {
                return scaleMultiplier;
            }
            set
            {
                scaleMultiplier = value;
                transform.localScale = Vector3.one * value;
            }
        }

        public override void OnInit()
        {
            tmp = GetComponent<TextMeshProUGUI>();
        }

        public override void OnAllocate(IEntityData entityData)
        {
            gameObject.SetActive(true);
            elapsed = 0f;
            started = false;
        }

        public override void OnRecycle()
        {
            gameObject.SetActive(false);
        }

        public override void OnUpdate()
        {
            base.OnUpdate();

            // 外部在 Allocate 之后才写 position，首帧补抓起点
            if (!started)
            {
                started = true;
                startPosition = transform.position;
            }

            elapsed += Time.unscaledDeltaTime;
            if (elapsed >= LifeTime)
            {
                Recycle();
                return;
            }

            float progress = elapsed / LifeTime;
            transform.position = startPosition + new Vector3(0f, RiseDistance * progress, 0f);
            transform.localScale = Vector3.one * (scaleMultiplier * Mathf.Lerp(PopScale, 1f, Mathf.Clamp01(elapsed / PopTime)));
            float alpha = Mathf.Clamp01((LifeTime - elapsed) / FadeTime);
            tmp.color = new Color(baseColor.r, baseColor.g, baseColor.b, baseColor.a * alpha);
        }
    }
}