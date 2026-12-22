using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared grid aiming math, independent of input devices and networking.</summary>
public static class AugmentAim
{
    // A pendulum slows at either end and reaches maximum speed at the center.
    public static float StackOffset(float seconds)=>Mathf.Sin(seconds*4f)*2f;
    public static float StackSpeed(float seconds)=>Mathf.Abs(Mathf.Cos(seconds*4f));
    public const int CatapultMaxPower = 5;
    public static int CatapultDistance(int power) => Mathf.Clamp(power,1,CatapultMaxPower)==CatapultMaxPower?22:Mathf.Clamp(power,1,CatapultMaxPower)*4;
    public static float CatapultCharge(float seconds)=>Mathf.PingPong(Mathf.Max(0,seconds)*2.5f,1f);
    public static int CatapultPower(float seconds)=>Mathf.Clamp(1+Mathf.FloorToInt(CatapultCharge(seconds)*CatapultMaxPower),1,CatapultMaxPower);
    public static bool CatapultDirection(Vector2 origin,Vector2 pointer,out Vector2Int direction)
    {
        Vector2 delta=pointer-origin;direction=Vector2Int.zero;if(delta.magnitude<.3f)return false;
        delta.Normalize();direction=new Vector2Int(Mathf.RoundToInt(delta.x*1000),Mathf.RoundToInt(delta.y*1000));return true;
    }
    public static Vector2Int CatapultLanding(Vector2Int origin,Vector2Int direction,int power)
    {
        Vector2 offset=PreciseDirection(direction)*CatapultDistance(power);
        return origin+new Vector2Int(Mathf.RoundToInt(offset.x),Mathf.RoundToInt(offset.y));
    }
    public static bool Directional(int id) => id == 3 || id == 9 || id == 13 || id == 17 || id == 22 || id == 34 || id == 44 || id == 45 || id == 48;
    // Slingshot cards: grab my stone, pull back, release. The exact pull vector is sent at 1/1000-cell precision.
    public static bool Slingshot(int id) => id == 3 || id == 31 || id == 40;
    // Gauge cards: press the target, hold while the gauge swings, release at the right moment.
    public static bool Gauge(int id) => id == 27 || id == 29 || id == 36 || id == 42;
    // Moving-aim cards: the aim moves by itself and the click time decides where it lands.
    public static bool MovingAim(int id) => id == 2 || id == 25 || id == 46;
    private static float GaugeSpeed(int id) => id == 42 ? .45f : id == 29 ? 1.9f : 1.25f;
    public static float GaugeCharge(int id, float seconds) => Mathf.PingPong(Mathf.Max(0, seconds) * GaugeSpeed(id), 1f);
    public const int PrimeGaugeMax = 19;
    /// <summary>1~5 for power gauges (5 is the perfect zone), 1~19 for the prime counter (42).</summary>
    public static int GaugeLevel(int id, float seconds)
    {
        float charge = GaugeCharge(id, seconds);
        if (id == 42) return 1 + Mathf.Clamp(Mathf.FloorToInt(charge * PrimeGaugeMax), 0, PrimeGaugeMax - 1);
        return Mathf.Clamp(1 + Mathf.FloorToInt(charge * 5), 1, 5);
    }
    // Hammer: one, two or three stones; the perfect zone also widens the blow to 5x5.
    public static int HammerCount(int level) => level >= 5 ? 3 : level >= 3 ? 2 : 1;
    public static int HammerRadius(int level) => level >= 5 ? 2 : 1;
    // Braum: the shield grows with the gauge.
    public static int ShieldRadius(int level) => level >= 5 ? 3 : level >= 3 ? 2 : 1;
    // Nine-star palace: the light visits the star points in this ring order, centre last.
    public static readonly int[] StarCycle = { 60, 66, 72, 186, 300, 294, 288, 174, 180 };
    public static int StarAt(float seconds) => StarCycle[Mathf.FloorToInt(Mathf.Max(0, seconds) * 3.2f) % StarCycle.Length];
    // Breakthrough: the aim circles the pointer quickly.
    public static Vector2Int OrbitOffset(float seconds)
    {
        float angle = Mathf.Max(0, seconds) * 6.5f;
        return new Vector2Int(Mathf.RoundToInt(Mathf.Cos(angle) * 1.6f), Mathf.RoundToInt(Mathf.Sin(angle) * 1.6f));
    }
    // Ember lob: the coal lands exactly where the pull sends it, over any stones in between.
    public static Vector2Int EmberLanding(Vector2Int origin, Vector2Int direction, int power)
    {
        Vector2 offset = PreciseDirection(direction) * Mathf.Clamp(power, 1, 8);
        return origin + new Vector2Int(Mathf.RoundToInt(offset.x), Mathf.RoundToInt(offset.y));
    }
    public static int LanceLength(int power) => Mathf.Clamp(power, 1, 8) * 2;
    /// <summary>Cells a precise ray crosses, excluding the origin, in travel order.</summary>
    public static List<Vector2Int> Ray(Vector2Int origin, Vector2Int direction, int length)
    {
        var cells = new List<Vector2Int>();
        Vector2 d = PreciseDirection(direction);
        if (d == Vector2.zero) return cells;
        for (int sample = 1; sample <= length * 4; sample++)
        {
            Vector2 point = (Vector2)origin + d * (sample * .25f);
            var cell = new Vector2Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y));
            if (!AugmentBoard.Inside(cell.x, cell.y)) break;
            if (cell == origin || cells.Count > 0 && cells[cells.Count - 1] == cell) continue;
            cells.Add(cell);
        }
        return cells;
    }
    // Preview radius of square-area added cards, so the target view shows what will be hit.
    private static int AreaRadius(int id, int power)
    {
        switch(id)
        {
            case 23: case 30: case 39: return 1;
            case 29: return HammerRadius(power);
            case 36: return ShieldRadius(power);
            case 24: return 2;
            case 32: return 3;
            case 46: return 1;
            default: return 0;
        }
    }
    public static bool Drag(Vector2 origin, Vector2 pointer, bool reverse, out Vector2Int direction, out int power)
    {
        Vector2 delta = reverse ? origin - pointer : pointer - origin;
        direction = Vector2Int.zero; power = 1;
        if (delta.magnitude < .3f) return false;
        int octant = Mathf.RoundToInt(Mathf.Atan2(delta.y, delta.x) / (Mathf.PI / 4));
        direction = new Vector2Int(Mathf.RoundToInt(Mathf.Cos(octant * Mathf.PI / 4)), Mathf.RoundToInt(Mathf.Sin(octant * Mathf.PI / 4)));
        power = Mathf.Clamp(Mathf.RoundToInt(delta.magnitude), 1, 3);
        return true;
    }
    /// <summary>Slingshot input for flicking. Keeps the exact pull vector at 1/1000-cell precision.</summary>
    public static bool FlickPull(Vector2 origin, Vector2 pointer, out Vector2Int direction, out int power)
    {
        Vector2 pull=origin-pointer;direction=Vector2Int.zero;power=1;
        if(pull.magnitude<.3f)return false;
        Vector2 normalized=pull.normalized;
        direction=new Vector2Int(Mathf.RoundToInt(normalized.x*1000),Mathf.RoundToInt(normalized.y*1000));
        power=Mathf.Clamp(Mathf.CeilToInt(pull.magnitude),1,8);
        return true;
    }
    public static Vector2 PreciseDirection(Vector2Int direction)
    {
        Vector2 value=new Vector2(direction.x,direction.y);
        return value.sqrMagnitude>.001f?value.normalized:Vector2.zero;
    }
    public static List<Vector2Int> Cells(int id, Vector2Int origin, Vector2Int direction, int power)
    {
        var cells = new List<Vector2Int>();
        if (id == 13)
        {
            if (direction == Vector2Int.zero) direction = Vector2Int.right;
            Vector2Int start = origin;
            while (AugmentBoard.Inside(start.x - direction.x, start.y - direction.y)) start -= direction;
            for (var p = start; AugmentBoard.Inside(p.x, p.y); p += direction) cells.Add(p);
            return cells;
        }
        if (id == 45 || id == 44)
        {
            cells.Add(origin);
            if (direction == Vector2Int.zero) return cells;
            for (var p = origin + direction; AugmentBoard.Inside(p.x, p.y); p += direction) cells.Add(p);
            if (id == 44) for (var p = origin - direction; AugmentBoard.Inside(p.x, p.y); p -= direction) cells.Add(p);
            return cells;
        }
        if (id == 22 || id == 34)
        {
            // Succession reaches three points; the supply route is as long as the drag (1~3).
            cells.Add(origin);
            if (direction == Vector2Int.zero) return cells;
            int reach = id == 22 ? 3 : Mathf.Clamp(power, 1, 2);
            for (int i = 1; i <= reach && AugmentBoard.Inside(origin.x + direction.x * i, origin.y + direction.y * i); i++) cells.Add(origin + direction * i);
            return cells;
        }
        if (id == 40)
        {
            cells.Add(origin);
            cells.AddRange(Ray(origin, direction, LanceLength(power)));
            return cells;
        }
        if (id == 31)
        {
            cells.Add(origin);
            var landing = EmberLanding(origin, direction, power);
            if (landing != origin && AugmentBoard.Inside(landing.x, landing.y)) cells.Add(landing);
            return cells;
        }
        if (id == 25)
        {
            cells.Add(origin);
            foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
                if (AugmentBoard.Inside(origin.x + d.x, origin.y + d.y)) cells.Add(origin + d);
            return cells;
        }
        if (id == 48)
        {
            cells.Add(origin);
            if (direction != Vector2Int.zero && AugmentBoard.Inside(origin.x + direction.x, origin.y + direction.y)) cells.Add(origin + direction);
            return cells;
        }
        if (id == 27)
        {
            // The formation's force reaches as far as the gauge (1~5) in the four directions.
            cells.Add(origin);
            foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
                for (int i = 1; i <= Mathf.Clamp(power, 1, 5) && AugmentBoard.Inside(origin.x + d.x * i, origin.y + d.y * i); i++) cells.Add(origin + d * i);
            return cells;
        }
        if (AreaRadius(id, power) > 0)
        {
            int r = AreaRadius(id, power);
            for (int y = -r; y <= r; y++) for (int x = -r; x <= r; x++)
                if (AugmentBoard.Inside(origin.x + x, origin.y + y)) cells.Add(origin + new Vector2Int(x, y));
            return cells;
        }
        if(id==3)
        {
            Vector2 precise=PreciseDirection(direction);
            origin+=new Vector2Int(Mathf.RoundToInt(precise.x*Mathf.Clamp(power,1,8)),Mathf.RoundToInt(precise.y*Mathf.Clamp(power,1,8)));
        }
        else if(id==9)
        {
            origin=CatapultLanding(origin,direction,power);
            if(!AugmentBoard.Inside(origin.x,origin.y))return cells;
        }
        else if (id == 17) origin += direction;
        int min = id == 1 || id == 9 || id == 14 || id == 15 || id == 19 ? -1 : id == 11 ? 1 - Mathf.Clamp(power, 1, 5) : 0;
        int max = id == 6 ? 1 : -min;
        for (int y = min; y <= max; y++) for (int x = min; x <= max; x++)
        {
            var cell = origin + new Vector2Int(x, y);
            if (AugmentBoard.Inside(cell.x, cell.y)) cells.Add(cell);
        }
        return cells;
    }
}
