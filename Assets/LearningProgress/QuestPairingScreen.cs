using System;
using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
#if UNITY_EDITOR
using Keyboard = UnityEngine.InputSystem.Keyboard;
#endif

namespace Upraise.Learning
{
    // This scene owns only the launch UI; the bridge owns identity, persistence and lesson loading.
    public sealed class QuestPairingScreen : MonoBehaviour
    {
        [SerializeField, Tooltip("Deployment HTTPS origin only, with no path, query, credentials or secret. Leave empty until deployment.")]
        string bridgeOrigin = "";
        // Set per app in this scene: each module is its own Quest app and Moodle activity.
        [SerializeField, Tooltip("This app's module ID (VR-A1 ... VR-B3). Must equal the lesson's own ModuleId.")]
        string moduleId = "VR-A1";
        [SerializeField, Tooltip("Assets/...unity path of the lesson, enabled in Build Settings right after this scene.")]
        string lessonScene = "Assets/HelmetInspection/Scenes/HelmetDefectInspection.unity";
        [SerializeField, Tooltip("Lesson name shown on the pairing panel.")]
        string lessonTitle = "Helmet inspection";
        public const string ScenePath = "Assets/LearningProgress/QuestPairing.unity";
        public string ModuleId => moduleId;
        public string LessonScene => lessonScene;
        public string BridgeOrigin => bridgeOrigin;
        // Same 32 characters the bridge issues: no look-alikes (0/O, 1/I).
        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        readonly List<Button> entryButtons = new List<Button>();
        readonly Text[] slots = new Text[8];
        BridgeLearningClient client;
        Text status;
        Button pair, cancel;
        Transform head, trackingSpace;
        Canvas panel;
        string code = "";
        bool busy;
#if UNITY_EDITOR
        Keyboard editorKeyboard;
#endif

        IEnumerator Start()
        {
            client = FindFirstObjectByType<BridgeLearningClient>();
            if (client == null) client = new GameObject("Bridge Learning Client").AddComponent<BridgeLearningClient>();
            QuestPairingSessionMenu.Ensure(client, moduleId);
            client.StatusChanged += ShowStatus;
            if (EventSystem.current == null)
                new GameObject("Pairing Event System", typeof(EventSystem));
            CreateTrackingRig();
            CreatePanel();
#if UNITY_EDITOR
            editorKeyboard = Keyboard.current;
            if (editorKeyboard != null) editorKeyboard.onTextInput += EnterCharacter;
#endif
            Application.onBeforeRender += UpdateHeadPose;
            Refresh();
            ShowStatus(OriginError() ?? "Open this activity in your learning platform, then enter its headset code.");
            // Let the first tracked head pose arrive before placing the stationary panel.
            yield return null;
            UpdateHeadPose();
            PairingUi.PlaceInFront(panel.transform, head.GetComponent<Camera>(), 1.8f);
        }

        void CreateTrackingRig()
        {
            var rig = new GameObject("Pairing XR Origin", typeof(XROrigin));
            rig.transform.SetParent(transform, false);
            trackingSpace = new GameObject("Tracking Space").transform;
            trackingSpace.SetParent(rig.transform, false);
            var cameraObject = new GameObject("Pairing Head Camera", typeof(Camera), typeof(AudioListener));
            cameraObject.tag = "MainCamera";
            head = cameraObject.transform;
            head.SetParent(trackingSpace, false);
            var camera = cameraObject.GetComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 30f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(12, 24, 35, 255);
            var origin = rig.GetComponent<XROrigin>();
            origin.Camera = camera;
            origin.CameraFloorOffsetObject = trackingSpace.gameObject;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            origin.CameraYOffset = 1.65f;
            head.localPosition = Vector3.zero;
        }

        void Update()
        {
            UpdateHeadPose();
#if UNITY_EDITOR
            if (editorKeyboard == null) return;
            if (editorKeyboard.backspaceKey.wasPressedThisFrame) DeleteCharacter();
            if (editorKeyboard.escapeKey.wasPressedThisFrame) ClearCode();
            if (editorKeyboard.enterKey.wasPressedThisFrame && !busy && code.Length == 8) Pair();
#endif
        }

