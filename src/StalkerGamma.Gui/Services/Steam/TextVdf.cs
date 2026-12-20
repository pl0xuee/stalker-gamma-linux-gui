using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>
/// Reader for Steam's text KeyValues files (loginusers.vdf, libraryfolders.vdf,
/// compatibilitytool.vdf). Maps are case-insensitive dictionaries of string or nested map;
/// a repeated key keeps its first value, as Steam does. config.vdf is edited as raw text by
/// <see cref="ConfigVdfService"/> instead, so its formatting survives.
/// </summary>
public static class TextVdf
{
    /// <summary>Throws InvalidDataException on unbalanced braces or a missing value.</summary>
    public static Dictionary<string, object> Parse(string text)
    {
        var pos = 0;
        return ParseMap(text, ref pos, topLevel: true);
    }

    /// <summary>The map at <paramref name="path"/> (keys compared case-insensitively), or null.</summary>
    public static Dictionary<string, object>? Map(Dictionary<string, object> root, params string[] path)
    {
        var current = root;
        foreach (var key in path)
        {
            if (!current.TryGetValue(key, out var next) || next is not Dictionary<string, object> map)
            {
                return null;
            }
            current = map;
        }
        return current;
    }

    public static string? Str(Dictionary<string, object> map, string key) =>
        map.TryGetValue(key, out var v) && v is string s ? s : null;

    private static Dictionary<string, object> ParseMap(string text, ref int pos, bool topLevel)
    {
        var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var token = NextToken(text, ref pos, out var quoted);
            if (token is null)
            {
                if (topLevel)
                {
                    return map;
                }
                throw new InvalidDataException("Unexpected end of file inside a block");
            }
            if (!quoted && token == "}")
            {
                if (topLevel)
                {
                    throw new InvalidDataException("Unbalanced closing brace");
                }
                return map;
            }
            if (!quoted && token == "{")
            {
                throw new InvalidDataException("Block without a key");
            }

            var value = NextToken(text, ref pos, out var valueQuoted)
                ?? throw new InvalidDataException($"Key \"{token}\" has no value");
            if (!valueQuoted && value == "{")
            {
                var child = ParseMap(text, ref pos, topLevel: false);
                map.TryAdd(token, child);
            }
            else if (!valueQuoted && value == "}")
            {
                throw new InvalidDataException($"Key \"{token}\" has no value");
            }
            else
            {
                map.TryAdd(token, value);
            }
        }
    }

    private static string? NextToken(string text, ref int pos, out bool quoted)
    {
        quoted = false;
        while (pos < text.Length)
        {
            var c = text[pos];
            if (char.IsWhiteSpace(c))
            {
                pos++;
            }
            else if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
            {
                while (pos < text.Length && text[pos] != '\n')
                {
                    pos++;
                }
            }
            else
            {
                break;
            }
        }
        if (pos >= text.Length)
        {
            return null;
        }

        if (text[pos] is '{' or '}')
        {
            return text[pos++].ToString();
        }

        var sb = new StringBuilder();
        if (text[pos] == '"')
        {
            quoted = true;
            pos++;
            while (pos < text.Length && text[pos] != '"')
            {
                if (text[pos] == '\\' && pos + 1 < text.Length)
                {
                    pos++;
                    sb.Append(
                        text[pos] switch
                        {
                            'n' => '\n',
                            't' => '\t',
                            _ => text[pos],
                        }
                    );
                }
                else
                {
                    sb.Append(text[pos]);
                }
                pos++;
            }
            if (pos >= text.Length)
            {
                throw new InvalidDataException("Unterminated string");
            }
            pos++;
            return sb.ToString();
        }

        while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] is not ('{' or '}' or '"'))
        {
            sb.Append(text[pos++]);
        }
        return sb.ToString();
    }
}
