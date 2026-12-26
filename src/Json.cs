using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LOMChat;

internal static class Json
{
	internal static string Str(string s)
	{
		if (s == null)
		{
			return "null";
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length + 16);
		stringBuilder.Append('"');
		foreach (char c in s)
		{
			switch (c)
			{
			case '\n':
				stringBuilder.Append("\\n");
				continue;
			case '\r':
				stringBuilder.Append("\\r");
				continue;
			case '\t':
				stringBuilder.Append("\\t");
				continue;
			case '\b':
				stringBuilder.Append("\\b");
				continue;
			case '\f':
				stringBuilder.Append("\\f");
				continue;
			}
			if (c != '"')
			{
				if (c == '\\')
				{
					stringBuilder.Append("\\\\");
				}
				else if (c < ' ')
				{
					StringBuilder stringBuilder2 = stringBuilder.Append("\\u");
					int num = c;
					stringBuilder2.Append(num.ToString("x4"));
				}
				else
				{
					stringBuilder.Append(c);
				}
			}
			else
			{
				stringBuilder.Append("\\\"");
			}
		}
		stringBuilder.Append('"');
		return stringBuilder.ToString();
	}

	internal static object Parse(string s)
	{
		if (s == null)
		{
			return null;
		}
		int i = 0;
		return ParseValue(s, ref i);
	}

	private static void SkipWs(string s, ref int i)
	{
		while (i < s.Length)
		{
			char c = s[i];
			if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
			{
				i++;
				continue;
			}
			break;
		}
	}

	private static object ParseValue(string s, ref int i)
	{
		SkipWs(s, ref i);
		if (i >= s.Length)
		{
			return null;
		}
		char c = s[i];
		switch (c)
		{
		case '{':
			return ParseObject(s, ref i);
		case '[':
			return ParseArray(s, ref i);
		case '"':
			return ParseString(s, ref i);
		case 'f':
		case 't':
			if (string.CompareOrdinal(s, i, "true", 0, 4) == 0)
			{
				i += 4;
				return true;
			}
			if (string.CompareOrdinal(s, i, "false", 0, 5) == 0)
			{
				i += 5;
				return false;
			}
			break;
		}
		if (c == 'n' && string.CompareOrdinal(s, i, "null", 0, 4) == 0)
		{
			i += 4;
			return null;
		}
		return ParseNumber(s, ref i);
	}

	private static Dictionary<string, object> ParseObject(string s, ref int i)
	{
		Dictionary<string, object> dictionary = new Dictionary<string, object>(StringComparer.Ordinal);
		i++;
		SkipWs(s, ref i);
		if (i < s.Length && s[i] == '}')
		{
			i++;
			return dictionary;
		}
		while (i < s.Length)
		{
			SkipWs(s, ref i);
			if (i >= s.Length || s[i] != '"')
			{
				break;
			}
			string key = ParseString(s, ref i);
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ':')
			{
				i++;
			}
			object value = ParseValue(s, ref i);
			dictionary[key] = value;
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ',')
			{
				i++;
				continue;
			}
			if (i < s.Length && s[i] == '}')
			{
				i++;
			}
			break;
		}
		return dictionary;
	}

	private static List<object> ParseArray(string s, ref int i)
	{
		List<object> list = new List<object>();
		i++;
		SkipWs(s, ref i);
		if (i < s.Length && s[i] == ']')
		{
			i++;
			return list;
		}
		while (i < s.Length)
		{
			list.Add(ParseValue(s, ref i));
			SkipWs(s, ref i);
			if (i < s.Length && s[i] == ',')
			{
				i++;
				continue;
			}
			if (i < s.Length && s[i] == ']')
			{
				i++;
			}
			break;
		}
		return list;
	}

	private static string ParseString(string s, ref int i)
	{
		StringBuilder stringBuilder = new StringBuilder();
		i++;
		while (i < s.Length)
		{
			char c = s[i++];
			switch (c)
			{
			default:
				stringBuilder.Append(c);
				continue;
			case '\\':
			{
				if (i >= s.Length)
				{
					break;
				}
				char c2 = s[i++];
				switch (c2)
				{
				case '"':
					stringBuilder.Append('"');
					break;
				case '\\':
					stringBuilder.Append('\\');
					break;
				case '/':
					stringBuilder.Append('/');
					break;
				case 'b':
					stringBuilder.Append('\b');
					break;
				case 'f':
					stringBuilder.Append('\f');
					break;
				case 'n':
					stringBuilder.Append('\n');
					break;
				case 'r':
					stringBuilder.Append('\r');
					break;
				case 't':
					stringBuilder.Append('\t');
					break;
				case 'u':
					if (i + 4 <= s.Length)
					{
						if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
						{
							stringBuilder.Append((char)result);
						}
						i += 4;
					}
					break;
				default:
					stringBuilder.Append(c2);
					break;
				}
				continue;
			}
			case '"':
				break;
			}
			break;
		}
		return stringBuilder.ToString();
	}

	private static object ParseNumber(string s, ref int i)
	{
		int num = i;
		while (i < s.Length)
		{
			char c = s[i];
			if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
			{
				i++;
				continue;
			}
			break;
		}
		if (double.TryParse(s.Substring(num, i - num), NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
		{
			return result;
		}
		return null;
	}

	internal static object Get(object root, string path)
	{
		if (root == null || string.IsNullOrEmpty(path))
		{
			return root;
		}
		object obj = root;
		string[] array = path.Split('/');
		for (int i = 0; i < array.Length; i++)
		{
			if (obj is Dictionary<string, object> dictionary)
			{
				if (!dictionary.TryGetValue(array[i], out var value))
				{
					return null;
				}
				obj = value;
				continue;
			}
			if (obj is List<object> list)
			{
				if (!int.TryParse(array[i], out var result))
				{
					return null;
				}
				if (result < 0 || result >= list.Count)
				{
					return null;
				}
				obj = list[result];
				continue;
			}
			return null;
		}
		return obj;
	}

	internal static string GetStr(object root, string path)
	{
		object obj = Get(root, path);
		return obj as string;
	}
}
