using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace VRLabs
{
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class Lab6Bootstrap : MonoBehaviour
    {
        public GameObject runtimeRoot;
        public Lab6Experience experience;
        public string Status { get; private set; } = "Ініціалізація OpenXR…";
        public bool Ready { get; private set; }
        bool ownsLoader;
        static bool earlyOwnsLoader, earlyStarted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetEarlyState() { earlyOwnsLoader = earlyStarted = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void InitializeBeforeMruk()
        {
            const string scenePath = "Assets/Lab6/Scenes/Lab6_MixedReality.unity";
#if UNITY_EDITOR
            if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath) return;
#else
            if (SceneUtility.GetScenePathByBuildIndex(0) != scenePath) return;
#endif
            // MRUK initializes its native scene backend at BeforeSplashScreen. Use the
            // same earlier phase as XRGeneralSettings auto-init, scoped to this MR scene.
            var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null) return;
            if (manager.activeLoader == null) { manager.InitializeLoaderSync(); earlyOwnsLoader = manager.activeLoader != null; }
            if (manager.activeLoader == null) return;
            manager.StartSubsystems(); earlyStarted = true;
            Debug.Log("LAB6_EARLY_XR_INITIALIZED: before MRUK native initialization");
        }

        IEnumerator Start()
        {
            var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            ownsLoader = earlyOwnsLoader;
            if (manager == null) { Status = "Немає налаштувань OpenXR."; yield break; }
            if (!earlyStarted || manager.activeLoader == null)
            { Status = "OpenXR не запущено до MRUK. Запустіть Meta XR Simulator і перезапустіть Play."; Debug.LogError(Status); yield break; }
            runtimeRoot.SetActive(true);
            float until = Time.realtimeSinceStartup + 20;
            while (OVRManager.instance == null || !OVRManager.isHmdPresent)
            {
                if (Time.realtimeSinceStartup > until)
                { Status = "Немає активного Meta HMD. Перевірте профіль Quest і Synthetic Room."; yield break; }
                yield return null;
            }
            Ready = true;
            Status = "OpenXR / Meta XR активні";
            yield return new WaitForSecondsRealtime(1);
            experience.Begin();
        }

        void OnDestroy()
        {
            if (!ownsLoader || XRGeneralSettings.Instance == null) return;
            var manager = XRGeneralSettings.Instance.Manager;
            if (manager == null || manager.activeLoader == null) return;
            manager.StopSubsystems();
            manager.DeinitializeLoader();
        }
    }
}
