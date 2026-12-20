using System.Text;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Blanks comments and string contents but keeps code, including the code inside interpolation holes.
/// A plain media-type literal starting with application/json survives, normalised to that text.
/// </summary>
internal sealed class IntegrationRequestBodyMasker(string source)
{
    private const string JsonMediaType = "application/json";

    private readonly StringBuilder output = new();
    private int position;

    internal static string Mask(string source) => new IntegrationRequestBodyMasker(source).Run();

    private string Run()
    {
        ReadCode(inHole: false);

        return output.ToString();
    }

    private void ReadCode(bool inHole)
    {
        var depth = 0;

        while (position < source.Length)
        {
            if (inHole && source[position] == '}' && depth == 0)
            {
                return;
            }

            depth += source[position] switch { '{' => 1, '}' => -1, _ => 0 };
            ReadToken();
        }
    }

    private void ReadToken()
    {
        if (StartsWith("//"))
        {
            SkipLineComment();
        }
        else if (StartsWith("/*"))
        {
            SkipBlockComment();
        }
        else if (source[position] == '\'')
        {
            SkipCharLiteral();
        }
        else if (!TryReadString())
        {
            output.Append(source[position++]);
        }
    }

    private void SkipLineComment()
    {
        while (position < source.Length && source[position] != '\n')
        {
            position++;
        }

        output.Append(' ');
    }

    private void SkipBlockComment()
    {
        var end = source.IndexOf("*/", position + 2, StringComparison.Ordinal);
        position = end < 0 ? source.Length : end + 2;
        output.Append(' ');
    }

    private void SkipCharLiteral()
    {
        position += source.ElementAtOrDefault(position + 1) == '\\' ? 3 : 2;

        while (position < source.Length && source[position] != '\'')
        {
            position++;
        }

        position++;
        output.Append("''");
    }

    private bool TryReadString()
    {
        var cursor = position;
        var dollars = 0;
        var verbatim = false;

        for (; cursor < source.Length && source[cursor] is '$' or '@'; cursor++)
        {
            dollars += source[cursor] == '$' ? 1 : 0;
            verbatim |= source[cursor] == '@';
        }

        if (cursor >= source.Length || source[cursor] != '"')
        {
            return false;
        }

        var quotes = RunLength(cursor, '"');
        position = cursor;

        if (quotes >= 3 && !verbatim)
        {
            ReadRaw(quotes, dollars);
        }
        else
        {
            ReadQuoted(dollars > 0, verbatim);
        }

        return true;
    }

    private void ReadQuoted(bool interpolated, bool verbatim)
    {
        position++;
        output.Append('"');
        var content = new StringBuilder();

        var closed = false;

        while (position < source.Length && !closed)
        {
            closed = ReadQuotedStep(interpolated, verbatim, content);
        }

        if (!interpolated && content.ToString().StartsWith(JsonMediaType, StringComparison.Ordinal))
        {
            output.Append(JsonMediaType);
        }

        output.Append('"');
    }

    private bool ReadQuotedStep(bool interpolated, bool verbatim, StringBuilder content)
    {
        var current = source[position];
        var next = source.ElementAtOrDefault(position + 1);

        if (current == '"' && verbatim && next == '"')
        {
            position += 2;
        }
        else if (current == '"')
        {
            position++;

            return true;
        }
        else if (current == '\\' && !verbatim)
        {
            position += 2;
        }
        else if (interpolated && current == '{' && next != '{')
        {
            position++;
            ReadHole(1);
        }
        else
        {
            content.Append(current);
            position += interpolated && current == '{' ? 2 : 1;
        }

        return false;
    }

    private void ReadRaw(int quotes, int dollars)
    {
        position += quotes;
        output.Append('"');
        var closing = new string('"', quotes);

        while (position < source.Length && !StartsWith(closing))
        {
            var braces = source[position] == '{' ? RunLength(position, '{') : 0;

            if (dollars > 0 && braces >= dollars)
            {
                position += braces;
                ReadHole(dollars);
            }
            else
            {
                position += Math.Max(braces, 1);
            }
        }

        position = Math.Min(source.Length, position + quotes);
        output.Append('"');
    }

    private void ReadHole(int closingBraces)
    {
        output.Append(' ');
        ReadCode(inHole: true);
        position = Math.Min(source.Length, position + closingBraces);
        output.Append(' ');
    }

    private int RunLength(int start, char character)
    {
        var end = start;

        while (end < source.Length && source[end] == character)
        {
            end++;
        }

        return end - start;
    }

    private bool StartsWith(string text) => string.CompareOrdinal(source, position, text, 0, text.Length) == 0;
}
