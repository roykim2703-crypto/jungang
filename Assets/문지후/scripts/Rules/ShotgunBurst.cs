using System;

/// <summary>A timed burst of repeated hits. Shotgun (1) is unlimited; embers (37) burn at most three times.</summary>
[Serializable]
public sealed class ShotgunBurst
{
    public const double Duration=3;
    public bool active;
    public int side,hits;
    public int card=1,maxHits;
    public double deadline;
    public bool Spent=>maxHits>0&&hits>=maxHits;
    public double Remaining(double now)=>active?Math.Max(0,deadline-now):0;
    public void Start(int player,double now,int burstCard=1,int limit=0)
    {
        active=true;side=player;hits=0;deadline=now+Duration;card=burstCard;maxHits=limit;
    }
    public bool Hit(int player,double now)
    {
        if(!active||player!=side||now>=deadline||Spent)return false;
        hits++;return true;
    }
}
