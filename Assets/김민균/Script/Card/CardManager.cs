using System;
using System.Collections.Generic;
using UnityEngine;

public class CardManager : MonoBehaviour

{
    public enum AcquisitionPhase { Early, Middle, Late }
    public enum PlayerSide { Black, White }

    [Serializable]
    public class CardData
    {
        public int Name;
        public float Value;
        public Sprite ItemImage;
        public string explanation;
        public bool Have;
        public bool Used;
        // Shown to the opponent by light, the sealing sword or a sprung trap.
        public bool Revealed;
        public int ResolvedAbility = -1;
        public string DisplayName;
        public string Category;
        public bool CustomTiming,NoGrade,PassiveOnAcquire;
        public string GradeLabel=>NoGrade?"무등급":$"등급 {Value:0.#}";
        public AcquisitionPhase AvailableFrom = AcquisitionPhase.Early;
        public AcquisitionPhase AvailableUntil = AcquisitionPhase.Late;
}
    public List<CardData> CardList = new List<CardData>();

    [Header("카드 획득: 흑·백 합산 착수 수")]
    [Min(1)] public int StonesPerReward = 30;
    [Min(1)] public int MaxRewardRounds = 4;
    [Min(1)] public int EarlyPhaseLastStone = 30;
    [Min(2)] public int MiddlePhaseLastStone = 90;
    [Range(0,100)] public int LovePartnerOfferChance=25;
    [Tooltip("각 플레이어의 후보 3장 중 최소 이 수만큼은 원본 증강(ID 0~20)으로 채운다.")]
    [Range(0,3)] public int MinOriginalOffers=1;
    public const int LastOriginalCardId=20;
    public void ConfigureRewardTiming(int seconds)
    {
        StonesPerReward=seconds<=180?15:seconds<=300?20:seconds<=600?30:seconds<=900?40:50;
        EarlyPhaseLastStone=StonesPerReward;MiddlePhaseLastStone=StonesPerReward*3;
    }
    [SerializeField] private CardAcquisitionUI acquisitionUI;
    [Header("같은 시드와 카드 설정은 같은 순서로 추첨")]
    public bool UseFixedSeed;
    public int FixedSeed = 12345;
    [SerializeField] private int currentSeed;
    [SerializeField] private int placedStoneCount;
    [SerializeField] private int rewardRoundCount;
    [SerializeField] private List<CardData> blackInventory = new List<CardData>();
    [SerializeField] private List<CardData> whiteInventory = new List<CardData>();
    [Header("턴당 카드 사용 제한")]
    [SerializeField] private bool currentTurnIsBlack = true;
    [SerializeField] private bool cardUsedThisTurn;

    private System.Random random;
    private CardData[] blackOffers = Array.Empty<CardData>();
    private CardData[] whiteOffers = Array.Empty<CardData>();
    private bool blackSelected;
    private bool whiteSelected;
    private bool turnInitialized;
    public bool IsChoosing { get; private set; }
    public bool SimultaneousSelection=>AugmentMatch.Instance!=null&&AugmentMatch.Instance.LocalSide!=0;
    public bool HasSelected(bool black)=>black?blackSelected:whiteSelected;
    public int CurrentSeed => currentSeed;
    public int PlacedStoneCount => placedStoneCount;
    public int RewardRoundCount => rewardRoundCount;
    public bool HasMoreRewards => rewardRoundCount < Mathf.Max(1, MaxRewardRounds);
    public int StonesUntilNextReward
    {
        get
        {
            if (!HasMoreRewards) return 0;
            int targetStoneCount = rewardRoundCount * Mathf.Max(1, StonesPerReward);
            return Mathf.Max(0, targetStoneCount - placedStoneCount);
        }
    }
    public float RewardProgress01
    {
        get
        {
            if (!HasMoreRewards) return 1f;
            if (rewardRoundCount == 0) return 0f;
            int interval = Mathf.Max(1, StonesPerReward);
            int previousTarget = (rewardRoundCount - 1) * interval;
            return Mathf.Clamp01((placedStoneCount - previousTarget) / (float)interval);
        }
    }
    public bool CurrentTurnIsBlack => currentTurnIsBlack;
    public bool CardUsedThisTurn => cardUsedThisTurn;
    public IReadOnlyList<CardData> BlackInventory => blackInventory;
    public IReadOnlyList<CardData> WhiteInventory => whiteInventory;
    public IReadOnlyList<CardData> GetRelatedCards(CardData selected)
    {
        if(selected==null||selected.Name<0||string.IsNullOrWhiteSpace(selected.DisplayName))return Array.Empty<CardData>();
        var related=new List<CardData>();
        string selectedText=selected.explanation??string.Empty;
        foreach(var candidate in CardList)
        {
            if(candidate==null||candidate.Name==selected.Name||string.IsNullOrWhiteSpace(candidate.DisplayName))continue;
            string candidateText=candidate.explanation??string.Empty;
            if(selectedText.IndexOf(candidate.DisplayName,StringComparison.Ordinal)>=0||
               candidateText.IndexOf(selected.DisplayName??string.Empty,StringComparison.Ordinal)>=0)
                related.Add(candidate);
        }
        return related;
    }
    public bool AllAcquiredCardsUsed=>!IsChoosing&&blackInventory.Count>0&&whiteInventory.Count>0
        &&blackInventory.TrueForAll(c=>c!=null&&c.Used)&&whiteInventory.TrueForAll(c=>c!=null&&c.Used);
    public event Action AcquisitionCompleted;
    public event Action<bool, CardData> CardAcquired;
    public event Action<PlayerSide, CardData> CardAcquiredForPlayer;
    public event Action CardAvailabilityChanged;
    public event Action RewardProgressChanged;

