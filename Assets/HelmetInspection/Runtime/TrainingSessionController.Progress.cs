using System;
using System.Linq;
using UnityEngine;
using Upraise.Learning;

namespace HelmetInspection
{
    public sealed partial class TrainingSessionController : ILearningCheckpoint
    {
        [Serializable] sealed class SavedInspection { public bool started, complete; public int[] found; public CapturePractice capture; }
        public string ModuleId => "VR-A1";
        string contentVersion;
        public string ContentVersion => contentVersion??(contentVersion=ContentFingerprint.Of("a1-capture-v2-"+TargetCount+"-"+string.Join("|",defectSet.Defects.Select(d=>d.id))));
        public bool LearningStarted => IsStarted;
        public bool LearningCompleted => IsComplete;
        public string SuccessStatus => IsComplete ? "passed" : "unknown";
        public float ProgressPercent => TargetCount > 0 ? (IsComplete ? 100f : 60f * FoundCount / TargetCount + Mathf.Max(0,capture.stage-1)*10f) : 0;
        public string CaptureCheckpoint() => JsonUtility.ToJson(new SavedInspection { started=m_Started, complete=m_Complete, found=m_Found.OrderBy(i=>i).ToArray(), capture=capture });
        public bool RestoreCheckpoint(string json)
        {
            var s=JsonUtility.FromJson<SavedInspection>(json);
            if(s==null || s.capture==null || s.capture.stage<0 || s.capture.stage>5 || s.capture.samples==null || s.capture.samples.Count>12 || (s.complete && s.capture.stage!=5) || s.found==null || s.found.Any(i=>i<0 || i>=AvailableDefectCount) || s.found.Distinct().Count()!=s.found.Length || s.found.Length>TargetCount || (s.complete && s.found.Length!=TargetCount))return false;
            ResetTraining();
            if(!s.started){narration?.PlayWelcome();return true;}
            BeginTraining();m_Found.UnionWith(s.found);m_Complete=s.complete;capture=s.capture;
            foreach(var hotspot in hotspots)if(hotspot!=null && m_Found.Contains(hotspot.DefectIndex))hotspot.MarkFound();
            SetHotspotsEnabled(!m_Complete && capture.stage==0);UpdateProgress();
            if(capture.stage>0){ShowCaptureInstruction();if(completionPanel!=null)completionPanel.SetActive(m_Complete);}
            return true;
        }
    }
}
