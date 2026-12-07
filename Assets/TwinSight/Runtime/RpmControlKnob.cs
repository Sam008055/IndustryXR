using UnityEngine;

namespace TwinSight
{
    public sealed class RpmControlKnob : MachineInteractable
    {
        public MachineSimulation machine;
        public Vector3 localAxis = Vector3.right;
        public float minimumRpm = 10f;
        public float maximumRpm = 90f;
        public float rotationRange = 270f;
        public float pointerSensitivity = .65f;
        public Transform rotatingVisual;

        Quaternion zeroRotation;
        Quaternion visualZeroRotation;
        float normalized;
        Vector3 previousHandVector;

        void Awake()
        {
            zeroRotation = transform.localRotation;
            visualZeroRotation = rotatingVisual ? rotatingVisual.localRotation : Quaternion.identity;
            if (!machine) machine = FindObjectOfType<MachineSimulation>();
            if (machine) normalized = Mathf.InverseLerp(minimumRpm, maximumRpm, machine.operatingRpm);
            ApplyRotation();
        }

        public override void PointerDrag(MachineSimulation simulation, Vector2 screenDelta)
        {
            Adjust((screenDelta.x - screenDelta.y * .15f) * pointerSensitivity / rotationRange, simulation);
        }

        public override void HandBegin(MachineSimulation simulation, Vector3 worldPoint)
        {
            previousHandVector = ProjectHandVector(worldPoint);
        }

        public override void HandMove(MachineSimulation simulation, Vector3 worldPoint)
        {
            Vector3 current = ProjectHandVector(worldPoint);
            Vector3 axis = transform.TransformDirection(localAxis).normalized;
            if (previousHandVector.sqrMagnitude > .001f && current.sqrMagnitude > .001f)
                Adjust(Vector3.SignedAngle(previousHandVector, current, axis) / rotationRange, simulation);
            previousHandVector = current;
        }

        void Adjust(float delta, MachineSimulation simulation)
        {
            normalized = Mathf.Clamp01(normalized + delta);
            ApplyRotation();
            (simulation ? simulation : machine)?.SetRequestedRpm(Mathf.Lerp(minimumRpm, maximumRpm, normalized));
        }

        void ApplyRotation()
        {
            Quaternion turn = Quaternion.AngleAxis(Mathf.Lerp(-rotationRange * .5f, rotationRange * .5f, normalized), localAxis.normalized);
            if (rotatingVisual) rotatingVisual.localRotation = visualZeroRotation * turn;
            else transform.localRotation = zeroRotation * turn;
        }

        Vector3 ProjectHandVector(Vector3 worldPoint)
        {
            Vector3 axis = transform.TransformDirection(localAxis).normalized;
            return Vector3.ProjectOnPlane(worldPoint - transform.position, axis).normalized;
        }
    }
}
