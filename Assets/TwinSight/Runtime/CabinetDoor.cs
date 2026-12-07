using UnityEngine;

namespace TwinSight
{
    public sealed class CabinetDoor : MachineInteractable
    {
        public bool startsOpen;
        public Vector3 localAxis = Vector3.up;
        public float openAngle = 78f;
        bool isOpen;
        Quaternion closedRotation;
        Quaternion targetRotation;

        void Awake()
        {
            closedRotation = transform.localRotation;
            isOpen = startsOpen;
            targetRotation = closedRotation * Quaternion.AngleAxis(isOpen ? openAngle : 0f, localAxis);
            transform.localRotation = targetRotation;
        }

        public override void PointerDown(MachineSimulation machine)
        {
            isOpen = !isOpen;
            targetRotation = closedRotation * Quaternion.AngleAxis(isOpen ? openAngle : 0f, localAxis);
            machine.SetInteractionMessage(isOpen ? "Electrical cabinet opened." : "Electrical cabinet closed.");
        }

        void Update()
        {
            transform.localRotation = Quaternion.Slerp(transform.localRotation, targetRotation, 1f - Mathf.Exp(-8f * Time.deltaTime));
        }
    }
}