    private void Awake()
    {
        // Added cards (ID 21+) take artwork from Resources/AugmentArt/<ID> unless the Inspector already assigns one.
        foreach (CardData card in CardList)
            if (card != null && card.ItemImage == null && card.Name >= 21)
                card.ItemImage = Resources.Load<Sprite>("AugmentArt/" + card.Name);
        InitializeSeed(UseFixedSeed ? FixedSeed : Guid.NewGuid().GetHashCode());
        if (acquisitionUI != null) acquisitionUI.Hide();
    }

    public void InitializeSeed(int seed)
    {
        currentSeed = seed;
        random = new System.Random(seed);
    }

    public AcquisitionPhase GetPhase(int stoneCount)
    {
        // A reward on a phase boundary belongs to the new phase.
        if (stoneCount < EarlyPhaseLastStone) return AcquisitionPhase.Early;
        return stoneCount < MiddlePhaseLastStone ? AcquisitionPhase.Middle : AcquisitionPhase.Late;
    }

    /// <summary>시드 기반 범위 난수. 시작값 포함, 끝값 제외.</summary>
    public int RandomInRange(int startInclusive, int endExclusive)
    {
        if (endExclusive <= startInclusive) throw new ArgumentOutOfRangeException(nameof(endExclusive));
        if (random == null) InitializeSeed(UseFixedSeed ? FixedSeed : Guid.NewGuid().GetHashCode());
        return random.Next(startInclusive, endExclusive);
    }

