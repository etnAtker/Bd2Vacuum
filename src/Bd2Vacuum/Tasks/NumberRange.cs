using System.Globalization;

namespace Bd2Vacuum;

// 小数控件以十分之一为步进单位，输入和加减按钮共用范围。
internal readonly record struct NumberRange(int Min, int Max, bool Tenths)
{
    public string Format(int value) => Tenths ? (value / 10m).ToString("0.0", CultureInfo.InvariantCulture)
        : value.ToString(CultureInfo.InvariantCulture);

    public bool TryRead(string text, out int value)
    {
        text = text.Trim();
        if (!Tenths)
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                value >= Min && value <= Max;

        value = 0;
        text = text.Replace(',', '.');
        var point = text.IndexOf('.');
        if (point >= 0 && text.Length - point > 2 ||
            !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            amount < Min / 10m || amount > Max / 10m) return false;
        value = (int)(amount * 10);
        return true;
    }
}
