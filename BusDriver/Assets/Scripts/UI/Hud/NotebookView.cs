using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.UI.Screens;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BusDriver.UI.Hud {
    // The open notebook: a paper page of short driving notes, over the view until it is closed.
    public sealed class NotebookView : MonoBehaviour {
        DashNotebook notes;
        ShiftServices shift;
        TMP_Text fontSource;
        GameObject root;
        TMP_Text body;
        TMP_Text pageText;
        TMP_Text nextText;
        TMP_Text closeText;
        int page;

        public void Bind(ShiftServices services, TMP_Text font) {
            Unbind();
            shift = services;
            notes = services.Notebook;
            fontSource = font;
            if (notes == null) {
                return;
            }
            notes.OnChanged += Refresh;
            if (shift.Game != null) {
                shift.Game.Input.OnBindingsChanged += Refresh;
            }
            EnsurePage();
            Refresh();
        }

        void OnDestroy() {
            Unbind();
        }

        void Unbind() {
            if (notes != null) {
                notes.OnChanged -= Refresh;
            }
            if (shift != null && shift.Game != null) {
                shift.Game.Input.OnBindingsChanged -= Refresh;
            }
        }

        void Update() {
            if (notes == null || !notes.IsOpen || shift == null || shift.Game == null) {
                return;
            }
            if (!shift.Game.Input.Actions.RefuseRider.WasPressedThisFrame()) {
                return;
            }
            int count = UIText.NotebookPages.Length;
            if (count == 0) {
                return;
            }
            page = (page + 1) % count;
            ShowPage();
        }

        void Refresh() {
            if (root == null) {
                return;
            }
            bool open = notes != null && notes.IsOpen;
            if (open && !root.activeSelf) {
                page = 0;
            }
            if (root.activeSelf != open) {
                root.SetActive(open);
            }
            if (!open || shift == null || shift.Game == null) {
                return;
            }
            ShowPage();
        }

        void ShowPage() {
            int count = UIText.NotebookPages.Length;
            if (count == 0 || body == null) {
                return;
            }
            if (page < 0 || page >= count) {
                page = 0;
            }
            body.text = UIText.NotebookPages[page];
            if (pageText != null) {
                pageText.text = (page + 1) + " / " + count;
            }
            if (nextText != null) {
                string next = PromptGlyphs.Key(shift.Game.Input, "RefuseRider");
                nextText.text = PromptGlyphs.Lines(shift.Game.Input, next + "   " + UIText.NotebookNext);
            }
            if (closeText != null) {
                string key = PromptGlyphs.Key(shift.Game.Input, "AcceptRider");
                closeText.text = PromptGlyphs.Lines(shift.Game.Input, key + "   " + UIText.NotebookClose);
            }
        }

        void EnsurePage() {
            if (root != null) {
                return;
            }
            root = new GameObject("Notebook", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            RectTransform panel = (RectTransform)root.transform;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.one;
            panel.offsetMin = Vector2.zero;
            panel.offsetMax = Vector2.zero;
            Image dim = root.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = false;

            RectTransform paper = NewRect("Paper", root.transform);
            paper.anchorMin = new Vector2(0.5f, 0.5f);
            paper.anchorMax = new Vector2(0.5f, 0.5f);
            paper.pivot = new Vector2(0.5f, 0.5f);
            paper.sizeDelta = new Vector2(640f, 740f);
            Image page = paper.gameObject.AddComponent<Image>();
            page.color = new Color(0.8f, 0.74f, 0.62f, 1f);
            page.raycastTarget = false;

            TMP_Text title = AddText("Title", paper, UIText.NotebookTitle, 34f, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            title.color = new Color(0.16f, 0.1f, 0.07f, 1f);
            Band(title.rectTransform, 1f, new Vector2(0f, -28f), 48f);

            pageText = AddText("Page", paper, "", 22f, FontStyles.Normal, TextAlignmentOptions.TopRight);
            pageText.color = new Color(0.28f, 0.18f, 0.12f, 1f);
            Band(pageText.rectTransform, 1f, new Vector2(0f, -28f), 48f);

            body = AddText("Body", paper, "", 32f, FontStyles.Normal, TextAlignmentOptions.Center);
            body.color = new Color(0.18f, 0.12f, 0.08f, 1f);
            body.textWrappingMode = TextWrappingModes.Normal;
            body.lineSpacing = 8f;
            body.rectTransform.anchorMin = Vector2.zero;
            body.rectTransform.anchorMax = Vector2.one;
            body.rectTransform.offsetMin = new Vector2(48f, 96f);
            body.rectTransform.offsetMax = new Vector2(-48f, -96f);

            nextText = AddText("Next", paper, "", 22f, FontStyles.Normal, TextAlignmentOptions.BottomLeft);
            nextText.color = new Color(0.28f, 0.18f, 0.12f, 1f);
            Band(nextText.rectTransform, 0f, new Vector2(0f, 24f), 36f);

            closeText = AddText("Close", paper, "", 22f, FontStyles.Normal, TextAlignmentOptions.BottomRight);
            closeText.color = new Color(0.28f, 0.18f, 0.12f, 1f);
            Band(closeText.rectTransform, 0f, new Vector2(0f, 24f), 36f);

            root.SetActive(false);
        }

        TMP_Text AddText(string labelName, Transform parent, string text, float size, FontStyles style, TextAlignmentOptions align) {
            RectTransform rect = NewRect(labelName, parent);
            TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.alignment = align;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            if (fontSource != null) {
                label.font = fontSource.font;
                label.fontSharedMaterial = fontSource.fontSharedMaterial;
            }
            return label;
        }

        static RectTransform NewRect(string rectName, Transform parent) {
            GameObject go = new GameObject(rectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        // A strip along the top (anchorY 1) or bottom (anchorY 0), inset 36px on each side
        static void Band(RectTransform rect, float anchorY, Vector2 anchored, float height) {
            rect.anchorMin = new Vector2(0f, anchorY);
            rect.anchorMax = new Vector2(1f, anchorY);
            rect.pivot = new Vector2(0.5f, anchorY);
            rect.anchoredPosition = anchored;
            rect.sizeDelta = new Vector2(-72f, height);
        }
    }
}