    /// <summary>카드 목록의 [시작, 끝) 범위와 획득 시기를 모두 적용한다. Name이 같은 카드는 같은 종류다.</summary>
    public bool TryDrawOffers(AcquisitionPhase phase, int startInclusive, int endExclusive,
        out CardData[] black, out CardData[] white)
    {
        black = Array.Empty<CardData>();
        white = Array.Empty<CardData>();
        if (startInclusive < 0 || endExclusive > CardList.Count || startInclusive >= endExclusive) return false;
        var candidates = new List<CardData>();
        var uniqueNames = new HashSet<int>();
        for (int i = startInclusive; i < endExclusive; i++)
        {
            CardData card = CardList[i];
            if (card != null && card.AvailableFrom <= phase && phase <= card.AvailableUntil && uniqueNames.Add(card.Name))
                candidates.Add(card);
        }
        // 후보가 부족하면 중복으로 채우거나 무한 재추첨하지 않는다.
        if (candidates.Count < 6) return false;
        candidates.RemoveAll(c=>c.Name==50||c.Name==53);
        if(candidates.Count<6)return false;
        var drawn = new CardData[6];
        for (int i = 0; i < drawn.Length; i++)
        {
            int index = RandomInRange(i, candidates.Count);
            CardData selected = candidates[index];
            candidates[index] = candidates[i];
            candidates[i] = selected;
            drawn[i] = selected;
        }
        black = new[] { drawn[0], drawn[1], drawn[2] };
        white = new[] { drawn[3], drawn[4], drawn[5] };
        var partner=CardList.Find(c=>c.Name==50);
        if(partner!=null&&phase>=partner.AvailableFrom&&phase<=partner.AvailableUntil)
        {
            if(blackInventory.Exists(c=>c.Name==49)&&RandomInRange(0,100)<LovePartnerOfferChance)black[RandomInRange(0,3)]=partner;
            if(whiteInventory.Exists(c=>c.Name==49)&&RandomInRange(0,100)<LovePartnerOfferChance)white[RandomInRange(0,3)]=partner;
        }
        var giant=CardList.Find(c=>c.Name==53);
        if(giant!=null&&phase>=giant.AvailableFrom&&phase<=giant.AvailableUntil)
        {
            if(whiteInventory.Exists(c=>c.Name==23))ReplaceOfferPreserving(black,giant,50);
            if(blackInventory.Exists(c=>c.Name==23))ReplaceOfferPreserving(white,giant,50);
        }
        // The original cards carry the game's feel; never let the added cards crowd them out of a hand.
        var spareOriginals=new List<CardData>();
        for(int i=drawn.Length;i<candidates.Count;i++)if(candidates[i].Name<=LastOriginalCardId)spareOriginals.Add(candidates[i]);
        EnsureOriginals(black,spareOriginals);
        EnsureOriginals(white,spareOriginals);
        return true;
    }
    private void EnsureOriginals(CardData[] hand,List<CardData> spare)
    {
        int originals=Array.FindAll(hand,c=>c.Name<=LastOriginalCardId).Length;
        for(int i=hand.Length-1;i>=0&&originals<MinOriginalOffers&&spare.Count>0;i--)
        {
            if(hand[i].Name<=LastOriginalCardId||hand[i].Name==50||hand[i].Name==53)continue;
            int index=RandomInRange(0,spare.Count);
            hand[i]=spare[index];spare.RemoveAt(index);originals++;
        }
    }
    private void ReplaceOfferPreserving(CardData[] offers,CardData replacement,int preservedId)
    {
        var slots=new List<int>();
        for(int i=0;i<offers.Length;i++)if(offers[i].Name!=preservedId)slots.Add(i);
        if(slots.Count>0)offers[slots[RandomInRange(0,slots.Count)]]=replacement;
    }

    /// <summary>일반 착수가 성공한 뒤 한 번 호출. 선택 중 호출은 카운트하지 않는다.</summary>
    public bool NotifyStonePlaced()
        =>NotifyStonesPlaced(1);
    public bool NotifyStonesPlaced(int count)
    {
        if (IsChoosing||count<=0) return false;
        placedStoneCount+=count;
        RewardProgressChanged?.Invoke();
        if (!HasMoreRewards||AugmentMatch.Instance!=null&&AugmentMatch.Instance.Board.winner!=0) return false;
        int targetStoneCount = rewardRoundCount * Mathf.Max(1, StonesPerReward);
        if (placedStoneCount < targetStoneCount) return false;
        return TryOpenAcquisition();
    }

    /// <summary>대국 시작 시 첫 번째 카드 획득을 연다.</summary>
    public bool TryStartInitialAcquisition()
    {
        if (IsChoosing || rewardRoundCount != 0 || placedStoneCount != 0) return false;
        return TryOpenAcquisition();
    }

    private bool TryOpenAcquisition()
    {
        AcquisitionPhase phase = GetPhase(placedStoneCount);
        if (acquisitionUI == null || !acquisitionUI.IsConfigured)
        {
            Debug.LogError("카드 획득 Canvas 연결을 확인하세요.", this);
            return false;
        }
        if (!TryDrawOffers(phase, 0, CardList.Count, out blackOffers, out whiteOffers))
        {
            Debug.LogWarning($"{phase} 시기에 획득 가능한 서로 다른 카드가 6장 이상 필요합니다.", this);
            return false;
        }
        blackSelected = whiteSelected = false;
        IsChoosing = true;
        rewardRoundCount++;
        CardAvailabilityChanged?.Invoke();
        RewardProgressChanged?.Invoke();
        acquisitionUI.Show(this, blackOffers, whiteOffers, phase, placedStoneCount);
        return true;
    }

