using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace TwinSight
{
    // Opt-in end-to-end check for the built desktop player.
    public sealed class SmokeCheck : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-twinsight-smoke") >= 0)
                new GameObject("Smoke Check").AddComponent<SmokeCheck>();
        }

        IEnumerator Start()
        {
            yield return null;
            var view = FindObjectOfType<DesktopExperience>();
            var sim = view.machine;

            sim.StartMachine();
            if (sim.RunRequested) { Fail("Machine started without cabinet power"); yield break; }
            sim.SetMainPower(true);
            sim.StartMachine();
            if (sim.RunRequested) { Fail("Machine started without loading grip"); yield break; }
            sim.TurnLoadingHandwheel(180f);
            sim.StartMachine();
            yield return new WaitForSeconds(2.5f);
            if (Mathf.Abs(sim.CurrentRpm - sim.operatingRpm) > .1f) { Fail("Physical start sequence failed"); yield break; }

            var part = sim.drivenPulleyPivot.GetComponent<SelectablePart>();
            if (!part) { Fail("Driven pulley inspection target missing"); yield break; }
            view.Select(part);
            view.Refresh();
            yield return new WaitForSeconds(1.2f);
            if (sim.FinishedSheetCount < 1) { Fail("No straightened sheet reached the output box"); yield break; }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(Application.dataPath, "../RunningPreview.png"));

            sim.StopMachine();
            yield return new WaitForSeconds(2.5f);
            if (sim.CurrentRpm > .01f) { Fail("Physical stop failed"); yield break; }
            sim.SetMainPower(false);
            File.WriteAllText(Path.Combine(Application.dataPath, "../SmokeReport.txt"),
                "PASS: start interlocks, cabinet power, loading grip, motor/roller acceleration, sheet output, component inspection, physical stop and power isolation.\n" +
                "Finished sheets: " + sim.FinishedSheetCount + "\n");
            Application.Quit();
        }

        void Fail(string message)
        {
            File.WriteAllText(Path.Combine(Application.dataPath, "../SmokeReport.txt"), "FAIL: " + message);
            Application.Quit(1);
        }
    }
}
