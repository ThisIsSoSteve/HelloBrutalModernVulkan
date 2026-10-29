using Brutal.Numerics;

public static class Extensions
{
    public static int2 ToInt2(uint x, uint y)
    {
        return new int2( Convert.ToInt32(x),  Convert.ToInt32(y));
    }
}