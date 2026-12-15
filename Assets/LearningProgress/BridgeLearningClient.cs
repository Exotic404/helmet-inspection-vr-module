using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace Upraise.Learning
{
    // Attach to a dedicated XR launch scene. Its UI awaits PairAndLoadAsync and displays StatusChanged.
    // Never attach this to a lesson: identity must be established before any lesson Start executes.
    public sealed class BridgeLearningClient : MonoBehaviour
    {
        public event Action<string> StatusChanged;
        public event Action<BridgeReceipt> CheckpointAcknowledged;
        public bool IsPaired => pairing != null && DateTimeOffset.UtcNow < expires;
        public string Status { get; private set; } = "Pair this headset to begin.";
        BridgePairing pairing;
        BridgeOutbox outbox;
        Uri origin;
        DateTimeOffset expires;
        string launchScene, lessonScene;
        int generation;
        bool pairingInProgress, loadingLesson, lessonLoaded, sending, ending;
        float retryAt, retryDelay = 5;
        // Pressing the Meta button, taking the headset off or meeting the boundary pauses / unfocuses the app.
        // The session survives that; only a long break on a possibly shared headset ends it.
        const double IdleSignOutMinutes = 20;
        DateTime? pausedAtUtc;
        int setAside;
        readonly HashSet<UnityWebRequest> requests = new HashSet<UnityWebRequest>();
        static BridgeLearningClient instance;

        [Serializable] sealed class PairRequest { public string code, moduleId; }
        [Serializable] sealed class CheckpointResponse { public LearningRecord record; }
        sealed class HttpFailure : IOException
        {
            internal readonly long Code;
            internal HttpFailure(long code) : base("Bridge request failed (HTTP " + code + ").") { Code = code; }
        }
        void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            launchScene = gameObject.scene.path;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            LearningSession.CheckpointSaved += OnCheckpoint;
        }

        // Invoke from an XR-visible code-entry UI in an enabled, separate launch scene. All calls run on Unity's main thread.
        public async Task PairAndLoadAsync(string bridgeOrigin, string code, string moduleId, string lessonScenePath)
        {
            if (pairingInProgress || pairing != null || ending) throw new InvalidOperationException("End the current session before pairing again.");
            if (string.IsNullOrEmpty(launchScene) || SceneUtility.GetBuildIndexByScenePath(launchScene) < 0 ||
                lessonScenePath == launchScene || SceneUtility.GetBuildIndexByScenePath(lessonScenePath) < 0)
                throw new ArgumentException("Launch and lesson must be distinct scenes enabled in Build Settings; supply their Assets/...unity paths.");
            foreach (var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (behaviour is ILearningCheckpoint) throw new InvalidOperationException("Pair from the launch scene, not a loaded lesson.");
            origin = BridgeProtocol.Endpoint(bridgeOrigin);
            BridgeProtocol.ValidateCode(code);
            BridgeProtocol.ValidateModule(moduleId);
            pairingInProgress = true;
            int operation = ++generation;
            try
            {
                SetStatus("Pairing...");
                string json = await Request("POST", "api/pair", JsonUtility.ToJson(new PairRequest { code = code, moduleId = moduleId }), operation, false);
                var result = JsonUtility.FromJson<BridgePairing>(json);
                expires = BridgeProtocol.ValidatePairing(result, moduleId);
                pairing = result;
                outbox = new BridgeOutbox(LearningStore.Root, origin, pairing);
                // The bridge copy is authoritative: anything that conflicts with it is set aside on this
                // headset (never deleted, never blocking) and the lesson continues from the bridge state.
                setAside = 0;
                var remote = await GetCheckpoint(operation);
                setAside += outbox.Reconcile(remote);
                await DrainResolvingConflicts(operation);
                remote = await GetCheckpoint(operation);
                bool replaceLocal = false;
                var local = LearningStore.Load(moduleId, pairing.learnerId, pairing.activityId);
                if (local != null)
                {
                    if (!BridgeProtocol.Owns(pairing, local)) throw new InvalidDataException("Local checkpoint content does not match the paired activity.");
                    if (remote != null && local.attemptId != remote.attemptId)
                    {
                        // Another headset moved this learner to a different attempt. The local attempt stays in
                        // LearningProgress/attempts; the lesson resumes the bridge attempt.
                        replaceLocal = true;
                        setAside++;
                    }
                    else if (remote == null || local.revision > remote.revision)
                    {
                        outbox.Enqueue(local);
                        await DrainResolvingConflicts(operation);
                        remote = await GetCheckpoint(operation);
                        replaceLocal = remote != null && (remote.attemptId != local.attemptId || remote.revision < local.revision);
                    }
                    else if (local.revision == remote.revision && JsonUtility.ToJson(local) != JsonUtility.ToJson(remote))
                        replaceLocal = true;
                }
                EnsureActive(operation);
                LearningSession.ConfigureIdentity(pairing.learnerId, pairing.activityId);
                if (remote != null) LearningSession.ImportCheckpoint(remote, replaceLocal);
                SetStatus("Loading lesson...");
                lessonScene = lessonScenePath;
                loadingLesson = true;
                var load = SceneManager.LoadSceneAsync(lessonScenePath, LoadSceneMode.Single);
                if (load == null) throw new InvalidOperationException("Cannot load the lesson scene.");
                while (!load.isDone) await Task.Yield();
                loadingLesson = false;
                lessonLoaded = true;
                EnsureActive(operation);
                pausedAtUtc = null;
                SetStatus(setAside > 0
                    ? "Connected. Newer progress from another headset was loaded; this headset's older copy was kept on the device."
                    : "Connected. Progress is saved locally and queued for delivery.");
            }
            catch
            {
                await SignOutAsync();
                SetStatus("Pairing/launch failed. Progress is retained; pair again after resolving the error.");
                throw;
            }
            finally { pairingInProgress = false; }
        }
        // A 409 means the bridge already holds a different history for this learner: set the queue aside and
        // carry on from the bridge state instead of stopping.
        async Task DrainResolvingConflicts(int operation)
        {
            try { await Drain(operation); }
            catch (HttpFailure error) when (error.Code == 409) { setAside += outbox.Quarantine(); }
        }
        async Task<LearningRecord> GetCheckpoint(int operation)
        {
            var response = JsonUtility.FromJson<CheckpointResponse>(await Request("GET", "api/checkpoint", null, operation));
            if (response == null) throw new InvalidDataException("Missing checkpoint response.");
            if (response.record != null && (!LearningStore.Valid(response.record) || !BridgeProtocol.Owns(pairing, response.record)))
                throw new InvalidDataException("Server checkpoint does not belong to this session/content.");
            return response.record;
        }
        void OnCheckpoint(LearningRecord record)
        {
            if (pairing == null) return;
            try
            {
                if (!BridgeProtocol.Owns(pairing, record)) throw new InvalidDataException("Lesson checkpoint does not match the paired module/identity/content.");
                outbox.Enqueue(record);
            }
            catch (Exception error) { SetStatus(error.Message); EndAfterFailure(); }
        }
        void Update()
        {
            if (pairing == null || ending) return;
            if (!IsPaired) { SetStatus("Session expired. Pair again to continue."); EndAfterFailure(); return; }
            if (!pairingInProgress && !sending && Time.unscaledTime >= retryAt && outbox.Data.pending.Count > 0)
                Deliver();
        }
        async void Deliver()
        {
            sending = true;
            try { await Drain(generation); retryDelay = 5; SetStatus("Progress stored by bridge."); }
            catch (OperationCanceledException) { }
            catch (HttpFailure error) when (error.Code == 409)
            {
                // Set aside here, so the next pairing starts clean from the bridge state.
                outbox?.Quarantine();
                SetStatus("This learner's progress was changed on another headset. Pair again to continue from it.");
                EndAfterFailure();
            }
            catch (HttpFailure error) when (error.Code == 401 || error.Code == 403)
            { SetStatus("Session ended (signed in on another headset or expired). Pair again."); EndAfterFailure(); }
            catch (Exception) { SetStatus("Delivery unavailable. Progress remains queued on this headset."); retryAt = Time.unscaledTime + retryDelay; retryDelay = Math.Min(60, retryDelay * 2); }
            finally { sending = false; }
        }
        async Task Drain(int operation)
        {
            while (outbox.Data.pending.Count > 0)
            {
                EnsureActive(operation);
                var sent = outbox.Data.pending[0];
                string previous = outbox.Data.acknowledgedAttempt;
                var receipt = JsonUtility.FromJson<BridgeReceipt>(await Request("POST", "api/checkpoints", JsonUtility.ToJson(sent), operation,
                    true, previous != sent.attemptId ? previous : null));
                if (receipt == null || receipt.status != "stored" || string.IsNullOrWhiteSpace(receipt.receiptId))
                    throw new InvalidDataException("Bridge did not acknowledge durable checkpoint storage.");
                outbox.Acknowledge(sent);
                if (CheckpointAcknowledged != null)
                    foreach (Action<BridgeReceipt> listener in CheckpointAcknowledged.GetInvocationList())
                        try { listener(receipt); } catch (Exception) { Debug.LogWarning("Checkpoint acknowledgement listener failed."); }
            }
        }
        public async Task<BridgeReceipt> GetReceiptAsync(string receiptId)
        {
            if (string.IsNullOrWhiteSpace(receiptId)) throw new ArgumentException("Receipt ID required.");
            var receipt = JsonUtility.FromJson<BridgeReceipt>(await Request("GET", "api/receipts/" + Uri.EscapeDataString(receiptId), null, generation));
            if (receipt == null || receipt.receiptId != receiptId) throw new InvalidDataException("Receipt mismatch.");
            return receipt;
        }
        async Task<string> Request(string method, string path, string body, int operation, bool authenticated = true, string previous = null)
        {
            if (authenticated) EnsureActive(operation);
            else if (operation != generation) throw new OperationCanceledException();
            using (var request = new UnityWebRequest(new Uri(origin, path), method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = 30;
                request.redirectLimit = 0; // Never forward a bearer token to a redirect target.
                if (body != null) { request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)); request.SetRequestHeader("Content-Type", "application/json"); }
                if (authenticated) request.SetRequestHeader("Authorization", "Bearer " + pairing.sessionToken);
                if (!string.IsNullOrEmpty(previous)) request.SetRequestHeader("X-Previous-Attempt-Id", previous);
                requests.Add(request);
                try
                {
                    var pending = request.SendWebRequest();
                    while (!pending.isDone) await Task.Yield();
                    if (operation != generation) throw new OperationCanceledException();
                    if (request.responseCode < 200 || request.responseCode >= 300) throw new HttpFailure(request.responseCode);
                    if (request.result != UnityWebRequest.Result.Success) throw new IOException("Bridge transport failed.");
                    return request.downloadHandler.text;
                }
                finally { requests.Remove(request); }
            }
        }
        void EnsureActive(int operation)
        {
            if (operation != generation || !IsPaired || ending) throw new OperationCanceledException("Pair again to continue.");
        }
        // Local forget/unload is mandatory even when server revocation cannot reach the network.
        public async Task SignOutAsync()
        {
            if (ending) return;
            ending = true;
            LearningSession.ExportCurrent();
            var oldPairing = pairing;
            var oldOrigin = origin;
            pairing = null; outbox = null; ++generation;
            HideLesson();
            foreach (var request in requests) request.Abort();
            try
            {
                if (lessonLoaded || loadingLesson)
                {
                    var load = SceneManager.LoadSceneAsync(launchScene, LoadSceneMode.Single);
                    if (load == null) throw new InvalidOperationException("Cannot return to the pairing scene.");
                    while (!load.isDone) await Task.Yield();
                }
                lessonLoaded = false;
                // Quarantine the static identity, never fall back to a previous learner or local-preview.
                LearningSession.ConfigureIdentity("unpaired-" + Guid.NewGuid().ToString("N"), "unpaired");
            }
            finally
            {
                ending = false;
                if (oldPairing != null) Revoke(oldOrigin, oldPairing.sessionToken);
            }
        }
        async void Revoke(Uri endpoint, string token)
        {
            try
            {
                using (var request = new UnityWebRequest(new Uri(endpoint, "api/session/revoke"), "POST"))
                {
                    request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5; request.redirectLimit = 0;
                    request.SetRequestHeader("Authorization", "Bearer " + token);
                    var pending = request.SendWebRequest();
                    while (!pending.isDone) await Task.Yield();
                }
            }
            catch (Exception) { /* Local credentials were already forgotten; server session expires independently. */ }
        }
        async void EndAfterFailure()
        { try { await SignOutAsync(); } catch (Exception) { SetStatus("Session ended, but return to launch failed. Restart the application before pairing."); } }
        // Pause (headset off, sleep) and focus loss (Meta menu, boundary) keep the session: the queue resumes
        // afterwards. Only a break longer than IdleSignOutMinutes signs out, for shared headsets.
        void OnApplicationPause(bool paused)
        {
            if (paused) { if (pausedAtUtc == null) pausedAtUtc = DateTime.UtcNow; return; }
            ResumeAfterBreak();
        }
        void OnApplicationFocus(bool focused)
        {
            if (!focused) { if (pausedAtUtc == null) pausedAtUtc = DateTime.UtcNow; return; }
            ResumeAfterBreak();
        }
        void ResumeAfterBreak()
        {
            var since = pausedAtUtc;
            pausedAtUtc = null;
            if (since == null || pairing == null || ending) return;
            if ((DateTime.UtcNow - since.Value).TotalMinutes >= IdleSignOutMinutes)
            { SetStatus("Signed out after a long break. Pair again to continue."); EndAfterFailure(); return; }
            retryAt = 0; retryDelay = 5;   // deliver anything queued during the break straight away
        }
        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        { if (pairing == null && scene.path == lessonScene) HideLesson(); }
        void HideLesson()
        {
            if (string.IsNullOrEmpty(lessonScene)) return;
            var scene = SceneManager.GetSceneByPath(lessonScene);
            if (scene.IsValid() && scene.isLoaded)
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
        }
        void OnDestroy()
        {
            if (instance != this) return;
            LearningSession.CheckpointSaved -= OnCheckpoint;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            pairing = null; ++generation;
            foreach (var request in requests) request.Abort();
            instance = null;
        }
        void SetStatus(string value)
        {
            Status = value;
            if (StatusChanged == null) return;
            foreach (Action<string> listener in StatusChanged.GetInvocationList())
                try { listener(value); } catch (Exception) { Debug.LogWarning("Bridge status listener failed."); }
        }
    }
}
