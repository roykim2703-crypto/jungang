/// <summary>Abilities whose activation must not reveal a delayed trap, hidden stone or decoy.</summary>
public static class AugmentVisibility
{
    // 8·12·16: original traps. 26·30·39·41: secret traps and counters. 33·52: hidden and decoy stones. 49: lovebird.
    public static bool IsSecret(int id)=>id==8||id==12||id==16||id==26||id==30||id==33||id==39||id==41||id==49||id==52;
    /// <summary>True when <paramref name="viewer"/> must not see this inventory slot. Revealed cards are always shown.</summary>
    public static bool HidesInventory(int id,bool used,int viewer,int owner,bool revealed=false)=>viewer!=0&&viewer!=owner&&!revealed&&(!used||IsSecret(id));
}
