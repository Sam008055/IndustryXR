using UnityEngine;

namespace TwinSight
{
    public sealed class LoadingHandwheel : MachineInteractable
    {
        public float sensitivity = 1.35f;
        public Vector3 localAxis = Vector3.right;
        Vector3 previousHandVector;
        public override void PointerDrag(MachineSimulation machine, Vector2 screenDelta)
        {
            machine.TurnLoadingHandwheel((screenDelta.x + screenDelta.y * .25f) * sensitivity);
        }
        public override void HandBegin(MachineSimulation machine, Vector3 worldPoint)
        {
            previousHandVector = Project(worldPoint);
        }
        public override void HandMove(MachineSimulation machine, Vector3 worldPoint)
        {
            Vector3 current = Project(worldPoint);
            Vector3 axis = transform.TransformDirection(localAxis).normalized;
            if (previousHandVector.sqrMagnitude > .001f && current.sqrMagnitude > .001f)
                machine.TurnLoadingHandwheel(Vector3.SignedAngle(previousHandVector, current, axis));
            previousHandVector = current;
        }
        Vector3 Project(Vector3 worldPoint)
        {
            Vector3 axis = transform.TransformDirection(localAxis).normalized;
            return Vector3.ProjectOnPlane(worldPoint - transform.position, axis).normalized;
        }
    }
}
