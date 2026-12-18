namespace HastaTakip.Core;

public static class NationalId
{
    /// <summary>TC kimlik (ve 99 ile başlayan yabancı kimlik) numarasının hane ve sağlama denetimi.</summary>
    public static bool IsValid(string value)
    {
        if (value.Length != 11 || value[0] == '0' || !value.All(char.IsAsciiDigit)) return false;
        var d = value.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        return ((odd * 7 - even) % 10 + 10) % 10 == d[9] && d.Take(10).Sum() % 10 == d[10];
    }

    /// <summary>Listelerde ve işlem kayıtlarında numaranın yalnız son dört hanesi görünür.</summary>
    public static string Mask(string value) => value.Length < 4 ? "" : "•••••••" + value[^4..];
}