    public bool SelectCard(bool black, int slot)
    {
        if (AugmentMatch.Instance != null && !AugmentMatch.Instance.ApplyingCommand)
            return AugmentMatch.Instance.RequestSelection(black, slot);
        if (!IsChoosing || slot < 0 || slot >= 3 || (black ? blackSelected : whiteSelected)) return false;
        if (!SimultaneousSelection&&!black && !blackSelected) return false;
        CardData source = (black ? blackOffers : whiteOffers)[slot];
        // 소유 상태는 카드 원본과 분리해 두 플레이어가 각각 보관한다.
        var acquired = new CardData
        {
            Name = source.Name, Value = source.Value, ItemImage = source.ItemImage,
            explanation = source.explanation, DisplayName = source.DisplayName,
            Category=source.Category,NoGrade=source.NoGrade,PassiveOnAcquire=source.PassiveOnAcquire,CustomTiming=source.CustomTiming,
            AvailableFrom = source.AvailableFrom, AvailableUntil = source.AvailableUntil, Have = true
        };
        (black ? blackInventory : whiteInventory).Add(acquired);
        if(acquired.PassiveOnAcquire){acquired.Used=true;acquired.Have=false;}
        // Lovebird (male): the couple brings back my most recently used card, of any grade.
        if(acquired.Name==50)RefreshUsedCard(black,true);
        AugmentMatch.Instance?.Board.AcquireExpansionCard(acquired.Name,black?1:2);
        CardAcquired?.Invoke(black, acquired);
        CardAcquiredForPlayer?.Invoke(black ? PlayerSide.Black : PlayerSide.White, acquired);
        if (black) blackSelected = true;
        else whiteSelected = true;
        acquisitionUI.MarkSelected(black, slot);
        if (blackSelected && whiteSelected)
        {
            IsChoosing = false;
            acquisitionUI.Hide();
            AcquisitionCompleted?.Invoke();
        }
        return true;
    }

    /// <summary>착수 가능한 턴이 시작될 때 호출한다. 같은 턴을 다시 준비해도 사용 횟수는 초기화하지 않는다.</summary>
    public void BeginTurn(bool black)
    {
        BeginTurn(black ? PlayerSide.Black : PlayerSide.White);
    }

    public void BeginTurn(PlayerSide side)
    {
        bool black = side == PlayerSide.Black;
        if (!turnInitialized || currentTurnIsBlack != black)
        {
            currentTurnIsBlack = black;
            cardUsedThisTurn = false;
            turnInitialized = true;
        }
        CardAvailabilityChanged?.Invoke();
    }

    public bool CanUseCard(bool black) =>
        CanUseCard(black ? PlayerSide.Black : PlayerSide.White);

    public bool CanUseCard(PlayerSide side) =>
        turnInitialized && !IsChoosing && (AugmentMatch.Instance == null || AugmentMatch.Instance.Board.winner == 0)
        &&(AugmentMatch.Instance==null||!AugmentMatch.Instance.Board.IsAbilitySealed(side==PlayerSide.Black?1:2))
        && currentTurnIsBlack == (side == PlayerSide.Black) && !cardUsedThisTurn;

    public void EndMatch()
    {
        IsChoosing = false; acquisitionUI.Hide(); CardAvailabilityChanged?.Invoke();
    }

    public bool CheckCard(int name, bool black) =>
        (black ? blackInventory : whiteInventory).Exists(card => card.Name == name && card.Have && !card.Used);

    public bool UseCard(int name, bool black)
    {
        return UseCard(name, black ? PlayerSide.Black : PlayerSide.White);
    }

    public bool UseCard(int name, PlayerSide side)
    {
        bool black = side == PlayerSide.Black;
        if (!CanUseCard(side)) return false;
        CardData card = (black ? blackInventory : whiteInventory).Find(c => c.Name == name && c.Have && !c.Used);
        if (card == null) return false;
        card.Used = true;
        card.Have = false;
        cardUsedThisTurn = true;
        CardAvailabilityChanged?.Invoke();
        return true;
    }
    public bool CanRefreshUsedCard(bool black)=>(black?blackInventory:whiteInventory).Exists(c=>c.Used&&c.Value<=2&&!c.NoGrade&&!c.PassiveOnAcquire&&c.Name!=47);
    public void RefreshUsedCard(bool black,bool anyGrade=false)
    {
        var inventory=black?blackInventory:whiteInventory;
        for(int i=inventory.Count-1;i>=0;i--)
        {
            var c=inventory[i];if(!c.Used||(!anyGrade&&c.Value>2)||c.NoGrade||c.PassiveOnAcquire||c.Name==47)continue;
            c.Used=false;c.Have=true;
            // A used mystery box shows what it resolved to; a refreshed box is a closed box again.
            if(c.Name==0&&c.ResolvedAbility>=0)
            {var box=CardList.Find(b=>b.Name==0);if(box!=null){c.ResolvedAbility=-1;c.DisplayName=box.DisplayName;c.ItemImage=box.ItemImage;c.explanation=box.explanation;c.Value=box.Value;}}
            CardAvailabilityChanged?.Invoke();return;
        }
    }

