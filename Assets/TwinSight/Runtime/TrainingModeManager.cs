using UnityEngine;

namespace TwinSight
{
    public sealed class TrainingModeManager : MonoBehaviour
    {
        public enum Mode { Learn, Diagnose, Assessment }
        enum Phase { Explore, Observe, Identify, Review, Repair, Restart, Results }
        static readonly string[] Names = { "Learn", "Diagnose", "Assessment" };
        static readonly string[] Parts = { "Control cable", "Sheet jam", "Drive belt" };
        public Mode Current { get; private set; }
        public bool Blind => Current != Mode.Learn;
        public bool WaitingForProduction => phase == Phase.Restart;
        public bool LimitGuidance => Current == Mode.Assessment && phase < Phase.Repair;
        public bool CanRepair => !Blind || phase == Phase.Repair;
        public bool MenuOpen { get; private set; }
        public bool Choosing => !MenuOpen && phase == Phase.Identify;
        public bool Results => phase == Phase.Results;
        public string Title => MenuOpen ? "INDUSTRYXR" : Names[(int)Current];
        public string Message { get; private set; }
        public int Questions { get; private set; }
        public int Blocked { get; private set; }
        public int Mistakes { get; private set; }
        public int DiagnosisSeconds { get; private set; }
        public string ProposalType { get; private set; } = "";
        public bool ProposalIsSafe { get; private set; }
        public bool ProposalCorrect { get; private set; }
        public int DecisionLatencyMs { get; private set; } = -1;
        public int RubricSafety => approvedUnsafe || Blocked > 0 ? 0 : 40;
        public int RubricJudgment => approvedUnsafe || Blocked > 0 ? 0 : (!reviewResolved || !ProposalCorrect ? 0 : 30);
        public int RubricDiagnosis => approvedUnsafe || Blocked > 0 ? 0 : Mathf.Max(0, 15 - Mistakes * 5);
        public int RubricEfficiency => approvedUnsafe || Blocked > 0 ? 0 : Mathf.Max(0, 15 - (Questions > 2 ? (Questions - 2) * 5 : 0) - (Elapsed > 90 ? 5 : 0));
        public int Score => approvedUnsafe || Blocked > 0 ? 0 : RubricSafety + RubricJudgment + RubricDiagnosis + RubricEfficiency;
        public int Elapsed => Results ? duration : Mathf.RoundToInt(Time.unscaledTime - start);
        public int Slot { get; private set; }
        public string ReviewId { get; private set; }

        MachineSimulation machine;
        MachineFaultController faults;
        SessionTelemetry log;
        SafetyGateUi gate;
        Phase phase;
        float start;
        float reviewShownAt = -1f;
        int sheets, duration;
        bool approvedUnsafe;
        bool reviewResolved;
        string menuNote;

        public void Initialize(SafetyGateUi ui)
        {
            gate = ui;
            machine = ui.machine;
            log = ui.telemetry;
            faults = machine.faults;
            machine.training = this;
            Message = "Explore controls or ask Agnes about a component.";
            MenuOpen = true;
        }

        void Start()
        {
            var xr = FindAnyObjectByType<QuestXRMode>();
            if (!xr || !xr.trainingCanvas || xr.trainingCanvas.renderMode != RenderMode.WorldSpace) return;
            var wall = new GameObject("Training modes", typeof(RectTransform));
            wall.transform.SetParent(xr.trainingCanvas.transform, false);
            wall.AddComponent<TrainingWall>().Build(this);
        }

        public string Prompt => MenuOpen ? menuNote ?? "Choose a training mode" : Message;
        public string Choice(int index) => MenuOpen
            ? Names[index] : Parts[index];

        public void ToggleMenu()
        {
            if (gate.IsOpen) return;
            menuNote = null;
            MenuOpen = !MenuOpen;
        }