        void UpdateHeadPose()
        {
            if (head == null) return;
            var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!device.isValid) return;
            // XROrigin manages floor/device origin offsets; head/controller poses share this space.
            if (device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position)) head.localPosition = position;
            if (device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation)) head.localRotation = rotation;
        }

        void CreatePanel()
        {
            panel = PairingUi.Panel("Headset pairing • " + moduleId, transform, new Vector2(1420, 1080));
            panel.worldCamera = head.GetComponent<Camera>();
            PairingUi.Label(panel.transform, "UPRAISE  /  " + moduleId, new Vector2(0, 465), new Vector2(1300, 50), 28, PairingUi.Teal);
            PairingUi.Label(panel.transform, lessonTitle, new Vector2(0, 402), new Vector2(1300, 72), 54, PairingUi.Ink);
            PairingUi.Label(panel.transform, "Pair your headset", new Vector2(0, 335), new Vector2(1300, 50), 32, PairingUi.Ink);
            for (int i = 0; i < slots.Length; i++)
            {
                var cell = PairingUi.Block("Code character " + (i + 1), panel.transform,
                    new Vector2((i - 3.5f) * 133, 238), new Vector2(119, 112), new Color32(221, 232, 235, 255));
                slots[i] = PairingUi.Label(cell.transform, "—", Vector2.zero, new Vector2(110, 100), 64, PairingUi.Ink);
            }
            PairingUi.Label(panel.transform, "Point and release the trigger to select. In the lesson, press left Y for sign-out.",
                new Vector2(0, 142), new Vector2(1300, 55), 26, PairingUi.Ink);
            for (int i = 0; i < Alphabet.Length; i++)
            {
                char character = Alphabet[i];
                var button = PairingUi.Button(panel.transform, character.ToString(),
                    new Vector2((i % 8 - 3.5f) * 135, 54 - (i / 8) * 108), new Vector2(119, 92),
                    () => EnterCharacter(character), false);
                entryButtons.Add(button);
            }
            entryButtons.Add(PairingUi.Button(panel.transform, "Clear", new Vector2(-405, -388), new Vector2(250, 86), ClearCode, false));
            entryButtons.Add(PairingUi.Button(panel.transform, "Delete", new Vector2(-135, -388), new Vector2(250, 86), DeleteCharacter, false));
            pair = PairingUi.Button(panel.transform, "Pair & begin", new Vector2(270, -388), new Vector2(520, 86), Pair, true);
            cancel = PairingUi.Button(panel.transform, "Cancel pairing", new Vector2(0, -388), new Vector2(1060, 86), Cancel, false);
            cancel.gameObject.SetActive(false);
            status = PairingUi.Label(panel.transform, "", new Vector2(0, -478), new Vector2(1300, 80), 26, PairingUi.Ink);
            panel.gameObject.AddComponent<QuestControllerUi>();
        }

        public void EnterCharacter(char character)
        {
            character = char.ToUpperInvariant(character);
            if (busy || code.Length == 8 || Alphabet.IndexOf(character) < 0) return;
            code += character;
            Refresh();
        }
        public void DeleteCharacter()
        {
            if (busy || code.Length == 0) return;
            code = code.Substring(0, code.Length - 1);
            Refresh();
        }
        public void ClearCode()
        {
            if (busy) return;
            code = "";
            Refresh();
        }
        void Refresh()
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != null) slots[i].text = i < code.Length ? code[i].ToString() : "—";
            foreach (var button in entryButtons) button.gameObject.SetActive(!busy);
            if (pair != null)
            {
                pair.gameObject.SetActive(!busy);
                pair.interactable = code.Length == 8 && OriginError() == null;
            }
            if (cancel != null) cancel.gameObject.SetActive(busy);
        }
        string OriginError()
        {
            try { BridgeProtocol.Endpoint(bridgeOrigin); return null; }
            catch (ArgumentException) { return "Setup needed: set Bridge Origin to your deployment HTTPS origin in the pairing scene."; }
        }
        void ShowStatus(string message) { if (status != null) status.text = message; }
        async void Pair()
        {
            if (busy) return;
            try
            {
                BridgeProtocol.Endpoint(bridgeOrigin);
                BridgeProtocol.ValidateCode(code);
                busy = true;
                Refresh();
                await client.PairAndLoadAsync(bridgeOrigin, code, ModuleId, LessonScene);
            }
            catch (Exception error)
            {
                if (this != null) ShowStatus(error.Message + " Request a fresh code if it expired or was already used.");
            }
            finally
            {
                if (this != null) { busy = false; ClearCode(); Refresh(); }
            }
        }
        async void Cancel()
        {
            cancel.interactable = false;
            try { await client.SignOutAsync(); }
            catch (Exception error) { if (this != null) ShowStatus(error.Message); }
            finally { if (this != null) cancel.interactable = true; }
        }
