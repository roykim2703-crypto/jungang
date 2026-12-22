using NUnit.Framework;
using UnityEngine;

public class AugmentExpansionTests
{
    private static int First(int min,int max)=>min;
    private static int CatapultFirst(int min,int max)=>Mathf.Clamp(7,min,max-1);
    private static int Count(AugmentBoard b,int color){int n=0;foreach(int c in b.cells)if(c==color)n++;return n;}
    private static int Phantoms(AugmentBoard b){int n=0;for(int p=0;p<361;p++)if(b.IsPhantom(p))n++;return n;}
    private static AugmentBoard Copy(AugmentBoard b)=>JsonUtility.FromJson<AugmentBoard>(JsonUtility.ToJson(b));
    [TestCase(1)][TestCase(2)]
    public void StoneOnOpponentHiddenStoneConsumesAttemptAndTurn(int owner)
    {
        var b=new AugmentBoard{turn=3-owner};b.cells[180]=b.hidden[180]=owner;
        b.grayNext=b.convertNext=b.turn;b.replay=3;
        Assert.IsTrue(b.Ability(10,9,9,1,0,1,First));
        Assert.IsTrue(b.lastHiddenCollision);Assert.AreEqual(owner,b.At(9,9));
        Assert.AreEqual(0,b.hidden[180]);Assert.AreEqual(owner,b.turn);Assert.AreEqual(1,b.moves);
        Assert.AreEqual(0,b.replay);Assert.AreEqual(0,b.grayNext);Assert.AreEqual(0,b.convertNext);
    }
    [TestCase(6)][TestCase(16)][TestCase(25)][TestCase(27)][TestCase(33)][TestCase(34)][TestCase(35)][TestCase(46)][TestCase(48)][TestCase(52)]
    public void StoneProducingAbilitiesAlsoLoseTheirTurnOnAHiddenTarget(int id)
    {
        var b=new AugmentBoard();b.cells[180]=b.hidden[180]=2;
        Assert.IsTrue(b.Ability(id,9,9,1,0,1,First));Assert.IsTrue(b.lastHiddenCollision);
        Assert.AreEqual(2,b.turn);Assert.AreEqual(2,b.At(9,9));Assert.AreEqual(1,b.moves);
    }
    [TestCase(21,9,9,0)][TestCase(22,9,9,1)][TestCase(23,9,9,0)][TestCase(24,8,8,0)][TestCase(25,9,9,0)]
    [TestCase(26,9,9,0)][TestCase(27,8,8,0)][TestCase(28,9,9,0)][TestCase(29,10,9,0)][TestCase(30,9,9,0)]
    [TestCase(31,9,9,1)][TestCase(32,9,9,0)][TestCase(33,11,8,0)][TestCase(34,8,8,1)][TestCase(35,8,8,0)]
    [TestCase(36,9,9,0)][TestCase(37,10,9,0)][TestCase(38,9,9,0)][TestCase(39,9,9,0)][TestCase(40,9,9,1)]
    [TestCase(41,9,9,0)][TestCase(42,9,9,0)][TestCase(43,9,9,0)][TestCase(44,9,9,1)][TestCase(45,9,9,-1)]
    [TestCase(46,8,8,0)][TestCase(47,9,9,0)][TestCase(48,8,8,1)][TestCase(51,9,9,0)][TestCase(52,8,8,0)]
    [TestCase(54,9,9,0)]
    public void EveryActivatableAddedCardHasAnExecutableEffect(int id,int x,int y,int dx)
    {
        var b=new AugmentBoard();b.cells[180]=1;b.order[180]=1;b.cells[181]=2;b.order[181]=2;
        b.fallenBlack.Add(0);b.cells[5]=b.hidden[5]=2;
        Assert.IsTrue(b.Ability(id,x,y,dx,0,1,First),"effect "+id);
    }
    [TestCase(22,6,0,-1)][TestCase(35,5,0,0)][TestCase(43,0,0,0)][TestCase(48,5,0,1)]
    public void TooEasyCardsNeverCompleteTheirCastersSix(int id,int x,int y,int dx)
    {
        // Black: five in a row on the top edge; each card would add the sixth in its own way without aim or setup.
        var b=new AugmentBoard();for(int i=0;i<5;i++){b.cells[i]=1;b.order[i]=i+1;}
        if(id==22){b.cells[5]=2;b.cells[6]=1;}
        if(id==43){b.cells[5]=2;b.order[5]=50;b.cells[30]=1;b.order[30]=60;}
        Assert.IsFalse(b.Ability(id,x,y,dx,0,1,First),"card "+id+" completed a six");
        var decoy=new AugmentBoard();for(int i=0;i<5;i++)decoy.cells[i]=1;
        Assert.IsTrue(decoy.Ability(52,5,0,1,0,1,First),"a decoy never counts, so it is allowed");Assert.AreEqual(0,decoy.winner);
    }
    [Test]
    public void PatienceSkipsNowAndPlacesTwoStonesNextTurn()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(21,9,9,1,0,1,First));
        Assert.AreEqual(2,b.turn);Assert.AreEqual(0,Count(b,1));
        Assert.IsTrue(b.Place(18,18,false));Assert.AreEqual(1,b.turn);Assert.AreEqual(1,b.extraPlacements[1]);
        Assert.IsTrue(b.Place(0,0,false));Assert.AreEqual(1,b.turn);
        Assert.IsTrue(b.Place(0,1,false));Assert.AreEqual(2,b.turn);
    }
    [Test]
    public void PatienceLetsEitherStoneOfTheDoubleTurnWin()
    {
        var b=new AugmentBoard();for(int x=0;x<5;x++)b.cells[x]=1;
        b.Ability(21,9,9,1,0,1,First);b.Place(18,18,false);
        Assert.IsTrue(b.Place(5,0,false),"the turn spent waiting pays off");Assert.AreEqual(1,b.winner);
    }
    [Test]
    public void OnlyTheLastStoneOfAChargedDoubleTurnCanCompleteSix()
    {
        var b=new AugmentBoard();for(int x=0;x<5;x++)b.cells[x]=1;
        b.Ability(38,9,9,1,0,1,First);b.Place(9,9,false);b.Place(18,18,false);
        Assert.IsFalse(b.Place(5,0,false),"first stone of the double turn");
        Assert.IsTrue(b.Place(9,10,false));Assert.IsTrue(b.Place(5,0,false));Assert.AreEqual(1,b.winner);
    }
    [Test]
    public void BreakthroughWinsWithThePlacedStoneOrWithAPushedStone()
    {
        // The landing stone itself completes the six.
        var landing=new AugmentBoard();for(int x=0;x<5;x++)landing.cells[9*19+x]=1;landing.cells[8*19+6]=2;
        Assert.IsTrue(landing.Ability(46,5,9,1,0,1,First));Assert.AreEqual(1,landing.winner);
        // My own stone at (5,1) is pushed up into the gap at (5,0) by the landing at (5,2).
        var pushed=new AugmentBoard();for(int x=0;x<5;x++)pushed.cells[x]=1;pushed.cells[19+5]=1;
        Assert.IsTrue(pushed.Ability(46,5,2,1,0,1,First));
        Assert.AreEqual(1,pushed.At(5,0));Assert.AreEqual(1,pushed.winner,"won with the pushed stone");
        // Misread: the push breaks my own line instead.
        var ruined=new AugmentBoard();for(int x=0;x<4;x++)ruined.cells[9*19+x]=1;
        Assert.IsTrue(ruined.Ability(46,4,10,1,0,1,First));Assert.AreEqual(1,ruined.At(2,9));Assert.AreEqual(0,ruined.At(3,9),"my own (3,9) was pushed off the line");Assert.AreEqual(1,ruined.At(2,8));
    }
    [Test]
    public void SkillCardsMayWinWithTheirEffect()
    {
        // Express train: my stone slides up the column and stops at the edge, closing row 0.
        var train=new AugmentBoard();for(int x=0;x<5;x++)train.cells[x]=1;train.cells[5*19+5]=1;
        Assert.IsTrue(train.Ability(45,5,5,0,-1,1,First));Assert.AreEqual(1,train.At(5,0));Assert.AreEqual(1,train.winner);
        // Five-point formation: the stone it places closes the line.
        var formation=new AugmentBoard();for(int x=0;x<5;x++)formation.cells[x]=1;
        Assert.IsTrue(formation.Ability(27,5,0,1,0,3,First));Assert.AreEqual(1,formation.winner);
        // Its force also moves my own stones: (5,3) flies two points up into (5,1)... then row 1 is complete.
        var force=new AugmentBoard();for(int x=0;x<5;x++)force.cells[19+x]=1;force.cells[3*19+5]=1;
        Assert.IsTrue(force.Ability(27,5,5,1,0,3,First));Assert.AreEqual(1,force.At(5,1));Assert.AreEqual(1,force.winner);
        // Nine-star palace: the lit star point (3,9) is the sixth of the column.
        var star=new AugmentBoard();for(int y=4;y<9;y++)star.cells[y*19+3]=1;
        Assert.IsTrue(star.Ability(25,3,9,1,0,1,First));Assert.AreEqual(1,star.winner);
    }
    [Test]
    public void KnockingAnEnemyStoneIntoItsOwnSixHandsThemTheGame()
    {
        // White has five on row 0 with a gap at (3,0); knocking the white stone at (3,2) upward fills the gap.
        var b=new AugmentBoard();for(int x=0;x<6;x++)if(x!=3)b.cells[x]=2;b.cells[2*19+3]=2;
        Assert.IsTrue(b.Ability(44,3,4,0,-1,1,First),"allowed, but a misread board");
        Assert.AreEqual(2,b.winner);
    }
    [Test]
    public void NoAddedCardGrantsAnExtraStoneOnTheTurnItIsUsed()
    {
        for(int id=21;id<=54;id++)
        {
            if(id==47||id==49||id==50||id==53)continue;
            var b=new AugmentBoard();b.cells[180]=1;b.order[180]=1;b.cells[181]=2;b.order[181]=2;b.cells[182]=2;b.order[182]=3;b.cells[5]=b.hidden[5]=2;b.fallenBlack.Add(0);
            int x=id==24||id==27||id==34||id==35||id==48||id==52?8:id==29||id==31||id==40?10:id==33?11:9,y=x==8?8:id==33?8:9;
            b.Ability(id,x,y,id==45?-1:1,0,1,First);
            Assert.AreEqual(0,b.extraPlacements[1],"card "+id);
        }
    }
    [Test]
    public void RapidChargeGivesTwoStonesNextTurnUnlessTheOpponentAnswersWithAnAugment()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(38,9,9,1,0,1,First));
        Assert.IsTrue(b.Place(0,0,false));Assert.IsTrue(b.Place(18,18,false));
        Assert.AreEqual(1,b.turn);Assert.AreEqual(1,b.extraPlacements[1],"charged");
        var broken=new AugmentBoard();broken.Ability(38,9,9,1,0,1,First);broken.Place(0,0,false);
        Assert.IsTrue(broken.Ability(10,9,9,1,0,1,First),"white answers with any augment");
        Assert.AreEqual(38,broken.boardEvents[0].card);Assert.IsFalse(broken.powers.Exists(e=>e.id==38));
        broken.Place(18,18,false);Assert.AreEqual(0,broken.extraPlacements[1]);
    }
    [Test]
    public void SupplyRouteArrivesNextTurnUntilTheOpponentCutsIt()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(34,5,5,1,0,3,First));Assert.AreEqual(0,b.At(5,5),"only announced");
        CollectionAssert.AreEqual(new[]{5*19+5,5*19+6,5*19+7},b.powers[0].marks,"three-point route");
        b.Place(0,0,false);b.Place(18,18,false);
        Assert.AreEqual(1,b.At(5,5));Assert.AreEqual(1,b.At(6,5));Assert.AreEqual(1,b.At(7,5));Assert.AreEqual(3,b.boardEvents[0].value);
        var cut=new AugmentBoard();cut.Ability(34,5,5,1,0,3,First);cut.Place(0,0,false);cut.Place(6,5,false);
        Assert.AreEqual(1,cut.At(5,5));Assert.AreEqual(2,cut.At(6,5));Assert.AreEqual(0,cut.At(7,5),"the cut drops the rest");
        Assert.AreEqual(1,cut.boardEvents[0].value);
        var blocked=new AugmentBoard();blocked.Ability(34,5,5,1,0,1,First);blocked.Place(0,0,false);blocked.Place(5,5,false);
        Assert.AreEqual(2,blocked.At(5,5));Assert.AreEqual(0,blocked.At(6,5));Assert.AreEqual(0,blocked.boardEvents[0].value,"supply failed");
        var shortRoute=new AugmentBoard();shortRoute.cells[6]=2;
        Assert.IsFalse(shortRoute.Ability(34,5,0,1,0,1,First),"a route needs at least two open points");
    }
    [Test]
    public void SuccessionPassesAlongTheDragToTheFirstEnemyStone()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[182]=2;b.cells[200]=2;
        Assert.IsTrue(b.Ability(22,9,9,1,0,1,First));
        Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(1,b.cells[182]);Assert.AreEqual(2,b.cells[200]);
        var far=new AugmentBoard();far.cells[180]=1;far.cells[184]=2;
        Assert.IsFalse(far.Ability(22,9,9,1,0,1,First),"four points away");
        var shielded=new AugmentBoard();shielded.cells[180]=1;shielded.cells[181]=1;shielded.cells[182]=2;
        Assert.IsFalse(shielded.Ability(22,9,9,1,0,1,First),"my own stone blocks the line");
    }
    [Test]
    public void StormIsTelegraphedAndBlowsStonesOutwardAtTheCastersNextTurn()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[182]=2;
        Assert.IsFalse(Copy(b).Ability(24,9,9,1,0,1,First),"the eye must be empty");
        Assert.IsTrue(b.Ability(24,9,10,1,0,1,First));Assert.AreEqual(1,b.cells[180]);
        Assert.IsTrue(b.Place(0,0,false));
        Assert.IsTrue(b.Place(10,10,false));
        Assert.AreEqual(1,b.turn);Assert.IsFalse(b.powers.Exists(e=>e.id==24));
        // Ring 1 flies two points, ring 2 one point: everything ends up just outside the 5x5.
        Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(1,b.At(9,7));
        Assert.AreEqual(0,b.At(10,10));Assert.AreEqual(2,b.At(12,10));
        Assert.AreEqual(0,b.cells[182]);Assert.AreEqual(2,b.At(12,8));
        Assert.AreEqual(1,b.At(0,0));Assert.AreEqual(3,b.boardEvents[0].value);
    }
    [Test]
    public void StoneKnockedPastTheEdgeIsLost()
    {
        var b=new AugmentBoard();b.cells[1]=2;
        Assert.IsTrue(b.Ability(44,3,0,1,0,1,First));
        Assert.AreEqual(0,Count(b,2),"knocked off the board");
    }
    [Test]
    public void OpponentStoneOnTheEyeDispersesTheStorm()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[182]=2;
        b.Ability(24,9,10,1,0,1,First);b.Place(0,0,false);
        Assert.IsTrue(b.Place(9,10,false));
        Assert.AreEqual(1,b.cells[180]);Assert.AreEqual(2,b.cells[182]);Assert.AreEqual(24,b.boardEvents[0].card);Assert.AreEqual(0,b.boardEvents[0].kind);
    }
    [Test]
    public void BraumShieldsAgainstTheStorm()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[182]=2;
        b.Ability(24,9,10,1,0,1,First);b.Place(0,0,false);
        Assert.IsTrue(b.Ability(36,9,9,1,0,3,First),"white shields 5x5");Assert.IsTrue(b.Place(18,18,false));
        Assert.AreEqual(1,b.turn);Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(2,b.cells[182],"the shielded stone stays put");
        Assert.IsTrue(b.powers.Exists(e=>e.id==36&&e.owner==2),"shield lasts until white's next turn");
        Assert.IsTrue(b.Place(0,1,false));Assert.IsFalse(b.powers.Exists(e=>e.id==36));
    }
    [Test]
    public void PhoenixNestRevivesStonesTheOpponentDestroys()
    {
        var b=new AugmentBoard();b.cells[180]=b.cells[181]=1;
        Assert.IsTrue(b.Ability(26,9,9,1,0,1,First));Assert.IsTrue(b.Place(0,0,false));
        Assert.IsTrue(b.Ability(1,9,9,1,0,1,First),"white smashes the pair");
        Assert.AreEqual(1,b.cells[180]);Assert.AreEqual(1,b.cells[181]);
        Assert.AreEqual(26,b.boardEvents[0].card);Assert.AreEqual(2,b.boardEvents[0].value);
        Assert.IsFalse(b.powers.Exists(e=>e.id==26),"one hatch per nest");
        var sorted=new AugmentBoard();sorted.cells[5]=1;sorted.order[5]=1;
        Assert.IsTrue(sorted.Ability(13,5,0,1,0,1,First));Assert.AreEqual(0,sorted.fallenBlack.Count);
    }
    [Test]
    public void QuietPhoenixNestStillRevivesTheLatestLostStone()
    {
        var b=new AugmentBoard();b.fallenBlack.Add(40);
        b.Ability(26,9,9,1,0,1,First);
        b.Place(0,0,false);b.Place(18,18,false);Assert.AreEqual(0,b.cells[40],"still armed");
        b.Place(0,1,false);b.Place(18,17,false);
        Assert.AreEqual(1,b.cells[40]);Assert.IsFalse(b.powers.Exists(e=>e.id==26));
    }
    [Test]
    public void FivePointFormationReachesAsFarAsTheGaugeAndKnocksTheFirstEnemyStones()
    {
        var b=new AugmentBoard();foreach(int p in new[]{183,177,9*19+9-19*3,9*19+9+19*5})b.cells[p]=2;
        var weak=Copy(b);
        Assert.IsTrue(b.Ability(27,9,9,1,0,5,First));Assert.AreEqual(1,b.cells[180]);
        Assert.AreEqual(2,b.At(14,9),"right: (12,9) flies two points");Assert.AreEqual(2,b.At(4,9),"left");
        Assert.AreEqual(2,b.At(9,4),"up");Assert.AreEqual(2,b.At(9,16),"down: five points away, still in reach");
        Assert.AreEqual(4,b.lastKnocked);
        Assert.IsTrue(weak.Ability(27,9,9,1,0,1,First),"a weak release still places the stone");
        Assert.AreEqual(2,weak.At(12,9),"one point of reach touches nothing");Assert.AreEqual(0,weak.lastKnocked);
    }
    [Test]
    public void HammerTimingSetsTheBlowAndTheAnvilAddsTwoSteps()
    {
        var weak=new AugmentBoard();foreach(int p in new[]{160,200,182,218,162,141})weak.cells[p]=2;
        var good=Copy(weak);var perfect=Copy(weak);var anvil=Copy(weak);
        Assert.IsTrue(weak.Ability(29,9,9,1,0,1,First));Assert.AreEqual(5,Count(weak,2),"weak: one stone");
        Assert.IsTrue(good.Ability(29,9,9,1,0,3,First));Assert.AreEqual(4,Count(good,2),"good: two stones");
        Assert.IsTrue(perfect.Ability(29,9,9,1,0,5,First));Assert.AreEqual(3,Count(perfect,2),"perfect: three stones in 5x5");
        Assert.AreEqual(2,perfect.cells[141],"(8,7) is reached only by the 5x5 blow, but three were already closer");
        anvil.cells[180]=1;Assert.IsTrue(anvil.Ability(28,9,9,1,0,1,First));Assert.IsTrue(anvil.IsAnchored(9,9));
        anvil.Place(0,0,false);anvil.Place(18,18,false);Assert.IsTrue(anvil.Ability(29,9,9,1,0,3,First));
        Assert.AreEqual(5,anvil.lastAbilityPower,"anvil turns a good blow into a perfect one");
        Assert.AreEqual(4,Count(anvil,2),"three of six, plus white's stone at 18,18");
        anvil.turn=2;anvil.Ability(1,9,9,1,0,1,First);Assert.AreEqual(1,anvil.cells[180],"anvil stone must be fixed");
    }
    [Test]
    public void AnvilAndForwardBaseHoldForThreeOpponentTurns()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(35,9,9,1,0,1,First));
        Assert.AreEqual(1,b.At(9,9));Assert.IsTrue(b.IsAnchored(9,9));Assert.AreEqual(2,b.turn);
        int opponentTurns=0;
        for(int i=0;i<3;i++){Assert.IsTrue(b.IsAnchored(9,9),"turn "+i);b.Place(18,18-i,false);opponentTurns++;b.Place(0,i,false);}
        Assert.AreEqual(3,opponentTurns);Assert.IsFalse(b.IsAnchored(9,9),"the base is an ordinary stone again");
        Assert.AreEqual(1,b.At(9,9));Assert.IsFalse(b.powers.Exists(e=>e.id==35));
    }
    [Test]
    public void WallMariaCrumblesAfterThreeOpponentTurns()
    {
        var b=new AugmentBoard();b.Ability(23,9,9,1,0,1,First);b.Place(9,9,false);
        for(int i=0;i<2;i++){b.Place(18,18-i,false);b.Place(0,i,false);}
        Assert.IsTrue(b.powers.Exists(e=>e.id==23),"still standing on the third opponent turn");
        b.Place(18,10,false);b.Place(0,5,false);
        Assert.IsFalse(b.powers.Exists(e=>e.id==23));
    }
    [Test]
    public void SecretOilMakesOpponentStonesSlideAndRevealsItself()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(30,9,9,1,0,1,First));b.Place(0,0,false);
        var view=Copy(b);view.HidePrivateExpansionState(2);Assert.AreEqual(0,view.powers.Count,"oil is secret");
        Assert.IsTrue(b.Place(10,9,false));Assert.AreEqual(0,b.At(10,9));Assert.AreEqual(2,b.At(11,9));Assert.AreEqual(9*19+11,b.lastPlacedCell);
        Assert.AreEqual(30,b.boardEvents[0].card);
        view=Copy(b);view.HidePrivateExpansionState(2);Assert.AreEqual(1,view.powers.Count,"sprung oil is public");
        b.cells[181]=b.cells[199]=2;b.cells[160]=2;b.cells[5*19+9]=1;
        Assert.AreEqual(1,b.turn);
        // Black lobs an ember from (9,5) straight down four points into the puddle.
        Assert.IsTrue(b.Ability(31,9,5,0,1000,4,First));Assert.AreEqual(9,b.lastAbilityX);Assert.AreEqual(9,b.lastAbilityY);
        Assert.AreEqual(0,b.cells[181]);Assert.AreEqual(0,b.cells[199]);Assert.AreEqual(0,b.cells[160]);
        Assert.AreEqual(2,b.At(11,9),"outside the puddle");Assert.IsFalse(b.powers.Exists(e=>e.id==30));
    }
    [Test]
    public void EmberLobsOverStonesAndBurnsOnlyWhereItLands()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[181]=2;b.cells[183]=2;
        Assert.IsTrue(b.Ability(31,9,9,1000,0,3,First),"lands on (12,9)");
        Assert.AreEqual(2,b.cells[181],"flew over the nearer stone");Assert.AreEqual(0,b.cells[183]);
        Assert.IsFalse(b.Ability(31,9,9,1000,0,5,First),"an empty landing point burns nothing");
        var secretOil=new AugmentBoard{turn=2};secretOil.Ability(30,12,9,1,0,1,First);secretOil.turn=1;secretOil.cells[180]=1;
        Assert.IsFalse(secretOil.Ability(31,9,9,1000,0,3,First),"unseen oil cannot be targeted");
    }
    [Test]
    public void EmbersBurnOneStoneAtTheClickedPoint()
    {
        var b=new AugmentBoard();b.cells[181]=2;b.cells[182]=2;
        Assert.IsTrue(b.Ability(37,10,9,1,0,1,First));Assert.AreEqual(0,b.cells[181]);Assert.AreEqual(2,b.cells[182]);
        Assert.IsFalse(b.Ability(37,10,9,1,0,1,First),"nothing left to burn there");
    }
    [Test]
    public void EmberBurstStopsAfterThreeBurns()
    {
        var burst=new ShotgunBurst();burst.Start(1,0,37,3);
        Assert.IsTrue(burst.Hit(1,.1));Assert.IsTrue(burst.Hit(1,.2));Assert.IsTrue(burst.Hit(1,.3));
        Assert.IsTrue(burst.Spent);Assert.IsFalse(burst.Hit(1,.4));
        var shotgun=new ShotgunBurst();shotgun.Start(1,0);for(int i=0;i<10;i++)Assert.IsTrue(shotgun.Hit(1,.1*i));
    }
    [Test]
    public void OwnOilDoesNotMoveMyStones()
    {
        var b=new AugmentBoard();b.Ability(30,9,9,1,0,1,First);
        Assert.IsTrue(b.Place(10,9,false));Assert.AreEqual(1,b.At(10,9));
    }
    [Test]
    public void LightSearchesItsSevenBySevenAreaOrPeeksWhenItFindsNothing()
    {
        var b=new AugmentBoard{turn=2};b.Ability(39,6,6,1,0,1,First);b.Ability(52,11,11,1,0,1,First);b.Ability(30,16,16,1,0,1,First);
        b.turn=1;b.cells[8*19+7]=b.hidden[8*19+7]=2;b.cells[0]=b.hidden[0]=2;b.grayNext=1;
        Assert.IsTrue(b.Ability(32,9,9,1,0,1,First));
        Assert.AreEqual(0,b.hidden[8*19+7],"hidden stone inside the light");Assert.AreEqual(2,b.hidden[0],"outside stays hidden");
        Assert.AreEqual(0,b.grayNext,"effects aimed at me are found anywhere");Assert.AreEqual(0,b.At(11,11),"decoy vanished");
        Assert.IsFalse(b.powers.Exists(e=>e.id==39),"ice overlapping the light");Assert.IsTrue(b.powers.Exists(e=>e.id==30),"far oil survives");
        Assert.AreEqual(4,b.lastDispelFound);Assert.AreEqual(0,b.fallenWhite.Count);
        var nest=new AugmentBoard{turn=2};nest.Ability(26,9,9,1,0,1,First);nest.turn=1;
        Assert.IsTrue(nest.Ability(32,0,0,1,0,1,First));Assert.AreEqual(1,nest.lastDispelFound,"secret counters are not on the board");
        var empty=new AugmentBoard();Assert.IsTrue(empty.Ability(32,9,9,1,0,1,First),"always usable");Assert.AreEqual(0,empty.lastDispelFound);
    }
    [Test]
    public void UnderTheLampMustTouchAnEnemyStone()
    {
        var b=new AugmentBoard();b.cells[180]=2;
        Assert.IsFalse(b.Ability(33,12,12,1,0,1,First));
        Assert.IsTrue(b.Ability(33,10,10,1,0,1,First));Assert.AreEqual(1,b.hidden[200]);
    }
    [Test]
    public void ThinIceShattersTheFirstOpponentStoneAndIsInvisibleUntilThen()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(39,9,9,1,0,1,First));
        Assert.IsTrue(b.Place(10,10,false),"caster may still place on own ice");
        var view=Copy(b);view.HidePrivateExpansionState(2);Assert.AreEqual(0,view.powers.Count,"ice is secret");
        Assert.IsTrue(b.PreviewLegal(8,8,2,false,2),"no visible ban");
        Assert.IsTrue(b.Place(8,8,false));
        Assert.AreEqual(0,b.At(8,8));Assert.IsTrue(b.lastPlacementFrozen);Assert.AreEqual(1,b.turn);Assert.AreEqual(39,b.boardEvents[0].card);
        Assert.IsTrue(b.Place(0,0,false));Assert.IsTrue(b.Place(8,8,false),"ice is gone after one stone");Assert.AreEqual(2,b.At(8,8));
    }
    [Test]
    public void LanceFliesAtTheExactPulledAngleAndPiercesUpToThree()
    {
        var b=new AugmentBoard();b.cells[9*19]=1;for(int x=1;x<=6;x++)b.cells[9*19+x]=2;
        Assert.IsTrue(b.Ability(40,0,9,1000,0,4,First));Assert.AreEqual(3,Count(b,2));
        var angled=new AugmentBoard();angled.cells[0]=1;angled.cells[2*19+4]=2;angled.cells[3*19+6]=2;angled.cells[3*19+3]=2;
        // A shallow 2:1 angle hits (4,2) and (6,3), which no eight-way direction reaches, and misses the diagonal (3,3).
        Assert.IsTrue(angled.Ability(40,0,0,894,447,4,First));
        Assert.AreEqual(0,angled.cells[2*19+4]);Assert.AreEqual(0,angled.cells[3*19+6]);Assert.AreEqual(2,angled.cells[3*19+3]);
        var shortThrow=new AugmentBoard();shortThrow.cells[9*19]=1;shortThrow.cells[9*19+5]=2;
        Assert.IsFalse(shortThrow.Ability(40,0,9,1000,0,2,First),"a weak pull flies only four points");
        Assert.IsTrue(shortThrow.Ability(40,0,9,1000,0,3,First));
        var own=new AugmentBoard();own.cells[9*19]=1;own.cells[9*19+1]=2;own.cells[9*19+2]=1;own.cells[9*19+3]=2;
        Assert.IsTrue(own.Ability(40,0,9,1000,0,4,First));Assert.AreEqual(2,own.cells[9*19+3],"stops at my own stone");
        Assert.IsFalse(new AugmentBoard().Ability(40,0,9,1000,0,4,First),"the thrower must be my stone");
    }
    [Test]
    public void BreakingATruceResolvesTheAugmentButPaysTheOwnerADoubleTurn()
    {
        var b=new AugmentBoard();b.cells[180]=b.cells[181]=1;Assert.IsTrue(b.Ability(41,9,9,1,0,1,First));b.Place(0,0,false);
        var view=Copy(b);view.HidePrivateExpansionState(2);Assert.AreEqual(0,view.powers.Count,"truce is secret");
        Assert.IsTrue(b.Ability(1,9,9,1,0,1,First),"white's shotgun works as usual");
        Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(0,b.cells[181]);
        Assert.AreEqual(41,b.boardEvents[0].card);Assert.AreEqual(1,b.boardEvents[0].value);Assert.AreEqual(0,b.boardEvents[0].kind);
        view=Copy(b);view.HidePrivateExpansionState(2);Assert.AreEqual(1,view.powers.Count,"a broken truce is public");
        Assert.IsTrue(b.Place(18,18,false));Assert.AreEqual(1,b.turn);Assert.AreEqual(1,b.extraPlacements[1],"black places two");
        Assert.IsFalse(b.powers.Exists(e=>e.id==41));
        var secret=new AugmentBoard();secret.Ability(41,9,9,1,0,1,First);secret.Place(0,0,false);
        secret.Ability(30,5,5,1,0,1,First);Assert.AreEqual(-1,secret.boardEvents[0].value,"a secret breach keeps its name");
    }
    [Test]
    public void UnusedTruceClearsTheOpponentsLingeringEffects()
    {
        var b=new AugmentBoard();b.Ability(41,9,9,1,0,1,First);b.Place(0,0,false);
        // White's effects are set directly: any white augment here would be swallowed by the truce.
        b.powers.Add(new AugmentBoard.OngoingPower{id=30,owner=2,anchor=15*19+15,duration=9});
        b.powers.Add(new AugmentBoard.OngoingPower{id=23,owner=2,anchor=3*19+3});
        b.Place(18,18,false);b.Place(0,1,false);b.Place(18,17,false);
        Assert.AreEqual(1,b.turn);Assert.IsFalse(b.powers.Exists(e=>e.id==30));Assert.IsTrue(b.powers.Exists(e=>e.id==23),"Wall Maria stays");
        Assert.AreEqual(41,b.boardEvents[0].card);Assert.AreEqual(1,b.boardEvents[0].kind);
    }
    [Test]
    public void PrimeCounterRemovesTwoLatestEnemyStonesWhenReleasedOnAPrime()
    {
        var prime=new AugmentBoard();prime.cells[1]=2;prime.cells[2]=2;prime.order[1]=5;prime.order[2]=9;
        var composite=Copy(prime);
        Assert.IsTrue(prime.Ability(42,9,9,1,0,13,First));Assert.AreEqual(0,prime.extraPlacements[1]);
        Assert.AreEqual(0,prime.cells[1]);Assert.AreEqual(0,prime.cells[2],"13 is prime: both removed");
        Assert.IsTrue(composite.Ability(42,9,9,1,0,15,First));
        Assert.AreEqual(2,composite.cells[1]);Assert.AreEqual(0,composite.cells[2],"15 is not prime: only the latest");
        Assert.AreEqual(15,composite.lastAbilityPower);
        Assert.IsFalse(new AugmentBoard().Ability(42,9,9,1,0,2,First),"no enemy stone");
        for(float t=0;t<5;t+=.01f){int n=AugmentAim.GaugeLevel(42,t);Assert.That(n,Is.InRange(1,AugmentAim.PrimeGaugeMax));}
    }
    [Test]
    public void GaugesSwingBetweenTheirLimits()
    {
        bool sawPerfect=false,sawWeak=false;
        for(float t=0;t<3;t+=.005f){int level=AugmentAim.GaugeLevel(29,t);Assert.That(level,Is.InRange(1,5));sawPerfect|=level==5;sawWeak|=level==1;}
        Assert.IsTrue(sawPerfect&&sawWeak);
        Assert.AreEqual(1,AugmentAim.ShieldRadius(1));Assert.AreEqual(2,AugmentAim.ShieldRadius(3));Assert.AreEqual(3,AugmentAim.ShieldRadius(5));
    }
    [Test]
    public void BraumShieldSizeFollowsTheGauge()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(36,9,9,1,0,5,First));
        b.cells[9*19+12]=1;b.turn=2;
        Assert.IsFalse(b.Ability(37,12,9,1,0,1,First),"(12,9) is inside the 7x7 shield");
        var small=new AugmentBoard();small.Ability(36,9,9,1,0,1,First);small.cells[9*19+11]=1;small.turn=2;
        Assert.IsTrue(small.Ability(37,11,9,1,0,1,First),"outside the 3x3 shield");
    }
    [Test]
    public void NineStarPalacePlacesACrossOnTheLitStarPoint()
    {
        var b=new AugmentBoard();b.cells[3*19+4]=2;
        Assert.IsFalse(Copy(b).Ability(25,4,4,1,0,1,First),"only star points");
        Assert.IsTrue(b.Ability(25,3,3,1,0,1,First));
        Assert.AreEqual(1,b.At(3,3));Assert.AreEqual(1,b.At(2,3));Assert.AreEqual(1,b.At(3,2));Assert.AreEqual(1,b.At(3,4));
        Assert.AreEqual(2,b.At(4,3),"occupied arm is skipped");
        CollectionAssert.AreEquivalent(new[]{60,66,72,174,180,186,288,294,300},AugmentAim.StarCycle);
    }
    [Test]
    public void BreakthroughLandsAndPushesAdjacentEnemyStonesOut()
    {
        var b=new AugmentBoard();b.cells[181]=2;b.cells[160]=2;b.cells[183]=2;b.cells[182]=2;
        Assert.IsTrue(b.Ability(46,9,9,1,0,1,First));
        Assert.AreEqual(1,b.cells[180]);Assert.AreEqual(2,b.At(7,7),"diagonal push");
        Assert.AreEqual(2,b.At(10,9),"blocked by (11,9), so it stays");
        Assert.IsFalse(b.Ability(46,9,9,1,0,1,First),"the landing point must be empty");
        var offset=AugmentAim.OrbitOffset(0);Assert.AreEqual(new Vector2Int(2,0),offset);
    }
    [Test]
    public void QuickFinishSwapsTheLatestStoneOfEachSide()
    {
        var b=new AugmentBoard();b.cells[0]=1;b.cells[1]=1;b.cells[2]=2;b.cells[3]=2;
        b.order[0]=1;b.order[1]=7;b.order[2]=2;b.order[3]=9;
        Assert.IsTrue(b.Ability(43,9,9,1,0,1,First));
        Assert.AreEqual(2,b.cells[1]);Assert.AreEqual(1,b.cells[3]);Assert.AreEqual(1,b.cells[0]);Assert.AreEqual(2,b.cells[2]);
        Assert.AreEqual(0,b.extraPlacements[1]+b.extraPlacements[2]);
        Assert.IsFalse(new AugmentBoard().Ability(43,9,9,1,0,1,First));
    }
    [Test]
    public void DualWieldKnocksTheFirstEnemyStoneBothWaysAlongTheDrag()
    {
        var b=new AugmentBoard();b.cells[9*19+12]=2;b.cells[9*19+15]=2;b.cells[9*19+5]=2;b.cells[2*19+9]=2;
        Assert.IsTrue(b.Ability(44,9,9,1,0,1,First));
        Assert.AreEqual(2,b.At(14,9),"right blade");Assert.AreEqual(2,b.At(15,9));Assert.AreEqual(2,b.At(3,9),"left blade");
        Assert.AreEqual(2,b.At(9,2),"the column is untouched");Assert.AreEqual(2,b.lastKnocked);
        Assert.IsFalse(new AugmentBoard().Ability(44,9,9,0,0,1,First),"needs a direction");
    }
    [Test]
    public void ExpressTrainSlidesUntilBlockedAndRevealsHiddenStones()
    {
        var b=new AugmentBoard();b.cells[180]=1;b.cells[185]=b.hidden[185]=2;
        Assert.IsTrue(b.Ability(45,9,9,1,0,1,First));
        Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(1,b.cells[184]);Assert.AreEqual(0,b.hidden[185]);
        Assert.AreEqual(2,b.cells[185],"a hidden stone is exposed, not rammed");
    }
    [Test]
    public void ExpressTrainRamsTheBlockingEnemyStoneAsFarAsItsSpeed()
    {
        var slow=new AugmentBoard();slow.cells[180]=1;slow.cells[185]=2;var fast=Copy(slow);
        Assert.IsTrue(slow.Ability(45,9,9,1,0,1,First));Assert.AreEqual(1,slow.At(13,9));Assert.AreEqual(2,slow.At(15,9));
        Assert.IsTrue(fast.Ability(45,9,9,1,0,3,First));Assert.AreEqual(2,fast.At(17,9));
        var parked=new AugmentBoard();parked.cells[180]=1;parked.cells[181]=2;
        Assert.IsTrue(parked.Ability(45,9,9,1,0,2,First),"no room to slide, but the ram still lands");Assert.AreEqual(2,parked.At(12,9));
    }
    [Test]
    public void DoubleDeploymentPlacesARealStoneAndAnIndistinguishableDecoy()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(48,5,5,-1,0,1,First));
        Assert.AreEqual(1,b.At(5,5));Assert.AreEqual(1,b.At(4,5));Assert.AreEqual(2,b.turn,"turn ends");
        Assert.IsFalse(b.IsPhantom(5*19+5));Assert.IsTrue(b.IsPhantom(5*19+4));
        Assert.AreEqual(b.order[5*19+5],b.order[5*19+4],"no ordering leak");
        Assert.AreEqual(4,b.lastAbilityX,"public aim is normalised to the lower cell");Assert.AreEqual(1,b.lastAbilityDx);
        var view=Copy(b);view.HidePrivateExpansionState(2);Assert.IsFalse(view.IsPhantom(5*19+4),"decoy mark is private");
        var blocked=new AugmentBoard();blocked.cells[1]=2;
        Assert.IsFalse(blocked.Ability(48,0,0,1,0,1,First));
    }
    [Test]
    public void DecoyStonesNeverCountForTheirOwner()
    {
        var b=new AugmentBoard();for(int x=0;x<4;x++)b.cells[x]=1;
        Assert.IsTrue(b.Ability(52,4,0,1,0,1,First));Assert.AreEqual(0,b.winner);Assert.IsTrue(b.IsPhantom(4));
        Assert.IsTrue(b.Place(18,18,false));Assert.IsTrue(b.Place(18,17,false));
        Assert.IsTrue(b.Place(5,0,false));Assert.AreEqual(0,b.winner,"the decoy does not join the line");
        Assert.IsFalse(b.Legal(4,0,2,false),"but it still occupies its point like a stone");
    }
    [Test]
    public void ThirteenOrphansScatterIsolatedStonesSixOfThemDecoys()
    {
        var random=new System.Random(1234);var b=new AugmentBoard();
        Assert.IsTrue(b.Ability(54,9,9,1,0,1,(min,max)=>random.Next(min,max)));
        Assert.AreEqual(13,Count(b,1));Assert.AreEqual(6,Phantoms(b));Assert.IsFalse(b.nineWinRequired[1]);
        for(int p=0;p<361;p++)if(b.cells[p]==1)
            for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
                if((ox!=0||oy!=0)&&b.At(p%19+ox,p/19+oy)==1)Assert.Fail("orphans touch at "+p);
    }
    [Test]
    public void LovebirdsNeverWinTheGame()
    {
        var b=new AugmentBoard();b.AcquireExpansionCard(49,1);b.AcquireExpansionCard(50,1);
        Assert.AreEqual(0,b.winner);Assert.IsTrue(b.lovePairOwned[1]);
    }
    [Test]
    public void WallMariaProtectsItsAreaAndGiantRemovesTheWall()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(23,9,9,1,0,1,First));
        b.cells[180]=1;b.cells[181]=1;b.cells[183]=1;b.turn=2;
        Assert.IsTrue(b.Ability(1,9,9,1,0,1,First));Assert.AreEqual(1,b.cells[180]);Assert.AreEqual(1,b.cells[181]);
        Assert.IsTrue(b.Ability(53,9,9,1,0,1,First));Assert.AreEqual(0,b.cells[180]);Assert.AreEqual(0,b.cells[181]);
        Assert.AreEqual(1,b.cells[183],"outside the fixed 3x3 wall");
        Assert.IsFalse(b.powers.Exists(e=>e.id==23));
    }
    [TestCase(8)][TestCase(12)][TestCase(16)][TestCase(26)][TestCase(30)][TestCase(33)][TestCase(39)][TestCase(41)][TestCase(49)][TestCase(52)]
    public void UsedSecretInventoryStaysPrivateForBothPerspectives(int id)
    {
        Assert.IsTrue(AugmentVisibility.HidesInventory(id,true,1,2));
        Assert.IsTrue(AugmentVisibility.HidesInventory(id,true,2,1));
        Assert.IsFalse(AugmentVisibility.HidesInventory(id,true,1,1));
        Assert.IsFalse(AugmentVisibility.HidesInventory(id,true,1,2,true),"revealed");
        Assert.IsFalse(AugmentVisibility.HidesInventory(10,true,1,2));
    }
    [Test]
    public void OngoingStateSurvivesSnapshotsAndPrivatePairFlagIsRedacted()
    {
        var b=new AugmentBoard();b.Ability(24,9,9,1,0,1,First);b.fallenBlack.Add(7);b.AcquireExpansionCard(49,2);
        var copy=Copy(b);
        Assert.AreEqual(24,copy.powers[0].id);Assert.AreEqual(180,copy.powers[0].anchor);Assert.AreEqual(7,copy.fallenBlack[0]);
        copy.HidePrivateExpansionState(1);Assert.IsFalse(copy.lovePairOwned[2]);Assert.IsTrue(b.lovePairOwned[2]);
        var opponent=Copy(b);opponent.HidePrivateExpansionState(2);Assert.AreEqual(1,opponent.powers.Count,"public forecast stays visible");
    }
    [Test]
    public void MysteryBoxCanResolveAddedCardsAndNeverUnresolvableOnes()
    {
        var seen=new System.Collections.Generic.HashSet<int>();
        for(int seed=0;seed<400;seed++)
        {
            var random=new System.Random(seed);var b=new AugmentBoard();
            for(int i=0;i<6;i++){b.cells[170+i]=1;b.cells[190+i]=2;}
            if(b.Ability(0,9,9,1,0,1,(lo,hi)=>random.Next(lo,hi)))seen.Add(b.lastAbility);
        }
        bool added=false;foreach(int id in seen)if(id>=21)added=true;
        Assert.IsTrue(added,"no added card ever resolved from the mystery box");
        foreach(int id in new[]{47,49,50,53})Assert.IsFalse(seen.Contains(id),"unresolvable card "+id);
    }
    [Test]
    public void SealingSwordNoLongerSealsTheBoard()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(51,9,9,1,0,1,First));
        Assert.AreEqual(0,b.abilitySealTurns[2]);
        Assert.IsTrue(b.Place(0,0,false));Assert.IsTrue(b.Ability(10,9,9,1,0,1,First),"white may still use augments");
    }
    [Test]
    public void MysteryBoxCatapultUsesFixedLauncherAndResolvedAim()
    {
        var b=new AugmentBoard();Assert.IsTrue(b.Ability(0,9,6,1,0,1,CatapultFirst));
        Assert.AreEqual(9,b.lastAbility);Assert.AreEqual(9,b.lastAbilityX);Assert.AreEqual(18,b.lastAbilityY);
        Assert.AreEqual(0,b.lastAbilityDx);Assert.Less(b.lastAbilityDy,0);Assert.AreEqual(3,b.lastAbilityPower);
        var landing=AugmentAim.CatapultLanding(new Vector2Int(b.lastAbilityX,b.lastAbilityY),new Vector2Int(b.lastAbilityDx,b.lastAbilityDy),b.lastAbilityPower);
        Assert.AreEqual(new Vector2Int(9,6),landing);Assert.AreEqual(1,b.At(landing.x,landing.y));Assert.IsTrue(b.IsAnchored(landing.x,landing.y));
    }
}
