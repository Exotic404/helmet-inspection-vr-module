#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace Upraise.Learning.Editor
{
    // Unity batch mode: -executeMethod Upraise.Learning.Editor.BridgeLearningValidation.Run -quit
    // Run: pure protocol/outbox checks. RunQuestApp: also checks this project's pairing + lesson setup (opens scenes, saves nothing).
    public static class BridgeLearningValidation
    {
        public static void Run()
        {
            string root = Path.Combine(Path.GetTempPath(), "quest-bridge-validation-" + Guid.NewGuid().ToString("N"));
            try
            {
                var origin = BridgeProtocol.Endpoint("https://bridge.example:8443/");
                foreach (var address in new[] { "http://bridge.example", "https://user@bridge.example", "https://bridge.example/path", "https://bridge.example/?token=x", "https://bridge.example/#x" })
                    Reject(() => BridgeProtocol.Endpoint(address), "Unsafe bridge origin accepted.");
                BridgeProtocol.ValidateCode("AB23CD45");
                // a learner with no saved progress yet: the bridge answers {"record":null}
                Require(BridgeProtocol.ParseCheckpointResponse("{\"record\":null}\n") == null &&
                        BridgeProtocol.ParseCheckpointResponse("{ \"record\" : null }") == null, "A first-time learner's empty checkpoint was not read as empty.");
                // expiry is read the same way whatever the headset's language and region
                var savedCulture = System.Globalization.CultureInfo.CurrentCulture;
                try
                {
                    System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");
                    BridgeProtocol.ValidatePairing(new BridgePairing { learnerId = "l", activityId = "a", moduleId = "VR-A1",
                        sessionToken = "t", expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5).ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ",
                        System.Globalization.CultureInfo.InvariantCulture) }, "VR-A1");
                }
                finally { System.Globalization.CultureInfo.CurrentCulture = savedCulture; }
                BridgeProtocol.ValidateCode("ab12cd34");
                foreach (var code in new[] { null, "", "AB12", "AB12CD345", "AB12-CD3", "AB12CD3\n", "ÅB12CD34" })
                    Reject(() => BridgeProtocol.ValidateCode(code), "Invalid code accepted.");
                Reject(() => BridgeProtocol.ValidateModule("VR-UNKNOWN"), "Unknown module accepted.");
                var pairing = new BridgePairing { learnerId = "learner-a", activityId = "activity-a", moduleId = "VR-A1",
                    sessionToken = "memory-only-secret", expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O") };
                BridgeProtocol.ValidatePairing(pairing, "VR-A1");
                Reject(() => BridgeProtocol.ValidatePairing(pairing, "VR-B1"), "Wrong paired module accepted.");
                var stored = BridgeProtocol.ParseCheckpointResponse("{\"record\":" + JsonUtility.ToJson(Record(pairing, Guid.NewGuid().ToString("N"), 3)) + "}");
                Require(stored != null && stored.revision == 3 && LearningStore.Valid(stored) && BridgeProtocol.Owns(pairing, stored),
                    "A stored checkpoint was not read back.");
                pairing.expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
                Reject(() => BridgeProtocol.ValidatePairing(pairing, "VR-A1"), "Expired pairing accepted.");
                pairing.expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O");
                var first = Record(pairing, Guid.NewGuid().ToString("N"), 1);
                Require(LearningStore.Valid(first), "Fixture is not a valid checkpoint.");
                var queue = new BridgeOutbox(root, origin, pairing);
                queue.Reconcile(null);
                queue.Enqueue(first);
                first.checkpointJson = "mutated after enqueue";
                Require(queue.Data.pending[0].checkpointJson == "{}", "Enqueue must detach the checkpoint.");
                first.checkpointJson = "{}";
                var newer = Record(pairing, first.attemptId, 2);
                queue.Enqueue(newer);
                Require(queue.Data.pending.Count == 1 && queue.Data.pending[0].revision == 2, "Same-attempt revisions must coalesce.");
                Reject(() => queue.Enqueue(first), "Regressing revision accepted.");
                queue.Acknowledge(first);
                Require(queue.Data.pending.Count == 1, "In-flight acknowledgement discarded a newer checkpoint.");
                var second = Record(pairing, Guid.NewGuid().ToString("N"), 1);
                queue.Enqueue(second);
                queue = new BridgeOutbox(root, origin, pairing);
                Require(queue.Data.pending.Count == 2 && queue.Data.pending[0].attemptId == first.attemptId && queue.Data.pending[1].attemptId == second.attemptId,
                    "Restart lost the ordered attempt transition.");
                Require(queue.Reconcile(first) == 0 && queue.Data.pending.Count == 2, "Consistent queue was set aside.");
                queue.Acknowledge(newer);
                Require(queue.Data.acknowledgedAttempt == first.attemptId && queue.Data.pending[0].attemptId == second.attemptId, "New attempt lost its predecessor.");
                queue.Acknowledge(second);
                queue = new BridgeOutbox(root, origin, pairing);
                Require(queue.Data.pending.Count == 0 && queue.Data.acknowledgedAttempt == second.attemptId, "Durable acknowledgement lost.");
                var other = new BridgePairing { learnerId = "learner-b", activityId = pairing.activityId, moduleId = pairing.moduleId };
                Require(!BridgeProtocol.Owns(other, first), "Cross-learner checkpoint accepted.");
                Require(new BridgeOutbox(root, origin, other).Data.acknowledgedAttempt == null, "Learners share an outbox.");
                other.learnerId = pairing.learnerId; other.activityId = "activity-b";
                Require(new BridgeOutbox(root, origin, other).Data.acknowledgedAttempt == null, "Activities share an outbox.");
                Require(new BridgeOutbox(root, new Uri("https://other.example"), pairing).Data.acknowledgedAttempt == null, "Bridge origins share an outbox.");
                pairing.contentVersion = "different-content";
                Require(!BridgeProtocol.Owns(pairing, first), "Pinned content version was ignored.");
                pairing.contentVersion = null;
                // Conflicts never block the headset: the bridge copy wins and the queued copy is kept aside.
                var conflicted = new BridgeOutbox(root, new Uri("https://conflict.example"), pairing);
                conflicted.Reconcile(null);
                conflicted.Enqueue(Record(pairing, Guid.NewGuid().ToString("N"), 1));
                var otherHeadset = Record(pairing, Guid.NewGuid().ToString("N"), 4);
                Require(conflicted.Reconcile(otherHeadset) == 1 && conflicted.Data.pending.Count == 0 &&
                        conflicted.Data.acknowledgedAttempt == otherHeadset.attemptId, "Concurrent remote attempt did not win cleanly.");
                conflicted.Enqueue(Record(pairing, otherHeadset.attemptId, 2));
                Require(conflicted.Reconcile(Record(pairing, otherHeadset.attemptId, 5)) == 1 && conflicted.Data.pending.Count == 0,
                    "Newer remote revision did not win cleanly.");
                conflicted.Enqueue(Record(pairing, otherHeadset.attemptId, 6));
                Require(conflicted.Quarantine() == 1 && new BridgeOutbox(root, new Uri("https://conflict.example"), pairing).Data.pending.Count == 0,
                    "Rejected queue was not set aside durably.");
                var quarantine = Directory.GetFiles(Path.Combine(root, "BridgeOutbox", "Quarantine"), "*.json");
                Require(quarantine.Length >= 1, "Set-aside progress was not kept on the headset.");
                foreach (var file in quarantine)
                    Require(!File.ReadAllText(file).Contains(pairing.sessionToken), "Credential persisted in quarantine.");
                foreach (var file in Directory.GetFiles(Path.Combine(root, "BridgeOutbox"), "*.json"))
                    Require(!File.ReadAllText(file).Contains(pairing.sessionToken), "Credential persisted in outbox.");
                var files = Directory.GetFiles(Path.Combine(root, "BridgeOutbox"), "*.json");
                foreach (var file in files) File.WriteAllText(file, "null");
                Reject(() => new BridgeOutbox(root, origin, pairing), "Corrupt outbox silently reset.");
                Debug.Log("Bridge learning protocol/outbox validation passed. XR, HTTP and scene lifecycle require separate Unity/headset acceptance.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        // Unity batch mode: -executeMethod Upraise.Learning.Editor.BridgeLearningValidation.RunQuestApp
        // Protocol checks plus this project's Quest app setup; exits Unity with 0 on success, 1 on failure.
        public static void RunQuestApp()
        {
            int exit = 0;
            try { Run(); CheckQuestAppSetup(); }
            catch (Exception error) { Debug.LogError("[Quest app] FAIL: " + error); exit = 1; }
            if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(exit);
        }

        // The app opens on the pairing scene, which pairs for exactly the module its one lesson reports.
        public static void CheckQuestAppSetup()
        {
            var enabled = Array.FindAll(UnityEditor.EditorBuildSettings.scenes, scene => scene.enabled);
            Require(enabled.Length == 2 && enabled[0].path == QuestPairingScreen.ScenePath,
                "Build Settings must enable exactly two scenes: the pairing scene first, then the lesson.");
            Require(UnityEditor.PlayerSettings.Android.forceInternetPermission, "Android internet permission is off: the headset could not reach the bridge.");
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(QuestPairingScreen.ScenePath);
            var screens = UnityEngine.Object.FindObjectsByType<QuestPairingScreen>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Require(screens.Length == 1, "The pairing scene must contain exactly one pairing screen.");
            var screen = screens[0];
            BridgeProtocol.ValidateModule(screen.ModuleId);
            BridgeProtocol.Endpoint(screen.BridgeOrigin);
            Require(screen.LessonScene == enabled[1].path, "The pairing screen opens '" + screen.LessonScene + "' but the second build scene is '" + enabled[1].path + "'.");
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(screen.LessonScene);
            var lessons = new System.Collections.Generic.List<ILearningCheckpoint>();
            foreach (var behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (behaviour is ILearningCheckpoint lesson && behaviour.isActiveAndEnabled) lessons.Add(lesson);
            Require(lessons.Count == 1, "The lesson scene must contain exactly one lesson that reports progress; found " + lessons.Count + ".");
            Require(lessons[0].ModuleId == screen.ModuleId, "The pairing screen pairs as " + screen.ModuleId + " but the lesson reports " + lessons[0].ModuleId + ".");
            Debug.Log("[Quest app] PASS " + screen.ModuleId + ": pairing scene first, then '" + screen.LessonScene +
                      "'; one lesson reports progress as " + lessons[0].ModuleId + "; bridge " + screen.BridgeOrigin + "; internet permission on.");
        }

        static LearningRecord Record(BridgePairing pairing, string attempt, long revision) => new LearningRecord {
            moduleId = pairing.moduleId, contentVersion = "test-v1", learnerId = pairing.learnerId, activityId = pairing.activityId,
            attemptId = attempt, revision = revision, savedAtUtc = DateTimeOffset.UtcNow.ToString("O"), checkpointJson = "{}",
            completionStatus = "in_progress", successStatus = "unknown", sessionState = "active", progressPercent = 10
        };
        static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            catch (InvalidDataException) { return; }
            catch (InvalidOperationException) { return; }
            throw new Exception(message);
        }
    }
}
#endif
