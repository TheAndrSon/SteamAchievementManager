/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would be
 *    appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System.Text;

namespace SAM.Core.Valve;

/// <summary>
/// Valve KeyValues tree. Supports the binary format used by Steam's
/// UserGameStatsSchema files and the text format used by app manifests.
/// </summary>
public sealed class KeyValue
{
    private static readonly KeyValue Invalid = new();

    public string Name = "<root>";
    public KeyValueType Type = KeyValueType.None;
    public object? Value;
    public bool Valid;
    public List<KeyValue>? Children;

    public KeyValue this[string key]
    {
        get
        {
            if (Children is null)
            {
                return Invalid;
            }

            KeyValue? child = Children.FirstOrDefault(
                c => string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase));
            return child ?? Invalid;
        }
    }

    public string AsString(string defaultValue)
    {
        if (!Valid || Value is null)
        {
            return defaultValue;
        }

        return Value.ToString() ?? defaultValue;
    }

    public int AsInteger(int defaultValue)
    {
        if (!Valid)
        {
            return defaultValue;
        }

        return Type switch
        {
            KeyValueType.String or KeyValueType.WideString =>
                int.TryParse((string)Value!, out int value) ? value : defaultValue,
            KeyValueType.Int32 => (int)Value!,
            KeyValueType.Float32 => (int)(float)Value!,
            KeyValueType.UInt64 => (int)((ulong)Value! & 0xFFFFFFFF),
            _ => defaultValue,
        };
    }

    public float AsFloat(float defaultValue)
    {
        if (!Valid)
        {
            return defaultValue;
        }

        return Type switch
        {
            KeyValueType.String or KeyValueType.WideString =>
                float.TryParse((string)Value!, out float value) ? value : defaultValue,
            KeyValueType.Int32 => (int)Value!,
            KeyValueType.Float32 => (float)Value!,
            KeyValueType.UInt64 => (ulong)Value! & 0xFFFFFFFF,
            _ => defaultValue,
        };
    }

    public bool AsBoolean(bool defaultValue)
    {
        if (!Valid)
        {
            return defaultValue;
        }

        return Type switch
        {
            KeyValueType.String or KeyValueType.WideString =>
                int.TryParse((string)Value!, out int value) ? value != 0 : defaultValue,
            KeyValueType.Int32 => (int)Value! != 0,
            KeyValueType.Float32 => (int)(float)Value! != 0,
            KeyValueType.UInt64 => (ulong)Value! != 0,
            _ => defaultValue,
        };
    }

    public override string ToString()
    {
        if (!Valid)
        {
            return "<invalid>";
        }

        return Type == KeyValueType.None ? Name : $"{Name} = {Value}";
    }

    public static KeyValue? LoadAsBinary(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var kv = new KeyValue();
            return kv.ReadAsBinary(input) ? kv : null;
        }
        catch
        {
            return null;
        }
    }

    public bool ReadAsBinary(Stream input)
    {
        Children = new List<KeyValue>();
        try
        {
            while (true)
            {
                var type = (KeyValueType)input.ReadValueU8();
                if (type == KeyValueType.End)
                {
                    break;
                }

                var current = new KeyValue
                {
                    Type = type,
                    Name = input.ReadStringUnicode(),
                };

                switch (type)
                {
                    case KeyValueType.None:
                        current.ReadAsBinary(input);
                        break;
                    case KeyValueType.String:
                        current.Valid = true;
                        current.Value = input.ReadStringUnicode();
                        break;
                    case KeyValueType.WideString:
                        throw new FormatException("wstring is unsupported");
                    case KeyValueType.Int32:
                        current.Valid = true;
                        current.Value = input.ReadValueS32();
                        break;
                    case KeyValueType.UInt64:
                        current.Valid = true;
                        current.Value = input.ReadValueU64();
                        break;
                    case KeyValueType.Float32:
                        current.Valid = true;
                        current.Value = input.ReadValueF32();
                        break;
                    case KeyValueType.Color:
                    case KeyValueType.Pointer:
                        current.Valid = true;
                        current.Value = input.ReadValueU32();
                        break;
                    default:
                        throw new FormatException();
                }

                Children.Add(current);
            }

            Valid = true;
            return input.Position == input.Length;
        }
        catch
        {
            return false;
        }
    }

    public static KeyValue? LoadAsText(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return ParseText(File.ReadAllText(path, Encoding.UTF8));
        }
        catch
        {
            return null;
        }
    }

    public static KeyValue ParseText(string text)
    {
        var root = new KeyValue
        {
            Name = "<root>",
            Type = KeyValueType.None,
            Valid = true,
            Children = new List<KeyValue>(),
        };

        int index = 0;
        ParseBlock(text, ref index, root, false);
        return root;
    }

    private static void ParseBlock(string text, ref int index, KeyValue parent, bool insideBrace)
    {
        while (true)
        {
            SkipTrivia(text, ref index);
            if (index >= text.Length)
            {
                return;
            }

            if (text[index] == '}')
            {
                index++;
                if (insideBrace)
                {
                    return;
                }

                continue;
            }

            string key = ReadToken(text, ref index);
            if (key.Length == 0)
            {
                index++;
                continue;
            }

            SkipTrivia(text, ref index);
            if (index >= text.Length)
            {
                AddString(parent, key, "");
                return;
            }

            if (text[index] == '{')
            {
                index++;
                var child = new KeyValue
                {
                    Name = key,
                    Type = KeyValueType.None,
                    Valid = true,
                    Children = new List<KeyValue>(),
                };
                ParseBlock(text, ref index, child, true);
                parent.Children!.Add(child);
                continue;
            }

            if (text[index] == '}')
            {
                AddString(parent, key, "");
                continue;
            }

            string value = ReadToken(text, ref index);
            AddString(parent, key, value);
        }
    }

    private static void AddString(KeyValue parent, string key, string value)
    {
        parent.Children!.Add(new KeyValue
        {
            Name = key,
            Type = KeyValueType.String,
            Value = value,
            Valid = true,
        });
    }

    private static void SkipTrivia(string text, ref int index)
    {
        while (index < text.Length)
        {
            char c = text[index];
            if (char.IsWhiteSpace(c))
            {
                index++;
                continue;
            }

            if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                index += 2;
                while (index < text.Length && text[index] != '\n')
                {
                    index++;
                }

                continue;
            }

            break;
        }
    }

    private static string ReadToken(string text, ref int index)
    {
        if (index >= text.Length)
        {
            return "";
        }

        if (text[index] == '"')
        {
            index++;
            var builder = new StringBuilder();
            while (index < text.Length)
            {
                char c = text[index++];
                if (c == '"')
                {
                    break;
                }

                if (c == '\\' && index < text.Length)
                {
                    char escaped = text[index++];
                    builder.Append(escaped switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        _ => escaped,
                    });
                    continue;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }

        int start = index;
        while (index < text.Length)
        {
            char c = text[index];
            if (char.IsWhiteSpace(c) || c == '{' || c == '}' ||
                (c == '/' && index + 1 < text.Length && text[index + 1] == '/'))
            {
                break;
            }

            index++;
        }

        return text[start..index];
    }
}
