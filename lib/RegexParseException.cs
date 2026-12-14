#if !ZERO_DOTNET
namespace System.Text.RegularExpressions
{
    // The syntax errors reported by the subset in Regex.cs, with .NET's values.
    public enum RegexParseError
    {
        Unknown = 0,
        UnrecognizedEscape = 5,
        InsufficientOrInvalidHexDigits = 8,
        UnescapedEndingBackslash = 13,
        InvalidGroupingConstruct = 15,
        CaptureGroupNameInvalid = 20,
        UnterminatedBracket = 22,
        ReversedCharacterRange = 24,
        InsufficientClosingParentheses = 26,
        ReversedQuantifierRange = 27,
        NestedQuantifiersNotParenthesized = 28,
        QuantifierAfterNothing = 29,
        InsufficientOpeningParentheses = 30,
    }

    public sealed class RegexParseException : ArgumentException
    {
        public RegexParseError Error { get; }
        public int Offset { get; }

        internal RegexParseException(ReadOnlySpan<char> pattern, RegexParseError error, int offset)
            : base("Invalid pattern '" + new string(pattern) + "' at offset " + offset.ToString()
                + ". " + Reason(pattern, error, offset))
        {
            Error = error;
            Offset = offset;
        }

        private static string Reason(ReadOnlySpan<char> pattern, RegexParseError error, int offset) => error switch
        {
            RegexParseError.UnrecognizedEscape => "Unrecognized escape sequence \\" + pattern[offset - 1].ToString() + ".",
            RegexParseError.InsufficientOrInvalidHexDigits => "Insufficient or invalid hexadecimal digits.",
            RegexParseError.UnescapedEndingBackslash => "Illegal \\ at end of pattern.",
            RegexParseError.InvalidGroupingConstruct => "Unrecognized grouping construct.",
            RegexParseError.CaptureGroupNameInvalid => "Invalid group name: Group names must begin with a word character.",
            RegexParseError.UnterminatedBracket => "Unterminated [] set.",
            RegexParseError.ReversedCharacterRange => "[x-y] range in reverse order.",
            RegexParseError.InsufficientClosingParentheses => "Not enough )'s.",
            RegexParseError.ReversedQuantifierRange => "Illegal {x,y} with x > y.",
            RegexParseError.NestedQuantifiersNotParenthesized => "Nested quantifier '" + pattern[offset - 1].ToString() + "'.",
            RegexParseError.QuantifierAfterNothing => "Quantifier '" + pattern[offset - 1].ToString() + "' following nothing.",
            RegexParseError.InsufficientOpeningParentheses => "Too many )'s.",
            _ => "Invalid pattern.",
        };
    }
}
#endif
