using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRLabs
{
    public sealed class Lab3InfoCards : MonoBehaviour
    {
        public Camera userCamera;
        public bool IsVisible => card != null && card.activeSelf;
        public string CurrentTitle { get; private set; } = "";
        public int shownCount;
        private GameObject card;
        private Text title;
        private Text details;
        private Lab2Part target;
        private readonly List<Lab2Part> hovered = new List<Lab2Part>();

        void Awake()
        {
            card = new GameObject("Component Information Card", typeof(RectTransform), typeof(Canvas));
            card.transform.SetParent(transform, false);
            var rect = card.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(580, 220);
            rect.localScale = Vector3.one * 0.001f;
            var canvas = card.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = userCamera;
            canvas.sortingOrder = 10; // Render above the workshop TextMesh signs, below the tablet.
            var image = card.AddComponent<Image>();
            image.color = new Color(0.025f, 0.065f, 0.105f, 1f);
            image.raycastTarget = false;
            title = Label("Title", new Vector2(20, -18), new Vector2(540, 52), 28, new Color(0.3f, 0.9f, 1));
            details = Label("Details", new Vector2(20, -76), new Vector2(540, 132), 22, Color.white);
            card.SetActive(false);
        }

        Text Label(string name, Vector2 pos, Vector2 size, int fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(card.transform, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = pos; rect.sizeDelta = size;
            var text = go.GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize; text.color = color; text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            return text;
        }

        public void Enter(Lab2Part part) { hovered.Remove(part); hovered.Add(part); Show(part); }
        public void Exit(Lab2Part part)
        {
            hovered.Remove(part);
            if (target == part)
            {
                if (hovered.Count > 0) Show(hovered[hovered.Count - 1]); else Hide();
            }
        }

        public void Show(Lab2Part part)
        {
            if (part == null || card == null) return;
            if (target != part || !IsVisible) ++shownCount;
            target = part;
            CurrentTitle = part.isRam ? "RAM / ОПЕРАТИВНА ПАМ’ЯТЬ" : part.displayName.Contains("sphere") ? "ТЕСТОВА СФЕРА" : "ТЕСТОВИЙ КУБ";
            title.text = CurrentTitle;
            details.text = part.isRam ? "Тримайте модуль за краї.\nСумістіть ключ зі слотом і відпустіть Grip.\nЗелений індикатор підтвердить фіксацію." : "Фізичний зразок для перевірки взаємодії.\nGrip — взяти / відпустити.\nВідпустіть у русі, щоб кинути.";
            card.SetActive(true);
            Position();
        }

        public void Hide() { if (card != null) card.SetActive(false); target = null; CurrentTitle = ""; }
        void LateUpdate() { if (IsVisible) Position(); }
        void Position()
        {
            if (target == null || userCamera == null) return;
            card.transform.position = target.transform.position + Vector3.up * 0.42f;
            Vector3 forward = card.transform.position - userCamera.transform.position;
            if (forward.sqrMagnitude > 0.001f) card.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }
    }
}
