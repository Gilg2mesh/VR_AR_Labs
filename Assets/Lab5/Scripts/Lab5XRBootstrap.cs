using System;
using System.Collections;
using UnityEngine;
using Unity.XR.CoreUtils;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace VRLabs
{
    /// <summary>Start XR only for the VR scene, keeping the desktop Lab 1 unchanged.</summary>
    public sealed class Lab5XRBootstrap : MonoBehaviour
    {
        private XRManagerSettings manager;
        private bool ownsRuntime;

        private IEnumerator Start()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lab5-self-test") >= 0)
            {
                Lab2Progress.Instance?.SetRuntimeStatus("Автотест XRI: без OpenXR-сеансу");
                yield break;
            }
            manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null)
            {
                Lab2Progress.Instance?.SetRuntimeStatus("Не налаштовано OpenXR. Виконайте VR Labs / Lab 2 / Configure XR.");
                yield break;
            }
            if (manager.activeLoader == null)
            {
                Lab2Progress.Instance?.SetRuntimeStatus("Запуск OpenXR…");
                // Manual XR initialization must run after all scene Start callbacks.
                yield return null;
                yield return manager.InitializeLoader();
                ownsRuntime = manager.activeLoader != null;
            }
            if (manager.activeLoader == null)
            {
                Lab2Progress.Instance?.SetRuntimeStatus("Увімкніть Meta XR Simulator і знову натисніть Play.");
                Debug.LogWarning("LAB5_XR_UNAVAILABLE: Start Meta XR Simulator, select a Synthetic Environment, then restart Play.");
                yield break;
            }
            manager.StartSubsystems();
            // XROrigin may have started before any input subsystem was available.
            var origin = FindAnyObjectByType<XROrigin>();
            if (origin != null)
                origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            Lab2Progress.Instance?.SetRuntimeStatus("OpenXR запущено — очікування трекінгу");
            Debug.Log("LAB5_XR_STARTED: " + manager.activeLoader.name);
            string previousStatus = "";
            while (manager != null && manager.activeLoader != null)
            {
                bool head = IsTracked(XRNode.Head);
                bool hands = IsTracked(XRNode.LeftHand) && IsTracked(XRNode.RightHand);
                string status = head && hands ? "OpenXR: голова та обидва контролери відстежуються" :
                    head ? "OpenXR: увімкніть Controller для обох рук" : "OpenXR: очікування трекінгу голови";
                if (status != previousStatus)
                {
                    Lab2Progress.Instance?.SetRuntimeStatus(status);
                    previousStatus = status;
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        private static bool IsTracked(XRNode node)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            return device.isValid && device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
        }

        private void OnDestroy()
        {
            if (!ownsRuntime || manager == null) return;
            manager.StopSubsystems();
            manager.DeinitializeLoader();
        }
    }
}
