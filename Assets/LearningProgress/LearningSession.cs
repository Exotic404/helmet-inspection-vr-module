using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Upraise.Learning
{
    public interface ILearningCheckpoint
    {
        string ModuleId { get; }
        string ContentVersion { get; }
        bool LearningStarted { get; }
        bool LearningCompleted { get; }
        string SuccessStatus { get; }
        float ProgressPercent { get; }
        string CaptureCheckpoint();
        bool RestoreCheckpoint(string json);
    }

    [Serializable]
    public sealed class LearningRecord
    {
        public int schemaVersion = 1;
        public string moduleId, contentVersion, learnerId, activityId, attemptId;
        public long revision;
        public string savedAtUtc, completionStatus, successStatus, sessionState;
        public float progressPercent;
        public double activeSeconds;
        public string checkpointJson;
    }

    // No HTTP or Moodle credentials: middleware consumes this interface later.
    // Identity is an integration input, not proof of authentication.
    public sealed class LearningSession : MonoBehaviour
    {
        public const string LocalLearner = "local-preview";
        public static string LearnerId { get; private set; } = LocalLearner;
        public static string ActivityId { get; private set; } = "local";
        public static event Action<LearningRecord> CheckpointSaved;
        static LearningSession current;
        ILearningCheckpoint lesson;
        LearningRecord record;
        bool ready, restoring, paused, focused = true;
        float nextSave;
        string lastPayload;
        Task pendingWrite = Task.CompletedTask;
        readonly Queue<(Task write,LearningRecord value)> notifications=new Queue<(Task,LearningRecord)>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ClearStatics()
        { current = null; LearnerId = LocalLearner; ActivityId = "local"; CheckpointSaved = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            SceneManager.sceneLoaded -= SceneLoaded; SceneManager.sceneLoaded += SceneLoaded;
            SceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }
        static void SceneLoaded(Scene scene, LoadSceneMode mode)
        { if (FindAnyObjectByType<LearningSession>() == null) new GameObject("Learning progress (local checkpoint)").AddComponent<LearningSession>(); }

        IEnumerator Start()
        {
            // All lesson Start methods must finish constructing meshes, UI and tools first.
            yield return null;
            // Exactly one lesson may report progress. With two (e.g. another module's lesson copied into this
            // scene) progress could be saved under the wrong module, so nothing is saved at all.
            int lessons = 0;
            foreach (var item in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (item is ILearningCheckpoint candidate) { lessons++; if (lesson == null) lesson = candidate; }
            if (lessons > 1)
            {
                Debug.LogError($"{lessons} lessons report progress in scene '{gameObject.scene.name}'; exactly one is allowed. Progress is not saved.");
                lesson = null;
            }
            if (lesson == null) { Destroy(gameObject); yield break; }
            current = this;
            record = NewRecord();
            var stored = LearningStore.Load(lesson.ModuleId, LearnerId, ActivityId);
            if (stored != null && stored.contentVersion == lesson.ContentVersion)
            {
                restoring = true;
                try
                {
                    if (lesson.RestoreCheckpoint(stored.checkpointJson)) record = stored;
                    else Debug.LogWarning("Saved learning state did not match this lesson. Starting a new attempt.");
                }
                catch (Exception error) { Debug.LogWarning("Cannot resume learning checkpoint: " + error.Message); }
                finally { restoring = false; }
            }
            else if (stored != null) Debug.LogWarning("Lesson content changed; old checkpoint retained in attempt history. Starting a new attempt.");
            ready = true; Save(true);
        }

        public static void ConfigureIdentity(string learnerId, string activityId)
        {
            if (current != null) throw new InvalidOperationException("Configure identity before the lesson scene starts. Reload the scene to switch learners.");
            if (string.IsNullOrWhiteSpace(learnerId) || string.IsNullOrWhiteSpace(activityId)) throw new ArgumentException("Learner and activity IDs are required.");
            LearnerId = learnerId; ActivityId = activityId;
        }

        public static LearningRecord ExportCurrent()
        {
            if (current == null || !current.ready) return null;
            current.Save(true); current.Flush();
            return JsonUtility.FromJson<LearningRecord>(JsonUtility.ToJson(current.record));
        }

        // Call before loading the lesson scene, after middleware authenticates the learner.
        // replaceLocal: the bridge copy wins over a conflicting local one (the local attempt stays in attempts/).
        public static void ImportCheckpoint(LearningRecord incoming, bool replaceLocal = false)
        {
            if (current != null) throw new InvalidOperationException("Import before loading the lesson scene.");
            if (!LearningStore.Valid(incoming) || incoming.learnerId != LearnerId || incoming.activityId != ActivityId)
                throw new ArgumentException("Checkpoint identity or schema mismatch.");
            var local = replaceLocal ? null : LearningStore.Load(incoming.moduleId, LearnerId, ActivityId);
            if (local != null && (local.attemptId != incoming.attemptId || local.revision > incoming.revision))
                throw new InvalidOperationException("Local progress conflicts with remote state. Resolve the attempt/revision before import.");
            if(local!=null && local.revision==incoming.revision && JsonUtility.ToJson(local)!=JsonUtility.ToJson(incoming))
                throw new InvalidOperationException("Same revision has different contents; explicit reconciliation is required.");
            LearningStore.Write(incoming);
        }

        public static void StartNewAttempt(ILearningCheckpoint owner)
        {
            if (current == null || !current.ready || current.restoring || !ReferenceEquals(owner, current.lesson)) return;
            current.Save(true, "abandoned"); current.Flush();
            current.record = current.NewRecord(); current.lastPayload = null;
        }
        public static void CheckpointNow(ILearningCheckpoint owner)
        {if(current!=null && ReferenceEquals(owner,current.lesson)){current.Save(true);current.Flush();}}

        LearningRecord NewRecord() => new LearningRecord {
            moduleId = lesson.ModuleId, contentVersion = lesson.ContentVersion,
            learnerId = LearnerId, activityId = ActivityId, attemptId = Guid.NewGuid().ToString("N")
        };

        void Update()
        {
            if (!ready) return;
            DrainNotifications();
            if (!paused && focused && lesson.LearningStarted && !lesson.LearningCompleted) record.activeSeconds += Time.unscaledDeltaTime;
            if (Time.unscaledTime >= nextSave) { nextSave = Time.unscaledTime + 2; Save(false); }
        }
        void OnApplicationPause(bool value) { paused = value; if (ready) { Save(true); if(value)Flush(); } }
        void OnApplicationFocus(bool value) { focused = value; if (ready) { Save(true); if(!value)Flush(); } }
        void OnApplicationQuit() { if (ready) { Save(true, "suspended"); Flush(); } }
        void OnDestroy() { if (ready) { Save(true, "suspended"); Flush(); } if (current == this) current = null; }
        void Flush()
        { try { pendingWrite.GetAwaiter().GetResult(); } catch(Exception) {} DrainNotifications(); }
        void DrainNotifications()
        {
            while(notifications.Count>0 && notifications.Peek().write.IsCompleted)
            {
                var entry=notifications.Dequeue();
                if(entry.write.IsFaulted){Debug.LogWarning("Learning checkpoint write failed: "+entry.write.Exception?.GetBaseException().Message);lastPayload=null;continue;}
                if(CheckpointSaved!=null)
                    foreach(Action<LearningRecord> listener in CheckpointSaved.GetInvocationList())
                        try{listener(JsonUtility.FromJson<LearningRecord>(JsonUtility.ToJson(entry.value)));}
                        catch(Exception error){Debug.LogWarning("Progress integration callback failed: "+error.Message);}
            }
        }

        void Save(bool force, string state = null)
        {
            if (!ready || restoring || lesson == null) return;
            try
            {
                string payload = lesson.CaptureCheckpoint();
                if (!force && payload == lastPayload && Time.unscaledTime < nextHeartbeat) return;
                record.checkpointJson = payload;
                record.completionStatus = lesson.LearningCompleted ? "completed" : lesson.LearningStarted ? "in_progress" : "not_started";
                record.successStatus = lesson.SuccessStatus;
                record.progressPercent = lesson.LearningCompleted ? 100 : Mathf.Clamp(lesson.ProgressPercent, 0, 99);
                record.sessionState = lesson.LearningCompleted ? "completed" : state ?? (paused || !focused ? "suspended" : "active");
                record.savedAtUtc = DateTime.UtcNow.ToString("O"); record.revision++;
                // Serialize Unity data on the main thread; disk writes are serialized off-thread.
                var write=LearningStore.Prepare(record);var previous=pendingWrite;
                pendingWrite=Task.Run(()=>{try {previous.GetAwaiter().GetResult();} catch(Exception) {} write();});
                notifications.Enqueue((pendingWrite,JsonUtility.FromJson<LearningRecord>(JsonUtility.ToJson(record))));
                lastPayload = payload; nextHeartbeat=Time.unscaledTime+30;
            }
            catch (Exception error) { Debug.LogWarning("Learning progress could not be saved: " + error.Message); }
        }
        float nextHeartbeat;
    }

    public static class LearningStore
    {
        [Serializable] sealed class Envelope { public string payload, sha256; }
        public static string Root => Path.Combine(Application.persistentDataPath, "LearningProgress");
        static string Hash(string value)
        { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant(); }
        static string Key(string module, string learner, string activity) => Hash(module.Length+":"+module+learner.Length+":"+learner+activity.Length+":"+activity);
        public static bool Valid(LearningRecord r) => r != null && r.schemaVersion == 1 &&
            Array.IndexOf(new[]{"VR-A1","VR-A2","VR-A3","VR-B1","VR-B2","VR-B3"},r.moduleId)>=0 && !string.IsNullOrEmpty(r.contentVersion) &&
            !string.IsNullOrEmpty(r.learnerId) && !string.IsNullOrEmpty(r.activityId) &&
            Guid.TryParseExact(r.attemptId, "N", out _) && r.revision >= 0 && !string.IsNullOrEmpty(r.checkpointJson) &&
            DateTimeOffset.TryParse(r.savedAtUtc,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out _) &&
            Array.IndexOf(new[]{"not_started","in_progress","completed"},r.completionStatus)>=0 &&
            Array.IndexOf(new[]{"unknown","passed","failed"},r.successStatus)>=0 &&
            Array.IndexOf(new[]{"active","suspended","completed","abandoned"},r.sessionState)>=0 &&
            float.IsFinite(r.progressPercent) && r.progressPercent >= 0 && r.progressPercent <= 100 &&
            (r.completionStatus=="completed" ? r.progressPercent==100 : r.progressPercent<100) &&
            !double.IsNaN(r.activeSeconds) && !double.IsInfinity(r.activeSeconds) && r.activeSeconds >= 0;
        static LearningRecord Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var envelope = JsonUtility.FromJson<Envelope>(File.ReadAllText(path));
                if (envelope == null || envelope.payload == null || Hash(envelope.payload) != envelope.sha256) return null;
                var record = JsonUtility.FromJson<LearningRecord>(envelope.payload);
                return Valid(record) ? record : null;
            }
            catch (Exception) { return null; }
        }
        public static LearningRecord Load(string module, string learner, string activity)
        {
            string path = Path.Combine(Root, Key(module, learner, activity) + ".json");
            var record = Read(path) ?? Read(path + ".bak");
            return record != null && record.moduleId == module && record.learnerId == learner && record.activityId == activity ? record : null;
        }
        public static LearningRecord[] ListAttempts(string module,string learner,string activity)
        {
            string directory=Path.Combine(Root,"attempts");var records=new List<LearningRecord>();
            if(!Directory.Exists(directory))return records.ToArray();
            foreach(var file in Directory.GetFiles(directory,"*.json"))
            {var record=Read(file)??Read(file+".bak");if(record!=null && record.moduleId==module && record.learnerId==learner && record.activityId==activity)records.Add(record);}
            return records.ToArray();
        }
        public static void Write(LearningRecord record)
        { Prepare(record)(); }
        public static Action Prepare(LearningRecord record)
        {
            if (!Valid(record)) throw new ArgumentException("Invalid learning record.");
            string root=Root;
            var payload = JsonUtility.ToJson(record);
            string text = JsonUtility.ToJson(new Envelope { payload = payload, sha256 = Hash(payload) });
            string path = Path.Combine(root, Key(record.moduleId, record.learnerId, record.activityId) + ".json");
            // Each attempt remains addressable after Reset. Middleware can reconcile by attempt/revision.
            string history = Path.Combine(root, "attempts"), attemptPath=Path.Combine(history,record.attemptId+".json");
            return ()=>{Directory.CreateDirectory(root);Directory.CreateDirectory(history);AtomicWrite(attemptPath,text);AtomicWrite(path,text);};
        }
        static void AtomicWrite(string path, string text)
        {
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { var bytes = Encoding.UTF8.GetBytes(text); stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
    }
}
