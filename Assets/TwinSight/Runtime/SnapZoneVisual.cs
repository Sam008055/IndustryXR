using UnityEngine;

namespace TwinSight
{
    public sealed class SnapZoneVisual : MonoBehaviour
    {
        public Transform candidate;
        public Renderer[] targetRenderers;
        public float nearDistance = .24f;
        public Color approachColor = new Color(1f, .65f, .08f, .38f);
        public Color readyColor = new Color(.08f, 1f, .35f, .62f);
        public float pulseSpeed = 4.5f;
        public float pulseAmount = .06f;

        Vector3 baseScale;
        MaterialPropertyBlock properties;

        void Awake()
        {
            baseScale = transform.localScale;
            if (targetRenderers == null || targetRenderers.Length == 0)
                targetRenderers = GetComponentsInChildren<Renderer>(true);
            properties = new MaterialPropertyBlock();
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
        }

        void Update()
        {
            float pulse = 1f + Mathf.Sin(Time.time * pulseSpeed) * pulseAmount;
            transform.localScale = baseScale * pulse;
            bool near = candidate && Vector3.Distance(candidate.position, transform.position) <= nearDistance;
            Color color = near ? readyColor : approachColor;
            foreach (var targetRenderer in targetRenderers)
            {
                if (!targetRenderer) continue;
                targetRenderer.GetPropertyBlock(properties);
                properties.SetColor("_Color", color);
                properties.SetColor("_EmissionColor", new Color(color.r, color.g, color.b) * (near ? .8f : .3f));
                targetRenderer.SetPropertyBlock(properties);
            }
        }
    }
}
