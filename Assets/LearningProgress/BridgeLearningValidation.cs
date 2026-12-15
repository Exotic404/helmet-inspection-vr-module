#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace Upraise.Learning.Editor
{
    // Unity batch mode: -executeMethod Upraise.Learning.Editor.BridgeLearningValidation.Run -quit
    // Pure protocol/outbox checks; does not open, run, or modify an authored lesson scene.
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
                BridgeProtocol.ValidateCode("AB12CD34");
                BridgeProtocol.ValidateCode("ab12cd34");
                foreach (var code in new[] { null, "", "AB12", "AB12CD345", "AB12-CD3", "AB12CD3\n", "ÅB12CD34" })
                    Reject(() => BridgeProtocol.ValidateCode(code), "Invalid code accepted.");
                Reject(() => BridgeProtocol.ValidateModule("VR-UNKNOWN"), "Unknown module accepted.");
                var pairing = new BridgePairing { learnerId = "learner-a", activityId = "activity-a", moduleId = "VR-A1",
                    sessionToken = "memory-only-secret", expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O") };
                BridgeProtocol.ValidatePairing(pairing, "VR-A1");
                Reject(() => BridgeProtocol.ValidatePairing(pairing, "VR-B1"), "Wrong paired module accepted.");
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
                queue.Reconcile(first);
                Reject(() => queue.Reconcile(Record(pairing, Guid.NewGuid().ToString("N"), 1)), "Concurrent remote attempt was silently replaced.");
                Reject(() => queue.Reconcile(Record(pairing, first.attemptId, 3)), "Newer remote revision was silently replaced.");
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
                foreach (var file in Directory.GetFiles(Path.Combine(root, "BridgeOutbox"), "*.json"))
                    Require(!File.ReadAllText(file).Contains(pairing.sessionToken), "Credential persisted in outbox.");
                var files = Directory.GetFiles(Path.Combine(root, "BridgeOutbox"), "*.json");
                foreach (var file in files) File.WriteAllText(file, "null");
                Reject(() => new BridgeOutbox(root, origin, pairing), "Corrupt outbox silently reset.");
                Debug.Log("Bridge learning protocol/outbox validation passed. XR, HTTP and scene lifecycle require separate Unity/headset acceptance.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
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
