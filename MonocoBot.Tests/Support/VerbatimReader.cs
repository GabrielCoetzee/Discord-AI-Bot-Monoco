using System.Text.RegularExpressions;
using MonocoBot.Errands;

namespace MonocoBot.Tests.Support;

/// <summary>
/// Reads what <see cref="Verbatim"/> showed back into what was written: each mark as what it stands for, each code as
/// its character, and each escape without its backslash. That every text reads back shows the preview loses nothing:
/// two texts that differ are never shown as the same characters. Whether two characters look alike is the plain set's
/// to decide, and its own tests pin that.
/// </summary>
public static partial class VerbatimReader
{
    public static string AsWritten(params IEnumerable<string> shown) => string.Concat(shown.Select(Read));

    /// <remarks>
    /// The marks go first: a mark character that was written is shown as its code, so every one left in the text is
    /// a mark, and decoding the codes first would turn those written ones into marks.
    /// </remarks>
    private static string Read(string shown)
    {
        var unmarked = shown.Replace(Verbatim.HiddenBreak, "").Replace(Verbatim.HiddenSpace, " ");
        var unescaped = Escape().Replace(unmarked, "$1");

        return Code().Replace(unescaped, code => char.ConvertFromUtf32(Convert.ToInt32(code.Groups[1].Value, 16)));
    }

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex Escape();

    [GeneratedRegex("\u2039U\\+([0-9A-F]{4,6})\u203A")]
    private static partial Regex Code();
}
