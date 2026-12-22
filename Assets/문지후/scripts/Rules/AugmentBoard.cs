using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Authoritative, serializable grid state. All randomness is supplied by the host.</summary>
[Serializable]
public sealed partial class AugmentBoard
{
    public int[] cells = new int[361], order = new int[361], hidden = new int[361];
    // Owner is stored only at the top-left anchor. The four cells remain occupied for rules,
    // while rendering treats them as one 2x2-sized stone.
    public int[] largeStone = new int[361];
    public int[] anchored = new int[361];
    public bool IsAnchored(int x,int y)=>Inside(x,y)&&anchored!=null&&anchored.Length==361&&anchored[y*19+x]!=0;
    public int turn = 1, winner, moves, sequence;
    public int grayNext, convertNext, takeover, capture, replay, noSix;
    public int[] giant = { -1, -1, -1 }, giantTurns = new int[3];
    public const int GolemCell = 6;
    public bool CanSummonGolem(int x,int y,int owner)
    {
        if(!Inside(x-1,y-1)||!Inside(x+1,y+1))return false;
        for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
        {
            int p=(y+oy)*19+x+ox;
            if(!Mutable(p)||(cells[p]!=0&&cells[p]!=owner))return false;
        }
        return true;
    }
    private void DestroyGolemAt(int cell)
    {
        if(cell<0||cell>=361)return;
        for(int owner=1;owner<=2;owner++)
        {
            int center=giant[owner];if(center<0||Math.Abs(cell%19-center%19)>1||Math.Abs(cell/19-center/19)>1)continue;
            giant[owner]=-1;giantTurns[owner]=0;
            for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
            {
                int x=center%19+ox,y=center/19+oy;if(!Inside(x,y))continue;int p=y*19+x;
                if(cells[p]==GolemCell){cells[p]=0;hidden[p]=0;order[p]=++sequence;}
            }
        }
    }
    public int piece = -1, pieceOwner, pieceKind;
    public int lastAbility = -1;
    // The authoritative aim that actually produced lastAbility. Mystery-box
    // effects may resolve to a different origin/direction than the box click.
    public int lastAbilityX,lastAbilityY,lastAbilityDx,lastAbilityDy,lastAbilityPower=1;
    [Serializable] public struct SortMotion { public int from,to,color,number; }
    [NonSerialized] public List<SortMotion> sortMotions = new List<SortMotion>();
    [Serializable] public struct CapturedStone { public int cell,color; }
    [NonSerialized] public List<CapturedStone> capturedStones = new List<CapturedStone>();
    [Serializable] public struct StoneConversion { public int cell,from,to; }
    [NonSerialized] public List<StoneConversion> stoneConversions = new List<StoneConversion>();
    // 1: front (swap colors), 2: back (remove own stones). Chosen only by the host.
    public int lastFlipResult;
    public int[] blackPremoves = new int[0], whitePremoves = new int[0];
    public int[] premoveIndex = new int[3];
    public int premoveSetup;
    [NonSerialized] public List<PremovePlacement> automaticPlacements = new List<PremovePlacement>();
    [NonSerialized] public int blockedPremoves;
    [NonSerialized] public bool lastPlacementVanished;
    public struct PremovePlacement { public int cell,color; public bool vanished; }
    public int[] Premoves(int side)=>side==1?blackPremoves:whitePremoves;
    public bool HasPendingPremoves=>premoveSetup!=0||(blackPremoves.Length==6&&premoveIndex[1]<6)||(whitePremoves.Length==6&&premoveIndex[2]<6);
    public bool QueuePremove(int x,int y)
    {
        if(winner!=0||premoveSetup!=turn||!Inside(x,y))return false;
        int visible=VisibleAt(x,y,turn);if(visible!=0&&visible!=5)return false;
        int cell=y*19+x;var queue=Premoves(turn);
        if(queue.Length>=6||Array.IndexOf(queue,cell)>=0)return false;
        Array.Resize(ref queue,queue.Length+1);queue[queue.Length-1]=cell;
        if(turn==1)blackPremoves=queue;else whitePremoves=queue;
        if(queue.Length==6)premoveSetup=0;
        return true;
    }
    public static bool Inside(int x, int y) => x >= 0 && x < 19 && y >= 0 && y < 19;
    public int At(int x, int y) => Inside(x, y) ? cells[y * 19 + x] : 5;
    public int VisibleAt(int x,int y,int viewer)
    {
        if(!Inside(x,y))return 5;
        int p=y*19+x;return hidden[p]!=0&&hidden[p]!=viewer?0:cells[p];
    }
    private bool Mutable(int p) => p >= 0 && p < 361 && cells[p] != 3 && cells[p] != 5&&cells[p]!=GolemCell&&!IsAnchored(p%19,p/19)&&!EffectProtects(p);
    private void Set(int p, int color)
    {
        if(p>=0&&p<361&&cells[p]==GolemCell)
        {
            if(color!=0&&color!=5)return;
            DestroyGolemAt(p);
        }
        if (!Mutable(p)) return;
        ClearLargeStoneAt(p);
        RecordFallen(p,cells[p],color);
        cells[p] = color; hidden[p] = 0; order[p] = ++sequence;
        if(phantom!=null&&phantom.Length==361)phantom[p]=false;
        if (piece == p && color != pieceOwner) piece = -1;
    }
    private void ClearLargeStoneAt(int p)
    {
        if(largeStone==null||largeStone.Length!=361)largeStone=new int[361];
        int px=p%19,py=p/19;
        for(int ay=Math.Max(0,py-1);ay<=py;ay++)for(int ax=Math.Max(0,px-1);ax<=px;ax++)
        {
            int anchor=ay*19+ax;if(largeStone[anchor]==0)continue;
            largeStone[anchor]=0;
            for(int oy=0;oy<2;oy++)for(int ox=0;ox<2;ox++)
            {
                int q=(ay+oy)*19+ax+ox;cells[q]=0;hidden[q]=0;order[q]=++sequence;
                if(piece==q)piece=-1;
                for(int side=1;side<=2;side++)if(giant[side]==q)giant[side]=-1;
            }
        }
    }
    private int Run(int x, int y, int dx, int dy, int color,int viewer=0)
    {
        int n = 0;
        for (x += dx, y += dy; Inside(x, y); x += dx, y += dy)
        {
            int stone=viewer==0?At(x,y):VisibleAt(x,y,viewer);
            if(stone!=color&&stone!=4)break;
            // A decoy stone looks like its owner's stone but never extends the owner's line.
            if(stone==color&&IsPhantom(y*19+x))break;
            n++;
        }
        return n;
    }
    private static readonly Vector2Int[] Axes = { new Vector2Int(1,0), new Vector2Int(0,1), new Vector2Int(1,1), new Vector2Int(1,-1) };
    public bool Legal(int x,int y,int color,bool augmented)=>LegalForView(x,y,color,augmented,0);
    public bool PreviewLegal(int x,int y,int color,bool augmented,int viewer)=>LegalForView(x,y,color,augmented,viewer);
    private bool LegalForView(int x, int y, int color, bool augmented,int viewer)
    {
        if(!Inside(x,y)||winner!=0)return false;
        int target=viewer==0?At(x,y):VisibleAt(x,y,viewer);
        if(target!=0&&target!=5)return false;
        if (replay > 0)
        {
            foreach (var d in Axes)
            {
                int n = 1 + Run(x,y,d.x,d.y,color,viewer) + Run(x,y,-d.x,-d.y,color,viewer);
                if (n >= 6) return false;
            }
            return true;
        }
        int fours = 0, fives = 0;
        foreach (var d in Axes)
        {
            int n = 1 + Run(x,y,d.x,d.y,color,viewer) + Run(x,y,-d.x,-d.y,color,viewer);
            if (augmented && n >= 6) return false;
            if (n == 4) fours++; if (n == 5) fives++;
        }
        return !(color == 1 || augmented) || (fours < 2 && fives < 2 && (!augmented || fours == 0 || fives == 0));
    }
    public bool Place(int x,int y,bool augmented)=>Place(x,y,augmented,out _);
    public bool Place(int x, int y, bool augmented,out bool revealedHiddenStone)
    {
        capturedStones.Clear();
        stoneConversions.Clear();
        revealedHiddenStone=false;
        automaticPlacements.Clear();
        blockedPremoves=0;
        lastPlacementVanished=false;
        lastHiddenCollision=false;
        lastPlacementFrozen=false;
        lastPlacedCell=-1;
        BeginEvents();
        if(!Inside(x,y)||winner!=0||premoveSetup!=0)return false;
        int target=y*19+x;
        if(hidden[target]!=0&&hidden[target]!=turn)
        {
            // The attempted placement is accepted as a lost turn, not a newly placed stone.
            ConsumeHiddenCollision(target);revealedHiddenStone=true;return true;
        }
        // Only the last stone of a multi-stone turn may complete six, except after Patience (21).
        if(extraPlacements[turn]>0&&!FreeDouble(turn))augmented=true;
        if (!Legal(x,y,turn,augmented)) return false;
        int p = y * 19 + x;
        if(TriggerIce(p))return true;
        // Oil may move the stone, so legality is checked again on the landing cell.
        int slid=OilSlide(p,turn);
        if(slid!=p&&Legal(slid%19,slid/19,turn,augmented)){RevealOil(p,slid);p=slid;}
        lastPlacedCell=p;
        bool blackHole=cells[p]==5;
        PutStone(p);
        CheckWinner();
        // The placed stone participates in victory before a non-winning stone is swallowed.
        if(blackHole&&winner==0){RestoreBlackHole(p);lastPlacementVanished=true;}
        if(winner==0&&extraPlacements[turn]>0){extraPlacements[turn]--;return true;}
        if (replay > 0) { replay--; if (replay > 0) return true; }
        FinishTurn(); return true;
    }
    private int PutStone(int p)
    {
        // Only an accepted placement may temporarily occupy the protected black-hole terrain.
        if(cells[p]==5)cells[p]=0;
        if(capture==turn)Capture(turn);
        int color = grayNext == turn ? 4 : convertNext == turn ? 3 - turn : turn;
        Set(p,color);
        if(convertNext==turn&&color!=4)stoneConversions.Add(new StoneConversion{cell=p,from=turn,to=color});
        if (grayNext == turn) { grayNext = 0; noSix = 3-turn; }
        if (convertNext == turn) convertNext = 0;
        if (capture == turn) { Capture(turn); capture = 0; }
        return color;
    }
    private void RestoreBlackHole(int p)
    {
        cells[p]=5;hidden[p]=0;order[p]=++sequence;
    }
    private void FinishTurn()
    {
        FinishOneTurn();
        // Two groups per player. Automatic turns also finish when a group is blocked.
        for(int round=0;round<32&&winner==0;round++)
        {
            if(ShouldSkipTurn(turn)){FinishOneTurn();continue;}
            var queue=Premoves(turn);int index=premoveIndex[turn];
            if(queue.Length!=6||index>=6||premoveSetup!=0)break;
            premoveIndex[turn]+=3;
            bool blocked=false;
            for(int i=index;i<index+3;i++)
            {
                int cell=queue[i];
                if(cell<0||cell>=361||(cells[cell]!=0&&cells[cell]!=5))blocked=true;
            }
            if(blocked)blockedPremoves++;
            else
            {
                int first=automaticPlacements.Count;
                for(int i=index;i<index+3;i++)
                {
                    int cell=queue[i];bool blackHole=cells[cell]==5;
                    automaticPlacements.Add(new PremovePlacement{cell=cell,color=PutStone(cell),vanished=blackHole});
                }
                // All three reservations land together, including those inside black holes.
                CheckWinner();
                for(int i=first;i<automaticPlacements.Count;i++)
                {
                    var placement=automaticPlacements[i];if(!placement.vanished)continue;
                    if(winner==0)RestoreBlackHole(placement.cell);
                    else {placement.vanished=false;automaticPlacements[i]=placement;}
                }
            }
            CheckWinner();FinishOneTurn();
        }
    }
    private void FinishOneTurn()
    {
        extraPlacements[turn]=0;ClearDouble(turn);
        moves++; if(takeover==turn)takeover=0;
        if(noSix==turn)noSix=0;
        if (giant[turn] >= 0)
        {
            if (cells[giant[turn]] != GolemCell) { giant[turn] = -1;giantTurns[turn]=0; }
            else if (++giantTurns[turn] >= 4) winner = turn;
        }
        if(winner==0)TickPowers(turn);
        turn = 3 - turn;
        if(winner==0)StartTurnPowers(turn);
    }
    public void CheckWinner()
    {
        // Gray stones connect either color, but never constitute an owner by themselves.
        // The one-turn gray penalty suppresses every six check, including ability/premove checks.
        for (int pass=0;pass<2&&winner==0;pass++)
        for (int p = 0; p < 361 && winner == 0; p++)
        {
            int color=pass==0?turn:3-turn;
            if(cells[p]!=color||noSix==color||IsPhantom(p))continue;
            int required=nineWinRequired!=null&&nineWinRequired.Length>color&&nineWinRequired[color]?9:6;
            foreach (var d in Axes)
                if (1 + Run(p%19,p/19,d.x,d.y,color)+Run(p%19,p/19,-d.x,-d.y,color) >= required) { winner = color; break; }
        }
    }
    private void Capture(int owner)
    {
        var seen = new HashSet<int>();
        for (int p = 0; p < 361; p++)
        {
            if (cells[p] != 3-owner || !seen.Add(p)) continue;
            var group = new List<int> { p }; bool liberty = false;
            for (int i=0;i<group.Count;i++)
                foreach (var d in new[] {Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right})
                {
                    int x=group[i]%19+d.x,y=group[i]/19+d.y;
                    if (!Inside(x,y)) continue;
                    int q=y*19+x; if(cells[q]==0) liberty=true;
                    if(cells[q]==3-owner && seen.Add(q)) group.Add(q);
                }
            if(!liberty)
            {
                // Record the whole group before removing a large stone clears its footprint.
                foreach(int q in group)if(Mutable(q)&&hidden[q]==0)
                    capturedStones.Add(new CapturedStone{cell=q,color=cells[q]});
                foreach(int q in group)Set(q,0);
            }
        }
    }
    private int StoneAnchor(int p)
    {
        int x=p%19,y=p/19;
        for(int ay=Math.Max(0,y-1);ay<=y;ay++)for(int ax=Math.Max(0,x-1);ax<=x;ax++)
            if(largeStone[ay*19+ax]!=0)return ay*19+ax;
        return p;
    }
    private int[] StoneCells(int p)
    {
        int anchor=StoneAnchor(p);
        return largeStone[anchor]!=0?new[]{anchor,anchor+1,anchor+19,anchor+20}:new[]{p};
    }
    private bool Move(int p,int q)
    {
        if(!Mutable(p)||!Mutable(q)||cells[p]==0)return false;
        int dx=q%19-p%19,dy=q/19-p/19,anchor=StoneAnchor(p);
        int[] source=StoneCells(p),destination=new int[source.Length];
        for(int i=0;i<source.Length;i++)
        {
            int x=source[i]%19+dx,y=source[i]/19+dy;if(!Inside(x,y))return false;
            int target=y*19+x;destination[i]=target;
            if(!Mutable(target)||(cells[target]!=0&&Array.IndexOf(source,target)<0))return false;
        }
        int[] colors=new int[source.Length],stamps=new int[source.Length],invisible=new int[source.Length];
        bool[] decoys=new bool[source.Length];EnsurePhantom();
        int largeOwner=largeStone[anchor],movedPiece=Array.IndexOf(source,piece);
        for(int i=0;i<source.Length;i++)
        {
            int cell=source[i];colors[i]=cells[cell];stamps[i]=order[cell];invisible[i]=hidden[cell];decoys[i]=phantom[cell];
            cells[cell]=0;hidden[cell]=0;phantom[cell]=false;order[cell]=++sequence;
        }
        largeStone[anchor]=0;
        for(int i=0;i<source.Length;i++)
        {
            int cell=destination[i];cells[cell]=colors[i];order[cell]=stamps[i];hidden[cell]=invisible[i];phantom[cell]=decoys[i];
        }
        if(largeOwner!=0)largeStone[destination[0]]=largeOwner;
        if(movedPiece>=0)piece=destination[movedPiece];
        return true;
    }
    private bool FlickStone(int start,int rawDx,int rawDy,int power)
    {
        Vector2 direction=new Vector2(rawDx,rawDy).normalized;
        if(direction.sqrMagnitude<.001f||cells[start]!=turn)return false;
        int current=start,lastCell=start;float energy=Math.Max(1,Math.Min(8,power));
        Vector2 origin=new Vector2(start%19,start/19);
        for(int sample=1;sample<=power*5;sample++)
        {
            Vector2 point=origin+direction*(sample*.2f);
            int x=Mathf.RoundToInt(point.x),y=Mathf.RoundToInt(point.y);
            if(!Inside(x,y))break;
            int target=y*19+x;if(target==lastCell)continue;lastCell=target;
            if(!Mutable(target))break;
            if(largeStone[StoneAnchor(current)]!=0)
            {
                var step=new Vector2Int(x-current%19,y-current/19);
                bool collision=false;
                int[] footprint=StoneCells(current);
                foreach(int cell in footprint)
                {
                    int nx=cell%19+step.x,ny=cell/19+step.y;
                    if(Inside(nx,ny)&&cells[ny*19+nx]!=0&&Array.IndexOf(footprint,ny*19+nx)<0)collision=true;
                }
                // Move the complete footprint, including when the pointer selected a covered cell.
                if(!PushOne(current,step,Mathf.FloorToInt(energy)))break;
                current=target;energy-=.55f+(collision?1.5f:0);
                if(energy<=.25f)break;
                continue;
            }
            if(cells[target]!=0)
            {
                Vector2Int step=new Vector2Int(Mathf.RoundToInt(direction.x),Mathf.RoundToInt(direction.y));
                if(step==Vector2Int.zero)step=Mathf.Abs(direction.x)>=Mathf.Abs(direction.y)?new Vector2Int(Math.Sign(direction.x),0):new Vector2Int(0,Math.Sign(direction.y));
                if(energy<1.5f||!PushOne(target,step,Mathf.FloorToInt(energy)))break;
                int pushed=target+step.y*19+step.x;
                int extraPushes=Mathf.Clamp(Mathf.FloorToInt((energy-2f)/2f),0,3);
                for(int i=0;i<extraPushes;i++)
                {
                    int nx=pushed%19+step.x,ny=pushed/19+step.y;if(!Inside(nx,ny))break;
                    int next=ny*19+nx;
                    if(cells[pushed]==0||cells[next]!=0||!Move(pushed,next))break;
                    pushed=next;energy-=.65f;
                }
                energy-=1.5f;
            }
            if(cells[target]!=0||!Move(current,target))break;
            current=target;energy-=.55f;
            if(energy<=.25f)break;
        }
        return current!=start;
    }
    private bool PushOne(int p,Vector2Int step,int energy)
    {
        var planned=new List<int>();var seen=new HashSet<int>();
        bool Plan(int cell,int strength)
        {
            int anchor=StoneAnchor(cell);if(seen.Contains(anchor))return true;
            if(!Mutable(anchor)||cells[anchor]==0)return false;
            int[] footprint=StoneCells(anchor);
            foreach(int source in footprint)
            {
                int x=source%19+step.x,y=source/19+step.y;if(!Inside(x,y))return false;
                int target=y*19+x;if(Array.IndexOf(footprint,target)>=0)continue;
                if(!Mutable(target))return false;
                if(cells[target]!=0&&(strength<2||!Plan(target,strength-2)))return false;
            }
            seen.Add(anchor);planned.Add(anchor);return true;
        }
        // Validate every leading cell before moving any member of the collision chain.
        if(!Plan(p,energy))return false;
        foreach(int source in planned)
            if(!Move(source,(source/19+step.y)*19+source%19+step.x))return false;
        return true;
    }
    public bool Ability(int id,int x,int y,int dx,int dy,int power,Func<int,int,int> random)
    {
        sortMotions.Clear();
        capturedStones.Clear();
        stoneConversions.Clear();
        lastHiddenCollision=false;
        lastDispelFound=-1;
        BeginEvents();
        if(winner!=0||premoveSetup!=0||!Inside(x,y)||IsAbilitySealed(turn)) return false;
        int caster=turn;
        int[] before=(int[])cells.Clone(),beforeHidden=(int[])hidden.Clone();
        if(!AbilityCore(id,x,y,dx,dy,power,random))return false;
        AfterAbility(caster,id,before,beforeHidden);
        return true;
    }
    private bool AbilityCore(int id,int x,int y,int dx,int dy,int power,Func<int,int,int> random)
    {
        sortMotions.Clear();
        capturedStones.Clear();
        stoneConversions.Clear();
        lastHiddenCollision=false;
        if(winner!=0||premoveSetup!=0||!Inside(x,y)||IsAbilitySealed(turn)) return false;
        int p=y*19+x, own=turn, enemy=3-turn;
        int collision=HiddenPlacementCollision(id,x,y,dx,dy,power);
        if(collision>=0){ConsumeHiddenCollision(collision);RememberAbility(id,x,y,dx,dy,power);return true;}
        if(id>=21)
        {
            if(!ExpansionAbility(id,ref x,ref y,ref dx,ref dy,ref power,random))return false;
            // Skill and setup cards may finish a six with their effect. Too-easy ones (instant conversions,
            // extra stones without aim, pure luck) are refused when they would decide the game.
            CheckWinner();if(winner!=0&&!EffectMayWin(id))return false;
            RememberAbility(id,x,y,dx,dy,power);return true;
        }
        int rawDx=dx,rawDy=dy;
        dx=Math.Sign(dx);dy=Math.Sign(dy);power=Math.Max(1,Math.Min(id==3?8:id==9?AugmentAim.CatapultMaxPower:id==11?5:3,power));
        if(id==0)
        {
            // Try each candidate at most once, without applying a failed candidate's partial changes.
            var candidates = new List<int>(); for(int i=1;i<=20;i++)if(i!=7)candidates.Add(i);
            // Added cards join the box too. 47 needs the card inventory, 49/50 are paired acquisition cards and 53 needs an enemy wall, so they cannot resolve here.
            for(int i=21;i<=54;i++)if(i!=47&&i!=49&&i!=50&&i!=53)candidates.Add(i);
            while(candidates.Count>0)
            {
                int index=random(0,candidates.Count),candidate=candidates[index];candidates.RemoveAt(index);
                var trial=JsonUtility.FromJson<AugmentBoard>(JsonUtility.ToJson(this));
                int resolvedX=x,resolvedY=y,resolvedDx=dx,resolvedDy=dy,resolvedPower=power;
                if(candidate==9)ResolveMysteryCatapult(x,y,out resolvedX,out resolvedY,out resolvedDx,out resolvedDy,out resolvedPower);
                if(!trial.AbilityCore(candidate,resolvedX,resolvedY,resolvedDx,resolvedDy,resolvedPower,random))continue;
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(trial),this);sortMotions=trial.sortMotions;capturedStones=trial.capturedStones;stoneConversions=trial.stoneConversions;lastHiddenCollision=trial.lastHiddenCollision;
                boardEvents=trial.boardEvents;lastDispelFound=trial.lastDispelFound;lastKnocked=trial.lastKnocked;return true;
            }
            return false;
        }
        switch(id)
        {
            case 1: // Clear every removable stone in the displayed 3x3 area; never push stones.
                for(int ay=-1;ay<=1;ay++)for(int ax=-1;ax<=1;ax++)
                    if(Inside(x+ax,y+ay))Set((y+ay)*19+x+ax,0);
                break;
            case 2: if(!Mutable(p))return false; Set(p,own); break;
            case 3:
                if(!FlickStone(p,rawDx,rawDy,power))return false;
                break;
            case 9:
                if(rawDx==0&&rawDy==0)return false;
                var landing=AugmentAim.CatapultLanding(new Vector2Int(x,y),new Vector2Int(rawDx,rawDy),power);
                int tx=landing.x,ty=landing.y;
                if(!Inside(tx,ty))return false;
                int dest=ty*19+tx;
                if(cells[dest]==3||IsAnchored(tx,ty))return false;
                if(cells[dest]==5)cells[dest]=0;
                Set(dest,0);
                var pushed=new HashSet<int>();var nearby=new List<int>();
                for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
                {
                    if(ox==0&&oy==0||!Inside(tx+ox,ty+oy))continue;
                    int q=(ty+oy)*19+tx+ox;
                    if(cells[q]!=0&&Mutable(q)&&pushed.Add(StoneAnchor(q)))nearby.Add(StoneAnchor(q));
                }
                nearby.Sort((a,b)=>((b%19-tx)*(b%19-tx)+(b/19-ty)*(b/19-ty)).CompareTo((a%19-tx)*(a%19-tx)+(a/19-ty)*(a/19-ty)));
                foreach(int q in nearby)
                {
                    float half=largeStone[q]!=0?.5f:0;
                    var outward=new Vector2Int(Math.Sign(q%19+half-tx),Math.Sign(q/19+half-ty));
                    PushOne(q,outward,1);
                }
                Set(dest,own);anchored[dest]=own;
                break;
            case 4: capture=own; Capture(own); break;
            case 5:
                if(Premoves(own).Length>0&&premoveIndex[own]<6)return false;
                var recent=new List<int>();
                for(int i=0;i<361;i++)if(cells[i]==own&&StoneAnchor(i)==i&&Mutable(i))recent.Add(i);
                if(recent.Count<2)return false;
                recent.Sort((a,b)=>order[b].CompareTo(order[a]));
                for(int i=0;i<2;i++)Set(recent[i],0);
                if(own==1)blackPremoves=new int[0];else whitePremoves=new int[0];
                premoveIndex[own]=0;premoveSetup=own;replay=0;break;
            case 6:
                if(!Inside(x+1,y+1))return false;
                for(int ay=0;ay<2;ay++)for(int ax=0;ax<2;ax++)if(At(x+ax,y+ay)!=0)return false;
                for(int ay=0;ay<2;ay++)for(int ax=0;ax<2;ax++)Set((y+ay)*19+x+ax,own);
                largeStone[p]=own;
                break;
            case 8: grayNext=enemy;break;
            case 10: if(cells[p]!=0)return false;Set(p,3);break;
            case 11:
                for(int ay=1-power;ay<power;ay++)for(int ax=1-power;ax<power;ax++)if(Inside(x+ax,y+ay))Set((y+ay)*19+x+ax,0);
                if(!Mutable(p))return false;Set(p,own);break;
            case 12: convertNext=enemy;break;
            case 13:
                if(dx==0&&dy==0)return false;
                var line=new List<int>();int lx=x,ly=y;
                while(Inside(lx-dx,ly-dy)){lx-=dx;ly-=dy;}
                for(;Inside(lx,ly);lx+=dx,ly+=dy)line.Add(ly*19+lx);
                // Anchored cells split the row; never sort across a permanent obstacle.
                var segment=new List<int>();
                foreach(int q in line) {if(!Mutable(q)){Sort(segment);segment.Clear();}else segment.Add(q);}Sort(segment);break;
            case 14:
                if(!CanSummonGolem(x,y,own))return false;
                for(int i=0;i<361;i++)if(cells[i]==own)Set(i,0);
                DestroyGolemAt(giant[own]);
                giant[own]=p;giantTurns[own]=0;
                for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
                {int q=(y+oy)*19+x+ox;cells[q]=GolemCell;hidden[q]=0;order[q]=++sequence;}
                break;
            case 15:
                for(int ay=-1;ay<=1;ay++)for(int ax=-1;ax<=1;ax++)if(Inside(x+ax,y+ay))Set((y+ay)*19+x+ax,5);
                break;
            case 16: if(cells[p]!=0)return false;Set(p,own);hidden[p]=own;break;
            case 17:
                if((dx==0&&dy==0)||!Inside(x+dx,y+dy)||!Move(p,(y+dy)*19+x+dx))return false;break;
            case 18: takeover=enemy;break;
            case 19:
                for(int ay=-1;ay<=1;ay++)for(int ax=-1;ax<=1;ax++)if(Inside(x+ax,y+ay))Set((y+ay)*19+x+ax,random(1,3));break;
            case 20:
                lastFlipResult=random(0,2)==0?1:2;
                if(lastFlipResult==1) {for(int i=0;i<361;i++)if(cells[i]==1||cells[i]==2)Set(i,3-cells[i]);}
                else {var owned=new List<int>();for(int i=0;i<361;i++)if(cells[i]==own)owned.Add(i);for(int i=0;i<3&&owned.Count>0;i++){int n=random(0,owned.Count);Set(owned[n],0);owned.RemoveAt(n);}}break;
            default:return false;
        }
        RememberAbility(id,x,y,rawDx,rawDy,power);CheckWinner();return true;
    }
    private void RememberAbility(int id,int x,int y,int dx,int dy,int power)
    {
        lastAbility=id;lastAbilityX=x;lastAbilityY=y;lastAbilityDx=dx;lastAbilityDy=dy;lastAbilityPower=power;
    }
    private static void ResolveMysteryCatapult(int targetX,int targetY,out int x,out int y,out int dx,out int dy,out int power)
    {
        // A normal catapult always launches from the bottom-center launcher.
        // Treat the box click as its desired target and choose the closest valid
        // charge level, so the board state and projectile animation agree.
        x=9;y=18;
        Vector2 delta=new Vector2(targetX-x,targetY-y);
        if(delta.sqrMagnitude<.001f)delta=Vector2.down;
        delta.Normalize();dx=Mathf.RoundToInt(delta.x*1000);dy=Mathf.RoundToInt(delta.y*1000);
        power=1;float closest=float.MaxValue;
        for(int candidate=1;candidate<=AugmentAim.CatapultMaxPower;candidate++)
        {
            Vector2Int landing=AugmentAim.CatapultLanding(new Vector2Int(x,y),new Vector2Int(dx,dy),candidate);
            if(!Inside(landing.x,landing.y))continue;
            float distance=(landing-new Vector2Int(targetX,targetY)).sqrMagnitude;
            if(distance<closest){closest=distance;power=candidate;}
        }
    }
    private void Sort(List<int> segment)
    {
        var stones=segment.FindAll(p=>cells[p]!=0);
        stones.Sort((a,b)=>order[a].CompareTo(order[b]));
        int[] colors=stones.ConvertAll(p=>cells[p]).ToArray();
        for(int i=0;i<stones.Count;i++)sortMotions.Add(new SortMotion{from=stones[i],to=segment[i],color=colors[i],number=i+1});
        // Sorting only rearranges stones; nothing is destroyed for the phoenix card.
        suppressFallen=true;
        try
        {
            foreach(int p in segment)Set(p,0);
            for(int i=0;i<colors.Length;i++)Set(segment[i],colors[i]);
        }
        finally{suppressFallen=false;}
    }
    public bool CanMovePiece(int x,int y)
    {
        if(winner!=0||premoveSetup!=0||piece<0||pieceOwner!=turn||!Inside(x,y))return false;
        int dx=Math.Abs(x-piece%19),dy=Math.Abs(y-piece/19),q=y*19+x;
        bool valid=pieceKind==0?(dx+dy==1):pieceKind==1?(dx==1&&dy==2||dx==2&&dy==1):(Math.Max(dx,dy)==1);
        return valid&&Mutable(q)&&cells[q]!=turn;
    }
    public bool MovePiece(int x,int y)
    {
        BeginEvents();
        capturedStones.Clear();
        stoneConversions.Clear();
        automaticPlacements.Clear();
        blockedPremoves=0;
        if(!CanMovePiece(x,y))return false;
        int q=y*19+x;
        if(cells[q]!=0){Set(q,0);Set(piece,0);piece=-1;}
        else Move(piece,q);
        CheckWinner();FinishTurn();return true;
    }
}
