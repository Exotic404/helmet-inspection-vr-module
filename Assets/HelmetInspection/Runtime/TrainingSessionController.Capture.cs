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
        CapturePractice capture = new CapturePractice();
        Collider[] captureSurfaces;
        float captureDwell, captureSampleClock;
        Vector3 previousCapturePoint;
        bool previousCaptureValid;
        public bool CapturePracticeActive => m_Started && !m_Complete && capture.stage > 0;
        void BeginCapturePractice()
        {
            capture.stage = 1;
            captureSurfaces = inspectedHelmet.GetComponentsInChildren<Collider>();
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
        }
        // Read existing colliders only. No collider, grab, locomotion or rigidbody changes.
        public void SampleCapture(Transform tip, bool pressed, float delta)
        {
            if (!CapturePracticeActive || tip == null) return;
            if (!pressed) { captureDwell = 0; previousCaptureValid = false; return; }
            delta = Mathf.Clamp(delta, 0, .05f);
            if (captureSurfaces == null) captureSurfaces = inspectedHelmet.GetComponentsInChildren<Collider>();
            var ray = new Ray(tip.position, tip.forward); RaycastHit closest = default;
            float distance = float.PositiveInfinity;
            foreach (var surface in captureSurfaces)
                if (surface != null && surface.enabled && !surface.isTrigger && surface.Raycast(ray, out var hit, 1f) && hit.distance < distance)
                { closest = hit; distance = hit.distance; }
            bool visible = !float.IsInfinity(distance), inBand = visible && distance >= .25f && distance <= .35f;
            var point = visible ? inspectedHelmet.InverseTransformPoint(closest.point) : Vector3.zero;
            // World-scale distances expressed in the helmet's local coordinates also survive repositioning.
            float scale = Mathf.Max(.0001f, Mathf.Abs(inspectedHelmet.lossyScale.x));
            bool steady = !previousCaptureValid || Vector3.Distance(point, previousCapturePoint) * scale <= .35f * delta + .003f;
            previousCaptureValid = visible; previousCapturePoint = point;
            float nearest = float.PositiveInfinity;
            foreach (var sample in capture.samples) nearest = Mathf.Min(nearest, Vector3.Distance(sample, point) * scale);
            if (capture.stage == 1)
            {
                capture.scanningSeconds += delta;
                if (inBand) capture.inBandSeconds += delta;
                captureSampleClock += delta;
                if (inBand && steady && captureSampleClock >= .12f && (capture.samples.Count == 0 || (nearest >= .015f && nearest <= .06f)))
                { capture.samples.Add(point); captureSampleClock = 0; }
                if (capture.samples.Count >= 12) AdvanceCapture(2);
            }
            else if (capture.stage == 2)
            { captureDwell = !visible ? captureDwell + delta : 0; if (captureDwell >= 1) { capture.losses++; AdvanceCapture(3); } }
            else if (capture.stage == 3)
            { captureDwell = inBand && steady && nearest <= .04f ? captureDwell + delta : 0; if (captureDwell >= 1) AdvanceCapture(4); }
            else if (capture.stage == 4)
            {
                bool atStart = capture.samples.Count > 0 && Vector3.Distance(point, capture.samples[0]) * scale <= .04f;
                captureDwell = inBand && steady && atStart ? captureDwell + delta : 0;
                if (captureDwell >= 1)
                { AdvanceCapture(5); m_Complete = true; if (completionPanel != null) completionPanel.SetActive(true); LearningSession.CheckpointNow(this); }
            }
            if(progressText!=null)
            {
                string distanceText=visible?$"{distance*100:0} cm":"NO SURFACE";
                progressText.text=capture.stage==5?"CAPTURE COMPLETE":capture.stage==2?"AIM AWAY / HOLD TRIGGER":capture.stage==3?"RECOVER / "+distanceText:
                    capture.stage==4?(visible?$"START AREA {Vector3.Distance(point,capture.samples[0])*scale*100:0} cm AWAY":"AIM AT RECORDED SURFACE"):
                    !inBand?(visible?(distance<.25f?"MOVE BACK / ":"MOVE CLOSER / ")+distanceText:distanceText):
                    !steady?"SLOWER / "+distanceText:nearest>.06f?"RETURN TO CAPTURED AREA":$"SWEEP {capture.samples.Count}/12 / {distanceText}";
            }
        }
        void AdvanceCapture(int stage)
        { capture.stage = stage; captureDwell = 0; previousCaptureValid = false; ShowCaptureInstruction(); LearningSession.CheckpointNow(this); }
    }
}
