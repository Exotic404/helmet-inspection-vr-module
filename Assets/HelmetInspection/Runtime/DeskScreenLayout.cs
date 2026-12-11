using TMPro;
using UnityEngine;

namespace HelmetInspection
{
    /// <summary>
    /// Lines the desk screen text up with the screen artwork behind it (the "screen" region of
    /// T_WS_Panels, 1024 x 904 px, stretched over the whole canvas):
    /// the header row sits beside the orange accent bar, above the orange rule; the title and body
    /// start under the rule, inside the corner brackets, on the bar's left edge; the footer line sits
    /// in the strip under the bottom divider; the completion badge fills the bottom of the content area.
    /// Positions are given in artwork pixels, so they follow the canvas size. Lessons call
    /// <see cref="Apply"/> from Awake, before they cache any text rects.
    /// </summary>
    public static class DeskScreenLayout
    {
        const float ArtW = 1024f, ArtH = 904f;
        const float Left = 54f, Right = 970f;
        const float HeaderLeft = 86f, HeaderRight = 952f, HeaderTop = 50f, HeaderBottom = 116f;
        const float ContentTop = 180f, ContentBottom = 748f;
        const float TitleMax = 140f, TitleGap = 22f, TitleSize = 56f;
        const float FooterTop = 792f, FooterBottom = 882f;
        const float CompletionTop = 566f, CompletionBottom = 744f;

        public static void Apply()
        {
            foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var rect = canvas.transform as RectTransform;
                if (rect == null) continue;
                if (canvas.name == "Start Panel") Intro(rect);
                else if (canvas.name == "Findings Panel") Findings(rect);
            }
        }

        static void Intro(RectTransform canvas)
        {
            Header(canvas, Find(canvas, "Intro Eyebrow"));
            float bodyTop = ContentTop;
            var title = Find(canvas, "Intro Title");
            if (title != null)
            {
                float width = (Right - Left) * canvas.rect.width / ArtW;
                title.enableAutoSizing = false;
                title.fontSize = TitleSize;
                title.textWrappingMode = TextWrappingModes.Normal;
                title.lineSpacing = -4f;
                title.margin = Vector4.zero;
                title.alignment = TextAlignmentOptions.TopLeft;
                float needed = title.GetPreferredValues(title.text, width, 0f).y * ArtH / canvas.rect.height;
                if (needed > TitleMax)
                {
                    title.enableAutoSizing = true;
                    title.fontSizeMin = 28f;
                    title.fontSizeMax = TitleSize;
                    needed = TitleMax;
                }
                Place(canvas, title, Left, ContentTop, Right, ContentTop + needed + 6f);
                bodyTop = ContentTop + needed + TitleGap;
            }
            Body(canvas, Find(canvas, "Intro Body"), bodyTop);
            Footer(canvas, Find(canvas, "Comfort Hint"));
        }

        static void Findings(RectTransform canvas)
        {
            Header(canvas, Find(canvas, "Progress"));
            Body(canvas, Find(canvas, "Defect Detail"), ContentTop);
            Footer(canvas, Find(canvas, "Data Provenance"));
            var completion = canvas.Find("Completion Panel") as RectTransform;
            if (completion == null) return;
            PlaceRect(canvas, completion, Left, CompletionTop, Right, CompletionBottom);
            foreach (var text in completion.GetComponentsInChildren<TMP_Text>(true))
            {
                var r = text.rectTransform;
                if (r.parent != completion) continue;
                r.anchorMin = Vector2.zero;
                r.anchorMax = Vector2.one;
                r.pivot = new Vector2(.5f, .5f);
                r.offsetMin = new Vector2(28f, 14f);
                r.offsetMax = new Vector2(-28f, -14f);
                text.margin = Vector4.zero;
                text.alignment = TextAlignmentOptions.Center;
                text.textWrappingMode = TextWrappingModes.Normal;
                text.enableAutoSizing = true;
                text.fontSizeMin = 24f;
                text.fontSizeMax = 46f;
            }
        }

        // One line beside the orange accent bar, centred on it, shrinking rather than wrapping.
        static void Header(RectTransform canvas, TMP_Text text)
        {
            if (text == null) return;
            Place(canvas, text, HeaderLeft, HeaderTop, HeaderRight, HeaderBottom);
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.enableAutoSizing = true;
            text.fontSizeMin = 18f;
            text.fontSizeMax = 44f;
        }

        static void Body(RectTransform canvas, TMP_Text text, float top)
        {
            if (text == null) return;
            float size = Mathf.Min(text.enableAutoSizing ? text.fontSizeMax : text.fontSize, 40f);
            Place(canvas, text, Left, top, Right, ContentBottom);
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            text.enableAutoSizing = true;
            text.fontSizeMin = 22f;
            text.fontSizeMax = size;
        }

        static void Footer(RectTransform canvas, TMP_Text text)
        {
            if (text == null) return;
            float size = Mathf.Min(text.enableAutoSizing ? text.fontSizeMax : text.fontSize, 30f);
            Place(canvas, text, Left, FooterTop, Right, FooterBottom);
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.enableAutoSizing = true;
            text.fontSizeMin = 16f;
            text.fontSizeMax = size;
        }

        static TMP_Text Find(RectTransform canvas, string name)
        {
            var child = canvas.Find(name);
            return child != null ? child.GetComponent<TMP_Text>() : null;
        }

        static void Place(RectTransform canvas, TMP_Text text, float x0, float y0, float x1, float y1) =>
            PlaceRect(canvas, text.rectTransform, x0, y0, x1, y1);

        // x0..x1 / y0..y1 are artwork pixels, measured from the screen's top-left corner.
        static void PlaceRect(RectTransform canvas, RectTransform r, float x0, float y0, float x1, float y1)
        {
            var size = canvas.rect.size;
            float sx = size.x / ArtW, sy = size.y / ArtH;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f);
            r.sizeDelta = new Vector2((x1 - x0) * sx, (y1 - y0) * sy);
            r.anchoredPosition = new Vector2(((x0 + x1) * .5f - ArtW * .5f) * sx, (ArtH * .5f - (y0 + y1) * .5f) * sy);
        }
    }
}
