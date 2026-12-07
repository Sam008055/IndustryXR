using UnityEngine;

namespace TwinSight
{
    // Headset-specific OpenXR/XR Hands code calls this bridge. Core machine
    // interactions remain independent of any one headset package.
    public sealed class HandInteractionBridge : MonoBehaviour
    {
        public MachineSimulation machine;
        public MachineInteractable target;

        void Awake()
        {
            if (!machine) machine = FindObjectOfType<MachineSimulation>();
            if (!target) target = GetComponent<MachineInteractable>();
        }

        public void BeginHandInteraction(Vector3 worldPoint) { if (target) target.HandBegin(machine, worldPoint); }
        public void UpdateHandInteraction(Vector3 worldPoint) { if (target) target.HandMove(machine, worldPoint); }
        public void EndHandInteraction(Vector3 worldPoint) { if (target) target.HandEnd(machine, worldPoint); }
    }
}
