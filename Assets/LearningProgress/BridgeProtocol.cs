using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Upraise.Learning
{
    [Serializable] public sealed class BridgePairing
    {
        public string sessionToken, expiresAtUtc, learnerId, activityId, moduleId, contentVersion;
    }
    [Serializable] public sealed class BridgeReceipt
    {
        public string receiptId, status, moodleStatus;
    }

    internal static class BridgeProtocol
    {
        internal static Uri Endpoint(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
                throw new ArgumentException("Use the bridge HTTPS origin, without a path, query or credentials.");
            return uri;
        }
        internal static void ValidateCode(string code)
        {
            if (code == null || code.Length != 8) throw new ArgumentException("Enter the eight-character pairing code.");
            foreach (char c in code)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                    throw new ArgumentException("The pairing code must contain only letters and numbers.");
        }
        internal static void ValidateModule(string module)
        {
            if (Array.IndexOf(new[] { "VR-A1", "VR-A2", "VR-A3", "VR-B1", "VR-B2", "VR-B3" }, module) < 0)
                throw new ArgumentException("Unknown learning module.");
        }
        internal static DateTimeOffset ValidatePairing(BridgePairing pairing, string module)
        {
            if (pairing == null || pairing.moduleId != module || string.IsNullOrWhiteSpace(pairing.learnerId) ||
                string.IsNullOrWhiteSpace(pairing.activityId) || string.IsNullOrWhiteSpace(pairing.sessionToken) ||
                pairing.sessionToken.IndexOfAny(new[] { '\r', '\n' }) >= 0 ||
                !DateTimeOffset.TryParse(pairing.expiresAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiry) ||
                expiry <= DateTimeOffset.UtcNow)
                throw new InvalidDataException("Bridge returned an invalid or expired session.");
            return expiry;
        }
        [Serializable] sealed class CheckpointResponse { public LearningRecord record; }

        // GET /api/checkpoint answers {"record":null} for a learner with no saved progress yet. Unity's JsonUtility
        // never leaves a nested class null: it would return an empty LearningRecord, which then fails validation
        // ("Server checkpoint does not belong to this session"). Read the null explicitly instead.
        internal static LearningRecord ParseCheckpointResponse(string json)
        {
            if (json == null) throw new InvalidDataException("Missing checkpoint response.");
            if (System.Text.RegularExpressions.Regex.IsMatch(json, @"^\s*\{\s*""record""\s*:\s*null\s*\}\s*$")) return null;
            var response = JsonUtility.FromJson<CheckpointResponse>(json);
            if (response == null || response.record == null) throw new InvalidDataException("Missing checkpoint response.");
            return response.record;
        }
        internal static bool Owns(BridgePairing pairing, LearningRecord record) => record != null &&
            record.learnerId == pairing.learnerId && record.activityId == pairing.activityId && record.moduleId == pairing.moduleId &&
            (string.IsNullOrEmpty(pairing.contentVersion) || record.contentVersion == pairing.contentVersion);
    }

    // Contains checkpoints, never credentials. Scope includes bridge origin as well as learner/activity/module.
    internal sealed class BridgeOutbox
    {
        [Serializable] internal sealed class State
        {
            public string acknowledgedAttempt;
            public List<LearningRecord> pending = new List<LearningRecord>();
        }
        readonly string path;
        internal State Data { get; private set; }
        internal BridgeOutbox(string root, Uri origin, BridgePairing pairing)
        {
            string key = JsonUtility.ToJson(new Scope { origin = origin.AbsoluteUri, learner = pairing.learnerId,
                activity = pairing.activityId, module = pairing.moduleId });
            using (var sha = SHA256.Create())
                key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "");
            path = Path.Combine(root, "BridgeOutbox", key + ".json");
            // Fail closed on unreadable queue: silently resetting it can lose the attempt transition chain.
            Data = File.Exists(path) ? JsonUtility.FromJson<State>(File.ReadAllText(path)) : new State();
            if (Data == null || Data.pending == null) throw new InvalidDataException("Invalid bridge outbox.");
            foreach (var record in Data.pending)
                if (!LearningStore.Valid(record) || !BridgeProtocol.Owns(pairing, record))
                    throw new InvalidDataException("Outbox checkpoint does not belong to this session/content.");
        }
        [Serializable] sealed class Scope { public string origin, learner, activity, module; }
        internal void Enqueue(LearningRecord record)
        {
            var copy = JsonUtility.FromJson<LearningRecord>(JsonUtility.ToJson(record));
            int last = Data.pending.Count - 1;
            if (last >= 0 && Data.pending[last].attemptId == copy.attemptId)
            {
                if (Data.pending[last].revision > copy.revision) throw new InvalidDataException("Outbox revision regressed.");
                Data.pending[last] = copy;
            }
            else Data.pending.Add(copy);
            Save();
        }
        // The bridge copy is authoritative. Queued progress that conflicts with it (another headset moved
        // the learner to a different attempt, or already stored newer revisions of this one) is set aside in
        // BridgeOutbox/Quarantine and the queue continues from the bridge state, so a conflict can never block
        // this headset for good. Returns how many queued checkpoints were set aside.
        internal int Reconcile(LearningRecord remote)
        {
            string current = remote?.attemptId;
            bool otherAttempt = Data.pending.Count > 0 && Data.pending[0].attemptId != current && Data.acknowledgedAttempt != current;
            // A crash after server commit but before local acknowledgement is safe to resend idempotently.
            bool olderRevision = remote != null && Data.pending.Count > 0 && Data.pending[0].attemptId == current &&
                Data.pending[0].revision < remote.revision;
            int setAside = otherAttempt || olderRevision ? Quarantine() : 0;
            Data.acknowledgedAttempt = current;
            Save();
            return setAside;
        }
        // Moves every queued checkpoint to BridgeOutbox/Quarantine/<scope>-<utc>.json (kept on the headset).
        internal int Quarantine()
        {
            int count = Data.pending.Count;
            if (count == 0) return 0;
            string folder = Path.Combine(Path.GetDirectoryName(path), "Quarantine");
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "-" +
                DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(target, JsonUtility.ToJson(Data));
            Data.pending.Clear();
            Save();
            return count;
        }
        internal void Acknowledge(LearningRecord sent)
        {
            Data.acknowledgedAttempt = sent.attemptId;
            if (Data.pending.Count > 0 && Data.pending[0].attemptId == sent.attemptId && Data.pending[0].revision == sent.revision)
                Data.pending.RemoveAt(0);
            Save();
        }
        void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(Data));
                stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
    }
}
