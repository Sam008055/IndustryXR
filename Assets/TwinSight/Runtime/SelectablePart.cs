using UnityEngine;

namespace TwinSight
{
    public sealed class SelectablePart : MonoBehaviour
    {
        public string partName;
        [TextArea] public string description;
        public string assembly;
        public enum Reading { Static, Motor, Driven, Belt, Feed, Roller, Press, Power, Handwheel, Output }
        public Reading reading;
        MaterialPropertyBlock block;
        public void Highlight(bool enabled)
        {
            if(block==null) block=new MaterialPropertyBlock();
            foreach(var renderer in GetComponentsInChildren<Renderer>())
            {
                if(!enabled) { renderer.SetPropertyBlock(null); continue; }
                block.Clear(); block.SetColor("_Color",new Color(1f,.72f,.16f));
                block.SetColor("_EmissionColor",new Color(.18f,.09f,0)); renderer.SetPropertyBlock(block);
            }
        }
        public string LiveStatus(MachineSimulation machine)
        {
            switch(reading)
            {
                case Reading.Motor:return "MOTOR SHAFT  " + machine.CurrentRpm.ToString("F1") + " RPM";
                case Reading.Driven:return "DRIVEN PULLEY  " + machine.DrivenRpm.ToString("F1") + " RPM";
                case Reading.Belt:return "Belt drive · ratio 0.346 : 1 · " + machine.State.ToLowerInvariant();
                case Reading.Feed:return "Coil feed · grip " + Mathf.RoundToInt(machine.GripSetting01*100f) + "% · " + machine.State.ToLowerInvariant();
                case Reading.Roller:return "STRAIGHTENING ROLLER  " + machine.DrivenRpm.ToString("F1") + " RPM";
                case Reading.Press:return "FINISHING HEAD  " + (machine.RunRequested ? "CYCLING" : "AT REST");
                case Reading.Power:return "CABINET POWER  " + (machine.MainPowerOn ? "ON" : "ISOLATED");
                case Reading.Handwheel:return "LOADING GRIP  " + Mathf.RoundToInt(machine.GripSetting01*100f) + "%";
                case Reading.Output:return "STRAIGHTENED SHEETS  " + machine.FinishedSheetCount;
                default:return "Stationary component · " + machine.State.ToLowerInvariant();
            }
        }
    }
}
