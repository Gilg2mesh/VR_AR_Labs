using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace VRLabs
{
    [DisallowMultipleComponent]
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class Lab2Progress : MonoBehaviour
    {
        public static Lab2Progress Instance { get; private set; }

        public TextMesh statusText;
        public TeleportationProvider teleportationProvider;
        public int grabCount;
        public int throwCount;
        public int socketCount;
        public int teleportCount;
        public int collisionCount;

        TeleportationProvider subscribedProvider;
        string runtimeStatus = "XR: очікування запуску";
        string lastEvent = "Візьміть деталь, відпустіть її та встановіть RAM у слот.";
        bool ramInstalled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        void Awake()
        {
            Instance = this;
        }

        void OnEnable()
        {
            SubscribeTeleportation();
            Refresh();
        }

        void Start()
        {
            SubscribeTeleportation();
            Refresh();
        }

        void OnDisable()
        {
            if (subscribedProvider != null)
                subscribedProvider.locomotionEnded -= OnTeleportEnded;
            subscribedProvider = null;
        }

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        void SubscribeTeleportation()
        {
            if (teleportationProvider == null)
                teleportationProvider = FindAnyObjectByType<TeleportationProvider>();
            if (subscribedProvider == teleportationProvider)
                return;
            if (subscribedProvider != null)
                subscribedProvider.locomotionEnded -= OnTeleportEnded;
            subscribedProvider = teleportationProvider;
            if (subscribedProvider != null)
                subscribedProvider.locomotionEnded += OnTeleportEnded;
        }

        public void SetRuntimeStatus(string message)
        {
            runtimeStatus = message;
            Refresh();
        }

        public void RecordGrab(Lab2Part part)
        {
            ++grabCount;
            lastEvent = "Захоплено: " + part.displayName;
            Refresh();
        }

        public void RecordRelease(Lab2Part part, float speed)
        {
            if (speed >= 0.5f)
                ++throwCount;
            lastEvent = "Відпущено: " + part.displayName + " (" + speed.ToString("F1") + " м/с)";
            Refresh();
        }

        public void RecordCollision(Lab2Part part, string otherName)
        {
            ++collisionCount;
            lastEvent = "Зіткнення: " + part.displayName + " / " + otherName;
            Refresh();
        }

        public void RecordSocket(Lab2Part part, bool installed)
        {
            ramInstalled = installed;
            if (installed)
                ++socketCount;
            lastEvent = (installed ? "Встановлено: " : "Вийнято: ") + part.displayName;
            Refresh();
        }

        void OnTeleportEnded(LocomotionProvider provider)
        {
            ++teleportCount;
            lastEvent = "Телепортацію завершено";
            Refresh();
        }

        public void ResetScene()
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        void Refresh()
        {
            if (statusText == null)
                return;
            statusText.text = "ЛР2 - VR-МАЙСТЕРНЯ\n" + runtimeStatus +
                "\nЗахвати: " + grabCount + "   Кидки: " + throwCount +
                "\nТелепортації: " + teleportCount + "   Зіткнення: " + collisionCount +
                "\nВстановлення RAM: " + socketCount + "   Слот: " + (ramInstalled ? "ГОТОВО" : "ПОРОЖНІЙ") +
                "\n" + lastEvent;
            statusText.transform.localScale = Vector3.one;
            var extent = statusText.GetComponent<Renderer>().bounds.size;
            float fit = Mathf.Min(1f, 4.15f / Mathf.Max(0.001f, extent.x), 0.85f / Mathf.Max(0.001f, extent.y));
            statusText.transform.localScale = Vector3.one * fit;
        }
    }
}
