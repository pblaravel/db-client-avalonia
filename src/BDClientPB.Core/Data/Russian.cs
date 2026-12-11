namespace BDClientPB.Core.Data;

public static class Russian
{
    public static string Rows(int count) => Noun(count, "строка", "строки", "строк");

    public static string Noun(int count, string one, string few, string many)
    {
        var n = Math.Abs(count) % 100;
        var tail = n % 10;
        if (n is >= 11 and <= 14)
            return many;
        if (tail == 1)
            return one;
        if (tail is >= 2 and <= 4)
            return few;
        return many;
    }
}
