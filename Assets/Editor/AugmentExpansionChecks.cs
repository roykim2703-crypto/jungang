using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

/// <summary>Local integration checks against the real match, draft, inventory and snapshots.</summary>
public static class AugmentExpansionChecks
{
    private static AugmentMatch match;
    private static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    private static void Prepare(int[] black=null,int[] white=null)
    {
        match.ResetMatch(12345);match.RequestSelection(true,0);match.RequestSelection(false,0);
        typeof(AugmentMatch).GetProperty(nameof(AugmentMatch.Board)).SetValue(match,new AugmentBoard());
        var state=match.Cards.Capture();state.choosing=false;state.turnBlack=true;state.used=false;state.stones=0;state.round=1;
        state.black=black??new[]{10};state.white=white??new[]{16};
        state.blackUsed=new bool[state.black.Length];state.whiteUsed=new bool[state.white.Length];
        state.blackResolved=Enumerable.Repeat(-1,state.black.Length).ToArray();state.whiteResolved=Enumerable.Repeat(-1,state.white.Length).ToArray();
        match.Cards.Restore(state);
    }
    private static bool Send(string kind,int side=1,int x=9,int y=9,int id=0)=>match.Apply(new AugmentMatch.Command{kind=kind,side=side,x=x,y=y,id=id,dx=1,power=1,revision=match.Revision,draftRound=match.Cards.RewardRoundCount});
    public static string Run()
    {
        match=AugmentMatch.Instance;
        Require(Application.isPlaying&&match!=null&&!AugmentMultiplayer.Instance.Active,"Use a local Game scene in Play Mode.");
        var results=new System.Collections.Generic.List<string>();
        void Check(string title,Action action){try{action();results.Add("PASS "+title);}catch(Exception e){results.Add("FAIL "+title+": "+e.Message);}}
        Check("54-card catalog, artwork for every card, special grades",()=>{
            Require(match.Cards.CardList.Count==54,"catalog count");Require(match.Cards.CardList.Select(c=>c.Name).Distinct().Count()==54,"duplicate ID");
            Require(match.Cards.CardList.Where(c=>c.Name>=21).All(c=>c.ItemImage!=null),"new artwork missing");
            var male=match.Cards.CardList.Single(c=>c.Name==50);Require(male.NoGrade&&male.Value==0&&male.GradeLabel=="무등급","male grade");
            var champion=match.Cards.CardList.Single(c=>c.Name==54);Require(champion.Value==4.5f&&champion.DisplayName=="국싸무쌍"&&champion.AvailableFrom==CardManager.AcquisitionPhase.Late,"champion grade/name");
            var wall=match.Cards.CardList.Single(c=>c.Name==23);Require(match.Cards.GetRelatedCards(wall).Any(c=>c.Name==53),"related giant card missing");
        });
        Check("time-scaled draft intervals",()=>{
            foreach(var p in new[]{new[]{180,15},new[]{300,20},new[]{600,30},new[]{900,40},new[]{1200,50}})
            {match.Cards.ConfigureRewardTiming(p[0]);Require(match.Cards.StonesPerReward==p[1]&&match.Cards.MiddlePhaseLastStone==p[1]*3,"timing "+p[0]);}
            var mutual=match.Cards.CardList.Single(c=>c.Name==43);var doubleStone=match.Cards.CardList.Single(c=>c.Name==48);
            Require(mutual.Value==2f&&mutual.AvailableFrom==CardManager.AcquisitionPhase.Early&&mutual.AvailableUntil==CardManager.AcquisitionPhase.Middle,"mutual tempo timing");
            Require(doubleStone.Value==2.5f&&doubleStone.AvailableFrom==CardManager.AcquisitionPhase.Early&&doubleStone.AvailableUntil==CardManager.AcquisitionPhase.Middle,"double-stone timing");
        });
        Check("Stone on hidden target spends card and ends turn without creating Stone",()=>{
            Prepare();match.Board.cells[180]=match.Board.hidden[180]=2;
            Require(Send("ability",id:10),"command rejected");
            Require(match.Board.At(9,9)==2&&match.Board.hidden[180]==0&&match.Board.turn==2,"collision state");
            Require(match.Cards.BlackInventory[0].Used&&!match.Cards.BlackInventory[0].Have&&!match.Cards.CurrentTurnIsBlack,"card/turn not consumed");
            Require(match.History.Count==0,"phantom placement history");
        });
        Check("host and guest both receive redacted used-secret inventory",()=>{
            Prepare(new[]{8,12,16},new[]{8,12,16});var state=match.Cards.Capture();state.blackUsed=state.whiteUsed=new[]{true,true,true};match.Cards.Restore(state);
            match.Board.cells[180]=match.Board.hidden[180]=2;match.Board.cells[181]=match.Board.hidden[181]=1;
            foreach(int side in new[]{1,2}){
                var snap=JsonUtility.FromJson<AugmentMatch.Snapshot>(match.CaptureForSide(side));
                Require((side==1?snap.cards.white:snap.cards.black).All(c=>c==-1),"opponent identity leaked to "+side);
                Require((side==1?snap.cards.whiteUsed:snap.cards.blackUsed).All(c=>!c),"secret usage marker leaked");
                Require(snap.board.cells[side==1?180:181]==0,"opponent hidden stone leaked");
            }
        });
        Check("sealing sword reveals the hidden hand to its caster only",()=>{
            Prepare(new[]{51},new[]{10,41});
            var state=match.Cards.Capture();state.whiteUsed=new[]{false,true};match.Cards.Restore(state);
            var before=JsonUtility.FromJson<AugmentMatch.Snapshot>(match.CaptureForSide(1));
            Require(before.cards.white.All(c=>c==-1),"hand visible before the sword");
            Require(Send("ability",id:51),"sword command rejected");
            Require(match.Board.abilitySealTurns[2]==0&&match.Cards.CanUseCard(true)==false,"sword still seals or card not spent");
            var after=JsonUtility.FromJson<AugmentMatch.Snapshot>(match.CaptureForSide(1));
            Require(after.cards.white.SequenceEqual(new[]{10,41})&&after.cards.whiteUsed[1],"unused and secretly used cards not revealed");
            Require(Send("place",x:0,y:0)&&Send("ability",side:2,id:10),"white can no longer use augments");
        });
        Check("a broken truce lets the augment resolve, announces itself and pays a double turn",()=>{
            Prepare(new[]{41},new[]{10});match.Board.cells[180]=1;
            Require(Send("ability",id:41)&&Send("place",x:0,y:0),"truce turn failed");
            var guest=JsonUtility.FromJson<AugmentMatch.Snapshot>(match.CaptureForSide(2));
            Require(guest.board.powers.Count==0&&guest.cards.black[0]==-1,"armed truce leaked to the guest");
            Require(Send("ability",side:2,x:5,y:5,id:10),"white augment was rejected");
            Require(match.Board.At(5,5)==3&&match.Cards.WhiteInventory[0].Used&&match.Board.turn==2,"white augment did not resolve");
            Require(match.Status.Contains("휴전 협정")&&match.Cards.BlackInventory[0].Revealed,"breach not announced");
            Require(Send("place",side:2,x:18,y:18)&&match.Board.turn==1&&match.Board.extraPlacements[1]==1,"double turn not paid");
        });
        Check("embers burn up to three times under the slow flame",()=>{
            Prepare(new[]{37},new[]{10});foreach(int p in new[]{0,2,4,6})match.Board.cells[p]=2;
            Require(Send("ability",x:0,y:0,id:37)&&match.Shotgun.active&&match.Shotgun.card==37,"burst not started");
            Require(Send("shotgun-hit",x:2,y:0)&&Send("shotgun-hit",x:4,y:0),"burn hits rejected");
            Require(!match.Shotgun.active&&match.Board.At(4,0)==0&&match.Board.At(6,0)==2,"burst not limited to three");
            Require(!Send("shotgun-hit",x:6,y:0)&&match.Board.turn==1,"fourth burn accepted or turn ended");
        });
        Check("decoys and secret traps stay private in snapshots",()=>{
            Prepare(new[]{52,39},new[]{10});
            Require(Send("ability",x:4,y:4,id:52),"decoy rejected");
            Require(match.History.Count==1,"decoy not recorded like a placement");
            Require(Send("place",x:0,y:0),"placement after decoy failed");
            var guest=JsonUtility.FromJson<AugmentMatch.Snapshot>(match.CaptureForSide(2));
            Require(guest.board.cells[4*19+4]==1&&!guest.board.phantom[4*19+4],"decoy mark leaked");
            Require(guest.cards.black.All(c=>c==-1),"secret decoy card leaked");
        });
        Check("partner offer requires female and respects configured probability",()=>{
            Prepare(new[]{49},new[]{10});match.Cards.LovePartnerOfferChance=100;
            Require(match.Cards.TryDrawOffers(CardManager.AcquisitionPhase.Middle,0,match.Cards.CardList.Count,out var black,out var white),"draw failed");
            Require(black.Any(c=>c.Name==50)&&white.All(c=>c.Name!=50),"partner eligibility");
            match.Cards.LovePartnerOfferChance=0;match.Cards.TryDrawOffers(CardManager.AcquisitionPhase.Middle,0,match.Cards.CardList.Count,out black,out white);
            Require(black.All(c=>c.Name!=50),"0% probability ignored");match.Cards.LovePartnerOfferChance=25;
        });
        Check("giant offer only appears against Wall Maria",()=>{
            Prepare(new[]{10},new[]{23});
            Require(match.Cards.TryDrawOffers(CardManager.AcquisitionPhase.Late,0,match.Cards.CardList.Count,out var black,out var white),"draw failed");
            Require(black.Any(c=>c.Name==53)&&white.All(c=>c.Name!=53),"conditional giant eligibility");
        });
        Check("male acquisition restores the latest used card and never wins",()=>{
            Prepare(new[]{49,37});match.Board.AcquireExpansionCard(49,1);
            var state=match.Cards.Capture();state.choosing=true;state.blackSelected=state.whiteSelected=false;
            state.blackOffers=new[]{50,22,23};state.whiteOffers=new[]{10,28,31};state.blackUsed=new[]{true,true};match.Cards.Restore(state);
            Require(Send("select",id:0),"select rejected");
            Require(Send("select",side:2,id:0),"white select rejected");
            Require(match.Board.winner==0&&!match.Cards.IsChoosing,"male must not win");
            Require(match.Cards.CheckCard(37,true),"latest used card was not restored");
            Require(match.Cards.GetCardGradeTotal(CardManager.PlayerSide.Black)==4.5f,"male counted toward grade");
        });
        Check("every hand offers at least one original card",()=>{
            Prepare();
            for(int i=0;i<200;i++)
            {
                var phase=(CardManager.AcquisitionPhase)(i%3);
                Require(match.Cards.TryDrawOffers(phase,0,match.Cards.CardList.Count,out var black,out var white),"draw failed");
                Require(black.Any(c=>c.Name<=20)&&white.Any(c=>c.Name<=20),"hand without an original card in "+phase);
                Require(black.Concat(white).Select(c=>c.Name).Distinct().Count()==6,"duplicate offer");
            }
        });
        Check("winning stone settles before a draft and needs no next click",()=>{
            Prepare();for(int x=0;x<5;x++)match.Board.cells[x]=1;
            var state=match.Cards.Capture();state.stones=19;match.Cards.Restore(state);
            Require(Send("place",x:5,y:0),"placement rejected");
            Require(match.Board.winner==1&&!match.Cards.IsChoosing,"winning move opened draft or delayed victory");
            Require((bool)typeof(AugmentMatch).GetField("resultQueued",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(match),"result not queued immediately");
        });
        Check("expired gray suppression settles in the same command",()=>{
            Prepare();for(int x=0;x<6;x++)match.Board.cells[x]=1;match.Board.noSix=1;
            Require(Send("place",x:18,y:18)&&match.Board.winner==1,"victory was left for the next input");
        });
        return string.Join("\n",results);
    }
    public static string QueueWinningSceneCheck()
    {
        match=AugmentMatch.Instance;Prepare();for(int x=0;x<5;x++)match.Board.cells[x]=1;
        Require(Send("place",x:5,y:0)&&match.Board.winner==1,"winning move failed");
        return "Winning move accepted; wait for Result scene without additional input.";
    }
}
