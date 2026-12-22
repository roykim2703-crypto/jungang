using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>A compact card expands into a readable card without intercepting clicks.</summary>
public sealed class CardDetails : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private const float PreviewWidth = 400f;
    private const float RelatedWidth = 320f;
    private static CardDetails current;
    private TMP_Text sourceTitle;
    private string title, description, grade;
    private Sprite artwork, frame;
    private GameObject overlay;
    private RectTransform preview;
    private CanvasGroup opacity;
    private Vector2 startPosition, endPosition;
    private float progress, startScale, finalScale;
    private bool used;
    private IReadOnlyList<CardManager.CardData> relatedCards=Array.Empty<CardManager.CardData>();
    private string relatedKey="";

    public void Bind(TMP_Text titleText, string body, string value, Sprite picture, Sprite background,bool isUsed=false,
        IReadOnlyList<CardManager.CardData> related=null)
    {
        string nextRelatedKey=related==null?"":string.Join(",",related.Select(card=>card.Name));
        bool changed = title != titleText.text || description != body || grade != value || artwork != picture||used!=isUsed||relatedKey!=nextRelatedKey;
        sourceTitle = titleText;
        title = titleText.text; description = body; grade = value; artwork = picture; frame = background;
        used=isUsed;relatedCards=related??Array.Empty<CardManager.CardData>();relatedKey=nextRelatedKey;
        if (changed && overlay != null) { Hide(); Show(); }
    }

    public void OnPointerEnter(PointerEventData data) => Show();
    public void OnPointerExit(PointerEventData data) => Hide();
    private void OnDisable() => Hide();
    private void OnDestroy() => Hide();

    private void Show()
    {
        if (sourceTitle == null || overlay != null) return;
        if (current != null && current != this) current.Hide();
        current = this;
        overlay = new GameObject("ExpandedCardPreview", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        Canvas canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 1000;
        opacity = overlay.GetComponent<CanvasGroup>();
        opacity.blocksRaycasts = false; opacity.interactable = false; opacity.alpha = 0;
        preview = MakeRect("Card", overlay.transform);
        preview.sizeDelta = new Vector2(PreviewWidth, 480);
        var frameRect = MakeRect("Frame", preview);
        frameRect.anchorMin = Vector2.zero; frameRect.anchorMax = Vector2.one;
        frameRect.offsetMin = frameRect.offsetMax = Vector2.zero;
        var face = frameRect.gameObject.AddComponent<Image>();
        face.sprite = frame; face.color = frame == null ? new Color(1f, .96f, .86f) : Color.white;
        face.raycastTarget = false;
        RoundedUI.Apply(face, 22f);
        var shadow = frameRect.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0, 0, 0, .4f); shadow.effectDistance = new Vector2(5, -5);
        TMP_Text heading = MakeText("Title", title, 24, TextAlignmentOptions.Center);
        TMP_Text body = MakeText("Description", description, 18, TextAlignmentOptions.TopLeft);
        TMP_Text value = MakeText("Grade", grade, 20, TextAlignmentOptions.Center);
        float titleHeight = Mathf.Max(42, heading.GetPreferredValues(title, PreviewWidth * .84f, 0).y + 8);
        float bodyHeight = Mathf.Max(96, body.GetPreferredValues(description, PreviewWidth * .78f, 0).y + 12);
        float gradeHeight = Mathf.Max(24, value.GetPreferredValues(grade, PreviewWidth * .72f, 0).y + 8);
        // Keep every element inside its printed slot as the card grows for long descriptions.
        float height = Mathf.Max(PreviewWidth * 169f / 100f, titleHeight / .13f, bodyHeight / .23f, gradeHeight / .08f);
        preview.sizeDelta = new Vector2(PreviewWidth, height);
        Place(heading.rectTransform, height * .055f, height * .13f, PreviewWidth * .84f);
        var window = MakeRect("ArtworkWindow", preview);
        Place(window, height * .22f, height * .34f, PreviewWidth * .80f);
        window.SetSiblingIndex(frame == null ? 1 : 0);
        var paper = window.gameObject.AddComponent<Image>();
        paper.color = new Color(1f, .98f, .93f); paper.raycastTarget = false;
        RoundedUI.Apply(paper, 14f);
        window.gameObject.AddComponent<RectMask2D>();
        var imageRect = MakeRect("Artwork", window);
        imageRect.anchorMin = imageRect.anchorMax = imageRect.pivot = new Vector2(.5f, .5f);
        imageRect.anchoredPosition = Vector2.zero;
        Image picture = imageRect.gameObject.AddComponent<Image>();
        RoundedUI.Apply(picture, 14f);
        picture.sprite = artwork; picture.raycastTarget = false; picture.enabled = artwork != null;
        if (artwork != null)
        {
            var fit = imageRect.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = artwork.rect.width / Mathf.Max(1, artwork.rect.height);
        }
        Place(body.rectTransform, height * .57f, height * .23f, PreviewWidth * .78f);
        Place(value.rectTransform, height * .845f, height * .08f, PreviewWidth * .72f);

        Canvas originalCanvas = GetComponentInParent<Canvas>();
        Camera camera = originalCanvas != null && originalCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? originalCanvas.worldCamera : null;
        var corners = new Vector3[4]; ((RectTransform)transform).GetWorldCorners(corners);
        Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        Vector2 topRight = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
        startPosition = (bottomLeft + topRight) * .5f;
        int relatedSign=startPosition.x>Screen.width*.5f?-1:1;
        if(relatedCards.Count>0)BuildRelatedPanel(height,relatedSign);
        float totalWidth=PreviewWidth+(relatedCards.Count>0?12f+RelatedWidth:0f);
        finalScale = Mathf.Min(1f, (Screen.height - 24f) / height, (Screen.width - 24f) / totalWidth);
        startScale = Mathf.Min(finalScale, Mathf.Max(.1f, (topRight.y - bottomLeft.y) / height));
        float halfWidth = PreviewWidth * .5f * finalScale, halfHeight = height * finalScale * .5f;
        float x = startPosition.x > Screen.width * .5f ? bottomLeft.x - halfWidth - 12 : topRight.x + halfWidth + 12;
        float leftExtent=(PreviewWidth*.5f+(relatedCards.Count>0&&relatedSign<0?12f+RelatedWidth:0f))*finalScale;
        float rightExtent=(PreviewWidth*.5f+(relatedCards.Count>0&&relatedSign>0?12f+RelatedWidth:0f))*finalScale;
        endPosition = new Vector2(Mathf.Clamp(x, leftExtent + 12, Screen.width - rightExtent - 12),
            Mathf.Clamp(startPosition.y, halfHeight + 12, Screen.height - halfHeight - 12));
        CardUsedAppearance.Apply(preview.gameObject,used);
        progress = 0; Animate();
    }
    private void BuildRelatedPanel(float height,int sign)
    {
        var panel=MakeRect("RelatedCards",preview);
        panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,.5f);
        panel.anchoredPosition=new Vector2(sign*(PreviewWidth*.5f+12f+RelatedWidth*.5f),0);
        panel.sizeDelta=new Vector2(RelatedWidth,height);
        var background=panel.gameObject.AddComponent<Image>();background.color=new Color(.98f,.94f,.84f,.98f);background.raycastTarget=false;RoundedUI.Apply(background,18f);
        var heading=MakeText("RelatedHeading","연계 카드",22,TextAlignmentOptions.Center,panel);
        PlaceInPanel(heading.rectTransform,.04f,.08f,.86f);
        int count=Mathf.Min(3,relatedCards.Count);float available=.82f/count;
        for(int i=0;i<count;i++)
        {
            var card=relatedCards[i];float top=.14f+i*available;
            var cardTitle=MakeText("RelatedTitle",card.DisplayName,19,TextAlignmentOptions.TopLeft,panel);
            cardTitle.fontStyle=FontStyles.Bold;PlaceInPanel(cardTitle.rectTransform,top,.07f,.86f);
            var cardGrade=MakeText("RelatedGrade",card.GradeLabel,15,TextAlignmentOptions.TopRight,panel);
            PlaceInPanel(cardGrade.rectTransform,top,.07f,.86f);
            var cardBody=MakeText("RelatedDescription",card.explanation,15,TextAlignmentOptions.TopLeft,panel);
            PlaceInPanel(cardBody.rectTransform,top+.085f,available-.105f,.86f);
        }
    }

    private void Update()
    {
        if (preview == null) return;
        progress = Mathf.Min(1, progress + Time.unscaledDeltaTime / .14f); Animate();
    }
    private void Animate()
    {
        float t = Mathf.SmoothStep(0, 1, progress);
        preview.position = Vector2.Lerp(startPosition, endPosition, t);
        preview.localScale = Vector3.one * Mathf.Lerp(startScale, finalScale, t); opacity.alpha = t;
    }
    private void Hide()
    {
        if (overlay != null) { overlay.SetActive(false); Destroy(overlay); }
        overlay = null; preview = null; if (current == this) current = null;
    }
    private static RectTransform MakeRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false); return rect;
    }
    private TMP_Text MakeText(string name, string content, float fontSize, TextAlignmentOptions alignment)
        =>MakeText(name,content,fontSize,alignment,preview);
    private TMP_Text MakeText(string name, string content, float fontSize, TextAlignmentOptions alignment,Transform parent)
    {
        var text = MakeRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = sourceTitle.font; text.fontSize = fontSize; text.enableAutoSizing = false;
        text.margin = Vector4.zero; text.textWrappingMode = TextWrappingModes.Normal;
        text.alignment = alignment; text.color = new Color(.12f, .09f, .06f);
        text.raycastTarget = false; text.text = content; text.overflowMode = TextOverflowModes.Overflow; return text;
    }
    private static void PlaceInPanel(RectTransform rect,float top,float height,float width)
    {
        rect.anchorMin=rect.anchorMax=new Vector2(.5f,1);rect.pivot=new Vector2(.5f,1);
        rect.anchoredPosition=new Vector2(0,-rect.parent.GetComponent<RectTransform>().rect.height*top);
        rect.sizeDelta=new Vector2(RelatedWidth*width,rect.parent.GetComponent<RectTransform>().rect.height*height);
    }
    private static void Place(RectTransform rect, float top, float height, float width)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1); rect.pivot = new Vector2(.5f, 1);
        rect.anchoredPosition = new Vector2(0, -top); rect.sizeDelta = new Vector2(width, height);
    }
}