    [Serializable] public class MatchCards
    {
        public int seed, stones, round;
        public int interval,early,middle;
        public bool choosing, blackSelected, whiteSelected, turnBlack, used;
        public int[] black, white, blackOffers, whiteOffers;
        public int[] blackResolved, whiteResolved;
        public bool[] blackUsed, whiteUsed;
        public bool[] blackRevealed, whiteRevealed;
    }
    /// <summary>Shows the opponent one random hidden card of <paramref name="ownerBlack"/>, or all of them. Returns how many.</summary>
    public int RevealHand(bool ownerBlack,bool all)
    {
        var hidden=(ownerBlack?blackInventory:whiteInventory).FindAll(c=>c!=null&&!c.Revealed&&(!c.Used||AugmentVisibility.IsSecret(c.ResolvedAbility>=0?c.ResolvedAbility:c.Name)));
        if(hidden.Count==0)return 0;
        if(all)foreach(var card in hidden)card.Revealed=true;
        else hidden[RandomInRange(0,hidden.Count)].Revealed=true;
        CardAvailabilityChanged?.Invoke();
        return all?hidden.Count:1;
    }
    /// <summary>A sprung secret card shows itself in its owner's inventory.</summary>
    public void RevealUsedCard(bool ownerBlack,int id)
    {
        var card=(ownerBlack?blackInventory:whiteInventory).Find(c=>c!=null&&c.Used&&!c.Revealed&&(c.Name==id||c.ResolvedAbility==id));
        if(card==null)return;card.Revealed=true;CardAvailabilityChanged?.Invoke();
    }

    public MatchCards Capture()
    {
        return new MatchCards { seed = currentSeed, stones = placedStoneCount, round = rewardRoundCount,interval=StonesPerReward,early=EarlyPhaseLastStone,middle=MiddlePhaseLastStone,
            choosing = IsChoosing, blackSelected = blackSelected, whiteSelected = whiteSelected,
            turnBlack = currentTurnIsBlack, used = cardUsedThisTurn,
            black = blackInventory.ConvertAll(c => c.Name).ToArray(), white = whiteInventory.ConvertAll(c => c.Name).ToArray(),
            blackUsed = blackInventory.ConvertAll(c => c.Used).ToArray(), whiteUsed = whiteInventory.ConvertAll(c => c.Used).ToArray(),
            blackResolved=blackInventory.ConvertAll(c=>c.ResolvedAbility).ToArray(),whiteResolved=whiteInventory.ConvertAll(c=>c.ResolvedAbility).ToArray(),
            blackRevealed=blackInventory.ConvertAll(c=>c.Revealed).ToArray(),whiteRevealed=whiteInventory.ConvertAll(c=>c.Revealed).ToArray(),
            blackOffers = Array.ConvertAll(blackOffers, c => c.Name), whiteOffers = Array.ConvertAll(whiteOffers, c => c.Name) };
    }

    private CardData CopyCard(int id, bool used = false)
    {
        if(id<0)return HiddenCard();
        CardData source = CardList.Find(c => c.Name == id);
        return new CardData { Name = id, DisplayName = source.DisplayName, explanation = source.explanation,
            Value = source.Value, ItemImage = source.ItemImage,Category=source.Category,NoGrade=source.NoGrade,PassiveOnAcquire=source.PassiveOnAcquire,CustomTiming=source.CustomTiming, AvailableFrom = source.AvailableFrom,
            AvailableUntil = source.AvailableUntil, Used = used, Have = !used };
    }
    public static CardData HiddenCard()=>new CardData{Name=-1,DisplayName="비공개 증강",explanation="상대의 후보와 획득한 증강은 공개되지 않습니다.",Have=false};
    private void SetMysteryBoxAppearance(CardData card,int resolved)
    {
        if(card.Name!=0||!card.Used||resolved<=0)return;
        var source=CardList.Find(c=>c.Name==resolved);if(source==null)return;
        card.ResolvedAbility=resolved;card.DisplayName=source.DisplayName;card.ItemImage=source.ItemImage;
        card.explanation=source.explanation;card.Value=2.5f;
    }
    public void RevealMysteryBox(bool black,int resolved)
    {
        var card=(black?blackInventory:whiteInventory).FindLast(c=>c.Name==0&&c.Used&&c.ResolvedAbility<0);
        if(card==null)return;SetMysteryBoxAppearance(card,resolved);CardAvailabilityChanged?.Invoke();
    }

