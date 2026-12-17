using System;
using System.Collections.Generic;
using UnityEngine;
using Upraise.Learning;

namespace HelmetInspection
{
    public sealed partial class TrainingSessionController
    {
        [Serializable] sealed class CapturePractice
        {
            public int stage; // 0 inspection, 1 sweep, 2 intentional loss, 3 recover, 4 close loop, 5 done
            public List<Vector3> samples = new List<Vector3>();
            public int losses;
            public float scanningSeconds, inBandSeconds;
        }

        // Taught band is 25-35 cm; a few centimetres either side still count so hand wobble does not
        // throw the learner out. Recovery accepts a little more, as a real scanner re-locks on known areas.
        const float BandNear = .22f, BandFar = .38f, RecoverNear = .19f, RecoverFar = .42f;
        const float LostFar = .45f;                       // beyond this (or off the shell) tracking is lost
        const float MaxSweepSpeed = .5f;                  // m/s of the aim point on the shell
        const float SampleSpacing = .015f, SampleReach = .08f, RecoverReach = .06f, StartReach = .05f;
        const float LoseSeconds = .6f, RecoverSeconds = .7f, CloseLoopSeconds = 1f;

        public enum CaptureAim { None, OutOfBand, Good }

        CapturePractice capture = new CapturePractice();
        Collider[] captureSurfaces;
        MeshFilter captureShell;
        float captureDwell, captureSampleClock;
        Vector3 previousCapturePoint;
        bool previousCaptureValid;

        public bool CapturePracticeActive => m_Started && !m_Complete && capture.stage > 0;
        public int CaptureStage => capture.stage;
        public Transform CaptureHelmet => inspectedHelmet;
        public IReadOnlyList<Vector3> CaptureSamplesLocal => capture.samples;
        /// <summary>Last aim on the shell (world), for the guide visual.</summary>
        public CaptureAim CaptureAimState { get; private set; }
        public Vector3 CaptureAimPoint { get; private set; }
        public Vector3 CaptureAimNormal { get; private set; }
        /// <summary>0..1 progress of the current hold (lose / recover / close loop).</summary>
        public float CaptureHoldProgress { get; private set; }

        void BeginCapturePractice()
        {
            capture.stage = 1;
            captureSurfaces = inspectedHelmet.GetComponentsInChildren<Collider>();
            captureShell = HelmetShellRaycast.FindShell(inspectedHelmet);
            CaptureGuideVisual.Ensure(this);
            ShowCaptureInstruction();
            LearningSession.CheckpointNow(this);
        }
        void ShowCaptureInstruction()
        {
            string[] text = { "",
                "Inspection recorded. Now practise capture on the helmet. Hold the trigger with the scanner tip 25 to 35 centimetres from the surface. Sweep slowly across neighbouring areas. The distance and recorded area count are on the progress screen.",
                "Surface recorded. Keep the trigger held and aim away from the helmet for one second to deliberately lose tracking.",
                "Tracking lost. Aim back at an area you already captured. Hold steady at the correct distance to recover tracking.",
                "Tracking recovered. Return to the area where you started the sweep and hold steady to close the loop.",
                "Capture practice complete. You maintained distance, recovered tracking and returned to your starting area. The inspected scan remains on hold. Press reset for another attempt." };
            if (objectiveText != null) objectiveText.text = "CAPTURE PRACTICE / " + new[]{"", "STEADY SWEEP", "LOSE TRACKING", "RECOVER TRACKING", "CLOSE LOOP", "COMPLETE"}[capture.stage];
            if (narration != null) narration.PlayPractice("capture_" + capture.stage, text[capture.stage]);
            else if (detailText != null) detailText.text = text[capture.stage];
            if (capture.stage > 0) CaptureGuideVisual.Ensure(this);
        }

        // Where the scanner tip points on the helmet's real shell. Falls back to the helmet's colliders
        // only when the shell mesh cannot be read. No collider, grab, locomotion or rigidbody changes.
        bool AimAtShell(Transform tip, out Vector3 point, out Vector3 normal, out float distance)
        {
            if (captureShell == null) captureShell = HelmetShellRaycast.FindShell(inspectedHelmet);
            if (captureShell != null)
                return HelmetShellRaycast.Raycast(captureShell, tip.position, tip.forward, 1f, out point, out normal, out distance);
            if (captureSurfaces == null) captureSurfaces = inspectedHelmet.GetComponentsInChildren<Collider>();
            var ray = new Ray(tip.position, tip.forward);
            point = normal = default; distance = float.PositiveInfinity;
            foreach (var surface in captureSurfaces)
                if (surface != null && surface.enabled && !surface.isTrigger && surface.Raycast(ray, out var hit, 1f) && hit.distance < distance)
                { point = hit.point; normal = hit.normal; distance = hit.distance; }
            return !float.IsInfinity(distance);
        }

        // A hold builds up while its condition is met and drains twice as fast when it is not, so a
        // single shaky frame no longer throws the learner back to zero.
        void Hold(bool condition, float delta) =>
            captureDwell = Mathf.Max(0f, captureDwell + (condition ? delta : -2f * delta));