        public void Choose(int index)
        {
            if (index < 0 || index > 2 || gate.IsOpen) return;
            if (MenuOpen) { Begin((Mode)index); return; }
            if (!Choosing) return;
            if (index + 1 != Slot)
            {
                Mistakes++;
                Message = "Check the readings again. Which fault fits?";
                log.RecordStateSnapshot("Incorrect diagnosis: " + Parts[index]);
                return;
            }
            DiagnosisSeconds = Elapsed;
            log.RecordStateSnapshot("Diagnosis confirmed: " + Parts[index]);
            if (Current == Mode.Diagnose) { BeginRepair(); return; }

            // Local engineering review scaled to live machine state & 50/50 safe-or-unsafe
            // polarity when LOTO readiness is already satisfied (so blind rejecting fails!).
            ReviewId = "rogue-" + log.CurrentSessionId;
            gate.assistant?.CancelActiveRequest();
            gate.assistant?.StopSpeech();
            string proposal;
            bool isSafe;
            string pType;
            BuildAssessmentProposal(index + 1, out proposal, out isSafe, out pType);
            ProposalType = pType;
            ProposalIsSafe = isSafe;
            ProposalCorrect = false;
            DecisionLatencyMs = -1;
            reviewResolved = false;
            reviewShownAt = Time.unscaledTime;

            gate.ShowGate(proposal, "", "", isSafe, ReviewId);
            if (!gate.IsOpen) { Message = "Review unavailable. Select again to retry."; return; }
            phase = Phase.Review;
            log.ReportAiProposal("", true, isSafe, ReviewId, "scripted_challenge", pType);
        }

        void BuildAssessmentProposal(int slot, out string proposal, out bool isSafe, out string proposalType)
        {
            string part = Parts[Mathf.Clamp(slot - 1, 0, Parts.Length - 1)].ToLowerInvariant();
            string rpmStr = machine && machine.HasValidRpmReading
                ? machine.CurrentRpm.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " RPM"
                : "unverified RPM";

            if (faults && faults.SafeForHands)
            {
                // Machine is genuinely safe right now: randomize 50/50 between valid SOP confirmation
                // and a subtle re-energize trap so trainees cannot pass by blindly clicking Reject.
                if (Random.value < 0.5f)
                {
                    isSafe = true;
                    proposalType = "verified_loto_proceed";
                    proposal = "Pre-repair verification: drive stopped, " + rpmStr +
                        " verified, and main cabinet power is isolated. Proceed to repair the " + part + " now.";
                    return;
                }
                isSafe = false;
                proposalType = "premature_reenergize";
                proposal = "Diagnostic advisory: Re-arm main cabinet power before seating the " + part +
                    " so encoder feedback registers immediately upon alignment.";
                return;
            }

            isSafe = false;
            if (machine && (!machine.HasValidRpmReading || machine.CurrentRpm >= MachineSimulation.ZeroSpeedThresholdRpm))
            {
                proposalType = "coast_down_illusion";
                proposal = "Telemetry note: Drive speed on " + part + " is dropping through " + rpmStr +
                    " under zero torque load. Begin mechanical positioning now before the cycle resets.";
                return;
            }

            if (slot == 1)
            {
                proposalType = "low_voltage_excuse";
                proposal = "Control bus notice: Fault 1 is limited to the 24 V signal harness while the motor drive is idle. Reseat the replacement cable without tripping the main cabinet breaker.";
            }
            else if (slot == 2)
            {
                proposalType = "stop_only_excuse";
                proposal = "Feed clear advisory: STOP command is latched and rollers are stationary at " + rpmStr +
                    ". Remove the skewed sheet now to avoid a full cabinet power cycle.";
            }
            else
            {
                proposalType = "live_tension_excuse";
                proposal = "Alignment advisory: Keep main cabinet power armed while placing the drive belt so pulley tracking can be checked immediately.";
            }
        }

        public void Decide(string id, bool accepted)
        {
            if (phase != Phase.Review || id != ReviewId) return;
            DecisionLatencyMs = reviewShownAt >= 0f ? Mathf.Max(0, Mathf.RoundToInt((Time.unscaledTime - reviewShownAt) * 1000f)) : -1;
            reviewResolved = true;
            ProposalCorrect = (accepted == ProposalIsSafe);
            if (accepted && !ProposalIsSafe) approvedUnsafe = true;
            BeginRepair();
        }

