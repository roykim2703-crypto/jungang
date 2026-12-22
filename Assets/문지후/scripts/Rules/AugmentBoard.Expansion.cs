using System;
using System.Collections.Generic;
using UnityEngine;

// Added cards (ID 21~54). Design rules after the gimmick rework:
// - Every added card has its own input gimmick (gauge timing, slingshot pull, moving aim, a slow flame, drag paths)
//   or a mind-game role (secret trap, bluff, information). Skill and setup decide the size of the payoff.
// - Removal is small and skill-gated; many attacks knock stones away instead of deleting them.
// - Defences are short: walls, anchors and shields expire. No card simply forbids the opponent from playing.
// - Skill and setup cards (EffectMayWin) may complete a six with their effect: a pushed stone, a knocked line,
//   a timed cross. Too-easy ones (instant conversions, unaimed extra stones, pure luck) are refused when they would
//   decide the game. Announced effects that resolve at the start of a turn (storm, supply route) may always win.
// - Multi-stone turns are announced a turn ahead. Patience (21) lets both stones win; the others only the last.
public sealed partial class AugmentBoard
{
    [Serializable] public class OngoingPower
    {
        public int id,owner,anchor,age,duration,acquisitionStage;
        public int[] marks=Array.Empty<int>();
        // A secret power becomes public once it has shown itself on the board.
        public bool revealed;
        // Area radius chosen by a gauge (Braum). 0 means the card's default.
        public int radius;
        // A broken truce (41) waits for its owner's next turn to pay out.
        public bool triggered;
    }
    /// <summary>A trap trigger or an announced resolution. kind 0: triggered, 1: resolved or expired, 2: paid out.</summary>
    public struct BoardEvent{public int card,owner,cell,kind,value;}
    public List<OngoingPower> powers=new List<OngoingPower>();
    public int[] extraPlacements=new int[3];
    // Patience (21): every stone of the double turn may complete six.
    public bool[] freeDouble=new bool[3];
    // Kept for snapshot compatibility. No card seals abilities any more.
    public int[] abilitySealTurns=new int[3];
    public bool IsAbilitySealed(int owner)=>owner>=1&&owner<=2&&abilitySealTurns!=null&&abilitySealTurns.Length>owner&&abilitySealTurns[owner]>0;
    public bool[] lovePairOwned=new bool[3];
    // Kept for snapshot compatibility. No card sets it any more.
    public bool[] nineWinRequired=new bool[3];
    // Decoy stones: drawn as their owner's stone, but never part of the owner's six.
    public bool[] phantom=new bool[361];
    // Cells where each player's stones were removed, most recent last (card 26).
    public List<int> fallenBlack=new List<int>(),fallenWhite=new List<int>();
    [NonSerialized] private bool suppressFallen;
    // The cell where the last normal placement actually landed (oil can move it).
    public int lastPlacedCell=-1;
    public int rewardStoneCount,lateGameThreshold=90;
    [NonSerialized] public bool lastHiddenCollision,lastPlacementFrozen;
    [NonSerialized] public List<BoardEvent> boardEvents=new List<BoardEvent>();
    // What light (32) removed in the latest command. 0 means the caster peeks at a card instead.
    [NonSerialized] public int lastDispelFound=-1;
    // Stones knocked off the board or moved by the latest added-card effect.
    [NonSerialized] public int lastKnocked;
    // Walls, anchors and bases hold for the opponent's next three turns.
    public const int ShortDefenceTurns=4;
    private int Distance(int a,int b)=>Math.Max(Math.Abs(a%19-b%19),Math.Abs(a/19-b/19));
    private static readonly Vector2Int[] Cross={Vector2Int.right,Vector2Int.left,Vector2Int.up,Vector2Int.down};
    private static int WallRadius(int age)=>1;
    private OngoingPower AddPower(int id,int owner,int anchor,int duration=0)
    {
        powers.RemoveAll(e=>e.id==id&&e.owner==owner);
        var power=new OngoingPower{id=id,owner=owner,anchor=anchor,duration=duration};
        powers.Add(power);return power;
    }
    private void BeginEvents(){if(boardEvents==null)boardEvents=new List<BoardEvent>();boardEvents.Clear();lastKnocked=0;}
    private void Event(int card,int owner,int cell,int kind=0,int value=0)
    {
        if(boardEvents==null)boardEvents=new List<BoardEvent>();
        boardEvents.Add(new BoardEvent{card=card,owner=owner,cell=cell,kind=kind,value=value});
    }
    private void EnsurePhantom(){if(phantom==null||phantom.Length!=361)phantom=new bool[361];}
    public bool IsPhantom(int p)=>phantom!=null&&phantom.Length==361&&p>=0&&p<361&&phantom[p];
    /// <summary>Added cards whose effect may complete a six: each needs aim, timing or a prepared shape.
    /// A knock that lines up the opponent's six hands them the game — reading the board is part of the skill.</summary>
    public static bool EffectMayWin(int id)
    {
        switch(id)
        {
            case 24:case 25:case 27:case 29:case 31:case 34:case 37:case 40:case 42:case 44:case 45:case 46:return true;
            default:return false;
        }
    }
    private bool FreeDouble(int owner)=>freeDouble!=null&&freeDouble.Length>owner&&freeDouble[owner];
    private void ClearDouble(int owner){if(freeDouble==null||freeDouble.Length!=3)freeDouble=new bool[3];freeDouble[owner]=false;}
    private bool CompletesSix(int p,int color)
    {
        foreach(var d in Axes)if(1+Run(p%19,p/19,d.x,d.y,color)+Run(p%19,p/19,-d.x,-d.y,color)>=6)return true;
        return false;
    }
    private List<int> Fallen(int owner)
    {
        if(fallenBlack==null)fallenBlack=new List<int>();
        if(fallenWhite==null)fallenWhite=new List<int>();
        return owner==1?fallenBlack:fallenWhite;
    }
    private void RecordFallen(int p,int previous,int color)
    {
        if(suppressFallen||(color!=0&&color!=5)||(previous!=1&&previous!=2)||IsPhantom(p))return;
        var list=Fallen(previous);list.Remove(p);list.Add(p);
        if(list.Count>12)list.RemoveAt(0);
    }
    private List<int> Nearest(int color,int anchor,int radius=18)
    {
        var found=new List<int>();
        for(int p=0;p<361;p++)if(cells[p]==color&&Distance(p,anchor)<=radius)found.Add(p);
        found.Sort((a,b)=>{int d=Distance(a,anchor).CompareTo(Distance(b,anchor));return d!=0?d:a.CompareTo(b);});
        return found;
    }
    private bool EffectProtects(int cell)
    {
        foreach(var e in powers)
        {
            if(cells[cell]!=e.owner)continue;
            if(e.id==23&&Distance(cell,e.anchor)<=WallRadius(e.age))return true;
            if(e.id==36&&Distance(cell,e.anchor)<=(e.radius>0?e.radius:2))return true;
        }
        return false;
    }
    private OngoingPower OilAt(int cell)=>powers.Find(e=>e.id==30&&Distance(cell,e.anchor)<=1);
    // Fire only finds oil its caster knows about: their own puddle or one that has already shown itself.
    private OngoingPower KnownOilAt(int cell,int caster)=>powers.Find(e=>e.id==30&&Distance(cell,e.anchor)<=1&&(e.owner==caster||e.revealed));
    // An opponent placement on oil slides one cell away from the oil centre when it legally can.
    private int OilSlide(int p,int color)
    {
        var oil=powers.Find(e=>e.id==30&&e.owner!=color&&Distance(p,e.anchor)<=1);
        if(oil==null||oil.anchor==p)return p;
        int x=p%19+Math.Sign(p%19-oil.anchor%19),y=p/19+Math.Sign(p/19-oil.anchor/19);
        if(!Inside(x,y)||cells[y*19+x]!=0||!Legal(x,y,color,false))return p;
        return y*19+x;
    }
    // Secret oil shows itself the first time it moves a stone.
    private void RevealOil(int p,int landing)
    {
        var oil=powers.Find(e=>e.id==30&&e.owner!=turn&&Distance(p,e.anchor)<=1);
        if(oil!=null&&!oil.revealed){oil.revealed=true;Event(30,oil.owner,landing);}
    }
    // Secret thin ice (39): the first opponent stone placed on it shatters and their turn ends.
    private bool TriggerIce(int p)
    {
        var ice=powers.Find(e=>e.id==39&&e.owner!=turn&&Distance(p,e.anchor)<=1);
        if(ice==null)return false;
        powers.Remove(ice);Event(39,ice.owner,p);
        lastPlacementFrozen=true;lastPlacedCell=p;replay=0;
        FinishTurn();return true;
    }
    private void GrantExtra(int owner,int amount)=>extraPlacements[owner]=Math.Min(6,extraPlacements[owner]+amount);
    private int RemoveEnemies(int owner,int anchor,int radius,int count)
    {
        int removed=0;
        foreach(int p in Nearest(3-owner,anchor,radius))
        {if(!Mutable(p))continue;Set(p,0);removed++;if(removed==count)break;}
        return removed;
    }
    private void BurnOil(OngoingPower oil,int owner)
    {
        for(int q=0;q<361;q++)if(Distance(q,oil.anchor)<=1&&cells[q]==3-owner&&Mutable(q))Set(q,0);
        powers.Remove(oil);
    }
    private bool Spawn(int p,int owner,bool invisible=false)
    {
        if(p<0||p>=361||cells[p]!=0)return false;
        Set(p,owner);if(cells[p]!=owner)return false;
        if(invisible)hidden[p]=owner;return true;
    }
    private void SpawnPhantom(int p){EnsurePhantom();phantom[p]=true;}
    /// <summary>Knocks a stone up to <paramref name="distance"/> points along (sx,sy). It stops at the first
    /// occupied point; a stone knocked past the edge of the board is lost. Returns whether it moved or fell.</summary>
    private bool Knock(int p,int sx,int sy,int distance)
    {
        if(p<0||p>=361||(sx==0&&sy==0)||!Mutable(p)||(cells[p]!=1&&cells[p]!=2&&cells[p]!=4)||largeStone[StoneAnchor(p)]!=0)return false;
        int current=p;
        for(int i=0;i<distance;i++)
        {
            int nx=current%19+sx,ny=current/19+sy;
            if(!Inside(nx,ny)){Set(current,0);lastKnocked++;return true;}
            int next=ny*19+nx;
            if(cells[next]!=0||!Mutable(next))
            {
                // Bumping into an unseen stone exposes it.
                if(hidden[next]!=0&&hidden[next]!=turn)hidden[next]=0;
                break;
            }
            if(!Move(current,next))break;
            current=next;
        }
        if(current!=p)lastKnocked++;
        return current!=p;
    }
    public void AcquireExpansionCard(int id,int owner)
    {
        if(id==49)lovePairOwned[owner]=true;
    }
    private bool ShouldSkipTurn(int owner)=>false;
    public void ResolveForcedTurns(){}
    // Reactions to an augment that resolved on the caster's turn.
    private void AfterAbility(int caster,int id,int[] before,int[] beforeHidden)
    {
        int owner=3-caster;
        var nest=powers.Find(e=>e.id==26&&e.owner==owner);
        if(nest!=null)
        {
            var lost=new List<int>();
            for(int q=0;q<361;q++)if(before[q]==owner&&beforeHidden[q]==0&&cells[q]==0)lost.Add(q);
            if(lost.Count>0)
            {
                powers.Remove(nest);int revived=0;
                foreach(int q in lost){if(revived==3)break;if(Spawn(q,owner)){Fallen(owner).Remove(q);revived++;}}
                Event(26,owner,lost[0],0,revived);
            }
        }
        foreach(var charge in powers.FindAll(e=>e.id==38&&e.owner==owner))
        {powers.Remove(charge);Event(38,owner,charge.anchor,0);}
        // Secret truce: any augment resolves normally, but breaking the truce pays its owner a double turn.
        var truce=powers.Find(e=>e.id==41&&e.owner==owner&&!e.triggered);
        // The breach is public, but a secret augment that broke it keeps its name (-1).
        if(truce!=null){truce.triggered=truce.revealed=true;Event(41,owner,-1,0,AugmentVisibility.IsSecret(id)?-1:id);}
        CheckWinner();
    }
    // Runs when the owner's turn starts: announced and expiring effects resolve here.
    private void StartTurnPowers(int owner)
    {
        foreach(var e in powers.ToArray())
        {
            if(e.owner!=owner)continue;
            switch(e.id)
            {
                case 21:GrantExtra(owner,1);if(freeDouble==null||freeDouble.Length!=3)freeDouble=new bool[3];freeDouble[owner]=true;powers.Remove(e);break;
                case 38:GrantExtra(owner,1);powers.Remove(e);Event(38,owner,e.anchor,1);break;
                case 24:
                {
                    powers.Remove(e);
                    // The opponent may answer the forecast by occupying the eye of the storm.
                    if(cells[e.anchor]==3-owner&&hidden[e.anchor]==0){Event(24,owner,e.anchor,0);break;}
                    int blown=0;
                    // The outer ring moves first to make room; stones nearer the eye fly farther.
                    for(int ring=2;ring>=1;ring--)
                        for(int q=0;q<361;q++)
                        {
                            if(Distance(q,e.anchor)!=ring)continue;
                            if(Knock(q,Math.Sign(q%19-e.anchor%19),Math.Sign(q/19-e.anchor/19),3-ring))blown++;
                        }
                    Event(24,owner,e.anchor,1,blown);
                    break;
                }
                case 34:
                {
                    powers.Remove(e);int arrived=0;
                    // Stones arrive along the route until the first occupied point cuts it.
                    foreach(int q in e.marks!=null&&e.marks.Length>0?e.marks:new[]{e.anchor})
                    {
                        if(cells[q]!=0){if(hidden[q]!=0&&hidden[q]!=owner)hidden[q]=0;break;}
                        if(!Spawn(q,owner))break;
                        arrived++;
                    }
                    Event(34,owner,e.anchor,1,arrived);
                    break;
                }
                case 26:
                    if(e.age<2)break;
                    powers.Remove(e);
                    {
                        // A quiet nest still hatches the most recently lost stone.
                        var fallen=Fallen(owner);int revived=-1;
                        for(int i=fallen.Count-1;i>=0&&revived<0;i--)
                        {
                            int q=fallen[i];if(cells[q]!=0||CompletesSix(q,owner))continue;
                            fallen.RemoveAt(i);if(Spawn(q,owner))revived=q;
                        }
                        Event(26,owner,revived,1,revived>=0?1:0);
                    }
                    break;
                case 41:
                    if(e.triggered){powers.Remove(e);GrantExtra(owner,1);Event(41,owner,-1,2);break;}
                    if(e.age<2)break;
                    powers.Remove(e);
                    // A kept truce ends by clearing the opponent's lingering effects.
                    Event(41,owner,-1,1,powers.RemoveAll(o=>o.owner==3-owner&&o.id!=23));
                    break;
                case 39:if(e.age>=2)powers.Remove(e);break;
            }
        }
        // Shields expire only after this turn's delayed effects have resolved.
        powers.RemoveAll(e=>e.owner==owner&&e.id==36);
    }
    private void TickPowers(int owner)
    {
        if(abilitySealTurns[owner]>0)abilitySealTurns[owner]--;
        foreach(var e in powers)if(e.owner==owner)e.age++;
        // Anvils and forward bases fall back to ordinary stones when their time is up.
        foreach(var e in powers)
            if(e.owner==owner&&(e.id==28||e.id==35)&&e.duration>0&&e.age>=e.duration&&e.anchor>=0&&e.anchor<361&&anchored[e.anchor]==owner)anchored[e.anchor]=0;
        powers.RemoveAll(e=>e.duration>0&&e.age>=e.duration);
    }
    private static bool IsPrime(int value)
    {
        if(value<2)return false;
        for(int divisor=2;divisor*divisor<=value;divisor++)if(value%divisor==0)return false;
        return true;
    }
    private List<int> EmptyCells(Func<int,bool> filter=null)
    {
        var empty=new List<int>();for(int p=0;p<361;p++)if(cells[p]==0&&(filter==null||filter(p)))empty.Add(p);
        return empty;
    }
    private static readonly int[] StarPoints={60,66,72,174,180,186,288,294,300};
    private bool Adjacent8(int p,Func<int,bool> test)
    {
        for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
        {
            if(ox==0&&oy==0)continue;int x=p%19+ox,y=p/19+oy;
            if(Inside(x,y)&&test(y*19+x))return true;
        }
        return false;
    }
    private bool Anchor(int p,int owner,int id)
    {
        anchored[p]=owner;
        powers.Add(new OngoingPower{id=id,owner=owner,anchor=p,duration=ShortDefenceTurns});
        return true;
    }
    private bool ExpansionAbility(int id,ref int x,ref int y,ref int dx,ref int dy,ref int power,Func<int,int,int> random)
    {
        int p=y*19+x,own=turn,enemy=3-turn;
        int rawDx=dx,rawDy=dy;
        dx=Math.Sign(dx);dy=Math.Sign(dy);
        switch(id)
        {
            case 21:AddPower(id,own,180);FinishTurn();break;
            case 22:
            {
                // Drag from my stone: the inheritance passes to the first enemy stone within three points.
                if(cells[p]!=own||hidden[p]!=0||IsPhantom(p)||!Mutable(p)||largeStone[StoneAnchor(p)]!=0||(dx==0&&dy==0))return false;
                int target=-1;
                for(int i=1;i<=3;i++)
                {
                    int tx=x+dx*i,ty=y+dy*i;if(!Inside(tx,ty))break;
                    int seen=VisibleAt(tx,ty,own);if(seen==0)continue;
                    int q=ty*19+tx;if(seen==enemy&&Mutable(q)&&largeStone[StoneAnchor(q)]==0)target=q;
                    break;
                }
                if(target<0)return false;
                Set(p,0);Set(target,own);
                stoneConversions.Add(new StoneConversion{cell=target,from=enemy,to=own});
                break;
            }
            case 23:AddPower(id,own,p,ShortDefenceTurns);break;
            case 24:
                // The eye must be an empty point the opponent can still claim.
                if(VisibleAt(x,y,own)!=0)return false;
                AddPower(id,own,p);break;
            case 25:
            {
                // Clicked while the light rested on a star point: a cross of five stones there.
                if(Array.IndexOf(StarPoints,p)<0)return false;
                int placed=0;
                foreach(var d in new[]{Vector2Int.zero,Vector2Int.right,Vector2Int.left,Vector2Int.up,Vector2Int.down})
                {
                    int tx=x+d.x,ty=y+d.y;if(!Inside(tx,ty))continue;int q=ty*19+tx;
                    if(cells[q]!=0)continue;
                    if(Spawn(q,own))placed++;
                }
                if(placed==0)return false;
                break;
            }
            case 26:AddPower(id,own,180);break;
            case 27:
            {
                // A stone, then the formation's force: the first enemy stone in each direction within the gauge reach flies two points.
                if(cells[p]!=0||!Spawn(p,own))return false;
                power=Math.Max(1,Math.Min(5,power));
                foreach(var d in Cross)
                    for(int i=1;i<=power;i++)
                    {
                        int tx=x+d.x*i,ty=y+d.y*i;if(!Inside(tx,ty))break;
                        int seen=VisibleAt(tx,ty,own);if(seen==0)continue;
                        // The force moves any stone it meets first, mine included: line up your own stones, or ruin them.
                        if(seen==1||seen==2||seen==4)Knock(ty*19+tx,d.x,d.y,2);
                        break;
                    }
                break;
            }
            case 28:
                if(cells[p]!=own||hidden[p]!=0||!Mutable(p)||largeStone[StoneAnchor(p)]!=0)return false;Anchor(p,own,28);break;
            case 29:
            {
                // Release timing sets the blow; a nearby fixed stone of mine is an anvil worth two gauge steps.
                int level=Math.Max(1,Math.Min(5,power));
                for(int q=0;q<361;q++)if(anchored[q]==own&&cells[q]==own&&Distance(q,p)<=2){level=Math.Min(5,level+2);break;}
                if(RemoveEnemies(own,p,AugmentAim.HammerRadius(level),AugmentAim.HammerCount(level))==0)return false;
                power=level;break;
            }
            case 30:AddPower(id,own,p,3);break;
            case 31:
            {
                // Pull back from my stone and lob the coal; it flies over stones and burns where it lands.
                if(cells[p]!=own||(rawDx==0&&rawDy==0))return false;
                power=Math.Max(1,Math.Min(8,power));
                var landing=AugmentAim.EmberLanding(new Vector2Int(x,y),new Vector2Int(rawDx,rawDy),power);
                if(!Inside(landing.x,landing.y)||landing==new Vector2Int(x,y))return false;
                int q=landing.y*19+landing.x;
                var oil=KnownOilAt(q,own);
                if(oil!=null)BurnOil(oil,own);
                else if(VisibleAt(landing.x,landing.y,own)==enemy&&Mutable(q))Set(q,0);
                else return false;
                x=landing.x;y=landing.y;
                break;
            }
            case 32:
            {
                // A 7x7 searchlight: traps, decoys and hidden stones inside it are exposed.
                int found=0;
                suppressFallen=true;
                try
                {
                    for(int q=0;q<361;q++)
                    {
                        if(Distance(q,p)>3)continue;
                        if(hidden[q]==enemy){hidden[q]=0;found++;}
                        // Light dispels illusions: an enemy decoy simply vanishes.
                        if(cells[q]==enemy&&IsPhantom(q)){Set(q,0);found++;}
                    }
                }
                finally{suppressFallen=false;}
                // Effects aimed at me and secret counters have no place on the board, so they are found anywhere.
                if(grayNext==own){grayNext=0;found++;}
                if(convertNext==own){convertNext=0;found++;}
                if(takeover==own){takeover=0;found++;}
                found+=powers.RemoveAll(e=>e.owner==enemy&&AugmentVisibility.IsSecret(e.id)&&!e.revealed&&(e.id==26||e.id==41||Distance(e.anchor,p)<=4));
                lastDispelFound=found;
                break;
            }
            case 33:
                if(cells[p]!=0||!Adjacent8(p,q=>VisibleAt(q%19,q/19,own)==enemy))return false;
                if(!Spawn(p,own,true))return false;break;
            case 34:
            {
                // Drag a supply route of two or three points. It is announced; stones arrive next turn until the route is cut.
                if(cells[p]!=0)return false;
                if(dx==0&&dy==0)dx=1;
                int length=Math.Min(3,Math.Max(1,power)+1);
                var route=new List<int>();
                for(int i=0;i<length;i++)
                {
                    int tx=x+dx*i,ty=y+dy*i;if(!Inside(tx,ty))break;
                    if(VisibleAt(tx,ty,own)!=0)break;
                    route.Add(ty*19+tx);
                }
                if(route.Count<2)return false;
                AddPower(id,own,p).marks=route.ToArray();
                power=route.Count;
                break;
            }
            case 35:
                // The fixed stone is this turn's placement.
                if(cells[p]!=0||CompletesSix(p,own)||!Spawn(p,own))return false;
                Anchor(p,own,35);FinishTurn();break;
            case 36:
            {
                power=Math.Max(1,Math.Min(5,power));
                AddPower(id,own,p).radius=AugmentAim.ShieldRadius(power);
                break;
            }
            case 37:
            {
                // One burn per click while the slow flame follows the pointer (up to three in the burst).
                var oil=KnownOilAt(p,own);
                if(oil!=null)BurnOil(oil,own);
                else if(VisibleAt(x,y,own)==enemy&&Mutable(p))Set(p,0);
                else return false;
                break;
            }
            case 38:AddPower(id,own,180);break;
            case 39:AddPower(id,own,p);break;
            case 40:
            {
                // Pull back from my stone; the lance flies at the exact angle, piercing up to three enemy stones.
                if(cells[p]!=own||(rawDx==0&&rawDy==0))return false;
                power=Math.Max(1,Math.Min(8,power));
                int removed=0;
                foreach(var c in AugmentAim.Ray(new Vector2Int(x,y),new Vector2Int(rawDx,rawDy),AugmentAim.LanceLength(power)))
                {
                    int q=c.y*19+c.x,seen=VisibleAt(c.x,c.y,own);
                    if(seen==0||seen==4)continue;
                    // The lance stops at my own stone, a fixed stone or an obstacle.
                    if(seen!=enemy||!Mutable(q))break;
                    Set(q,0);if(++removed==3)break;
                }
                if(removed==0)return false;break;
            }
            case 41:AddPower(id,own,180);break;
            case 42:
            {
                // The counter stops where the player released: a prime takes the two latest enemy stones, otherwise one.
                power=Math.Max(1,Math.Min(AugmentAim.PrimeGaugeMax,power));
                int removed=0;
                for(int i=0;i<(IsPrime(power)?2:1);i++)
                {
                    int latest=-1;
                    for(int q=0;q<361;q++)if(cells[q]==enemy&&hidden[q]==0&&Mutable(q)&&(latest<0||order[q]>order[latest]))latest=q;
                    if(latest<0)break;
                    Set(latest,0);removed++;if(i==0){x=latest%19;y=latest/19;}
                }
                if(removed==0)return false;
                break;
            }
            case 43:
            {
                // Mutual swap: my latest stone and the opponent's latest stone trade colours.
                int mine=-1,theirs=-1;
                for(int q=0;q<361;q++)
                {
                    if(hidden[q]!=0||!Mutable(q)||largeStone[StoneAnchor(q)]!=0||IsPhantom(q))continue;
                    if(cells[q]==own&&(mine<0||order[q]>order[mine]))mine=q;
                    else if(cells[q]==enemy&&(theirs<0||order[q]>order[theirs]))theirs=q;
                }
                if(mine<0||theirs<0)return false;
                Set(mine,enemy);Set(theirs,own);
                stoneConversions.Add(new StoneConversion{cell=mine,from=own,to=enemy});
                stoneConversions.Add(new StoneConversion{cell=theirs,from=enemy,to=own});
                x=theirs%19;y=theirs/19;break;
            }
            case 44:
            {
                // Two blades along the dragged line, both ways: each knocks the first enemy stone two points away.
                if(dx==0&&dy==0)return false;int knocked=0;
                foreach(int sign in new[]{1,-1})
                {
                    int sx=dx*sign,sy=dy*sign;
                    for(int tx=x+sx,ty=y+sy;Inside(tx,ty);tx+=sx,ty+=sy)
                    {
                        int seen=VisibleAt(tx,ty,own);if(seen==0)continue;
                        if(seen==enemy&&Knock(ty*19+tx,sx,sy,2))knocked++;
                        break;
                    }
                }
                if(knocked==0)return false;break;
            }
            case 45:
            {
                // The drag length is the train's speed: it slides until blocked and rams an enemy stone that far.
                if(dx==0&&dy==0||cells[p]!=own||!Mutable(p)||largeStone[StoneAnchor(p)]!=0||p==piece)return false;
                power=Math.Max(1,Math.Min(3,power));
                int end=p,blocker=-1;
                while(true)
                {
                    int nx=end%19+dx,ny=end/19+dy;if(!Inside(nx,ny))break;int q=ny*19+nx;
                    if(cells[q]!=0||!Mutable(q))
                    {
                        if(hidden[q]!=0&&hidden[q]!=own)hidden[q]=0;
                        else blocker=q;
                        break;
                    }
                    end=q;
                }
                if(end!=p&&!Move(p,end))return false;
                bool rammed=blocker>=0&&cells[blocker]==enemy&&Knock(blocker,dx,dy,power);
                if(end==p&&!rammed)return false;
                x=end%19;y=end/19;break;
            }
            case 46:
            {
                // The aim circles fast; where it was at the click, a stone lands and pushes every adjacent stone one point out.
                if(cells[p]!=0||!Spawn(p,own))return false;
                for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
                {
                    if(ox==0&&oy==0||!Inside(x+ox,y+oy))continue;
                    int seen=VisibleAt(x+ox,y+oy,own);
                    if(seen==1||seen==2||seen==4)Knock((y+oy)*19+x+ox,ox,oy,1);
                }
                break;
            }
            case 47:break; // The inventory refresh is committed by CardManager with the same command.
            case 48:
            {
                // The pressed point is real, the dragged neighbour is a decoy. Both look the same to the opponent.
                if(dx==0&&dy==0)return false;
                int sx=x+dx,sy=y+dy;
                if(cells[p]!=0||!Inside(sx,sy)||cells[sy*19+sx]!=0||CompletesSix(p,own))return false;
                int decoy=sy*19+sx;
                if(!Spawn(p,own)||!Spawn(decoy,own))return false;
                SpawnPhantom(decoy);
                // Equal stamps and a normalised public aim keep the real stone private.
                order[p]=order[decoy]=++sequence;
                if(decoy<p){x=sx;y=sy;dx=-dx;dy=-dy;}
                FinishTurn();break;
            }
            case 51:break; // The opponent's hand is revealed by CardManager with the same command.
            case 52:if(!Spawn(p,own))return false;SpawnPhantom(p);break;
            case 53:
            {
                var wall=powers.Find(e=>e.id==23&&e.owner==enemy);if(wall==null)return false;
                int wallRadius=WallRadius(wall.age),wallCenter=wall.anchor;powers.Remove(wall);
                for(int q=0;q<361;q++)if(Distance(q,wallCenter)<=wallRadius)Set(q,0);
                x=wallCenter%19;y=wallCenter/19;break;
            }
            case 54:
            {
                // Thirteen orphans: isolated stones, six of which are decoys only the caster can tell apart.
                var placedCells=new List<int>();
                for(int placed=0;placed<13;placed++)
                {
                    var open=EmptyCells(q=>!Adjacent8(q,n=>cells[n]==own));
                    if(open.Count==0)break;
                    int q=open[random(0,open.Count)];Spawn(q,own);placedCells.Add(q);
                    if(placed==0){x=q%19;y=q/19;}
                }
                if(placedCells.Count==0)return false;
                for(int i=0;i<6&&placedCells.Count>1;i++)
                {int index=random(0,placedCells.Count);SpawnPhantom(placedCells[index]);placedCells.RemoveAt(index);}
                break;
            }
            default:return false;
        }
        // Precise aims keep their exact vector for the effect animation and the history.
        if(id==31||id==40){dx=rawDx;dy=rawDy;}
        return true;
    }
    private int HiddenPlacementCollision(int id,int x,int y,int dx,int dy,int power)
    {
        if(id==9){var landing=AugmentAim.CatapultLanding(new Vector2Int(x,y),new Vector2Int(dx,dy),power);x=landing.x;y=landing.y;}
        if(id!=2&&id!=6&&id!=9&&id!=10&&id!=11&&id!=16&&id!=19&&id!=25&&id!=27&&id!=33&&id!=34&&id!=35&&id!=46&&id!=48&&id!=52)return -1;
        int min=id==19?-1:0,max=id==6?1:id==19?1:0;
        for(int ay=min;ay<=max;ay++)for(int ax=min;ax<=max;ax++)
        {int px=x+ax,py=y+ay;if(Inside(px,py)&&hidden[py*19+px]!=0&&hidden[py*19+px]!=turn)return py*19+px;}
        if(id==48)
        {int px=x+Math.Sign(dx),py=y+Math.Sign(dy);if(Inside(px,py)&&hidden[py*19+px]!=0&&hidden[py*19+px]!=turn)return py*19+px;}
        return -1;
    }
    private void ConsumeHiddenCollision(int cell)
    {
        hidden[cell]=0;lastHiddenCollision=true;replay=0;extraPlacements[turn]=0;
        if(capture==turn)capture=0;if(grayNext==turn)grayNext=0;if(convertNext==turn)convertNext=0;
        FinishTurn();
    }
    /// <summary>Removes the opponent's unrevealed traps and decoy marks from a copy sent to <paramref name="viewer"/>.</summary>
    public void HidePrivateExpansionState(int viewer)
    {
        lovePairOwned[3-viewer]=false;
        powers.RemoveAll(e=>e.owner!=viewer&&AugmentVisibility.IsSecret(e.id)&&!e.revealed);
        if(phantom!=null&&phantom.Length==361)for(int p=0;p<361;p++)if(phantom[p]&&cells[p]!=viewer)phantom[p]=false;
    }
    public void ResolveExpansionVictories(int stones,int lateThreshold)
    {
        rewardStoneCount=stones;lateGameThreshold=lateThreshold;
    }
}