        public void SampleCapture(Transform tip, bool pressed, float delta)
        {
            if (!CapturePracticeActive || tip == null) return;
            delta = Mathf.Clamp(delta, 0, .05f);
            bool visible = AimAtShell(tip, out var worldPoint, out var worldNormal, out float distance);
            bool inBand = visible && distance >= BandNear && distance <= BandFar;
            bool recoverBand = visible && distance >= RecoverNear && distance <= RecoverFar;
            bool lost = !visible || distance > LostFar;
            CaptureAimState = !visible ? CaptureAim.None : (capture.stage >= 3 ? recoverBand : inBand) ? CaptureAim.Good : CaptureAim.OutOfBand;
            CaptureAimPoint = worldPoint; CaptureAimNormal = worldNormal;

            // Aiming away needs no trigger: losing tracking is about where the scanner points.
            if (capture.stage == 2)
            {
                Hold(lost, delta);
                CaptureHoldProgress = Mathf.Clamp01(captureDwell / LoseSeconds);
                if (captureDwell >= LoseSeconds) { capture.losses++; AdvanceCapture(3); }
                UpdateCaptureText(visible, distance, worldPoint, float.PositiveInfinity);
                previousCaptureValid = false;
                return;
            }
            if (!pressed)
            {
                Hold(false, delta); previousCaptureValid = false;
                CaptureHoldProgress = capture.stage >= 3 ? Mathf.Clamp01(captureDwell / (capture.stage == 3 ? RecoverSeconds : CloseLoopSeconds)) : 0f;
                UpdateCaptureText(visible, distance, worldPoint, float.PositiveInfinity, triggerUp: true);
                return;
            }

            var point = visible ? inspectedHelmet.InverseTransformPoint(worldPoint) : Vector3.zero;
            // World-scale distances expressed in the helmet's local coordinates also survive repositioning.
            float scale = Mathf.Max(.0001f, Mathf.Abs(inspectedHelmet.lossyScale.x));
            bool steady = !previousCaptureValid || Vector3.Distance(point, previousCapturePoint) * scale <= MaxSweepSpeed * delta + .004f;
            previousCaptureValid = visible; previousCapturePoint = point;
            float nearest = float.PositiveInfinity;
            if (visible) foreach (var sample in capture.samples) nearest = Mathf.Min(nearest, Vector3.Distance(sample, point) * scale);

            if (capture.stage == 1)
            {
                capture.scanningSeconds += delta;
                if (inBand) capture.inBandSeconds += delta;
                captureSampleClock += delta;
                if (inBand && steady && captureSampleClock >= .12f && (capture.samples.Count == 0 || (nearest >= SampleSpacing && nearest <= SampleReach)))
                { capture.samples.Add(point); captureSampleClock = 0; }
                CaptureHoldProgress = 0f;
                if (capture.samples.Count >= 12) AdvanceCapture(2);
            }
            else if (capture.stage == 3)
            {
                Hold(recoverBand && steady && nearest <= RecoverReach, delta);
                CaptureHoldProgress = Mathf.Clamp01(captureDwell / RecoverSeconds);
                if (captureDwell >= RecoverSeconds) AdvanceCapture(4);
            }
            else if (capture.stage == 4)
            {
                bool atStart = visible && capture.samples.Count > 0 && Vector3.Distance(point, capture.samples[0]) * scale <= StartReach;
                Hold(recoverBand && steady && atStart, delta);
                CaptureHoldProgress = Mathf.Clamp01(captureDwell / CloseLoopSeconds);
                if (captureDwell >= CloseLoopSeconds)
                { AdvanceCapture(5); m_Complete = true; if (completionPanel != null) completionPanel.SetActive(true); LearningSession.CheckpointNow(this); }
            }
            UpdateCaptureText(visible, distance, worldPoint, nearest, steady: steady);
        }

        void UpdateCaptureText(bool visible, float distance, Vector3 worldPoint, float nearest, bool steady = true, bool triggerUp = false)
        {
            if (progressText == null) return;
            string distanceText = visible ? $"{distance * 100:0} cm" : "NO SURFACE";
            float scale = Mathf.Max(.0001f, Mathf.Abs(inspectedHelmet.lossyScale.x));
            string hold = $" / HOLD {Mathf.RoundToInt(CaptureHoldProgress * 100)}%";
            string Band(float near, float far) => !visible ? "AIM AT THE HELMET" :
                distance < near ? "MOVE BACK / " + distanceText : distance > far ? "MOVE CLOSER / " + distanceText : null;
            switch (capture.stage)
            {
                case 5: progressText.text = "CAPTURE COMPLETE"; break;
                case 2:
                    progressText.text = !visible || distance > LostFar ? "TRACKING LOST" + hold : "AIM AWAY FROM THE HELMET / " + distanceText;
                    break;
                case 3:
                    progressText.text = triggerUp ? "HOLD THE TRIGGER / AIM AT A GREEN DOT" :
                        Band(RecoverNear, RecoverFar) ?? (nearest > RecoverReach ? "AIM AT A GREEN DOT / " + distanceText :
                        !steady ? "HOLD STILL / " + distanceText : "RECOVERING" + hold);
                    break;
                case 4:
                    var start = capture.samples.Count > 0 ? inspectedHelmet.TransformPoint(capture.samples[0]) : worldPoint;
                    progressText.text = triggerUp ? "HOLD THE TRIGGER / AIM AT THE START DOT" :
                        Band(RecoverNear, RecoverFar) ?? (Vector3.Distance(worldPoint, start) > StartReach ?
                        $"START DOT {Vector3.Distance(worldPoint, start) * 100:0} cm AWAY" : !steady ? "HOLD STILL" : "CLOSING LOOP" + hold);
                    break;
                default:
                    progressText.text = triggerUp ? $"HOLD THE TRIGGER TO SWEEP / {capture.samples.Count}/12" :
                        Band(BandNear, BandFar) ?? (!steady ? "SLOWER / " + distanceText :
                        capture.samples.Count > 0 && nearest > SampleReach ? "CONTINUE FROM THE GREEN DOTS" : $"SWEEP {capture.samples.Count}/12 / {distanceText}");
                    break;
            }
        }

        void AdvanceCapture(int stage)
        { capture.stage = stage; captureDwell = 0; CaptureHoldProgress = 0; previousCaptureValid = false; ShowCaptureInstruction(); LearningSession.CheckpointNow(this); }
    }
}
