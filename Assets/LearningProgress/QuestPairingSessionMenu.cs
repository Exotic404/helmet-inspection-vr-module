using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
#if UNITY_EDITOR
using Keyboard = UnityEngine.InputSystem.Keyboard;
#endif

namespace Upraise.Learning
{
    // A separate, opt-in session panel: never modifies or replaces the lesson's existing UI.
    public sealed class QuestPairingSessionMenu : MonoBehaviour
    {
        static QuestPairingSessionMenu instance;
        BridgeLearningClient client;
        Canvas panel;
        Text status;
        Button signOut, resume;
        bool wasDown, ending, returnFailed;

        string moduleId;
        internal static void Ensure(BridgeLearningClient bridge, string module)
        {
            if (instance != null) return;
            var root = new GameObject("Bridge session controls (left Y)");
            instance = root.AddComponent<QuestPairingSessionMenu>();
            instance.client = bridge;
            instance.moduleId = module;
            DontDestroyOnLoad(root);
            instance.BuildPanel();
        }
        void BuildPanel()
        {
            panel = PairingUi.Panel("Session controls", transform, new Vector2(1000, 500));
            PairingUi.Label(panel.transform, "HEADSET SESSION  /  " + moduleId, new Vector2(0, 180), new Vector2(940, 60), 32, PairingUi.Teal);
            status = PairingUi.Label(panel.transform, "", new Vector2(0, 70), new Vector2(900, 140), 28, PairingUi.Ink);
            resume = PairingUi.Button(panel.transform, "Resume lesson", new Vector2(-235, -90), new Vector2(440, 95), Hide, false);
            signOut = PairingUi.Button(panel.transform, "Sign out & pair again", new Vector2(235, -90), new Vector2(440, 95), SignOut, true);
            PairingUi.Label(panel.transform, "Progress stays on this headset and is delivered by the bridge.", new Vector2(0, -195), new Vector2(940, 65), 24, PairingUi.Ink);
            panel.gameObject.AddComponent<QuestControllerUi>();
            Hide();
        }
        void Update()
        {
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool down = left.TryGetFeatureValue(CommonUsages.secondaryButton, out bool pressed) && pressed;
#if UNITY_EDITOR
            down |= Keyboard.current != null && Keyboard.current.f1Key.isPressed;
#endif
            if (!client.IsPaired && !ending && !returnFailed) Hide();
            else if (client.IsPaired && down && !wasDown && !ending)
            {
                if (panel.gameObject.activeSelf) Hide();
                else
                {
                    var camera = Camera.main;
                    if (camera != null)
                    {
                        if (EventSystem.current == null)
                            new GameObject("Pairing Session Event System", typeof(EventSystem));
                        panel.worldCamera = camera;
                        PairingUi.PlaceInFront(panel.transform, camera, 1.4f);
                        panel.gameObject.SetActive(true);
                    }
                }
            }
            wasDown = down;
            if (panel.gameObject.activeSelf && !ending && !returnFailed) status.text = client.Status;
        }
        void Hide() { panel.gameObject.SetActive(false); }
        async void SignOut()
        {
            if (ending) return;
            ending = true;
            returnFailed = false;
            signOut.interactable = resume.interactable = false;
            status.text = "Signing out. Retaining your saved progress…";
            try
            {
                await client.SignOutAsync();
                Hide();
            }
            catch (Exception error)
            {
                returnFailed = true;
                status.text = "Return to pairing failed: " + error.Message + " Try sign-out again, or restart the application.";
            }
            finally
            {
                ending = false;
                signOut.interactable = true;
                resume.interactable = !returnFailed;
            }
        }
        void OnDestroy() { if (instance == this) instance = null; }
    }
}