#if UNITY_EDITOR
        [ContextMenu("Check virtual code input")]
        void CheckVirtualCodeInput()
        {
            string previousCode = code;
            bool previousBusy = busy;
            try
            {
                busy = false;
                ClearCode();
                DeleteCharacter();
                UnityEngine.Assertions.Assert.AreEqual("", code);
                foreach (char character in "ab2O1I3!éCD45Z") EnterCharacter(character);
                UnityEngine.Assertions.Assert.AreEqual("AB23CD45", code);
                DeleteCharacter();
                EnterCharacter('z');
                UnityEngine.Assertions.Assert.AreEqual("AB23CD4Z", code);
                busy = true;
                ClearCode();
                DeleteCharacter();
                EnterCharacter('X');
                UnityEngine.Assertions.Assert.AreEqual("AB23CD4Z", code);
                Debug.Log("Virtual code checks passed: normalization, invalid characters, length, editing and busy guard.");
            }
            finally { code = previousCode; busy = previousBusy; Refresh(); }
        }
#endif
        void OnDestroy()
        {
#if UNITY_EDITOR
            if (editorKeyboard != null) editorKeyboard.onTextInput -= EnterCharacter;
#endif
            Application.onBeforeRender -= UpdateHeadPose;
            if (client != null) client.StatusChanged -= ShowStatus;
        }
    }

    internal static class PairingUi
    {
        internal static readonly Color Ink = new Color32(20, 46, 60, 255);
        internal static readonly Color Teal = new Color32(0, 102, 105, 255);
        static Font font;
        internal static Canvas Panel(string name, Transform parent, Vector2 size)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(parent, false);
            root.transform.localScale = Vector3.one * 0.00125f;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            root.GetComponent<RectTransform>().sizeDelta = size;
            Block("Panel", root.transform, Vector2.zero, size, new Color32(244, 247, 246, 255));
            return canvas;
        }
        internal static Image Block(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            root.transform.SetParent(parent, false);
            var rect = root.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = root.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
        internal static Text Label(Transform parent, string text, Vector2 position, Vector2 size, int fontSize, Color color)
        {
            var root = new GameObject(text.Length == 0 ? "Status" : text, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            root.transform.SetParent(parent, false);
            var rect = root.GetComponent<RectTransform>();
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var label = root.GetComponent<Text>();
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.font = font;
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = color;
            label.raycastTarget = false;
            return label;
        }
        internal static Button Button(Transform parent, string text, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action, bool primary)
        {
            var image = Block(text, parent, position, size, primary ? Teal : new Color32(220, 231, 234, 255));
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.72f, 0.92f, 0.9f);
            colors.pressedColor = new Color(0.5f, 0.72f, 0.7f);
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f);
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(action);
            Label(image.transform, text, Vector2.zero, size - new Vector2(12, 8), 32, primary ? Color.white : Ink);
            return button;
        }
        internal static void PlaceInFront(Transform panel, Camera camera, float distance)
        {
            var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            // A world-space canvas reads correctly when its forward axis points away from the viewer.
            panel.SetPositionAndRotation(camera.transform.position + forward * distance, Quaternion.LookRotation(forward, Vector3.up));
        }
    }
}
