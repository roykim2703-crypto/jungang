using System;
using UnityEngine;

public static class AugmentCatalog
{
    [Serializable] private class Catalog { public CardManager.CardData[] cards; }
    public static void Populate(CardManager manager)
    {
        TextAsset source = Resources.Load<TextAsset>("AugmentCatalog");
        if (source == null) return;
        var catalog = JsonUtility.FromJson<Catalog>(source.text.TrimStart('\uFEFF'));
        var artwork = Resources.Load<AugmentArtworkCatalog>("AugmentArtworkCatalog");
        foreach (var card in catalog.cards)
        {
            card.Value=card.NoGrade?0:Mathf.Round((card.CustomTiming?Mathf.Max(1f,card.Value):Mathf.Clamp(card.Value,1f,5f))*2f)/2f;
            if(!card.NoGrade&&!card.CustomTiming)
            {
                card.AvailableFrom=card.Value<3f?CardManager.AcquisitionPhase.Early:card.Value<4.5f?CardManager.AcquisitionPhase.Middle:CardManager.AcquisitionPhase.Late;
                card.AvailableUntil=card.Value<2f?CardManager.AcquisitionPhase.Early:card.Value<3.5f?CardManager.AcquisitionPhase.Middle:CardManager.AcquisitionPhase.Late;
            }
            int usage = card.explanation == null ? -1 : card.explanation.IndexOf("사용법:", StringComparison.Ordinal);
            if (usage >= 0) card.explanation = card.explanation.Substring(0, usage).TrimEnd();
            card.ItemImage = card.Name>=21||artwork == null ? null : artwork.Find(card.DisplayName);
            if (card.ItemImage == null&&card.Name<21)
                Debug.LogWarning($"증강 이미지 연결을 확인하세요: {card.DisplayName}", manager);
        }
        manager.CardList.Clear(); manager.CardList.AddRange(catalog.cards);
    }
}
