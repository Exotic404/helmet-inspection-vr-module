using System;
using System.Linq;
using UnityEngine;
using Upraise.Learning;

namespace HelmetInspection
{
    public sealed partial class TrainingSessionController : ILearningCheckpoint
    {
        [Serializable] sealed class SavedInspection { public bool started, complete; public int[] found; }
        public string ModuleId => "VR-A1";
        string contentVersion;
        public string ContentVersion => contentVersion??(contentVersion=ContentFingerprint.Of("a1-findings-v1-"+TargetCount+"-"+string.Join("|",defectSet.Defects.Select(d=>d.id))));
        public bool LearningStarted => IsStarted;
        public bool LearningCompleted => IsComplete;
        public string SuccessStatus => IsComplete ? "passed" : "unknown";
        public float ProgressPercent => TargetCount > 0 ? 100f * FoundCount / TargetCount : 0;
        public string CaptureCheckpoint() => JsonUtility.ToJson(new SavedInspection { started=m_Started, complete=m_Complete, found=m_Found.OrderBy(i=>i).ToArray() });
        public bool RestoreCheckpoint(string json)
        {
            var s=JsonUtility.FromJson<SavedInspection>(json);
            if(s==null || s.found==null || s.found.Any(i=>i<0 || i>=AvailableDefectCount) || s.found.Distinct().Count()!=s.found.Length || s.found.Length>TargetCount || (s.complete && s.found.Length!=TargetCount))return false;
            ResetTraining();
            if(!s.started){narration?.PlayWelcome();return true;}
            BeginTraining();m_Found.UnionWith(s.found);m_Complete=s.complete;
            foreach(var hotspot in hotspots)if(hotspot!=null && m_Found.Contains(hotspot.DefectIndex))hotspot.MarkFound();
            SetHotspotsEnabled(!m_Complete);UpdateProgress();
            if(m_Complete)StartCoroutine(CompleteAfterFeedback(m_SessionGeneration));
            return true;
        }
    }
}
