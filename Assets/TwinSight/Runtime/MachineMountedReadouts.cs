using UnityEngine;

namespace TwinSight
{
    public sealed class MachineMountedReadouts : MonoBehaviour
    {
        public MachineSimulation machine;
        public TextMesh rpmText;
        public TextMesh gripText;

        int lastActual = int.MinValue;
        int lastSet = int.MinValue;
        int lastGrip = int.MinValue;

        void Awake()
        {
            if (!machine) machine = GetComponent<MachineSimulation>();
            Refresh(true);
        }

        void Update() { Refresh(false); }

        void Refresh(bool force)
        {
            if (!machine) return;
            int actual = Mathf.RoundToInt(machine.CurrentRpm);
            int requested = Mathf.RoundToInt(machine.RequestedRpm);
            int grip = Mathf.RoundToInt(machine.GripSetting01 * 100f);

            if (rpmText && (force || actual != lastActual || requested != lastSet))
                rpmText.text = "RPM " + actual.ToString("00") + "  SET " + requested.ToString("00");
            if (gripText && (force || grip != lastGrip))
                gripText.text = "GRIP " + grip.ToString("00") + "%";

            lastActual = actual;
            lastSet = requested;
            lastGrip = grip;
        }
    }
}
