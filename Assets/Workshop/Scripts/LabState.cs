using System.Collections.Generic;
using UnityEngine;

namespace VRLabs
{
    /// <summary>Live evidence of the collision, trigger and installation exercises.</summary>
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    public sealed partial class LabState : MonoBehaviour
    {
        public static LabState Instance;

        public int collisionCount;
        public int triggerCount;
        public int installedCount;

        private readonly Queue<string> events = new Queue<string>();
        private GUIStyle titleStyle;
        private GUIStyle labelStyle;
        private GUIStyle smallStyle;
        private GUIStyle headingStyle;
        private GUIStyle centerStyle;
        private LabPlayer player;

        private void Awake()
        {
            Instance = this;
            AddEvent("Майстерню відкрито. Візьміть RAM клавішею E.");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void RecordCollision(string details)
        {
            collisionCount++;
            AddEvent("COLLISION  " + details);
        }

        public void RecordTrigger(string details)
        {
            triggerCount++;
            AddEvent("TRIGGER  " + details);
        }

        public void RecordInstalled(string details)
        {
            installedCount++;
            AddEvent("ВСТАНОВЛЕНО  " + details);
        }

        private void AddEvent(string details)
        {
            string entry = "[" + Time.timeSinceLevelLoad.ToString("000.0") + " c] " + details;
            events.Enqueue(entry);
            while (events.Count > 6) events.Dequeue();
            Debug.Log("[Workshop] " + details, this);
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, wordWrap = true };
            titleStyle.normal.textColor = Color.white;
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, wordWrap = true };
            labelStyle.normal.textColor = new Color(0.88f, 0.93f, 1f);
            smallStyle = new GUIStyle(labelStyle) { fontSize = 14 };
            headingStyle = new GUIStyle(labelStyle) { fontSize = 13, fontStyle = FontStyle.Bold };
            headingStyle.normal.textColor = new Color(0.32f, 0.84f, 1f);
            centerStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }

        private static void Panel(Rect rect)
        {
            Color oldColor = GUI.color;
            GUI.color = new Color(0.035f, 0.065f, 0.11f, 0.90f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = oldColor;
        }

        private void OnGUI()
        {
            EnsureStyles();
            if (player == null) player = FindAnyObjectByType<LabPlayer>();

            Matrix4x4 previousMatrix = GUI.matrix;
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            float offsetX = (Screen.width - 1280f * scale) * 0.5f;
            float offsetY = (Screen.height - 720f * scale) * 0.5f;
            GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, offsetY, 0), Quaternion.identity, new Vector3(scale, scale, 1));

            Panel(new Rect(20, 20, 472, 154));
            GUI.Label(new Rect(36, 31, 440, 25), "VR / AR  •  ЛАБОРАТОРНА РОБОТА №1", headingStyle);
            GUI.Label(new Rect(36, 56, 440, 36), "Майстерня комп’ютера", titleStyle);
            GUI.Label(new Rect(36, 98, 440, 65), "Киньте предмет на поверхню, перевірте тригер і встановіть модуль RAM у підсвічений слот.", labelStyle);

            bool complete = collisionCount > 0 && triggerCount > 0 && installedCount > 0;
            Panel(new Rect(932, 20, 328, 154));
            GUI.Label(new Rect(948, 31, 296, 25), complete ? "УСІ ЕТАПИ ВИКОНАНО" : "ПРОГРЕС ЕКСПЕРИМЕНТУ", headingStyle);
            GUI.Label(new Rect(948, 60, 296, 27), "Зіткнення: " + collisionCount, labelStyle);
            GUI.Label(new Rect(948, 89, 296, 27), "Входи у тригер: " + triggerCount, labelStyle);
            GUI.Label(new Rect(948, 118, 296, 36), installedCount > 0 ? "RAM: встановлено ✓" : "RAM: очікує встановлення", labelStyle);

            Panel(new Rect(20, 444, 660, 178));
            GUI.Label(new Rect(36, 454, 628, 23), "ЖУРНАЛ ФІЗИЧНИХ ПОДІЙ", headingStyle);
            float y = 479;
            foreach (string entry in events)
            {
                GUI.Label(new Rect(36, y, 628, 23), entry, smallStyle);
                y += 22;
            }

            Color previousColor = GUI.color;
            GUI.color = new Color(0.6f, 0.93f, 1f, 0.92f);
            GUI.DrawTexture(new Rect(637, 357, 6, 6), Texture2D.whiteTexture);
            GUI.color = previousColor;

            if (player != null)
            {
                string hint = player.HeldPart != null
                    ? "У руках: " + player.HeldPart.displayName + "  •  E — відпустити  /  Q — кинути"
                    : (player.TargetPart != null ? "E — взяти " + player.TargetPart.displayName : "Наведіть приціл на предмет і натисніть E");
                Panel(new Rect(700, 548, 560, 74));
                GUI.Label(new Rect(714, 556, 532, 58), hint, centerStyle);
            }

            Panel(new Rect(20, 642, 1240, 58));
            GUI.Label(new Rect(36, 649, 1208, 24), "WASD — рух   •   ПКМ (утримувати) — огляд   •   E — взяти / відпустити   •   Q — кинути   •   R — почати знову   •   ESC — курсор", labelStyle);
            GUI.Label(new Rect(36, 675, 1208, 20), "Клацніть у вікні Game, щоб керувати. У слоті відпустіть RAM клавішею E; зелений індикатор підтвердить встановлення.", smallStyle);
            GUI.matrix = previousMatrix;
        }
    }
}

