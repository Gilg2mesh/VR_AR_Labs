using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    [DefaultExecutionOrder(-11000)]
    public sealed class Lab4HandDriver : MonoBehaviour, IXRInputButtonReader
    {
        public bool leftHand;
        public Transform trackingSpace;
        public XRDirectInteractor direct;
        public Transform indexTip;
        public Material handMaterial;
        public float pinchCloseDistance = .025f;
        public float pinchReleaseDistance = .045f;
        public bool TrackingValid { get; private set; }
        public bool IndexExtended { get; private set; }
        public bool IsPinching { get; private set; }
        public int PinchCount { get; private set; }
        public int ValidJointCount { get; private set; }
        public float PinchDistance { get; private set; }
        public string Source => fixture ? "Programmatic joint fixture" : "OpenXR / XRHandSubsystem";
        public XRHandSubsystem Subsystem => subsystem;
        public Vector3 WristPosition => world[0].position;
        public Vector3 ThumbTipPosition => world[5].position;
        public Vector3 IndexTipPosition => world[10].position;
        public static bool TestMode => Array.IndexOf(Environment.GetCommandLineArgs(), "--lab4-self-test") >= 0;

        public static readonly XRHandJointID[] JointIds = {
            XRHandJointID.Wrist, XRHandJointID.Palm,
            XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip,
            XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip,
            XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip,
            XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip,
            XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip };
        static readonly int[] Parents = { -1, 0, 0, 2, 3, 4, 0, 6, 7, 8, 9, 0, 11, 12, 13, 14, 0, 16, 17, 18, 19, 0, 21, 22, 23, 24 };
        readonly Pose[] world = new Pose[26];
        readonly bool[] valid = new bool[26];
        readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
        readonly Transform[] joints = new Transform[26];
        readonly Transform[] bones = new Transform[26];
        XRHandSubsystem subsystem;
        GameObject visualRoot;
        Collider tipCollider;
        Collider grabCollider;
        bool fixture, armed;
        int performedFrame = -1, completedFrame = -1;
        float nextDiscovery;

        void Awake()
        {
            grabCollider = direct.GetComponent<Collider>();
            tipCollider = indexTip.GetComponent<Collider>();
            var reader = new XRInputButtonReader { inputSourceMode = XRInputButtonReader.InputSourceMode.ObjectReference };
            reader.SetObjectReference(this);
            direct.selectInput = reader;
            direct.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.State;
            visualRoot = new GameObject((leftHand ? "Left" : "Right") + " articulated hand joints");
            visualRoot.transform.SetParent(transform, false);
            for (int i = 0; i < 26; i++)
            {
                joints[i] = Visual(PrimitiveType.Sphere, JointIds[i].ToString());
                joints[i].localScale = Vector3.one * (i == 1 ? .035f : .015f);
                if (Parents[i] >= 0) bones[i] = Visual(PrimitiveType.Cylinder, "Bone " + JointIds[i]);
            }
            SetLost();
        }

        Transform Visual(PrimitiveType shape, string label)
        {
            var obj = GameObject.CreatePrimitive(shape); obj.name = label;
            Destroy(obj.GetComponent<Collider>());
            obj.transform.SetParent(visualRoot.transform, false);
            obj.GetComponent<Renderer>().sharedMaterial = handMaterial;
            return obj.transform;
        }

        void Update()
        {
            if (!fixture)
            {
                if ((subsystem == null || !subsystem.running) && Time.unscaledTime >= nextDiscovery)
                {
                    nextDiscovery = Time.unscaledTime + .5f;
                    subsystems.Clear(); SubsystemManager.GetSubsystems(subsystems);
                    subsystem = subsystems.Find(s => s.running);
                }
                Array.Clear(valid, 0, valid.Length);
                if (subsystem != null && subsystem.running)
                {
                    var hand = leftHand ? subsystem.leftHand : subsystem.rightHand;
                    if (hand.isTracked)
                        for (int i = 0; i < JointIds.Length; i++)
                            if (hand.GetJoint(JointIds[i]).TryGetPose(out var pose))
                            {
                                valid[i] = true;
                                world[i] = new Pose(trackingSpace.TransformPoint(pose.position), trackingSpace.rotation * pose.rotation);
                            }
                }
            }
            ValidJointCount = 0;
            foreach (bool v in valid) if (v) ++ValidJointCount;
            if (!valid[0] || !valid[5] || !valid[7] || !valid[8] || !valid[10]) { SetLost(); return; }
            TrackingValid = true;
            visualRoot.SetActive(true);
            grabCollider.enabled = true;
            direct.enabled = true;
            PinchDistance = Vector3.Distance(world[5].position, world[10].position);
            if (PinchDistance >= pinchReleaseDistance) armed = true;
            bool pinched = armed && (IsPinching ? PinchDistance < pinchReleaseDistance : PinchDistance <= pinchCloseDistance);
            SetPinch(pinched);
            Vector3 a = world[8].position - world[7].position;
            Vector3 b = world[10].position - world[8].position;
            IndexExtended = !IsPinching && a.sqrMagnitude > .00001f && b.sqrMagnitude > .00001f && Vector3.Dot(a.normalized, b.normalized) > .65f;
            direct.transform.SetPositionAndRotation((world[5].position + world[10].position) * .5f, world[0].rotation);
            indexTip.SetPositionAndRotation(world[10].position, world[10].rotation);
            tipCollider.enabled = IndexExtended;
            for (int i = 0; i < 26; i++)
            {
                joints[i].gameObject.SetActive(valid[i]);
                if (valid[i]) joints[i].SetPositionAndRotation(world[i].position, world[i].rotation);
                int p = Parents[i]; if (p < 0) continue;
                bool show = valid[i] && valid[p]; bones[i].gameObject.SetActive(show);
                if (!show) continue;
                Vector3 delta = world[i].position - world[p].position;
                bones[i].position = (world[i].position + world[p].position) * .5f;
                if (delta.sqrMagnitude > .000001f) bones[i].rotation = Quaternion.FromToRotation(Vector3.up, delta);
                bones[i].localScale = new Vector3(.011f, delta.magnitude * .5f, .011f);
            }
        }

        void SetPinch(bool value)
        {
            if (value == IsPinching) return;
            IsPinching = value;
            if (value) { performedFrame = Time.frameCount; ++PinchCount; }
            else completedFrame = Time.frameCount;
        }
        void SetLost()
        {
            TrackingValid = false; IndexExtended = false; armed = false;
            SetPinch(false);
            if (tipCollider) tipCollider.enabled = false;
            if (grabCollider) grabCollider.enabled = false;
            if (direct) direct.enabled = false;
            if (visualRoot) visualRoot.SetActive(false);
        }
        void OnDisable() { SetLost(); }

        // Test-only poses exercise the same gesture/contact pipeline. They cannot be enabled by a normal launch.
        public void SetFixturePose(Pose[] poses, bool[] validity)
        {
            if (!TestMode) throw new InvalidOperationException("Joint fixtures require --lab4-self-test.");
            if (poses == null || validity == null || poses.Length != 26 || validity.Length != 26) throw new ArgumentException("26 joints required.");
            fixture = true;
            Array.Copy(poses, world, 26); Array.Copy(validity, valid, 26);
        }
        public bool ReadIsPerformed() => TrackingValid && IsPinching;
        public bool ReadWasPerformedThisFrame() => performedFrame == Time.frameCount;
        public bool ReadWasCompletedThisFrame() => completedFrame == Time.frameCount;
        public float ReadValue() => ReadIsPerformed() ? 1 : 0;
        public bool TryReadValue(out float value) { value = ReadValue(); return TrackingValid; }
    }
}