    public void Restore(MatchCards state)
    {
        currentSeed = state.seed; placedStoneCount = state.stones; rewardRoundCount = state.round;
        if(state.interval>0){StonesPerReward=state.interval;EarlyPhaseLastStone=state.early;MiddlePhaseLastStone=state.middle;}
        IsChoosing = state.choosing; blackSelected = state.blackSelected; whiteSelected = state.whiteSelected;
        currentTurnIsBlack = state.turnBlack; cardUsedThisTurn = state.used; turnInitialized = true;
        blackInventory.Clear(); whiteInventory.Clear();
        for (int i = 0; i < state.black.Length; i++) blackInventory.Add(CopyCard(state.black[i], state.blackUsed[i]));
        for (int i = 0; i < state.white.Length; i++) whiteInventory.Add(CopyCard(state.white[i], state.whiteUsed[i]));
        if(state.blackResolved!=null)for(int i=0;i<blackInventory.Count&&i<state.blackResolved.Length;i++)SetMysteryBoxAppearance(blackInventory[i],state.blackResolved[i]);
        if(state.whiteResolved!=null)for(int i=0;i<whiteInventory.Count&&i<state.whiteResolved.Length;i++)SetMysteryBoxAppearance(whiteInventory[i],state.whiteResolved[i]);
        if(state.blackRevealed!=null)for(int i=0;i<blackInventory.Count&&i<state.blackRevealed.Length;i++)blackInventory[i].Revealed=state.blackRevealed[i];
        if(state.whiteRevealed!=null)for(int i=0;i<whiteInventory.Count&&i<state.whiteRevealed.Length;i++)whiteInventory[i].Revealed=state.whiteRevealed[i];
        blackOffers = Array.ConvertAll(state.blackOffers, id => CopyCard(id));
        whiteOffers = Array.ConvertAll(state.whiteOffers, id => CopyCard(id));
        if (IsChoosing)
        {
            acquisitionUI.Show(this, blackOffers, whiteOffers, GetPhase(placedStoneCount), placedStoneCount);
            if (!SimultaneousSelection&&blackSelected&&blackInventory.Count>0) acquisitionUI.MarkSelected(true, Array.FindIndex(blackOffers, c => c.Name == blackInventory[blackInventory.Count - 1].Name));
        }
        else acquisitionUI.Hide();
        CardAvailabilityChanged?.Invoke(); RewardProgressChanged?.Invoke();
    }

    public void ResetMatch(int seed)
    {
        InitializeSeed(seed); placedStoneCount = rewardRoundCount = 0;
        blackInventory.Clear(); whiteInventory.Clear();
        blackOffers = whiteOffers = Array.Empty<CardData>();
        blackSelected = whiteSelected = IsChoosing = cardUsedThisTurn = false;
        turnInitialized = false; acquisitionUI.Hide();
        BeginTurn(true); TryStartInitialAcquisition();
    }

    /// <summary>사용 여부와 관계없이 이번 대국에서 획득한 모든 카드의 등급 합계.</summary>
    public float GetCardGradeTotal(PlayerSide side)
    {
        List<CardData> inventory = side == PlayerSide.Black ? blackInventory : whiteInventory;
        float total = 0f;
        foreach (CardData card in inventory)
            if (card != null) total += card.Value;
        return total;
    }

    /// <summary>양수면 흑의 등급 합이 높고, 음수면 백의 등급 합이 높다.</summary>
    public int CompareCardGradeTotals() =>
        GetCardGradeTotal(PlayerSide.Black).CompareTo(GetCardGradeTotal(PlayerSide.White));

    public bool CheckCard(int name)
    {
        foreach (var card in CardList)
        {
            if (card.Name == name)
            {
                return card.Have;
            }
        }
        return false;
    }

    public void GetCard(int name)
    {
        foreach (var card in CardList)
        {
            if (card.Name == name)
            {
                if (!card.Have && !card.Used)
                {
                    card.Have = true;
                }
                break;
            }
        }
    }

    public bool UseCard(int name)
    {
        foreach (var card in CardList)
        {
            if (card.Name == name && card.Have && !card.Used)
            {
                if(card.Name == name)
                {
                    if (card.Have && !card.Used)
                    {
                        card.Used = true;
                        card.Have = false;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    
   
}
