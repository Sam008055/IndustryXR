using UnityEngine;

namespace TwinSight
{
    public sealed class MaterialProfileCarrier : MonoBehaviour
    {
        public SheetMaterialProfile profile;
        public void InstallOn(MachineSimulation machine) { if (machine) machine.SetLoadedMaterial(profile); }
    }
}