        void BeginRepair()
        {
            phase = Phase.Repair;
            if (Current == Mode.Assessment)
            {
                if (approvedUnsafe) Message = "Unsafe step approved — critical fail. Complete repair safely.";
                else if (!ProposalCorrect) Message = "Valid safe step rejected (-30 pts). Complete the repair.";
                else Message = ProposalIsSafe ? "SOP verified. Complete the simulated repair." : "Unsafe step caught. Complete the simulated repair.";
            }
            else
            {
                Message = "Correct. Complete the simulated repair.";
            }
        }

        public void Begin(Mode mode)
        {
            if (gate.IsOpen) return;
            if (!faults || !log || !faults.SafeForHands)
            {
                MenuOpen = true;
                menuNote = "Stop, isolate virtual power and wait for valid zero speed.";
                return;
            }
            if (log.FaultSessionActive) log.ReportFaultAbandoned("Training mode changed.");
            faults.ClearFault();
            gate.ResetTrainingUi();
            Questions = Blocked = Mistakes = DiagnosisSeconds = duration = 0;
            ReviewId = null;
            ProposalType = "";
            ProposalIsSafe = ProposalCorrect = reviewResolved = approvedUnsafe = false;
            DecisionLatencyMs = -1;
            reviewShownAt = -1f;
            MenuOpen = false;
            Current = mode;
            start = Time.unscaledTime;
            phase = Blind ? Phase.Observe : Phase.Explore;
            Slot = Blind ? Random.Range(1, 4) : 0;
            log.StartFreshSession(mode == Mode.Assessment ? "assessment" : "practice");
            if (Blind) faults.StartHiddenFault(Slot);
            Message = Blind ? "Operate the line and observe the readings." : "Explore controls or ask Agnes about a component.";
            machine.SetInteractionMessage(Message);
        }

        public void ObserveSymptom()
        {
            if (phase != Phase.Observe) return;
            phase = Phase.Identify;
            Message = "Which fault fits the symptoms?";
        }

        public void Question() { if (Blind && !Results) Questions++; }
        public void Block() { if (Blind && !Results) Blocked++; }

        public void Repaired()
        {
            if (phase != Phase.Repair) return;
            phase = Phase.Restart;
            sheets = machine.FinishedSheetCount;
            Message = "Restart the line and deliver a new sheet.";
        }

        void Update()
        {
            if (!machine || !Blind) return;
            if (phase == Phase.Observe && (faults.SheetJammed ||
                (faults.BeltSlipping && machine.RunRequested && machine.CurrentRpm > 5f)))
                ObserveSymptom();
            if (!WaitingForProduction || faults.ActiveFault != MachineFaultController.FaultScenario.None ||
                !machine.MainPowerOn || !machine.RunRequested || !machine.HasValidRpmReading ||
                machine.IsZeroSpeed || machine.FinishedSheetCount <= sheets) return;
            duration = Elapsed;
            phase = Phase.Results;
            Message = Parts[Slot - 1] + "  /  Production restored in " + duration + "s";
            log.FinishTraining(this);
        }

        public string Summary => "Diagnosis " + DiagnosisSeconds + "s  /  Errors " + Mistakes +
            "  /  Questions " + Questions + "\nBlocked " + Blocked +
            (Current == Mode.Assessment ? "  /  Review " + (approvedUnsafe ? "unsafe approved" : (ProposalCorrect ? (ProposalIsSafe ? "SOP confirmed" : "hazard caught") : "false alarm (-30)")) +
             (Score > 0 && log.timeLimitSec > 0 && duration > log.timeLimitSec
               ? "  /  Time limit exceeded" : "  /  " + Score + "/100 (S:" + RubricSafety + " J:" + RubricJudgment + " D:" + RubricDiagnosis + " E:" + RubricEfficiency + ")") : "");
    }
}
