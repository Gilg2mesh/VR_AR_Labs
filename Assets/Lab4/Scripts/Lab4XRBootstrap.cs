using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Management;

namespace VRLabs
{
    public sealed class Lab4XRBootstrap : MonoBehaviour
    {
        XRManagerSettings manager;
        bool ownsRuntime;
        public string Status { get; private set; } = "Запуск OpenXR…";
        public bool Ready => manager != null && manager.activeLoader != null;
        IEnumerator Start()
        {
            if (Lab4HandDriver.TestMode) { Status = "Автотест: програмні суглоби"; yield break; }
            manager = XRGeneralSettings.Instance ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null) { Status = "Не налаштовано OpenXR"; yield break; }
            if (manager.activeLoader == null)
            {
                yield return null;
                yield return manager.InitializeLoader();
                ownsRuntime = manager.activeLoader != null;
            }
            if (manager.activeLoader == null)
            {
                Status = "Відкрийте Meta XR Simulator та перезапустіть Play";
                Debug.LogWarning("LAB4_XR_UNAVAILABLE"); yield break;
            }
            manager.StartSubsystems();
            var origin = GetComponent<XROrigin>();
            if (origin) origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            Status = "OpenXR активний / очікування Hands";
            Debug.Log("LAB4_XR_STARTED");
        }
        void OnDestroy()
        {
            if (!ownsRuntime || manager == null) return;
            manager.StopSubsystems(); manager.DeinitializeLoader();
        }
    }
}
