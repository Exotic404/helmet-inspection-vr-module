using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Upraise.Learning
{
    // A small native XR pointer for these stationary button panels only. No keyboard, samples or action-asset dependency.
    public sealed class QuestControllerUi : MonoBehaviour
    {
        sealed class Hand
        {
            internal readonly XRNode node;
            internal LineRenderer line;
            internal Image cursor;
            internal Button hovered, pressed;
            internal PointerEventData data;
            internal EventSystem eventSystem;
            internal bool trigger;
            internal Hand(XRNode node) { this.node = node; }
        }
        readonly Hand[] hands = { new Hand(XRNode.LeftHand), new Hand(XRNode.RightHand) };
        Button[] buttons;
        RectTransform panel;
        Material rayMaterial;

        void Awake()
        {
            panel = (RectTransform)transform;
            buttons = GetComponentsInChildren<Button>(true);
            // UI/Default is retained by the actual panel graphics, including in stripped players.
            rayMaterial = new Material(Shader.Find("UI/Default"));
            for (int i = 0; i < hands.Length; i++)
            {
                var hand = hands[i];
                var root = new GameObject(hand.node + " pointer", typeof(LineRenderer));
                root.transform.SetParent(transform, false);
                hand.line = root.GetComponent<LineRenderer>();
                hand.line.sharedMaterial = rayMaterial;
                hand.line.useWorldSpace = true;
                hand.line.positionCount = 2;
                hand.line.startWidth = 0.003f;
                hand.line.endWidth = 0.0015f;
                hand.line.startColor = hand.line.endColor = i == 0 ? new Color(0.1f, 0.9f, 0.95f) : new Color(1, 0.7f, 0.2f);
                hand.cursor = PairingUi.Block(hand.node + " cursor", transform, Vector2.zero, new Vector2(16, 16), hand.line.startColor);
                hand.cursor.transform.localPosition = new Vector3(0, 0, -0.002f);
            }
        }

        void Update()
        {
            var camera = Camera.main;
            if (camera == null) { ResetHands(); return; }
            var origin = camera.GetComponentInParent<XROrigin>();
            var space = origin != null && origin.CameraFloorOffsetObject != null
                ? origin.CameraFloorOffsetObject.transform : camera.transform.parent;
            foreach (var hand in hands) UpdateHand(hand, space);
        }

        void UpdateHand(Hand hand, Transform space)
        {
            var device = InputDevices.GetDeviceAtXRNode(hand.node);
            if (!device.isValid ||
                (device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked) ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 localPosition) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion localRotation))
            {
                ResetHand(hand);
                return;
            }
            var position = space != null ? space.TransformPoint(localPosition) : localPosition;
            var rotation = space != null ? space.rotation * localRotation : localRotation;
            var ray = new Ray(position, rotation * Vector3.forward);
            var plane = new Plane(panel.forward, panel.position);
            Button target = null;
            bool intersects = plane.Raycast(ray, out float distance) && distance <= 5f;
            var hit = ray.GetPoint(intersects ? distance : 3f);
            bool inside = intersects && panel.rect.Contains((Vector2)panel.InverseTransformPoint(hit));
            if (inside)
            {
                foreach (var button in buttons)
                {
                    if (!button.isActiveAndEnabled || !button.IsInteractable()) continue;
                    var rect = (RectTransform)button.transform;
                    if (rect.rect.Contains((Vector2)rect.InverseTransformPoint(hit))) { target = button; break; }
                }
                hand.cursor.transform.position = hit + panel.forward * 0.003f;
            }
            hand.line.enabled = true;
            hand.line.SetPosition(0, position);
            hand.line.SetPosition(1, hit);
            hand.cursor.gameObject.SetActive(inside);
            if (hand.data == null || hand.eventSystem != EventSystem.current)
            {
                hand.eventSystem = EventSystem.current;
                hand.data = new PointerEventData(hand.eventSystem) { pointerId = hand.node == XRNode.LeftHand ? -101 : -102, button = PointerEventData.InputButton.Left };
            }
            if (target != hand.hovered)
            {
                if (hand.hovered != null) ExecuteEvents.Execute(hand.hovered.gameObject, hand.data, ExecuteEvents.pointerExitHandler);
                hand.hovered = target;
                if (target != null) ExecuteEvents.Execute(target.gameObject, hand.data, ExecuteEvents.pointerEnterHandler);
            }
            bool down = device.TryGetFeatureValue(CommonUsages.triggerButton, out bool trigger) && trigger;
            if (down && !hand.trigger && target != null)
            {
                hand.pressed = target;
                ExecuteEvents.Execute(target.gameObject, hand.data, ExecuteEvents.pointerDownHandler);
            }
            if (!down && hand.trigger && hand.pressed != null)
            {
                var pressed = hand.pressed;
                hand.pressed = null;
                ExecuteEvents.Execute(pressed.gameObject, hand.data, ExecuteEvents.pointerUpHandler);
                if (pressed == target && pressed.isActiveAndEnabled && pressed.IsInteractable())
                    ExecuteEvents.Execute(pressed.gameObject, hand.data, ExecuteEvents.pointerClickHandler);
            }
            hand.trigger = down;
        }
        void ResetHand(Hand hand)
        {
            if (hand.line != null) hand.line.enabled = false;
            if (hand.cursor != null) hand.cursor.gameObject.SetActive(false);
            if (hand.data != null)
            {
                if (hand.pressed != null) ExecuteEvents.Execute(hand.pressed.gameObject, hand.data, ExecuteEvents.pointerUpHandler);
                if (hand.hovered != null) ExecuteEvents.Execute(hand.hovered.gameObject, hand.data, ExecuteEvents.pointerExitHandler);
            }
            hand.pressed = hand.hovered = null;
            hand.trigger = false;
        }
        void ResetHands() { foreach (var hand in hands) ResetHand(hand); }
        void OnDisable() { ResetHands(); }
        void OnDestroy() { if (rayMaterial != null) Destroy(rayMaterial); }
    }
}
