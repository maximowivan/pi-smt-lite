namespace PiSmtLite.Core.Services;

/// <summary>Russian plural forms for counts ("1 тег", "2 тега", "5 тегов").</summary>
public static class RussianPlural
{
    public static string Form(int count, string one, string few, string many)
    {
        var mod100 = Math.Abs(count) % 100;
        var mod10 = mod100 % 10;
        if (mod100 is > 10 and < 20)
        {
            return many;
        }

        return mod10 switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many,
        };
    }

    public static string Of(int count, string one, string few, string many)
        => $"{count:N0} {Form(count, one, few, many)}";
}
